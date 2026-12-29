using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Driveglass
{
    sealed class RiskWindow
    {
        readonly Dictionary<string,Tuple<DateTime,int>> groups=new Dictionary<string,Tuple<DateTime,int>>();
        DateTime lastArrival=DateTime.MinValue;
        bool input;
        public const int Usb=1,Storage=2,Hid=4,Keyboard=8;
        public static readonly string[] Hosts={"cmd.exe","powershell.exe","pwsh.exe","wscript.exe","cscript.exe","mshta.exe"};
        public string Device(int type,string container,DateTime now)
        {
            if((now-lastArrival).TotalSeconds>12) input=false;
            lastArrival=now;
            foreach(var k in groups.Keys.Where(k=>(now-groups[k].Item1).TotalSeconds>20).ToList()) groups.Remove(k);
            int flags=type;
            if(!String.IsNullOrEmpty(container)) {
                if(groups.ContainsKey(container)) {
                    int before=groups[container].Item2;
                    flags|=before;
                    if(flags==before) return "";
                }
                groups[container]=Tuple.Create(now,flags);
            }
            input|=(flags&(Hid|Keyboard))!=0;
            if((flags&Storage)!=0 && (flags&Keyboard)!=0) return "Keyboard and storage interfaces share a device container. If unexpected, disconnect the device now.";
            if((flags&Storage)!=0 && (flags&Hid)!=0) return "Input and storage share a device container. Check whether this combination is expected.";
            if(type==Keyboard) return "New keyboard interface. If you only expected storage, disconnect the device.";
            if(type==Hid) return "New HID interface. Input devices can be legitimate. Check that you expected it.";
            return "";
        }
        public string Process(string name,int parent,int own,DateTime now)
        {
            double seconds=(now-lastArrival).TotalSeconds;
            if(seconds<0 || seconds>12 || parent==own || !Hosts.Contains(name,StringComparer.OrdinalIgnoreCase)) return "";
            return name+" started within 12 seconds of "+(input?"an input":"a device")+" arrival. Timing alone does not establish a connection.";
        }
        public static bool Script(string path)
        {
            string name=System.IO.Path.GetFileName(path);
            return name.Equals("autorun.inf",StringComparison.OrdinalIgnoreCase) || new[]{".bat",".cmd",".ps1",".vbs",".vbe",".js",".jse",".wsf",".hta",".lnk"}.Contains(System.IO.Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
        }
    }

    sealed class UsbWatch : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Filter { public int Size,Type,Reserved; public Guid Class; public int Name; }
        [StructLayout(LayoutKind.Sequential)] struct Key { public Guid Format; public uint Property; }
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr RegisterDeviceNotification(IntPtr h,ref Filter f,int flags);
        [DllImport("user32.dll")] static extern bool UnregisterDeviceNotification(IntPtr h);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_Interface_PropertyW(string path,ref Key key,out uint type,byte[] data,ref int size,uint flags);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node,string id,uint flags);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(uint node,ref Key key,out uint type,byte[] data,ref int size,uint flags);
        static readonly Dictionary<Guid,int> classes=new Dictionary<Guid,int>{
            {new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED"),RiskWindow.Usb},
            {new Guid("53F56307-B6BF-11D0-94F2-00A0C91EFB8B"),RiskWindow.Storage},
            {new Guid("4D1E55B2-F16F-11CF-88CB-001111000030"),RiskWindow.Hid},
            {new Guid("884B96C3-56EF-11D1-BC8C-00A0C91405DD"),RiskWindow.Keyboard}};
        readonly List<IntPtr> registrations=new List<IntPtr>();
        readonly RiskWindow risk=new RiskWindow();
        readonly Action<string> warn;
        readonly int pid=System.Diagnostics.Process.GetCurrentProcess().Id;
        ManagementEventWatcher watch;
        bool closed;
        public string Status;
        public UsbWatch(Window owner,bool processes,Action<string> alert)
        {
            warn=alert;
            foreach(var pair in classes) {
                var filter=new Filter{Size=32,Type=5,Class=pair.Key};
                var handle=RegisterDeviceNotification(new WindowInteropHelper(owner).Handle,ref filter,0);
                if(handle!=IntPtr.Zero) registrations.Add(handle);
            }
            Status=registrations.Count==classes.Count?"Device alerts on":"Limited device alerts ("+registrations.Count+"/4 sources)";
            if(!processes) { Status+="  ·  Process timing off"; return; }
            try {
                string query="SELECT * FROM Win32_ProcessStartTrace WHERE "+String.Join(" OR ",RiskWindow.Hosts.Select(name=>"ProcessName='"+name+"'"));
                watch=new ManagementEventWatcher(@"root\CIMV2",query);
                watch.EventArrived+=(s,e)=>{
                    string name=Convert.ToString(e.NewEvent["ProcessName"]);
                    int parent=unchecked((int)Convert.ToUInt32(e.NewEvent["ParentProcessID"])); var time=DateTime.UtcNow;
                    owner.Dispatcher.BeginInvoke(new Action(()=>{ if(!closed) Emit(risk.Process(name,parent,pid,time)); }));
                };
                watch.Stopped+=(s,e)=>owner.Dispatcher.BeginInvoke(new Action(()=>{if(!closed) Status="Process timing stopped  ·  "+registrations.Count+"/4 device sources";}));
                watch.Start(); Status+="  ·  Process timing on";
            } catch(Exception) { Status+="  ·  Process timing unavailable"; }
        }
        static string Container(string path)
        {
            var key=new Key{Format=new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"),Property=256};
            int size=4096; byte[] bytes=new byte[size]; uint type,node;
            if(CM_Get_Device_Interface_PropertyW(path,ref key,out type,bytes,ref size,0)!=0 || size<=2 || size>bytes.Length) return "";
            if(CM_Locate_DevNodeW(out node,Encoding.Unicode.GetString(bytes,0,size).TrimEnd('\0'),0)!=0) return "";
            key=new Key{Format=new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"),Property=2};
            size=16; bytes=new byte[size];
            if(CM_Get_DevNode_PropertyW(node,ref key,out type,bytes,ref size,0)!=0 || size!=16) return "";
            var guid=new Guid(bytes);
            return guid==Guid.Empty || guid==new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF")?"":guid.ToString();
        }
        public void Arrival(IntPtr data)
        {
            if(data==IntPtr.Zero || Marshal.ReadInt32(data,4)!=5) return;
            int size=Marshal.ReadInt32(data);
            if(size<30 || size>65536) return;
            Guid g=(Guid)Marshal.PtrToStructure(IntPtr.Add(data,12),typeof(Guid)); int kind;
            if(!classes.TryGetValue(g,out kind)) return;
            string path=Marshal.PtrToStringUni(IntPtr.Add(data,28),(size-28)/2).TrimEnd('\0');
            string id="";
            try { id=Container(path); } catch(Exception) { Status="Limited device correlation"; }
            Emit(risk.Device(kind,id,DateTime.UtcNow));
        }
        void Emit(string message) { if(message!="") warn(message); }
        public void Dispose()
        {
            closed=true;
            foreach(var h in registrations) UnregisterDeviceNotification(h);
            if(watch!=null) { try { watch.Stop(); } catch(Exception) {} watch.Dispose(); }
        }
    }

    sealed partial class Desktop
    {
        UsbWatch watch;
        bool deviceAlerts=true,timing;
        Window warning;
        DispatcherTimer hideWarning;
        string LastAlert="";
        void ConfigureAlerts()
        {
            if(watch!=null) { watch.Dispose(); watch=null; }
            if(warning!=null) warning.Close();
            if(!demo && !closing && deviceAlerts && Mode!=Policy.Manual && new WindowInteropHelper(Window).Handle!=IntPtr.Zero) {
                try { watch=new UsbWatch(Window,timing,Alert); }
                catch(Exception ex) { Log("BadUSB monitoring unavailable. "+Format.Error(ex)); }
            }
        }
        void Alert(string message)
        {
            LastAlert=message; Log("BadUSB warning  ·  "+message);
            if(warning!=null) warning.Close();
            StackPanel body;
            var notice=Dialog("BadUSB warning",out body,true); warning=notice;
            notice.WindowStartupLocation=WindowStartupLocation.Manual;
            notice.Width=390; notice.Left=SystemParameters.WorkArea.Right-410; notice.Top=SystemParameters.WorkArea.Top+22;
            body.Children.Add(Label(message,15,true,"#943D0F")); body.Children.Add(Label("Warning only. Input is not blocked.",13));
            AddActions(body,Button("Dismiss",()=>notice.Close()));
            hideWarning=new DispatcherTimer{Interval=TimeSpan.FromSeconds(15)};
            var timeout=hideWarning;
            timeout.Tick+=(s,e)=>notice.Close();
            notice.Closed+=(s,e)=>{timeout.Stop(); if(warning==notice) warning=null;};
            notice.Show(); timeout.Start();
        }
    }
}
