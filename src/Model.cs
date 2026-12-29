using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Globalization;
using System.Security.Principal;
using System.Threading;

namespace Driveglass
{
    enum Policy { Ask, Always, Manual }
    enum Decision { Idle, Ask, Scan }
    enum Grade { Idle, Busy, Good, Limited, Warning, Danger }

    static class Format
    {
        public const int MiB = 1048576;
        public static string Size(long bytes)
        {
            if (bytes < 0) return "Unknown";
            double value = bytes;
            string[] labels = { "B", "KiB", "MiB", "GiB", "TiB", "PiB" };
            int i = 0;
            while (value >= 1024 && i < labels.Length-1) { value /= 1024; i++; }
            return value.ToString("0.##", CultureInfo.InvariantCulture) + " " + labels[i];
        }
        public static string Safe(string s)
        {
            return new string((s ?? "").Where(c => !Char.IsControl(c) && Char.GetUnicodeCategory(c) != UnicodeCategory.Format).Take(500).ToArray()).Trim();
        }
        public static bool Admin { get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } }
        public static string Home { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Driveglass"); } }
        public static string Error(Exception ex)
        {
            if (ex is UnauthorizedAccessException || (ex is System.ComponentModel.Win32Exception && ((System.ComponentModel.Win32Exception)ex).NativeErrorCode == 5))
                return "Access denied. Run as administrator and check drive permissions.";
            return Safe(ex.Message);
        }
    }

    sealed class Preferences
    {
        readonly string path;
        public Preferences(string file) { path = file; }
        public Policy Read()
        {
            try {
                string s = File.ReadLines(path).FirstOrDefault();
                if (s == "Always") return Policy.Always;
                if (s == "Manual") return Policy.Manual;
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
            return Policy.Ask;
        }
        public Policy EnabledMode()
        {
            if(Read()==Policy.Always) return Policy.Always;
            try { if(Read()==Policy.Manual && File.ReadLines(path).Skip(1).FirstOrDefault()=="Always") return Policy.Always; }
            catch(IOException) {} catch(UnauthorizedAccessException) {}
            return Policy.Ask;
        }
        public void Save(Policy value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Policy enabled=value==Policy.Manual?EnabledMode():value;
            using (var f = new StreamWriter(new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None))) { f.WriteLine(value.ToString()); f.WriteLine(enabled); }
        }
    }

    sealed class Options
    {
        public bool VirusOnly, Timing, Alerts=true;
        public Provider Scanner=Provider.Portable;
        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path,new[]{VirusOnly?"Virus":"Combined",Alerts?"Alerts":"Disabled",Timing?"Timing":"Private",Scanner.ToString()});
        }
        public static Options Read(string path)
        {
            try {
                string[] a=File.ReadAllLines(path);
                if(a.Length>=3) return new Options{VirusOnly=a[0]=="Virus",Alerts=a[1]=="Alerts",Timing=a[2]=="Timing",Scanner=a.Length>3 && a[3]=="Installed"?Provider.Installed:a.Length>3 && a[3]=="Defender"?Provider.Defender:Provider.Portable};
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
            return new Options();
        }
    }
    sealed class Part
    {
        public int Number;
        public long Offset, Size, Free = -1, Capacity = -1;
        public string Letter = "", Label = "", FileSystem = "", Volume = "", Type = "", Id = "";
        public bool Protected, Data, Removable;
        public string Root { get { return Letter == "" ? "" : Letter + @":\"; } }
        public string Title { get { return (Letter == "" ? "Partition " + Number : Letter + ":") + (Label == "" ? "" : "   " + Label); } }
        public string Layout { get { return String.Join("|",Number,Offset,Size,Letter,Volume,Type,Id,Protected,Data); } }
        public string Info { get { return Title + "   ·   " + Format.Size(Size) + "   ·   " + (FileSystem=="" ? Type : FileSystem); } }
        public override string ToString() { return Info; }
    }

    sealed class Disk
    {
        public string Name="", Path="", Serial="", Uid="", Pnp="", Style="RAW", Health="Unknown", Interface="";
        public int Number, Bus, Sector, PhysicalSector, Expected;
        public long Size, Largest;
        public bool Boot, Offline, ReadOnly, Removable, Trusted;
        public List<Part> Parts = new List<Part>();
        public string BusName {
            get { string[] names={"Unknown","SCSI","ATAPI","ATA","1394","SSA","Fibre","USB","RAID","iSCSI","SAS","SATA","SD","MMC","Virtual","File","Spaces","NVMe","SCM","UFS"};
                return Bus>=0 && Bus<names.Length && Bus!=0 ? names[Bus] : (Interface=="" ? "Unknown" : Interface); }
        }
        public bool External { get {
            return Bus == 7 || Bus == 4 || Bus == 12 || Interface.Equals("USB",StringComparison.OrdinalIgnoreCase) ||
                Pnp.StartsWith("USBSTOR\\",StringComparison.OrdinalIgnoreCase) || Removable || Parts.Any(p=>p.Removable);
        }}
        public bool Eligible { get { return External && !Boot && !Offline && Size>0 && !Parts.Any(p=>p.Letter!="" && p.Letter.Equals(Environment.SystemDirectory.Substring(0,1),StringComparison.OrdinalIgnoreCase)); } }
        // A connection is physical. Assigning a drive letter, unlocking or formatting must not undo Skip.
        public string Key { get { return String.Join("\n",Number,Path,Pnp,Serial,Size); } }
        public string Layout { get { return String.Join("\n",Key,Uid,Style,Sector,Expected,String.Join("\n",Parts.Select(p=>p.Layout))); } }
        public string Mounts { get { return String.Join("  ",Parts.Where(p=>p.Letter!="").Select(p=>p.Letter+":")); } }
        public string Short { get { return "Disk "+Number+"   ·   "+BusName+"   ·   "+Format.Size(Size)+(Mounts=="" ? "" : "   ·   "+Mounts); } }
        public string Identity { get { return Name+"   ·   "+Short+"\nSerial "+(Serial=="" ? "unavailable" : Serial)+"   ·   ID "+(Uid==""?"unavailable":Uid); } }
        public override string ToString() { return Short+"   ·   "+Name; }
        public bool Fault { get { return Health=="Warning" || Health=="Unhealthy"; } }
    }

    // Owned by the UI thread. Consume an arrival only once, even when a prompt is dismissed.
    sealed class Connections
    {
        sealed class Seen { public bool Handled; public DateTime Since; public string Layout; }
        readonly Dictionary<string,Seen> entries=new Dictionary<string,Seen>();
        bool started;
        public bool Settling { get { return entries.Values.Any(s=>!s.Handled); } }
        public void Forget(string key) { entries.Remove(key); }
        public void Silence(Disk d)
        {
            entries[d.Key]=new Seen{ Handled=true };
        }
        public List<Tuple<Disk,Decision>> Update(List<Disk> disks, Policy policy, DateTime now)
        {
            var result = new List<Tuple<Disk,Decision>>();
            foreach(string key in entries.Keys.Where(k=>!disks.Any(d=>d.Key==k)).ToList()) entries.Remove(key);
            foreach(Disk d in disks) {
                Seen s;
                if(!entries.TryGetValue(d.Key,out s)) {
                    entries[d.Key]=s=new Seen { Handled=!started || d.Boot, Since=now, Layout=d.Layout };
                }
                if(policy==Policy.Manual) s.Handled=true;
                if(s.Handled) continue;
                if(d.Layout!=s.Layout) { s.Layout=d.Layout; s.Since=now; }
                if((now-s.Since).TotalSeconds < (d.Mounts=="" ? 5 : 1.5)) continue;
                if(!d.Eligible) { if(!d.External || d.Offline) s.Handled=true; continue; }
                s.Handled=true;
                result.Add(Tuple.Create(d, policy==Policy.Always ? Decision.Scan : policy==Policy.Ask ? Decision.Ask : Decision.Idle));
            }
            started=true;
            return result;
        }
    }

    sealed class Finding
    {
        public readonly Grade Grade;
        public readonly string Title, Detail;
        public Finding(Grade grade,string title,string detail) { Grade=grade; Title=title; Detail=detail; }
        public override string ToString() { return Title+"   ·   "+Detail; }
        public static Finding Pending(string detail) { return new Finding(Grade.Idle,"Not checked",detail); }
        public static Finding Busy(string detail) { return new Finding(Grade.Busy,"Checking…",detail); }
    }

    sealed class Report
    {
        public volatile Finding Hardware = Finding.Pending("SMART failure prediction and Windows reliability counters");
        public volatile Finding Surface = Finding.Pending("Quick reads up to 256 MiB across the disk. Full reads every sector.");
        public volatile Finding Virus = Finding.Pending("Files on volumes with drive letters");
        public volatile bool Running, Interrupted;
        public bool Full, VirusOnly;
        public string Time="";
        public Finding Verdict(Disk d)
        {
            var all=new[]{Hardware,Surface,Virus};
            if(Virus.Grade==Grade.Danger) return new Finding(Grade.Danger,"ClamAV alert", "Avoid opening files. Review detections in Activity.");
            if(VirusOnly) {
                if(Interrupted) return new Finding(Grade.Limited,"Virus scan incomplete","The scan stopped early.");
                if(Running) return Finding.Busy("Virus scan only. No hardware or sector tests.");
                return new Finding(Virus.Grade, Virus.Title,"Virus scan only. No hardware or sector tests. See Activity for details.");
            }
            if(d.Fault || all.Any(f=>f.Grade>=Grade.Warning)) return new Finding(Grade.Warning,"Drive needs attention","Review the warnings below. Back up important files.");
            if(Interrupted) return new Finding(Grade.Limited,"Checks incomplete","Stopped before all checks finished.");
            if(Running) return Finding.Busy("Checks are in progress.");
            if(all.All(f=>f.Grade==Grade.Idle)) return new Finding(Grade.Idle,"Not scanned",d.Offline ? "This disk is offline." : "Choose Scan now to check this disk.");
            if(all.Any(f=>f.Grade!=Grade.Good)) return new Finding(Grade.Limited,"Limited evidence","One or more checks are unavailable or incomplete.");
            return new Finding(Grade.Good,Full?"No issues detected":"No issues in sample", Full?"All reported checks passed. Keep regular backups.":"Surface coverage was sampled. Use Full for every sector.");
        }
    }

    sealed class Job
    {
        public Disk Source, Target;
        public string Name;
        public bool Exclusive;
        public bool Scan;
        public CancellationTokenSource Stop=new CancellationTokenSource();
        public volatile string Reason="";
        public volatile string Progress="Preparing…";
        public volatile int Percent=-1;
        public Action<string> Log;
        public CancellationToken Token { get { return Stop.Token; } }
        public bool Uses(Disk disk) { return (Source!=null && Source.Key==disk.Key) || (Target!=null && Target.Key==disk.Key); }
        public void Cancel(string why) { Reason=why; Stop.Cancel(); }
        public void Show(string msg,int pct=-1) { Progress=msg; Percent=pct; }
    }
}
