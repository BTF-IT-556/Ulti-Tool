using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Driveglass
{
    sealed partial class Desktop
    {
        public bool TestMenu()
        {
            var menu=Get<Menu>("Commands");
            if(menu.Items.Count!=6) return false;
            foreach(MenuItem item in menu.Items) if(item.Items.Count==0) return false;
            ((MenuItem)((MenuItem)menu.Items[0]).Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if(Get<TabControl>("Tabs").SelectedIndex!=1) return false;
            ((MenuItem)((MenuItem)menu.Items[2]).Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if(Get<TabControl>("Tabs").SelectedIndex!=3) return false;
            ((MenuItem)((MenuItem)menu.Items[4]).Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            return Get<TabControl>("Tabs").SelectedIndex==5;
        }
        public bool TestPrompt()
        {
            var disk=selected;
            Ask(disk);
            var w=prompts[disk.Key];
            var body=(StackPanel)((ScrollViewer)w.Content).Content;
            var buttons=((WrapPanel)body.Children[3]).Children.OfType<Button>().ToArray();
            if(Window.Topmost || !w.Topmost || w.Owner!=null || w.ShowActivated || buttons.Length!=2 || buttons.Any(b=>b.IsDefault) || (string)buttons[1].Content!="Skip") return false;
            Ask(disk); var other=new Disk{Size=4096,Bus=7,Number=9}; disks.Add(other); Ask(other);
            if(asking.Count!=1 || prompts.Count!=1) return false;
            buttons[1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); ShowNext();
            if(prompts.Count!=1 || !prompts.ContainsKey(other.Key) || active!=null) return false;
            ClosePrompt(other);
            Ask(disk); prompts[disk.Key].Close();
            if(prompts.Count!=0 || active!=null) return false;
            Ask(disk); Ask(other); Get<Button>("Switch").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            return Mode==Policy.Manual && prompts.Count==0 && asking.Count==0 && pending.Count==0 && active==null;
        }
    }
    sealed class MemoryBlocks : ITarget
    {
        public byte[] Bytes;
        public bool Corrupt, Fault;
        public int Writes;
        public MemoryBlocks(int length) { Bytes=new byte[length]; }
        public void Read(long at,byte[] buf,int n)
        {
            if(Fault) throw new IOException("simulated read fault");
            Buffer.BlockCopy(Bytes,(int)at,buf,0,n);
            if(Corrupt) buf[0]^=1;
        }
        public void Write(long at,byte[] buf,int n) { Writes++; Buffer.BlockCopy(buf,0,Bytes,(int)at,n); }
        public void Flush() {}
    }
    static class Tests
    {
        static int passed;
        static void Check(bool yes,string name)
        {
            if(!yes) throw new Exception("FAILED "+name);
            passed++; Console.WriteLine("PASS  "+name);
        }
        static void Reject(Action a,string name)
        {
            try { a(); } catch(IOException) { Check(true,name); return; }
            throw new Exception("Expected rejection: "+name);
        }
        static Disk Fake(int number)
        {
            return new Disk{Number=number,Size=4*Format.MiB,Bus=7,Path=@"\\?\test"+number,Serial="test"+number,Uid="id"+number,Trusted=true,Sector=512,PhysicalSector=4096,Name="Test USB"};
        }
        static Job Job() { return new Job{Log=s=>{}}; }
        static void ConnectionsTest(string folder)
        {
            string path=Path.Combine(folder,"settings.ini");
            var prefs=new Preferences(path);
            Check(prefs.Read()==Policy.Ask && prefs.EnabledMode()==Policy.Ask,"default Ask");
            prefs.Save(Policy.Always); prefs.Save(Policy.Manual);
            prefs=new Preferences(path);
            Check(prefs.Read()==Policy.Manual && prefs.EnabledMode()==Policy.Always,"off survives restart and remembers Always");
            prefs.Save(prefs.EnabledMode()); Check(new Preferences(path).Read()==Policy.Always,"on restores Always");
            prefs.Save(Policy.Ask); prefs.Save(Policy.Manual);
            Check(new Preferences(path).EnabledMode()==Policy.Ask,"off remembers Ask");
            File.WriteAllText(path,"garbage"); Check(prefs.Read()==Policy.Ask,"corrupt preference fails to Ask");
            var now=DateTime.UtcNow;
            var c=new Connections();
            var d=Fake(2); d.Parts.Add(new Part{Letter="Q",Number=1});
            var disks=new List<Disk>{d};
            Func<Policy,List<Tuple<Disk,Decision>>> poll=m=>c.Update(disks,m,now=now.AddSeconds(6));
            Check(poll(Policy.Always).Count==0 && poll(Policy.Always).Count==0,"existing drive idle");
            disks.Clear(); poll(Policy.Ask); disks.Add(d);
            Check(poll(Policy.Ask).Count==0,"debounce arrival");
            Check(poll(Policy.Ask).Single().Item2==Decision.Ask,"fixed USB prompts once");
            Check(poll(Policy.Ask).Count==0,"Skip and dismissal do not repeat");
            d.Parts[0].Letter="W";
            Check(poll(Policy.Always).Count==0 && poll(Policy.Always).Count==0,"letter or policy change cannot undo Skip");
            disks.Clear(); poll(Policy.Always); disks.Add(d); poll(Policy.Always);
            Check(poll(Policy.Always).Single().Item2==Decision.Scan && poll(Policy.Always).Count==0,"reinsert automatically scans once");
            disks.Clear(); poll(Policy.Manual); disks.Add(d); poll(Policy.Manual);
            Check(poll(Policy.Always).Count==0,"Off suppresses insertion even after On");
            d.Bus=11; Check(!d.Eligible,"internal SATA excluded");
            d.Removable=true; Check(d.Eligible,"removable on non-USB");
            d.Boot=true; Check(!d.Eligible,"boot drives excluded"); d.Boot=false;
            d.Offline=true; Check(!d.Eligible,"offline excluded"); d.Offline=false; d.Removable=false;
            d.Pnp=@"USBSTOR\flash"; Check(d.Eligible,"USB PnP fallback");
            Check(Inventory.VolumeId(new[]{@"\\?\Volume{11111111-2222-3333-4444-555555555555}\"})!="","volume GUID recognition");
            Reject(()=>Inventory.Match(new List<Disk>{Fake(2)},d),"number reuse rejected");
            var ui=new Desktop(true); var toggle=(Button)ui.Window.FindName("Switch"); var mode=(ComboBox)ui.Window.FindName("Mode");
            mode.SelectedIndex=1; toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(mode.SelectedIndex==2 && toggle.Content.ToString().EndsWith("Off") && ((Button)ui.Window.FindName("Scan")).IsEnabled,"UI Off plus manual Scan now enabled");
            toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(mode.SelectedIndex==1 && toggle.Content.ToString().EndsWith("On"),"UI On restores Always");
            mode.SelectedIndex=0; toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(mode.SelectedIndex==0,"UI On restores Ask");
            foreach(TabItem tab in ((TabControl)ui.Window.FindName("Tabs")).Items) { tab.IsSelected=true; var root=(FrameworkElement)ui.Window.Content; root.Measure(new Size(980,650)); root.Arrange(new Rect(0,0,980,650)); root.UpdateLayout(); }
            Check(true,"all six simulated tabs render at compact width");
            Check(ui.TestPrompt(),"ownerless topmost dialog, Skip, close, one at a time, disconnect and Off clear prompts");
            Check(ui.TestMenu(),"menu groups route to partitions, recovery and setup");
        }
        static void IoTest(string folder)
        {
            int length=Format.MiB*2+512;
            var src=new MemoryBlocks(length); new Random(88).NextBytes(src.Bytes);
            var dst=new MemoryBlocks(length);
            var full=Surface.Test(Job(),src,0,length,512,true);
            Check(full.Grade==Grade.Good && full.Detail.Contains("100%"),"full surface with short final block");
            long capacity=8000000000000L;
            var sample=Surface.Offsets(capacity,4096,false).ToArray();
            Check(sample.Length==256 && sample[0]==0 && sample.Last()+Format.MiB==capacity && sample.All(v=>v%4096==0),"quick coverage first to last aligned on 4K");
            Reject(()=>Surface.Geometry(444,512),"invalid geometry");
            src.Fault=true;
            Check(Surface.Test(Job(),src,0,length,512,false).Grade==Grade.Warning,"failed reads not healthy"); src.Fault=false;
            Copying.Transfer(Job(),src,dst,length);
            Check(src.Writes==0 && dst.Bytes.SequenceEqual(src.Bytes),"verified clone, read-only source");
            dst.Corrupt=true; Reject(()=>Copying.Transfer(Job(),src,dst,length),"clone mismatch stops");
            var cancellation=Job(); cancellation.Cancel("Removed");
            try { Surface.Test(cancellation,src,0,length,512,true); throw new Exception("cancel failed"); } catch(OperationCanceledException) { Check(true,"removal cancellation"); }
            string image=Path.Combine(folder,"test.img"); Copying.Export(Job(),src,512,1024,image);
            Check(File.ReadAllBytes(image).SequenceEqual(src.Bytes.Skip(512).Take(1024)),"image range exact");
            Reject(()=>Copying.Export(Job(),src,0,512,image),"no overwrite");
            var img=new MemoryBlocks(Format.MiB*2);
            var jpg=new byte[]{255,216,255,3,6,255,217}; img.Write(Format.MiB-2,jpg,jpg.Length);
            Check(Recovery.Search(Job(),img,img.Bytes.Length,true).Single().Size==7,"carving across buffer boundary");
            var boot=img.Bytes; boot[0]=235; boot[510]=85; boot[511]=170; Encoding.ASCII.GetBytes("EXFAT   ").CopyTo(boot,3); boot[108]=9; boot[72]=32;
            Check(Recovery.Search(Job(),img,img.Bytes.Length,false).Single().Size==16384,"exFAT volume candidate");
            boot[77]=1; Check(Recovery.Search(Job(),img,img.Bytes.Length,false).Count==0,"reject out-of-bounds candidates");
        }
        static void SafetyTest()
        {
            var a=Fake(1); var b=Fake(2);
            Copying.CheckPair(a,b);
            Reject(()=>Copying.CheckPair(a,a),"same target rejected");
            b.Boot=true; Reject(()=>Copying.CheckPair(a,b),"system target rejected"); b.Boot=false;
            b.Trusted=false; Reject(()=>Copying.CheckPair(a,b),"legacy inventory cannot write"); b.Trusted=true;
            b.ReadOnly=true; Reject(()=>Copying.CheckPair(a,b),"read-only target rejected"); b.ReadOnly=false;
            b.Size/=2; Reject(()=>Copying.CheckPair(a,b),"undersized target rejected"); b.Size*=2;
            b.Style="GPT"; Reject(()=>Copying.CheckPair(a,b),"initialized target rejected"); b.Style="RAW";
            b.Sector=4096; Reject(()=>Copying.CheckPair(a,b),"sector mismatch rejected"); b.Sector=512;
            b.Uid=a.Uid; Reject(()=>Copying.CheckPair(a,b),"ambiguous ID rejected");
            var op=new Change{Disk=a,Action=Edit.Initialize,Value="GPT"};
            a.Uid="a'; dangerous text ’"; var script=op.Script();
            Check(!script.Contains("dangerous text") && script.Contains("IsSystem") && script.Contains("Partition identity"),"reviewed script encodes untrusted values and checks identity");
            a.Style="GPT"; var p=new Part{Number=1,Size=a.Size,Data=true}; a.Parts.Add(p); a.Expected=1;
            op.Part=p; op.Action=Edit.Letter; op.Value="C"; Reject(op.Validate,"cannot assign C");
            op.Action=Edit.Format; op.Value="NTFS"; p.Protected=true; Reject(op.Validate,"protected partition rejected");
            p.Protected=false; op.Value="other"; Reject(op.Validate,"unsupported format rejected");
        }
        static void RecoveryTest(string folder)
        {
            var fat=new MemoryBlocks(512*100);
            byte[] b=fat.Bytes;
            b[0]=235; b[510]=85; b[511]=170; b[12]=2; b[13]=1; b[14]=1; b[16]=1; b[17]=16; b[19]=100; b[22]=1;
            Encoding.ASCII.GetBytes("FAT12   ").CopyTo(b,54);
            Encoding.ASCII.GetBytes("XAMPLE  TXT").CopyTo(b,1024); b[1024]=229; b[1024+26]=2; b[1024+28]=18;
            var rows=new List<Candidate>();
            RecoveryData.Fat(Job(),fat,b.Length,rows.Add);
            Check(rows.Single().Name=="?AMPLE.TXT" && rows[0].At==1536 && rows[0].Size==18,"deleted FAT12 candidate");
            b[515]=255;
            RecoveryData.Fat(Job(),fat,b.Length,rows.Add);
            Check(rows.Count==1,"ignore reused FAT clusters");
            string path=Path.Combine(folder,"fixture.dgr");
            RecoveryData.Save(path,"DGR1|fixture",rows); rows.Clear();
            RecoveryData.Load(path,"DGR1|fixture",b.Length,Job(),rows.Add);
            Check(rows.Count==1 && rows[0].At==1536,"reload saved recovery results");
            Reject(()=>RecoveryData.Load(path,"other",b.Length,Job(),rows.Add),"mismatched image rejected");
            Reject(()=>RecoveryData.Load(path,"DGR1|fixture",100,Job(),rows.Add),"index bounds checked");
            string duplicates=Directory.CreateDirectory(Path.Combine(folder,"same")).FullName;
            try {
                File.WriteAllText(Path.Combine(duplicates,"a"),"same"); File.WriteAllText(Path.Combine(duplicates,"b"),"same");
                File.WriteAllText(Path.Combine(duplicates,"c"),"diff"); string summary;
                var matches=Analyzer.Find(Job(),new[]{duplicates},true,out summary);
                Check(matches.Count==2 && matches[0].Hash==matches[1].Hash,"duplicate hashes distinguish same-length files");
            } finally { foreach(var f in Directory.GetFiles(duplicates)) File.Delete(f); Directory.Delete(duplicates); }
        }
        static void ClamTest(string folder)
        {
            var options=Path.Combine(folder,"options");
            new Options{VirusOnly=true,Alerts=false,Timing=true,Scanner=Provider.Defender}.Save(options);
            var saved=Options.Read(options);
            Check(saved.VirusOnly && !saved.Alerts && saved.Timing && saved.Scanner==Provider.Defender,"saved virus-only, provider and USB alert settings");
            var job=Job(); job.Source=Fake(4);
            var virusReport=new Report{VirusOnly=true,Running=true};
            int called=0;
            Checks.Run(job,virusReport,x=>{called++;return new Finding(Grade.Good,"No threats detected","One test file");},d=>{});
            Check(called==1 && virusReport.Hardware.Grade==Grade.Idle && virusReport.Surface.Grade==Grade.Idle && virusReport.Verdict(job.Source).Grade==Grade.Good,"virus-only bypasses every diagnostic");
            var clock=DateTime.UtcNow;
            var risk=new RiskWindow();
            Check(risk.Device(RiskWindow.Hid,"a",clock).Contains("HID"),"standalone HID warning without volume");
            Check(risk.Device(RiskWindow.Keyboard,"b",clock).Contains("keyboard"),"keyboard warning");
            Check(risk.Device(RiskWindow.Storage,"b",clock).Contains("share"),"correlate storage and keyboard");
            Check(risk.Device(RiskWindow.Storage,"c",clock)=="" && risk.Device(RiskWindow.Storage,"b",clock)=="","unrelated and duplicate arrivals");
            Check(risk.Process("powershell.exe",1,2,clock.AddSeconds(6)).Contains("Timing") && risk.Process("cmd.exe",2,2,clock)=="" && risk.Process("cmd.exe",1,2,clock.AddSeconds(13))=="","process timing excludes app children and old events");
            Check(RiskWindow.Script("AUTORUN.INF") && RiskWindow.Script("sample.ps1") && !RiskWindow.Script("sheet.xlsx"),"script indicator filenames");
            Check(Providers.DefenderArguments(@"X:\")==@"-Scan -ScanType 3 -DisableRemediation -File X:\","Defender report-only custom request");
            Reject(()=>Providers.DefenderArguments("C: /something"),"Defender rejects non-root arguments");
            var now=DateTime.UtcNow;
            var files=new[]{folder};
            string fake=Path.Combine(folder,"fake.exe"); Check(!Clam.Inspect(fake,files,now).Ready,"missing engine");
            File.WriteAllText(fake,"Nothing executable");
            Check(!Clam.Inspect(fake,files,now).Ready,"missing definitions");
            var header=Encoding.ASCII.GetBytes(("ClamAV-VDB:date:1:2:3:x:y:z:"+(long)(now-new DateTime(1970,1,1)).TotalSeconds).PadRight(600));
            foreach(string part in new[]{"main","daily"}) File.WriteAllBytes(Path.Combine(folder,part+".cvd"),header);
            Check(Clam.Inspect(fake,files,now).Ready && !Clam.Inspect(fake,files,now.AddDays(8)).Ready,"signature freshness from build header");
            var cmd=Clam.Arguments(folder,Path.Combine(folder,"list.txt"));
            Check(!cmd.Contains("--remove") && !cmd.Contains("--move") && cmd.Contains("--file-list") && cmd.Contains("--fail-if-cvd"),"report-only file list scan");
            var r=new ClamResult();
            var j=Job(); Check(r.Finish(0,1,0).Grade==Grade.Limited,"exit zero alone is incomplete");
            foreach(string s in new[]{"Known viruses: 150","Scanned files: 1","Infected files: 0"}) r.Parse(s,j,1);
            Check(r.Finish(0,1,0).Grade==Grade.Good,"complete scan summary");
            Check(r.Finish(2,1,0).Grade==Grade.Limited && r.Finish(0,2,0).Grade==Grade.Limited && r.Finish(0,1,1).Grade==Grade.Limited,"error, count mismatch and skips incomplete");
            r.Parse("Q:\\large: Heuristics.Limits.Exceeded.MaxFileSize FOUND",j,1);
            Check(r.Finish(1,1,0).Grade==Grade.Limited,"engine limits are not detections");
            r.Parse("Q:\\example: Simulated.Alert FOUND",j,1);
            Check(r.Finish(2,1,0).Grade==Grade.Danger,"detection preserved despite errors");
            var report=new Report{Virus=Finding.Pending("Missing"),Hardware=Finding.Pending("Unknown"),Surface=new Finding(Grade.Good,"Readable","")};
            Check(report.Verdict(Fake(0)).Grade==Grade.Limited,"partial checks do not pass");
        }
        static void RealClam(string folder)
        {
            var c=Clam.Inspect();
            if(!Engine.Bundled || !c.Ready) throw new Exception(c.Status);
            string file=Path.Combine(folder,"sample.txt"),list=Path.Combine(folder,"scan-list.txt");
            File.WriteAllText(file,"Harmless test content only. Driveglass integration fixture.");
            File.WriteAllLines(list,new[]{file},new UTF8Encoding(false));
            var result=new ClamResult(); var j=Job(); int code;
            using(var engine=new Engine("clamscan.exe",j))
                code=Runner.Run(engine.PathToExe,Clam.Arguments(c.Database,list),j.Token,s=>{Console.WriteLine(s); result.Parse(s,j,1);});
            Check(result.Finish(code,1,0).Grade==Grade.Good,"real verified clamscan on one generated harmless fixture");
        }
        [STAThread] public static int Main(string[] args)
        {
            string folder=Path.Combine(Path.GetTempPath(),"Driveglass-test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try {
                new Application();
                ConnectionsTest(folder); IoTest(folder); SafetyTest(); ClamTest(folder); RecoveryTest(folder);
                if(args.Contains("--clam")) RealClam(folder);
                Console.WriteLine(passed+" checks passed. No disks opened."); return 0;
            } catch(Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { foreach(string f in Directory.GetFiles(folder)) File.Delete(f); Directory.Delete(folder); }
        }
    }
}
