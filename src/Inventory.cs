using System;
using System.IO;
using System.Linq;
using System.Management;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Driveglass
{
    static class Inventory
    {
        const string Storage=@"root\Microsoft\Windows\Storage", Cim=@"root\cimv2";
        static void Rows(string ns,string query,Action<ManagementObject> use)
        {
            using(var q = new ManagementObjectSearcher(ns,query))
            using(var rows = q.Get()) foreach(ManagementObject row in rows) using(row) use(row);
        }
        static object Value(ManagementBaseObject o,string key) { try { return o[key]; } catch(ManagementException) { return null; } }
        static long N(ManagementBaseObject o,string key,long missing=0) { return Convert.ToInt64(Value(o,key)??missing); }
        static string S(ManagementBaseObject o,string key) { return Format.Safe(Convert.ToString(Value(o,key))); }
        static bool B(ManagementBaseObject o,string key) { return Convert.ToBoolean(Value(o,key)??false); }
        static string Letter(string s) { return Regex.IsMatch(s,@"^[A-Za-z]:?$")?s.Substring(0,1).ToUpperInvariant():""; }
        public static string VolumeId(string[] paths)
        {
            return (paths??new string[0]).FirstOrDefault(p=>Regex.IsMatch(p,@"^\\\\\?\\Volume\{[0-9a-f-]{36}\}\\$",RegexOptions.IgnoreCase))??"";
        }
        static void Classify(Part p,ManagementObject o)
        {
            string g=S(o,"GptType").Trim('{','}').ToLowerInvariant();
            int m=(int)N(o,"MbrType");
            p.Id=g=="" ? m.ToString() : g;
            p.Data=g=="ebd0a0a2-b9e5-4433-87c0-68b6b72699c7" || (g=="" && new[]{1,4,6,7,11,12,14}.Contains(m));
            p.Type=p.Data?"Basic data":g.StartsWith("c12a7328")?"EFI system":g.StartsWith("e3c9e316")?"Reserved":g.StartsWith("de94bba4")?"Recovery":g!=""?"GPT":"MBR "+m;
            p.Protected=!p.Data || B(o,"IsBoot") || B(o,"IsSystem") || B(o,"IsHidden") || B(o,"IsShadowCopy") || B(o,"IsReadOnly") || B(o,"IsOffline");
        }
        static List<Disk> Primary()
        {
            var list=new List<Disk>();
            Rows(Storage,"SELECT * FROM MSFT_Disk",o=>{
                if(N(o,"Size")<=0 || N(o,"Number",-1)<0 || N(o,"Number")>Int32.MaxValue) return;
                long health=N(o,"HealthStatus",-1),style=N(o,"PartitionStyle");
                var d=new Disk { Number=(int)N(o,"Number"), Size=N(o,"Size"), Name=S(o,"FriendlyName"), Path=S(o,"Path"), Serial=S(o,"SerialNumber"), Uid=S(o,"UniqueId"),
                    Style=style==1?"MBR":style==2?"GPT":"RAW", Expected=(int)N(o,"NumberOfPartitions",-1), Bus=(int)N(o,"BusType"), Sector=(int)N(o,"LogicalSectorSize"), PhysicalSector=(int)N(o,"PhysicalSectorSize"),
                    Largest=N(o,"LargestFreeExtent"), Boot=B(o,"IsBoot")||B(o,"IsSystem")||B(o,"BootFromDisk"), Offline=B(o,"IsOffline"),ReadOnly=B(o,"IsReadOnly"),
                    Health=health==0?"Healthy":health==1?"Warning":health==2?"Unhealthy":"Unknown",
                    Trusted=Value(o,"IsBoot")!=null && Value(o,"IsSystem")!=null && !B(o,"IsClustered") && Value(o,"IsReadOnly")!=null && Value(o,"IsOffline")!=null && Value(o,"PartitionStyle")!=null };
                list.Add(d);
            });
            Rows(Storage,"SELECT * FROM MSFT_Partition",o=>{
                Disk d=list.Find(x=>x.Number==N(o,"DiskNumber",-1));
                if(d==null) return;
                var p=new Part { Number=(int)N(o,"PartitionNumber"),Size=N(o,"Size"),Offset=N(o,"Offset"), Letter=Letter(S(o,"DriveLetter")),
                    Volume=VolumeId(Value(o,"AccessPaths") as string[]) };
                Classify(p,o);
                if(B(o,"IsSystem")||B(o,"IsBoot")) d.Boot=true;
                d.Parts.Add(p);
            });
            try {
                Rows(Storage,"SELECT * FROM MSFT_Volume",o=>{
                    string l=Letter(S(o,"DriveLetter")), v=S(o,"Path");
                    var p=list.SelectMany(d=>d.Parts).FirstOrDefault(x=>(l!="" && l==x.Letter)||(v!="" && v.Equals(x.Volume,StringComparison.OrdinalIgnoreCase)));
                    if(p==null) return;
                    p.Label=S(o,"FileSystemLabel"); p.FileSystem=S(o,"FileSystem"); p.Free=N(o,"SizeRemaining",-1); p.Capacity=N(o,"Size",-1); p.Removable=N(o,"DriveType")==2;
                    if(p.Volume=="") p.Volume=VolumeId(new[]{v});
                });
            } catch (ManagementException) {} catch(UnauthorizedAccessException) {}
            try { Rows(Cim,"SELECT Index,PNPDeviceID,InterfaceType,MediaType FROM Win32_DiskDrive",o=>{
                var d=list.Find(x=>x.Number==N(o,"Index",-1)); if(d!=null) Transport(d,o);
            }); } catch(ManagementException) {} catch(UnauthorizedAccessException) {}
            return list;
        }
        static void Transport(Disk d,ManagementObject o)
        {
            d.Interface=S(o,"InterfaceType"); d.Pnp=S(o,"PNPDeviceID"); d.Removable=S(o,"MediaType").StartsWith("Removable",StringComparison.OrdinalIgnoreCase);
        }
        static List<Disk> Legacy()
        {
            var list=new List<Disk>();
            Rows(Cim,"SELECT * FROM Win32_DiskDrive",o=>{
                if(N(o,"Size")<=0) return;
                var d=new Disk { Number=(int)N(o,"Index"), Name=S(o,"Model"), Size=N(o,"Size"), Serial=S(o,"SerialNumber"), Sector=(int)N(o,"BytesPerSector"), Style="Unknown", Expected=(int)N(o,"Partitions") };
                Transport(d,o);
                using(var parts=o.GetRelated("Win32_DiskPartition")) foreach(ManagementObject r in parts) using(r) {
                    var p=new Part { Number=(int)N(r,"Index")+1,Offset=N(r,"StartingOffset"),Size=N(r,"Size"),Type=S(r,"Type"),Protected=true };
                    d.Boot |= B(r,"BootPartition");
                    using(var vols=r.GetRelated("Win32_LogicalDisk")) foreach(ManagementObject v in vols) using(v) {
                        p.Letter=Letter(S(v,"DeviceID")); p.FileSystem=S(v,"FileSystem"); p.Label=S(v,"VolumeName"); p.Removable=N(v,"DriveType")==2;
                        p.Free=N(v,"FreeSpace",-1); p.Capacity=N(v,"Size",-1);
                    }
                    d.Parts.Add(p);
                }
                list.Add(d);
            });
            return list;
        }
        public static List<Disk> Read(bool requirePrimary=false)
        {
            List<Disk> list;
            try { list=Primary(); }
            catch(Exception) { if(requirePrimary) throw; list=Legacy(); }
            foreach(var d in list) {
                if(d.Name=="") d.Name="Physical disk "+d.Number;
                d.Parts.Sort((a,b)=>a.Offset.CompareTo(b.Offset));
                if(d.Parts.Any(p=>p.Letter==Environment.SystemDirectory.Substring(0,1))) d.Boot=true;
            }
            return list.OrderBy(d=>d.Number).ToList();
        }
        public static Disk Match(List<Disk> disks, Disk expected)
        {
            Disk d=disks.SingleOrDefault(x=>x.Key==expected.Key);
            if(d==null || d.Layout!=expected.Layout || d.Offline) throw new IOException("Disk removed, offline or layout changed. Refresh and select it again.");
            return d;
        }
        public static Finding Hardware(Disk d)
        {
            var facts=new List<string>{"Windows: "+d.Health};
            bool warning=d.Fault, known=false;
            try {
                bool predicted=Device.Predict(d);
                facts.Add(predicted?"SMART predicts failure":"SMART reports no predicted failure");
                warning|=predicted; known=true;
            } catch(Exception e) { facts.Add("SMART unavailable ("+Format.Error(e)+")"); }
            try {
                Rows(Storage,"SELECT * FROM MSFT_Disk WHERE Number="+d.Number,o=>{
                    if(S(o,"Path")!=d.Path || N(o,"Size")!=d.Size) return;
                    using(var counters=o.GetRelated("MSFT_StorageReliabilityCounter","MSFT_DiskToStorageReliabilityCounter",null,null,null,null,false,null))
                    foreach(ManagementObject data in counters) using(data) {
                        foreach(string k in new[]{"Temperature","PowerOnHours","Wear","ReadErrorsUncorrected","WriteErrorsUncorrected"}) {
                            long v=N(data,k,-1); if(v<0 || (k=="Temperature" && v==0)) continue;
                            facts.Add(k=="Temperature"?v+" °C":k=="PowerOnHours"?v+" h on":k=="Wear"?v+"% wear":v+" uncorrected "+(k.StartsWith("Read")?"reads":"writes"));
                            if(k.Contains("Errors") || k=="Wear") known=true;
                            warning |= (k.Contains("Errors") && v>0) || (k=="Wear" && v>=100);
                        }
                    }
                });
            } catch(Exception) { facts.Add("Counters unavailable"); }
            return new Finding(warning?Grade.Warning:known?Grade.Good:Grade.Limited,warning?"Hardware warning":known?"No reported fault":"Hardware evidence limited",String.Join("  ·  ",facts));
        }
    }
}
