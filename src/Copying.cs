using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Driveglass
{
    static class Safety
    {
        public static void Identified(Disk d,bool write)
        {
            if(d.Boot || !d.Trusted || d.Offline || !d.Eligible || (write && d.ReadOnly)) throw new IOException("Requires an online, non-system external disk identified by Windows Storage"+(write?" with write access.":"."));
            if(String.IsNullOrWhiteSpace(d.Uid) || !d.Path.StartsWith(@"\\?\") || d.Expected!=d.Parts.Count || d.Size<=0)
                throw new IOException("Missing hardware ID, device path or complete partition map.");
            Surface.Geometry(d.Size,d.Sector);
            if(d.Parts.Any(p=>p.Offset<0 || p.Size<=0 || p.Offset>d.Size-p.Size || p.Id=="66" || p.Id.StartsWith("5808c8aa") || p.Id.StartsWith("af9b60a0")))
                throw new IOException("Invalid or dynamic partition map.");
        }
        public static void Unique(List<Disk> disks,Disk d)
        {
            if(disks.Count(x=>String.Equals(x.Uid,d.Uid,StringComparison.OrdinalIgnoreCase))!=1) throw new IOException("Disk ID is ambiguous.");
        }
        public static void OutputFolder(string folder,Disk source,string sourceFile)
        {
            var dir=new DirectoryInfo(folder);
            if(!dir.Exists || dir.FullName.StartsWith(@"\\") || dir.Root.FullName.Length!=3) throw new IOException("Choose a local output folder.");
            for(var at=dir;at!=null;at=at.Parent) if((at.Attributes&FileAttributes.ReparsePoint)!=0) throw new IOException("Choose a folder without junctions or links.");
            if(source!=null) {
                var disks=Inventory.Read(true);
                Inventory.Match(disks,source);
                Disk target=disks.SingleOrDefault(x=>x.Parts.Any(p=>p.Root.Equals(dir.Root.FullName,StringComparison.OrdinalIgnoreCase)));
                if(target==null || target.Number==source.Number || target.Offline || target.ReadOnly || !target.Trusted) throw new IOException("Choose a folder on another writable physical disk.");
                Device.CheckVolume(target,target.Parts.Single(p=>p.Root.Equals(dir.Root.FullName,StringComparison.OrdinalIgnoreCase)));
            }
            if(sourceFile!=null && Path.GetFullPath(sourceFile).Equals(dir.FullName,StringComparison.OrdinalIgnoreCase)) throw new IOException("Invalid destination.");
        }
    }

    static class Copying
    {
        public static void CheckPair(Disk a,Disk b)
        {
            Safety.Identified(a,false); Safety.Identified(b,true);
            if(a.Number==b.Number || a.Path.Equals(b.Path,StringComparison.OrdinalIgnoreCase) || a.Uid.Equals(b.Uid,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Select two distinct hardware IDs.");
            if(b.Style!="RAW" || b.Parts.Count!=0 || b.Bus!=7) throw new IOException("Destination must be an uninitialized USB disk without partitions.");
            if(a.Sector!=b.Sector || b.Size<a.Size || (a.Style!="MBR" && b.Size!=a.Size)) throw new IOException("Match logical sector sizes and capacity. Only MBR sources allow a larger target.");
            if(a.Parts.Any(p=>p.Letter=="" && p.Type!="Reserved")) throw new IOException("Cannot lock every source volume. Use an image for unmounted partitions.");
        }
        public static void Transfer(Job j,IBlocks source,ITarget dest,long size)
        {
            // Keep the primary partition table until last. An interruption still leaves an unusable target.
            byte[] buf=new byte[Format.MiB], verify=new byte[Format.MiB];
            for(long at=buf.Length;;at+=buf.Length) {
                long pos=at>=size ? 0 : at;
                int n=(int)Math.Min(buf.Length,size-pos);
                j.Token.ThrowIfCancellationRequested();
                source.Read(pos,buf,n);
                j.Token.ThrowIfCancellationRequested();
                dest.Write(pos,buf,n);
                j.Show("Copying   ·   "+Format.Size(Math.Min(size,at))+" / "+Format.Size(size),(int)(50.0*Math.Min(at,size)/size));
                if(pos==0) break;
            }
            dest.Flush();
            for(long pos=0;pos<size;pos+=buf.Length) {
                j.Token.ThrowIfCancellationRequested();
                int n=(int)Math.Min(buf.Length,size-pos);
                source.Read(pos,buf,n); dest.Read(pos,verify,n);
                for(int i=0;i<n;i++) if(buf[i]!=verify[i]) throw new IOException("Verification failed at byte "+(pos+i));
                j.Show("Verifying destination   ·   "+Format.Size(pos+n)+" / "+Format.Size(size),50+(int)(50.0*(pos+n)/size));
            }
        }
        public static string Clone(Job j)
        {
            var list=Inventory.Read(true);
            var a=Inventory.Match(list,j.Source); var b=Inventory.Match(list,j.Target);
            CheckPair(a,b); Safety.Unique(list,a); Safety.Unique(list,b);
            var locked=new List<IDisposable>();
            try {
                using(var src=Device.Reader(a,j.Token))
                using(var target=Device.CloneTarget(a,b,j.Token)) {
                    list=Inventory.Read(true);
                    CheckPair(Inventory.Match(list,a),Inventory.Match(list,b));
                    foreach(var p in a.Parts.Where(p=>p.Letter!="")) locked.Add(Device.Lock(p,a));
                    Transfer(j,src,target,a.Size);
                }
            } finally { foreach(var item in locked) item.Dispose(); }
            return "Copied and verified "+Format.Size(a.Size)+". Safely eject both disks. Reconnect the copy alone to avoid duplicate disk IDs.";
        }
        public static string Export(Job j,IBlocks src,long start,long size,string destination)
        {
            if(File.Exists(destination)) throw new IOException("Choose a new filename. Existing files are never overwritten.");
            string temp=destination+"."+Guid.NewGuid().ToString("N")+".partial";
            var buf=new byte[Format.MiB];
            string hash;
            using(var sha=SHA256.Create())
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                for(long pos=0;pos<size;pos+=buf.Length) {
                    j.Token.ThrowIfCancellationRequested();
                    int n=(int)Math.Min(buf.Length,size-pos);
                    src.Read(start+pos,buf,n);
                    f.Write(buf,0,n);
                    sha.TransformBlock(buf,0,n,null,0);
                    j.Show("Saving   ·   "+Format.Size(pos+n)+" / "+Format.Size(size),(int)(100.0*(pos+n)/size));
                }
                sha.TransformFinalBlock(new byte[0],0,0);
                hash=BitConverter.ToString(sha.Hash).Replace("-","");
                f.Flush(true);
            }
            j.Token.ThrowIfCancellationRequested();
            File.Move(temp,destination);
            return "Saved "+destination+"\nSHA-256  "+hash;
        }
        public static string Image(Job j,Part p,string path)
        {
            Safety.OutputFolder(Path.GetDirectoryName(path),j.Source,null);
            using(var disk=Device.Reader(j.Source,j.Token)) return Export(j,disk,p==null?0:p.Offset,p==null?j.Source.Size:p.Size,path)+"\nLive copy. Files may have changed during the read.";
        }
    }

    sealed class ImageReader : IBlocks,IDisposable
    {
        readonly FileStream stream;
        public long Length { get { return stream.Length; } }
        public ImageReader(string path) { stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read); }
        public void Read(long at,byte[] buf,int count)
        {
            if(stream.Position!=at) stream.Position=at;
            int total=0;
            while(total<count) { int n=stream.Read(buf,total,count-total); if(n==0) throw new EndOfStreamException(); total+=n; }
        }
        public void Dispose() { stream.Dispose(); }
    }

    sealed class Candidate
    {
        public string Type;
        public string Name="";
        public DateTime? Modified;
        public long At,Size;
        public override string ToString() { return Type+"   "+Name+"   ·   "+Format.Size(Size)+"   ·   byte "+At+(Modified.HasValue?"   ·   "+Modified.Value.ToString("yyyy-MM-dd"):""); }
    }

    static class Recovery
    {
        public static Candidate BootRecord(byte[] b,int i,long at,long remaining)
        {
            if(b[i+510]!=85 || b[i+511]!=170 || (b[i]!=0xEB && b[i]!=0xE9)) return null;
            string oem=Encoding.ASCII.GetString(b,i+3,8), type;
            long sectors;
            int bytes=BitConverter.ToUInt16(b,i+11);
            if(oem=="NTFS    ") { type="NTFS"; sectors=BitConverter.ToInt64(b,i+40); if(sectors<Int64.MaxValue) sectors++; }
            else if(oem=="EXFAT   " && b[i+108]>=9 && b[i+108]<=12) { type="exFAT"; bytes=1<<b[i+108]; sectors=BitConverter.ToInt64(b,i+72); }
            else if(Encoding.ASCII.GetString(b,i+82,8)=="FAT32   ") { type="FAT32"; sectors=BitConverter.ToUInt32(b,i+32); }
            else if(Encoding.ASCII.GetString(b,i+54,5)=="FAT16" || Encoding.ASCII.GetString(b,i+54,5)=="FAT12") {
                type=Encoding.ASCII.GetString(b,i+54,5); sectors=BitConverter.ToUInt16(b,i+19); if(sectors==0) sectors=BitConverter.ToUInt32(b,i+32);
            } else return null;
            if(bytes<512 || bytes>4096 || (bytes&(bytes-1))!=0 || sectors<16 || sectors>remaining/bytes) return null;
            return new Candidate{Type=type+" volume",At=at,Size=sectors*bytes};
        }
        // Marker search in a raw image. Candidates are never mounted or executed.
        public static List<Candidate> Search(Job j,IBlocks src,long length,bool files,Action<Candidate> publish=null)
        {
            var found=new List<Candidate>();
            byte[] buf=new byte[Format.MiB];
            byte[][] start={new byte[]{255,216,255},new byte[]{137,80,78,71,13,10,26,10},Encoding.ASCII.GetBytes("%PDF-")};
            byte[][] end={new byte[]{255,217},new byte[]{73,69,78,68,174,66,96,130},Encoding.ASCII.GetBytes("%%EOF")};
            string[] names={"JPEG","PNG","PDF"};
            int[] heads=new int[3], tails=new int[3];
            long[] begin={-1,-1,-1};
            int sent=0;
            for(long pos=0;pos<length;pos+=buf.Length) {
                j.Token.ThrowIfCancellationRequested();
                int n=(int)Math.Min(buf.Length,length-pos); src.Read(pos,buf,n);
                j.Show(files?"Searching for contiguous files":"Searching for volume boot records",(int)(100.0*pos/length));
                if(!files) {
                    for(int i=0;i+512<=n;i+=512) {
                        var c=BootRecord(buf,i,pos+i,length-pos-i);
                        if(c!=null) found.Add(c);
                    }
                } else {
                    for(int i=0;i<n;i++) for(int t=0;t<3;t++) {
                        byte v=buf[i];
                        if(begin[t]<0) {
                            begin[t]=-1;
                            heads[t]=v==start[t][heads[t]]?heads[t]+1:(v==start[t][0]?1:0);
                            if(heads[t]==start[t].Length) { begin[t]=pos+i+1-heads[t]; heads[t]=tails[t]=0; }
                        } else {
                            tails[t]=v==end[t][tails[t]]?tails[t]+1:(v==end[t][0]?1:0);
                            if(tails[t]==end[t].Length) {
                                found.Add(new Candidate{Type=names[t],At=begin[t],Size=pos+i+1-begin[t]}); begin[t]=-1; tails[t]=0;
                            }
                        }
                    }
                }
                if(publish!=null) while(sent<found.Count) publish(found[sent++]);
            }
            return found;
        }
    }
}
