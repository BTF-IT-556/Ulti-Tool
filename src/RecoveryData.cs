using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Generic;

namespace Driveglass
{
    static class RecoveryData
    {
        // Use only an explicitly selected image. Never deserialize arbitrary objects or file paths.
        public static string Fingerprint(ImageReader image,DateTime modified)
        {
            int n=(int)Math.Min(65536,image.Length);
            byte[] buf=new byte[n];
            using(var hash=SHA256.Create()) {
                image.Read(0,buf,n); hash.TransformBlock(buf,0,n,null,0);
                image.Read(image.Length-n,buf,n); hash.TransformFinalBlock(buf,0,n);
                return "DGR1|"+image.Length+"|"+modified.Ticks+"|"+BitConverter.ToString(hash.Hash);
            }
        }
        public static void Save(string path,string fingerprint,IEnumerable<Candidate> rows)
        {
            using(var writer=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write),new UTF8Encoding(false))) {
                writer.WriteLine(fingerprint);
                foreach(var c in rows) writer.WriteLine(String.Join("|",c.At,c.Size,c.Modified.HasValue?c.Modified.Value.Ticks:0,c.Type,Convert.ToBase64String(Encoding.UTF8.GetBytes(c.Name))));
            }
        }
        public static void Load(string path,string fingerprint,long length,Job job,Action<Candidate> add)
        {
            using(var reader=new StreamReader(path)) {
                if(reader.ReadLine()!=fingerprint) throw new IOException("Results do not match the chosen image.");
                string line;
                while((line=reader.ReadLine())!=null) {
                    job.Token.ThrowIfCancellationRequested();
                    var fields=line.Split('|'); long at,n,t;
                    if(line.Length>4096 || fields.Length!=5 || !Int64.TryParse(fields[0],out at) || !Int64.TryParse(fields[1],out n) ||
                        !Int64.TryParse(fields[2],out t) || t<0 || t>DateTime.MaxValue.Ticks || at<0 || n<=0 || at>length-n ||
                        !new[]{"JPEG","PNG","PDF","NTFS volume","FAT12 volume","FAT16 volume","FAT32 volume","exFAT volume","Deleted FAT"}.Contains(fields[3]))
                        throw new IOException("Invalid or out-of-range recovery result.");
                    add(new Candidate{At=at,Size=n,Type=fields[3],Name=Format.Safe(Encoding.UTF8.GetString(Convert.FromBase64String(fields[4]))),Modified=t==0?(DateTime?)null:new DateTime(t)});
                }
            }
        }
        static long Entry(IBlocks image,long fat,long fatSize,int bits,long cluster,byte[] tmp)
        {
            long loc=cluster*bits/8;
            int n=bits==32?4:2;
            if(loc<0 || loc>fatSize-n) throw new IOException("FAT index out of bounds.");
            image.Read(fat+loc,tmp,n);
            if(bits==32) return BitConverter.ToUInt32(tmp,0)&0xFFFFFFF;
            int value=BitConverter.ToUInt16(tmp,0);
            return bits==16?value:cluster%2==0?value&4095:value>>4;
        }
        // Quick recovery reads deleted short-name records in a FAT partition image.
        // The original chain is gone. Only propose a contiguous extent if all clusters are free.
        public static void Fat(Job j,IBlocks image,long length,Action<Candidate> add)
        {
            if(length<512) throw new IOException("Empty image.");
            byte[] b=new byte[512]; image.Read(0,b,512);
            var volume=Recovery.BootRecord(b,0,0,length);
            if(volume==null || !volume.Type.StartsWith("FAT")) throw new IOException("Choose a FAT12, FAT16 or FAT32 partition image starting at its boot sector. Use Find volumes on whole-disk images.");
            int bits=Int32.Parse(volume.Type.Substring(3,2));
            int sector=BitConverter.ToUInt16(b,11), block=sector*b[13], copies=b[16];
            long fat=sector*(long)BitConverter.ToUInt16(b,14);
            long fatSize=sector*(bits==32?(long)BitConverter.ToUInt32(b,36):BitConverter.ToUInt16(b,22));
            long root=fat+copies*fatSize;
            int fixedSize=(BitConverter.ToUInt16(b,17)*32+sector-1)/sector*sector;
            long data=root+fixedSize;
            if(block==0 || (block&(block-1))!=0 || fat<sector || fatSize==0 || copies<1 || copies>2 || data>=volume.Size) throw new IOException("Invalid FAT geometry.");
            long max=(volume.Size-data)/block+1;
            var todo=new Queue<long>();
            var used=new HashSet<long>();
            todo.Enqueue(bits==32?BitConverter.ToUInt32(b,44):0);
            byte[] tmp=new byte[4];
            while(todo.Count>0) {
                j.Token.ThrowIfCancellationRequested();
                long dir=todo.Dequeue();
                if(dir>max || !used.Add(dir) || dir==1) continue;
                byte[] entries=new byte[dir==0?fixedSize:block];
                image.Read(dir==0?root:data+(dir-2)*block,entries,entries.Length);
                if(dir>1) {
                    long next=Entry(image,fat,fatSize,bits,dir,tmp);
                    if(next>1 && next<=max) todo.Enqueue(next);
                }
                j.Show("FAT directories   ·   "+used.Count+" blocks visited");
                for(int i=0;i+32<=entries.Length;i+=32) {
                    if(entries[i]==0) break;
                    int attrs=entries[i+11]; if((attrs&8)!=0) continue;
                    long first=BitConverter.ToUInt16(entries,i+26);
                    if(bits==32) first|=(long)(BitConverter.ToUInt16(entries,i+20)&4095)<<16;
                    if(first<2 || first>max) continue;
                    if((attrs&16)!=0) { if(entries[i]!=229 && entries[i]!='.') todo.Enqueue(first); continue; }
                    if(entries[i]!=229) continue;
                    long n=BitConverter.ToUInt32(entries,i+28), start=data+(first-2)*block;
                    if(n==0 || start>volume.Size-n) continue;
                    bool free=true;
                    for(long k=0;k<(n+block-1)/block;k++) {
                        j.Token.ThrowIfCancellationRequested();
                        if(Entry(image,fat,fatSize,bits,first+k,tmp)!=0) { free=false; break; }
                    }
                    if(!free) continue;
                    string name="?"+Encoding.ASCII.GetString(entries,i+1,7).TrimEnd()+"."+Encoding.ASCII.GetString(entries,i+8,3).TrimEnd();
                    int date=BitConverter.ToUInt16(entries,i+24);
                    DateTime? modified=null;
                    try { modified=new DateTime(1980+(date>>9),(date>>5)&15,date&31); } catch(ArgumentOutOfRangeException) {}
                    add(new Candidate{Type="Deleted FAT",Name=Format.Safe(name),Modified=modified,At=start,Size=n});
                }
            }
        }
    }
}
