using Microsoft.Win32.SafeHandles;
using System;
using System.IO;
using System.ComponentModel;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;
using System.Threading;
using System.Diagnostics;

namespace Driveglass
{
    interface IBlocks { void Read(long offset,byte[] buffer,int count); }
    interface ITarget : IBlocks { void Write(long offset,byte[] buffer,int count); void Flush(); }

    sealed class Device : ITarget, IDisposable
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,int creation,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool DeviceIoControl(SafeFileHandle h,uint code,IntPtr input,int insize,byte[] output,int outsize,out int returned,IntPtr overlapped);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetFilePointerEx(SafeFileHandle h,long distance,out long position,int method);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool ReadFile(SafeFileHandle h,byte[] data,int count,out int done,IntPtr overlapped);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool WriteFile(SafeFileHandle h,byte[] data,int count,out int done,IntPtr overlapped);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool FlushFileBuffers(SafeFileHandle h);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool CancelIoEx(SafeFileHandle h,IntPtr all);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool GetVolumeNameForVolumeMountPoint(string root,StringBuilder name,int length);

        const uint ReadAccess=0x80000000,WriteAccess=0x40000000;
        readonly SafeFileHandle file;
        readonly Disk disk;
        readonly bool writable;
        readonly CancellationTokenRegistration cancel;
        static SafeFileHandle Open(string name,uint access)
        {
            var h=CreateFile(name,access,3,IntPtr.Zero,3,(access&WriteAccess)!=0 ? 0x80000000u : 0,IntPtr.Zero);
            if(h.IsInvalid) { int err=Marshal.GetLastWin32Error(); h.Dispose(); throw new Win32Exception(err); }
            return h;
        }
        static byte[] Control(SafeFileHandle h,uint code,int size,int minimum)
        {
            int returned;
            var data=new byte[size];
            if(!DeviceIoControl(h,code,IntPtr.Zero,0,data,size,out returned,IntPtr.Zero)) throw new Win32Exception();
            if(returned<minimum) throw new IOException("Incomplete device response.");
            return data;
        }
        static int Number(SafeFileHandle h)
        {
            byte[] b=Control(h,0x2d1080,12,12);
            if(BitConverter.ToInt32(b,0)!=7) throw new IOException("Not a disk.");
            return BitConverter.ToInt32(b,4);
        }
        static string Address(Disk d)
        {
            return d.Path.StartsWith(@"\\?\",StringComparison.Ordinal) ? d.Path : @"\\.\PhysicalDrive"+d.Number;
        }
        public static void CheckVolume(Disk d,Part p)
        {
            if(p.Letter.Length!=1 || p.Letter[0]<'A' || p.Letter[0]>'Z') throw new IOException("Select a volume with a drive letter.");
            var sb=new StringBuilder(256);
            if(!GetVolumeNameForVolumeMountPoint(p.Root,sb,sb.Capacity)) throw new Win32Exception();
            if(p.Volume!="" && !String.Equals(p.Volume,sb.ToString(),StringComparison.OrdinalIgnoreCase)) throw new IOException("Drive letter reassigned.");
            using(var h=Open(@"\\.\"+p.Letter+":",0)) if(Number(h)!=d.Number) throw new IOException("Volume is no longer on this disk.");
        }
        public static bool Predict(Disk d)
        {
            using(var h=Open(Address(d),0)) {
                if(Number(h)!=d.Number) throw new IOException("Device changed.");
                return BitConverter.ToUInt32(Control(h,0x2d1100,516,516),0)!=0;
            }
        }
        Device(Disk d, CancellationToken token,bool write)
        {
            disk=d; writable=write;
            token.ThrowIfCancellationRequested();
            file=Open(Address(d),ReadAccess|(write?WriteAccess:0));
            try {
                if(Number(file)!=d.Number) throw new IOException("Disk identity changed.");
                long length=BitConverter.ToInt64(Control(file,0x7405c,8,8),0);
                if(length!=d.Size && (write || d.Trusted || length<d.Size)) throw new IOException("Disk size changed. Refresh first.");
                if(write) {
                    var layout=Control(file,0x70050,65536,8);
                    if(BitConverter.ToInt32(layout,0)!=2 || BitConverter.ToInt32(layout,4)!=0) throw new IOException("Destination is no longer an uninitialized disk.");
                }
                cancel=token.Register(()=>CancelIoEx(file,IntPtr.Zero));
            } catch { file.Dispose(); throw; }
        }
        public static Device Reader(Disk d,CancellationToken token) { return new Device(d,token,false); }
        public static Device CloneTarget(Disk source,Disk dest,CancellationToken token)
        {
            Copying.CheckPair(source,dest);
            return new Device(dest,token,true);
        }
        public static IDisposable Lock(Part p,Disk source)
        {
            CheckVolume(source,p);
            var h=Open(@"\\.\"+p.Letter+":",ReadAccess);
            try {
                if(Number(h)!=source.Number) throw new IOException("Volume changed.");
                Control(h,0x90018,0,0);
                return h;
            } catch { h.Dispose(); throw; }
        }
        void Seek(long offset,int count)
        {
            if(offset<0 || count<=0 || offset>disk.Size-count || offset%disk.Sector!=0 || count%disk.Sector!=0) throw new IOException("Invalid or unaligned block.");
            long pos;
            if(!SetFilePointerEx(file,offset,out pos,0)) throw new Win32Exception();
            if(pos!=offset) throw new IOException("Unexpected device position.");
        }
        public void Read(long offset,byte[] data,int count)
        {
            if(count>data.Length) throw new ArgumentException();
            Seek(offset,count);
            int done;
            if(!ReadFile(file,data,count,out done,IntPtr.Zero)) throw new Win32Exception();
            if(done!=count) throw new EndOfStreamException("Short read.");
        }
        public void Write(long offset,byte[] data,int count)
        {
            if(!writable || count>data.Length) throw new UnauthorizedAccessException();
            Seek(offset,count);
            int done;
            if(!WriteFile(file,data,count,out done,IntPtr.Zero)) throw new Win32Exception();
            if(done!=count) throw new IOException("Short write.");
        }
        public void Flush() { if(writable && !FlushFileBuffers(file)) throw new Win32Exception(); }
        public void Dispose() { cancel.Dispose(); file.Dispose(); }
    }

    static class Surface
    {
        public static void Geometry(long length,int sector)
        {
            if(sector<512 || sector>65536 || Format.MiB%sector!=0 || length<=0 || length%sector!=0) throw new IOException("Unknown or inconsistent sector geometry.");
        }
        public static IEnumerable<long> Offsets(long length,int sector,bool full)
        {
            Geometry(length,sector);
            if(full || length<=256L*Format.MiB) {
                for(long pos=0;pos<length;pos+=Format.MiB) yield return pos;
            } else {
                long last=(length-Format.MiB)/sector;
                for(int i=0;i<256;i++) yield return (last/255*i + last%255*i/255)*sector;
            }
        }
        public static Finding Test(Job j,IBlocks src,long start,long length,int sector,bool full)
        {
            long read=0,attempted=0,goal=full?length:Math.Min(length,256L*Format.MiB);
            int faults=0;
            byte[] buf=new byte[Format.MiB];
            foreach(long pos in Offsets(length,sector,full)) {
                j.Token.ThrowIfCancellationRequested();
                int n=(int)Math.Min(buf.Length,length-pos);
                try { src.Read(start+pos,buf,n); read+=n; }
                catch(Exception e) {
                    j.Token.ThrowIfCancellationRequested();
                    Win32Exception win=e as Win32Exception;
                    if(win!=null && (win.NativeErrorCode==5 || win.NativeErrorCode==87 || win.NativeErrorCode==1167 || win.NativeErrorCode==21))
                        return new Finding(Grade.Limited,"Surface incomplete",Format.Size(read)+" read. "+Format.Error(e));
                    faults++; j.Log("Read failure at LBA "+((start+pos)/sector)+" ("+(n/sector)+" sectors in block). "+Format.Error(e));
                    if(faults>=16) break;
                }
                attempted+=n;
                j.Show((full?"Full surface":"Sample")+"   ·   "+Format.Size(read)+" read of "+Format.Size(goal)+" planned   ·   "+faults+" failed blocks",(int)(100.0*attempted/goal));
            }
            string detail=String.Format("{0:N0} / {1:N0} sectors read ({2:0.####}%)  ·  {3} of {4}",read/sector,length/sector,read*100.0/length,Format.Size(read),Format.Size(length));
            if(faults>0) return new Finding(Grade.Warning,faults+" failed blocks",detail+(faults>=16?"  ·  Stopped early":""));
            return new Finding(Grade.Good,read==length?"All sectors readable":"Sample readable",detail);
        }
        public static string Benchmark(Job j,IBlocks reader,long size,int sector)
        {
            Geometry(size,sector);
            byte[] buf=new byte[Format.MiB];
            Random rng=new Random(37);
            var results=new List<string>();
            for(int pass=0;pass<2;pass++) {
                int block=pass==0 ? Format.MiB : Math.Max(sector,4096);
                int count=(int)Math.Min(pass==0?256:512,size/block);
                if(count==0) throw new IOException("Disk too small.");
                var clock=Stopwatch.StartNew();
                for(int i=0;i<count;i++) {
                    j.Token.ThrowIfCancellationRequested();
                    j.Show(pass==0?"Sequential reads":"Random reads",pass*50+50*i/count);
                    long at=pass==0?i:(long)(rng.NextDouble()*(size/block));
                    reader.Read(at*block,buf,block);
                }
                clock.Stop();
                double t=Math.Max(clock.Elapsed.TotalSeconds,0.000001);
                results.Add((pass==0?"Sequential":"Random")+" "+Format.Size(block)+"  ·  "+(block*count/t/Format.MiB).ToString("0.00")+" MiB/s  ·  "+(count/t).ToString("0")+" IOPS");
            }
            return String.Join("\n",results)+"\nRead only. OS and device caching may affect results.";
        }
    }
}
