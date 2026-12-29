using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Driveglass
{
    static class Runner
    {
        public static string Q(string s) { if(s.Contains("\"") || s.EndsWith("\\")) throw new ArgumentException("Invalid argument."); return "\""+s+"\""; }
        [DllImport("kernel32.dll")] static extern int GetOEMCP();
        public static int Run(string exe,string args,CancellationToken token,Action<string> line,bool utf8=false)
        {
            token.ThrowIfCancellationRequested();
            var enc=utf8?Encoding.UTF8:Encoding.GetEncoding(GetOEMCP());
            var info=new ProcessStartInfo(exe,args) { WorkingDirectory=Path.GetDirectoryName(exe),CreateNoWindow=true, UseShellExecute=false,
                RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true, StandardOutputEncoding=enc,StandardErrorEncoding=enc };
            if(utf8==false && (Path.GetFileName(exe)=="clamscan.exe" || Path.GetFileName(exe)=="freshclam.exe")) {
                info.EnvironmentVariables["PATH"]=Environment.SystemDirectory;
                info.EnvironmentVariables.Remove("OPENSSL_CONF"); info.EnvironmentVariables.Remove("OPENSSL_MODULES");
            }
            using(var p=new Process{StartInfo=info}) {
                object sync=new object();
                DataReceivedEventHandler handle=(s,e)=>{ if(!String.IsNullOrWhiteSpace(e.Data)) lock(sync) line(e.Data.Trim()); };
                p.OutputDataReceived+=handle; p.ErrorDataReceived+=handle;
                if(!p.Start()) throw new IOException("Could not launch "+exe);
                using(token.Register(()=>{ try { if(!p.HasExited) p.Kill(); } catch(Exception) {} })) {
                    p.StandardInput.Close(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); p.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    return p.ExitCode;
                }
            }
        }
    }

    sealed class Walk
    {
        public long Count, Bytes, Skipped, Empty, Scripts;
        public void Visit(string root,Job j,Action<string,long> take)
        {
            var todo=new Stack<string>();
            todo.Push(root);
            while(todo.Count>0) {
                j.Token.ThrowIfCancellationRequested();
                string folder=todo.Pop();
                try {
                    if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0) { Skipped++; continue; }
                    foreach(var path in Directory.EnumerateFileSystemEntries(folder)) {
                        j.Token.ThrowIfCancellationRequested();
                        FileAttributes a;
                        long size;
                        try {
                            a=File.GetAttributes(path);
                            if((a&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.Device))!=0 || path.Contains("\r") || path.Contains("\n")) { Skipped++; continue; }
                            if((a&FileAttributes.Directory)!=0) { todo.Push(path); continue; }
                            size=new FileInfo(path).Length;
                        } catch(UnauthorizedAccessException) { Skipped++; continue; } catch(IOException) { Skipped++; continue; }
                        if(j.Scan && RiskWindow.Script(path)) {
                            if(++Scripts<=10) j.Log("Review script, shortcut or autorun entry  ·  "+Format.Safe(path));
                        }
                        if(size==0) { Empty++; continue; }
                        Count++; Bytes+=size;
                        if(Count%128==1) j.Show("Listing files   ·   "+Count.ToString("N0")+"   ·   "+Format.Size(Bytes));
                        take(path,size);
                    }
                } catch(UnauthorizedAccessException) { Skipped++; } catch(IOException) { Skipped++; }
            }
        }
    }

    sealed class ClamResult
    {
        public long Scanned=-1, Infected=-1, Total, Alerts, Limited, Errors, Signatures;
        public string Last="";
        static long Field(string line)
        {
            long n; return Int64.TryParse(line.Substring(line.IndexOf(':')+1).Trim(),out n)?n:-1;
        }
        public void Parse(string s,Job job,long planned)
        {
            if(s.StartsWith("Scanned files:")) Scanned=Field(s);
            else if(s.StartsWith("Infected files:")) Infected=Field(s);
            else if(s.StartsWith("Known viruses:")) Signatures=Field(s);
            else if(s.StartsWith("Total errors:")) Errors+=Math.Max(0,Field(s));
            else if(s.EndsWith(" FOUND")) {
                if(s.Contains("Heuristics.Limits.Exceeded") || s.Contains("Heuristics.Encrypted")) Limited++; else Alerts++;
                Total++; job.Log(Format.Safe(s));
            }
            else if(s.EndsWith(": OK")) Total++;
            else if(s.IndexOf("WARNING",StringComparison.OrdinalIgnoreCase)>=0 || s.IndexOf("ERROR",StringComparison.OrdinalIgnoreCase)>=0 ||
                s.IndexOf("skipped",StringComparison.OrdinalIgnoreCase)>=0 || s.Contains("Can't ")) {
                Last=Format.Safe(s); if(++Errors<12) job.Log(Last);
            }
            if(Total%16==1 || Total==planned) job.Show("ClamAV   ·   "+Total.ToString("N0")+" of "+planned.ToString("N0")+" files   ·   "+Alerts+" alerts",(int)Math.Min(99,100.0*Total/Math.Max(1,planned)));
        }
        public Finding Finish(int code,long planned,long skipped)
        {
            string info=(Scanned<0?"No scan summary":Scanned.ToString("N0")+" of "+planned.ToString("N0")+" files scanned")+
                (skipped==0?"":"  ·  "+skipped+" entries skipped")+(Limited==0?"":"  ·  "+Limited+" encrypted or over limits")+
                (Errors==0?"":"  ·  Scanner warnings or errors")+(code>1?"  ·  Exit "+code:"");
            if(Alerts>0 || Infected>Limited || (code==1 && Limited==0)) return new Finding(Grade.Danger,"ClamAV detections",info+"  ·  See Activity");
            if(code!=0 || Errors>0 || Limited>0 || Scanned!=planned || Scanned<=0 || Infected!=0 || Signatures<=0 || skipped>0)
                return new Finding(Grade.Limited,"Malware check incomplete",info+(Last==""?"":"  ·  "+Last));
            return new Finding(Grade.Good,"No threats detected",info+"  ·  Engine limits apply");
        }
    }

    sealed class Clam
    {
        public string Exe="", Database="", Status="";
        public bool Ready;
        public static string Folder { get { return Providers.Choice!=Provider.Installed?Engine.Portable:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"ClamAV"); } }
        public static string Local { get { return Path.Combine(Format.Home,"signatures"); } }
        static string Db(string dir,string part)
        {
            string file=Path.Combine(dir,part+".cld"); return File.Exists(file)?file:Path.Combine(dir,part+".cvd");
        }
        public static DateTime Stamp(string file)
        {
            byte[] header=new byte[512];
            using(var f=File.OpenRead(file)) if(f.Read(header,0,512)!=512 || f.Length<=512) throw new IOException("Database is incomplete.");
            string[] fields=Encoding.ASCII.GetString(header).Trim('\0',' ').Split(':');
            long seconds;
            if(fields.Length<9 || fields[0]!="ClamAV-VDB" || !Int64.TryParse(fields[8].Trim(),out seconds)) throw new IOException("Unreadable signature header.");
            return new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(seconds);
        }
        public static Clam Inspect()
        {
            return Inspect(Path.Combine(Folder,"clamscan.exe"),Engine.OfflineKit && Providers.Choice==Provider.Portable?new[]{Engine.BundledDb}:new[]{Local,Engine.BundledDb,Path.Combine(Folder,"database")},DateTime.UtcNow);
        }
        public static Clam Inspect(string exe,string[] directories,DateTime now)
        {
            var c=new Clam { Exe=exe,Status="Main and daily signatures required. Choose Update signatures." };
            if(!File.Exists(exe)) { c.Status="ClamAV missing. Select a scanner under Setup."; return c; }
            DateTime best=DateTime.MinValue;
            foreach(string dir in directories) {
                try {
                    if(!File.Exists(Db(dir,"daily")) || !File.Exists(Db(dir,"main"))) continue;
                    Stamp(Db(dir,"main"));
                    DateTime stamp=Stamp(Db(dir,"daily"));
                    if(stamp>now.AddHours(24)) throw new IOException("Signature date is in the future.");
                    if(stamp<=best) continue;
                    best=stamp; c.Database=dir;
                    c.Ready=(now-stamp).TotalDays<=7;
                    c.Status=(c.Ready?"Signatures present":"Stale signatures. Update required")+"  ·  Daily build "+stamp.ToString("yyyy-MM-dd HH:mm")+" UTC  ·  "+Math.Max(0,(int)(now-stamp).TotalHours)+" h old";
                } catch(Exception ex) { if(best==DateTime.MinValue) c.Status=Format.Error(ex); }
            }
            return c;
        }
        public static string Update(Job j)
        {
            string updater=Path.Combine(Folder,"freshclam.exe");
            if(!File.Exists(updater)) throw new IOException("Install ClamAV including freshclam.exe in "+Folder);
            Directory.CreateDirectory(Local);
            string config=Path.Combine(Format.Home,Guid.NewGuid().ToString("N")+".conf");
            using(var w=new StreamWriter(new FileStream(config,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false))) w.WriteLine("DatabaseMirror database.clamav.net");
            try {
                int code;
                using(var engine=new Engine("freshclam.exe",j))
                    code=Runner.Run(engine.PathToExe,"--config-file="+Runner.Q(config)+" --datadir="+Runner.Q(Local)+" --stdout",j.Token,s=>{j.Show(Format.Safe(s)); if(!s.StartsWith("Time:")) j.Log(Format.Safe(s));});
                var c=Inspect();
                if(code!=0 || !c.Ready) throw new IOException("FreshClam exit "+code+". "+c.Status+" See Activity.");
                return c.Status;
            } finally { File.Delete(config); }
        }
        public static string Arguments(string database,string list)
        {
            return "--database="+Runner.Q(database)+" --file-list="+Runner.Q(list)+" --official-db-only=yes --fail-if-cvd-older-than=7 --follow-dir-symlinks=0 --follow-file-symlinks=0 --alert-exceeds-max=yes --alert-encrypted=yes --stdout";
        }
        public static Finding Scan(Job j)
        {
            var d=j.Source;
            var c=Inspect();
            if(!c.Ready) return new Finding(Grade.Limited,"ClamAV unavailable",c.Status);
            var volumes=d.Parts.Where(p=>p.Letter!="").ToList();
            if(volumes.Count==0) return new Finding(Grade.Limited,"No mounted volumes","ClamAV requires an accessible drive letter.");
            if(d.Parts.Any(p=>p.Root!="" && Format.Home.StartsWith(p.Root,StringComparison.OrdinalIgnoreCase)))
                return new Finding(Grade.Limited,"Local working disk","The file list must be on another disk. This disk contains the app data folder.");
            Directory.CreateDirectory(Format.Home);
            string list=Path.Combine(Format.Home,Guid.NewGuid().ToString("N")+".txt");
            var walk=new Walk();
            long omitted=Math.Max(d.Expected,d.Parts.Count)-volumes.Count;
            if(omitted>0) j.Log(omitted+" partitions without drive letters were excluded from ClamAV.");
            try {
                using(var output=new StreamWriter(new FileStream(list,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false))) {
                    foreach(var p in volumes) {
                        j.Token.ThrowIfCancellationRequested();
                        try { Device.CheckVolume(d,p); }
                        catch(Exception e) { omitted++; j.Log(p.Title+" inaccessible. "+Format.Error(e)); continue; }
                        j.Log("Listing "+p.Title);
                        walk.Visit(p.Root,j,(path,n)=>output.WriteLine(path));
                    }
                }
                if(walk.Count==0) return new Finding(Grade.Limited,"No scannable files",(walk.Skipped+omitted)+" entries skipped  ·  "+walk.Empty+" empty files");
                var result=new ClamResult();
                j.Show("ClamAV   ·   Loading signatures for "+walk.Count.ToString("N0")+" files");
                j.Log(c.Status+"  ·  "+walk.Empty+" empty files excluded");
                int code;
                using(var engine=new Engine("clamscan.exe",j)) {
                    j.Show("Loading ClamAV for "+walk.Count.ToString("N0")+" files");
                    code=Runner.Run(engine.PathToExe,Arguments(c.Database,list),j.Token,s=>result.Parse(s,j,walk.Count));
                }
                Finding outcome=result.Finish(code,walk.Count,walk.Skipped+omitted);
                if(walk.Scripts>0) return new Finding(outcome.Grade==Grade.Good?Grade.Limited:outcome.Grade,outcome.Grade==Grade.Good?"Review script indicators":outcome.Title,
                    outcome.Detail+"  ·  "+walk.Scripts+" scripts, shortcuts or autorun entries. These may be legitimate. See Activity.");
                return outcome;
            } finally { if(File.Exists(list)) File.Delete(list); }
        }
        public static bool Fixture()
        {
            var c=Inspect();
            if(Format.Admin || !Engine.Bundled || !Engine.OfflineKit || !c.Ready || c.Database!=Engine.BundledDb) return false;
            string path=Path.Combine(Path.GetTempPath(),"UT-"+Guid.NewGuid().ToString("N")+".txt");
            var j=new Job{Log=s=>{}};
            try {
                using(var writer=new StreamWriter(File.Open(path,FileMode.CreateNew,FileAccess.Write))) writer.WriteLine("Ulti-Tool harmless offline test file.");
                using(var writer=new StreamWriter(File.Open(path+".list",FileMode.CreateNew,FileAccess.Write))) writer.WriteLine(path);
                var result=new ClamResult();
                using(var engine=new Engine("clamscan.exe",j)) {
                    int code=Runner.Run(engine.PathToExe,Arguments(c.Database,path+".list"),j.Token,s=>result.Parse(s,j,1));
                    return result.Finish(code,1,0).Grade==Grade.Good;
                }
            } finally { File.Delete(path+".list"); File.Delete(path); }
        }
    }

    static class Checks
    {
        static Finding Attempt(Func<Finding> run)
        {
            try { return run(); } catch(OperationCanceledException) { throw; }
            catch(Exception e) { return new Finding(Grade.Limited,"Check incomplete",Format.Error(e)); }
        }
        public static string Run(Job j,Report r,Func<Job,Finding> virus=null,Action<Disk> recheck=null)
        {
            Disk d=j.Source;
            try {
                j.Token.ThrowIfCancellationRequested();
                if(!r.VirusOnly) {
                j.Show("Reading hardware status");
                r.Hardware=Finding.Busy(j.Progress);
                r.Hardware=Attempt(()=>Inventory.Hardware(d)); j.Log(r.Hardware.ToString());
                j.Token.ThrowIfCancellationRequested();
                r.Surface=Finding.Busy("Read-only sector check");
                r.Surface=Attempt(()=>{
                    using(var device=Device.Reader(d,j.Token)) return Surface.Test(j,device,0,d.Size,d.Sector,r.Full);
                }); j.Log(r.Surface.ToString());
                j.Token.ThrowIfCancellationRequested();
                Inventory.Match(Inventory.Read(),d);
                }
                j.Show("Checking "+Providers.Display+" and signatures");
                r.Virus=Finding.Busy(j.Progress);
                r.Virus=Attempt(()=>virus!=null?virus(j):Providers.Choice==Provider.Defender?Providers.Defender(j):Clam.Scan(j)); j.Log(r.Virus.ToString());
                j.Token.ThrowIfCancellationRequested();
                if(recheck==null) Inventory.Match(Inventory.Read(),d); else recheck(d);
            } catch {
                r.Interrupted=true;
                var stopped=new Finding(Grade.Limited,"Incomplete",j.Reason==""?"Check interrupted.":j.Reason);
                if(r.Hardware.Grade==Grade.Busy) r.Hardware=stopped;
                if(r.Surface.Grade==Grade.Busy) r.Surface=stopped;
                if(r.Virus.Grade==Grade.Busy) r.Virus=stopped;
                throw;
            } finally { r.Running=false; r.Time=DateTime.Now.ToString("g"); }
            return r.Verdict(d).Title;
        }
    }
}
