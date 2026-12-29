using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;

namespace Driveglass
{
    sealed class FileRow
    {
        public string Path,Hash="";
        public long Size;
        public override string ToString() { return Format.Size(Size)+"   "+(Hash==""?"":Hash.Substring(0,10)+"   ")+Path; }
    }
    static class Analyzer
    {
        public static string Hash(string path,Job j)
        {
            using(var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var hash=SHA256.Create()) {
                var b=new byte[Format.MiB]; int n;
                while((n=file.Read(b,0,b.Length))!=0) {
                    j.Token.ThrowIfCancellationRequested(); hash.TransformBlock(b,0,n,null,0);
                }
                hash.TransformFinalBlock(b,0,0);
                return BitConverter.ToString(hash.Hash).Replace("-","");
            }
        }
        public static List<FileRow> Find(Job j,IEnumerable<string> roots,bool duplicates,out string summary)
        {
            var files=new List<FileRow>(); var walk=new Walk();
            foreach(string root in roots) walk.Visit(root,j,(path,n)=>files.Add(new FileRow{Path=path,Size=n}));
            summary=walk.Count.ToString("N0")+" files   ·   "+Format.Size(walk.Bytes)+" logical size";
            if(duplicates) {
                var candidates=files.GroupBy(x=>x.Size).Where(g=>g.Count()>1).SelectMany(g=>g).ToList();
                int i=0;
                foreach(var row in candidates) {
                    j.Token.ThrowIfCancellationRequested();
                    j.Show("Comparing file content   ·   "+(++i)+" / "+candidates.Count,(int)(100.0*i/candidates.Count));
                    try { row.Hash=Hash(row.Path,j); } catch(IOException) { walk.Skipped++; } catch(UnauthorizedAccessException) { walk.Skipped++; }
                }
                var groups=candidates.Where(x=>x.Hash!="").GroupBy(x=>x.Hash).Where(g=>g.Count()>1).OrderByDescending(g=>g.First().Size).ToList();
                summary+="   ·   "+groups.Count+" groups with matching SHA-256";
                files=groups.SelectMany(g=>g).ToList();
            } else files=files.OrderByDescending(x=>x.Size).ToList();
            return files.Count==0 ? Empty(ref summary,walk.Skipped) : Finish(files,ref summary,walk.Skipped);
        }
        static List<FileRow> Empty(ref string info,long skipped) { return Finish(new List<FileRow>(),ref info,skipped); }
        static List<FileRow> Finish(List<FileRow> list,ref string info,long skipped) { info+="   ·   "+skipped+" skipped"; return list; }

        public static string Writes(Job j,Part p)
        {
            Device.CheckVolume(j.Source,p);
            string scratch=Path.Combine(p.Root,"Driveglass-"+Guid.NewGuid().ToString("N")+".tmp");
            var rng=new Random(44); var buf=new byte[Format.MiB]; rng.NextBytes(buf);
            var summary=new List<string>();
            using(var stream=new FileStream(scratch,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose|FileOptions.WriteThrough)) {
                for(int pass=0;pass<2;pass++) {
                    int count=pass==0?64:256, size=pass==0?Format.MiB:4096;
                    var clock=Stopwatch.StartNew();
                    for(int i=0;i<count;i++) {
                        j.Token.ThrowIfCancellationRequested();
                        if(pass==1) stream.Position=rng.Next(16384)*4096;
                        stream.Write(buf,0,size); j.Show(pass==0?"Writing sequentially":"Writing randomly",pass*50+i*50/count);
                    }
                    stream.Flush(true); clock.Stop();
                    summary.Add((pass==0?"Sequential 1 MiB":"Random 4 KiB")+"   ·   "+(count*size/clock.Elapsed.TotalSeconds/Format.MiB).ToString("0.00")+" MiB/s");
                }
            }
            return String.Join("\n",summary);
        }
    }
    sealed partial class Desktop
    {
        partial void MoreTools(StackPanel parent,Disk d)
        {
            if(d!=null) {
                var files=Card(parent,"Space and duplicates","Analyze all lettered volumes on this disk. Files are compared by size and SHA-256. Hard links may refer to the same data.");
                AddActions(files,Button("Largest files",()=>Analyze(d,false)),Button("Find duplicates",()=>Analyze(d,true)));
                if(d.Boot && d.Style=="MBR") {
                    var system=Card(parent,"System disk","Check MBR to GPT eligibility only. Windows writes diagnostic logs.");
                    AddActions(system,Button("Validate layout",()=>ReadTool(d,null,"mbr2gpt.exe","/validate /allowFullOS /disk:"+d.Number,"MBR2GPT validation")));
                }
                if(d.Eligible && d.Trusted && !d.ReadOnly) {
                    var writes=Card(parent,"Write benchmark","Uses a new temporary 64 MiB file. Sequential and random write tests require explicit confirmation.");
                    foreach(var p in d.Parts.Where(p=>p.Letter!="" && !p.Protected && p.Data))
                        AddActions(writes,Button("Benchmark "+p.Title,()=>{
                            RequireIdle();
                            if(!Confirm("Write benchmark",d.Identity+"\n"+p.Info+"\nWrite 65 MiB of test data to a new temporary file and remove it on close? This uses device write cycles.","WRITE "+p.Letter)) return;
                            RequireIdle(); Start(new Job{Source=d,Name="Write benchmark"},j=>Analyzer.Writes(j,p));
                        }));
                }
            }
            var tools=Card(parent,"Windows utilities","These open separate Windows tools. Availability depends on your edition. Verify the target again in Windows before continuing.");
            AddActions(tools,Button("Disk Management",()=>WindowsTool("mmc.exe","diskmgmt.msc")),Button("Manage BitLocker",()=>WindowsTool("control.exe","/name Microsoft.BitLockerDriveEncryption")),Button("Recovery Drive",()=>WindowsTool("RecoveryDrive.exe","")),Button("System image backup",()=>WindowsTool("control.exe","/name Microsoft.BackupAndRestore")));
        }
        void Analyze(Disk d,bool duplicates)
        {
            RequireIdle(); var parts=d.Parts.Where(x=>x.Letter!="").ToList();
            if(parts.Count==0) throw new IOException("No lettered volumes.");
            List<FileRow> rows=null; string summary="";
            Start(new Job{Source=d,Name=duplicates?"Duplicates":"Space analysis"},j=>{
                foreach(var p in parts) Device.CheckVolume(d,p);
                rows=Analyzer.Find(j,parts.Select(p=>p.Root),duplicates,out summary); return summary;
            },()=>{
                StackPanel panel; var w=Dialog(duplicates?"Matching files":"Largest files",out panel); w.Width=Math.Min(900,SystemParameters.WorkArea.Width-32);
                panel.Children.Add(Label(d.Short+"\n"+summary));
                var list=new ListBox{ItemsSource=rows,Height=Math.Min(370,SystemParameters.WorkArea.Height-280)}; panel.Children.Add(list);
                panel.Children.Add(Label("Review in Explorer before making changes. Matching hashes share the same leading code."));
                AddActions(panel,Button("Show in Explorer",()=>{
                    var row=list.SelectedItem as FileRow; if(row==null) return;
                    RequireIdle(); Device.CheckVolume(d,parts.Single(x=>row.Path.StartsWith(x.Root,StringComparison.OrdinalIgnoreCase)));
                    Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"/select,"+Runner.Q(row.Path));
                }),Button("Close",()=>w.Close()));
                w.ShowDialog();
            });
        }
    }
}
