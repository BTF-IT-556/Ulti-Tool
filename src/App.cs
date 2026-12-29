using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Driveglass
{
    static class Program
    {
        [STAThread] public static void Main(string[] args)
        {
            if(args.Length==1 && args[0]=="--offline-test") {
                try { Environment.ExitCode=Clam.Fixture()?0:1; } catch { Environment.ExitCode=1; }
                return;
            }
            if(args.Length==1 && args[0]=="--smoke-test") {
                try {
                    var test=new Application(); var preview=new Desktop(true);
                    preview.RenderPreview(); test.Shutdown();
                } catch(Exception e) { File.WriteAllText("smoke-error.txt",e.ToString()); Environment.ExitCode=1; }
                return;
            }
            bool demo=args.Contains("--demo");
            bool first;
            using(var handle=new Mutex(true,@"Local\Driveglass.Desktop"+(demo?".Demo":""),out first)) {
                if(!first) { MessageBox.Show("Ulti-Tool is already running. Check the system tray."); return; }
                var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
                try { var ui=new Desktop(demo); app.Run(ui.Window); }
                catch(Exception ex) { MessageBox.Show(ex.ToString(),"Ulti-Tool startup error"); }
            }
        }
    }
    sealed partial class Desktop
    {
        public Window Window;
        readonly bool demo;
        readonly Preferences prefs=new Preferences(Path.Combine(Format.Home,"on-connect.txt"));
        readonly Connections seen=new Connections();
        readonly Dictionary<string,Report> results=new Dictionary<string,Report>();
        readonly Dictionary<string,Window> prompts=new Dictionary<string,Window>();
        readonly Queue<string> asking=new Queue<string>();
        readonly Queue<Tuple<Disk,bool,bool>> pending=new Queue<Tuple<Disk,bool,bool>>();
        List<Disk> disks=new List<Disk>();
        Disk selected;
        Job active;
        Forms.NotifyIcon tray;
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
        DateTime next;
        bool reading,closing,ready;
        string last="Ready", lastError="", signature="";
        string overview="";
        T Get<T>(string name) where T:FrameworkElement { return (T)Window.FindName(name); }
        StackPanel Panel(string name) { return Get<StackPanel>(name); }
        static Brush Color(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        static string Tone(Grade g) { return g==Grade.Danger?"#AE203C":g==Grade.Warning?"#A13D0A":g==Grade.Limited?"#966010":g==Grade.Good?"#007769":g==Grade.Busy?"#265BA7":"#455E80"; }
        static TextBlock Label(string s,int size=14,bool strong=false,string color="#526580")
        {
            return new TextBlock{Text=s,FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,Foreground=Color(color),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,5)};
        }
        StackPanel Card(StackPanel parent,string name,string text)
        {
            var body=new StackPanel();
            body.Children.Add(Label(name,17,true,"#1A3151")); if(text!="") body.Children.Add(Label(text));
            parent.Children.Add(new Border{Child=body,Style=(Style)Window.Resources["card"]});
            return body;
        }
        Button Button(string label,Action click,bool primary=false)
        {
            var b=new Button{Content=label,Style=(Style)Window.Resources[primary?(object)"primary":typeof(Button)]};
            b.Click+=(s,e)=>Guard(click); return b;
        }
        void Guard(Action a) { try { a(); } catch(Exception e) { MessageBox.Show(Window,Format.Error(e),"Ulti-Tool",MessageBoxButton.OK,MessageBoxImage.Warning); } }
        void Bind(string id,Action a) { Get<Button>(id).Click+=(s,e)=>Guard(a); }
        void AddActions(StackPanel parent,params Button[] buttons)
        {
            var panel=new WrapPanel{Margin=new Thickness(0,8,0,-6)};
            foreach(var b in buttons) panel.Children.Add(b); parent.Children.Add(panel);
        }
        Policy Mode { get { return (Policy)Get<ComboBox>("Mode").SelectedIndex; } }
        Policy remembered=Policy.Ask;
        string OptionsPath { get {return Path.Combine(Format.Home,Engine.OfflineKit?"offline-options.txt":"options.txt");} }
        bool VirusOnly { get { return Get<ComboBox>("Profile").SelectedIndex==1; } }
        void SaveOptions()
        {
            if(!demo) Guard(()=>new Options{VirusOnly=VirusOnly,Alerts=deviceAlerts,Timing=timing,Scanner=Providers.Choice}.Save(OptionsPath));
        }
        string ProtectionStatus { get { return demo?"BadUSB alerts  ·  Simulation":Mode==Policy.Manual || !deviceAlerts?"BadUSB alerts off":watch==null?"BadUSB monitor unavailable":watch.Status; } }
        void ShowSwitch()
        {
            bool on=Mode!=Policy.Manual;
            var b=Get<Button>("Switch"); b.Content="Scan on connection    "+(on?"On":"Off");
            b.Background=Color(on?"#076F68":"#314562"); b.BorderBrush=Color(on?"#41DBC8":"#627999");
            if(on) remembered=Mode;
        }
        Report Result(Disk d)
        {
            if(d==null) return new Report();
            if(!results.ContainsKey(d.Key)) results.Add(d.Key,new Report());
            return results[d.Key];
        }
        public Desktop(bool preview)
        {
            demo=preview;
            using(Stream xaml=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml")) Window=(Window)XamlReader.Load(xaml);
            Window.Title+="    "+Release.Version+(preview?"    •    Simulation":"");
            using(var icon=Assembly.GetExecutingAssembly().GetManifestResourceStream("UT.ico")) if(icon!=null) {
                var decoder=new System.Windows.Media.Imaging.IconBitmapDecoder(icon,System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                Window.Icon=decoder.Frames.OrderByDescending(f=>f.PixelWidth).First();
                var badge=Get<Grid>("Badge"); badge.Children.Clear(); badge.Children.Add(new Image{Source=Window.Icon});
            }
            Get<TextBlock>("Privilege").Text=demo?"SIMULATION  •  No disk access":Format.Admin?"Administrator access":"Standard access  ·  Raw reads need administrator rights";
            Get<ComboBox>("Mode").SelectedIndex=demo?0:(int)prefs.Read();
            remembered=demo?Policy.Ask:prefs.EnabledMode(); ShowSwitch();
            var options=demo?new Options():Options.Read(OptionsPath);
            if(!demo && Engine.OfflineKit && !File.Exists(OptionsPath)) options.VirusOnly=true;
            deviceAlerts=options.Alerts; timing=options.Timing;
            Providers.Choice=options.Scanner;
            Get<ComboBox>("Profile").SelectedIndex=options.VirusOnly?1:0;
            Get<ComboBox>("Profile").SelectionChanged+=(s,e)=>{
                SaveOptions(); asking.Clear(); foreach(var w in prompts.Values.ToList()) w.Close();
            };
            Bind("Switch",()=>Get<ComboBox>("Mode").SelectedIndex=(int)(Mode==Policy.Manual?remembered:Policy.Manual));
            Get<ComboBox>("Mode").SelectionChanged+=(s,e)=>{
                ShowSwitch();
                foreach(var d in disks) seen.Silence(d);
                asking.Clear();
                foreach(var w in prompts.Values.ToList()) w.Close();
                pending.Clear();
                if(!demo) Guard(()=>prefs.Save(Mode));
                ConfigureAlerts(); Draw();
            };
            Bind("Refresh",()=>{ next=DateTime.MinValue; if(demo) Preview(); });
            Bind("Scan",()=>StartScan(selected,false));
            Bind("Virus",()=>StartScan(selected,true,true));
            Bind("Clone",Clone);
            Bind("Tray",()=>{ if(tray!=null) Window.Hide(); else Window.WindowState=WindowState.Minimized; });
            Bind("CopyLog",()=>Clipboard.SetText(Get<TextBox>("Log").Text));
            Bind("Cancel",()=>{ if(active!=null && !active.Exclusive) active.Cancel("Cancelled by user"); });
            Window.Closing+=(s,e)=>{
                if(exportJob!=null) { e.Cancel=true; MessageBox.Show(Window,"Finish or stop the recovery export first."); return; }
                if(active!=null) {
                    e.Cancel=true;
                    if(active.Exclusive) MessageBox.Show(Window,"Wait for the operation to finish before closing.");
                    else if(MessageBox.Show(Window,"Cancel the current operation? Close once it has stopped.","Ulti-Tool",MessageBoxButton.YesNo)==MessageBoxResult.Yes) { pending.Clear(); active.Cancel("Cancelled by user"); }
                    return;
                }
                closing=true; timer.Stop(); ConfigureAlerts(); foreach(var w in prompts.Values.ToList()) w.Close(); if(tray!=null) tray.Dispose();
            };
            Window.SourceInitialized+=(s,e)=>{
                if(demo) return;
                HwndSource.FromHwnd(new WindowInteropHelper(Window).Handle).AddHook(Message);
                ConfigureAlerts();
                tray=new Forms.NotifyIcon{Text="Ulti-Tool • Disk manager",Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location), Visible=true};
                tray.DoubleClick+=(t,a)=>Restore(); tray.BalloonTipClicked+=(t,a)=>Restore();
                var menu=new Forms.ContextMenuStrip();
                menu.Items.Add("Open Ulti-Tool",null,(t,a)=>Restore()); menu.Items.Add("Exit",null,(t,a)=>{Restore(); Window.Close();}); tray.ContextMenuStrip=menu;
                timer.Tick+=(t,a)=>Tick(); timer.Start(); Tick();
            };
            MenuBar(); Setup(); RecoveryPage(); Draw();
            if(demo) Preview();
        }
        void Preview()
        {
            ready=true;
            var usb=new Disk{Name="Field Archive",Number=2,Size=128L*1024*Format.MiB,Bus=7,Sector=512,PhysicalSector=4096,Style="GPT",Serial="SIM-002",Uid="SIMULATED",Health="Healthy",Trusted=true,Expected=2,Largest=16L*1024*Format.MiB};
            usb.Parts.Add(new Part{Number=1,Letter="E",Label="Archive",Size=80L*1024*Format.MiB,Offset=Format.MiB,Free=32L*1024*Format.MiB,FileSystem="NTFS",Type="Basic data",Data=true});
            usb.Parts.Add(new Part{Number=2,Letter="F",Label="Transfer",Size=32L*1024*Format.MiB,Offset=usb.Parts[0].Size+Format.MiB,FileSystem="exFAT",Type="Basic data",Data=true});
            disks=new List<Disk>{new Disk{Name="System SSD",Number=0,Bus=17,Size=512L*1024*Format.MiB,Boot=true,Health="Healthy",Style="GPT",Trusted=true},usb};
            selected=usb;
            results[usb.Key]=new Report{Hardware=new Finding(Grade.Limited,"SMART unavailable","Windows reports Healthy. This USB bridge returned no failure prediction."),
                Surface=new Finding(Grade.Good,"Sample readable","524,288 / 268,435,456 sectors read (0.1953%)  ·  256 MiB of 128 GiB"),
                Virus=new Finding(Grade.Good,"No detections","1,247 files scanned on E: and F:  ·  Engine limits apply")};
            last="Simulated drives and results   ·   No physical disk access"; Draw();
        }
        public void RenderPreview()
        {
            if(!demo) throw new InvalidOperationException();
            var root=(FrameworkElement)Window.Content;
            root.Measure(new Size(1140,750)); root.Arrange(new Rect(0,0,1140,750)); root.UpdateLayout();
            var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(1140,750,96,96,PixelFormats.Pbgra32);
            bmp.Render(root); var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using(var output=File.Create("preview.png")) png.Save(output);
        }
        void Restore() { Window.Show(); Window.WindowState=WindowState.Normal; Window.Activate(); }
        IntPtr Message(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
        {
            if(msg==0x219) {
                if(w.ToInt64()==0x8000 && watch!=null) watch.Arrival(l);
                next=DateTime.MinValue;
                if(w.ToInt64()==0x8004 && l!=IntPtr.Zero && System.Runtime.InteropServices.Marshal.ReadInt32(l,4)==2) {
                    int mask=System.Runtime.InteropServices.Marshal.ReadInt32(l,12);
                    foreach(var d in disks.Where(x=>x.Parts.Any(p=>p.Letter!="" && (mask & (1<<(p.Letter[0]-'A')))!=0))) {
                        if(active!=null && active.Uses(d) && !active.Exclusive) active.Cancel("Volume disconnected");
                        ClosePrompt(d);
                    }
                }
            }
            return IntPtr.Zero;
        }
        void Notify(string name,string msg)
        {
            if(tray!=null) tray.ShowBalloonTip(5000,name,msg,Forms.ToolTipIcon.Info);
        }
        async void Tick()
        {
            Progress();
            if(reading || DateTime.UtcNow<next || closing || (active!=null && active.Exclusive)) return;
            reading=true; next=DateTime.UtcNow.AddSeconds(6);
            try {
                var fresh=await Task.Run(()=>Inventory.Read());
                if(closing || (active!=null && active.Exclusive)) return;
                bool redraw=lastError!="" || !fresh.Select(d=>d.Layout+d.Health+d.Offline+d.ReadOnly+String.Join("",d.Parts.Select(p=>p.Label+p.FileSystem))).SequenceEqual(disks.Select(d=>d.Layout+d.Health+d.Offline+d.ReadOnly+String.Join("",d.Parts.Select(p=>p.Label+p.FileSystem))));
                lastError=""; ready=true;
                foreach(var d in disks.Where(d=>!fresh.Any(n=>n.Key==d.Key))) { ClosePrompt(d); results.Remove(d.Key); Log(d.Short+" disconnected"); }
                if(active!=null && active.Source!=null && !fresh.Any(n=>n.Layout==active.Source.Layout && !n.Offline)) active.Cancel("Removed or layout changed");
                disks=fresh;
                selected=disks.FirstOrDefault(d=>selected!=null && d.Key==selected.Key)??disks.FirstOrDefault(d=>d.Eligible)??disks.FirstOrDefault();
                var actions=seen.Update(disks,Mode,DateTime.UtcNow);
                if(seen.Settling) next=DateTime.UtcNow.AddSeconds(1);
                if(redraw) Draw();
                foreach(var a in actions) {
                    if(a.Item2==Decision.Ask) Ask(a.Item1);
                    else if(a.Item2==Decision.Scan) { Enqueue(a.Item1,VirusOnly,false); Dispatch(); }
                }
                Watch();
            } catch(Exception ex) {
                lastError=Format.Error(ex); Watch();
                if(active!=null && active.Source!=null && !active.Exclusive) active.Cancel("Lost disk inventory");
            } finally { reading=false; }
        }
        void Watch()
        {
            Get<TextBlock>("Watch").Text=demo?"●   Simulation":lastError!=""?"Inventory unavailable. "+lastError:!ready?"●   Reading disk list…":seen.Settling?"●   Detecting media…":"●   Watching connections";
        }
        void Log(string text)
        {
            if(!Window.Dispatcher.CheckAccess()) { Window.Dispatcher.BeginInvoke(new Action(()=>Log(text))); return; }
            var box=Get<TextBox>("Log");
            if(box.Text.Length>100000) box.Text=box.Text.Substring(25000);
            box.AppendText(DateTime.Now.ToString("HH:mm:ss")+"   "+text+Environment.NewLine); box.ScrollToEnd();
        }
        void Draw()
        {
            Watch(); var side=Panel("Drives"); side.Children.Clear();
            Get<TextBlock>("Connected").Text="PHYSICAL DISKS    /    "+disks.Count;
            foreach(var d in disks) {
                var b=Button("",()=>{selected=d; Draw();});
                b.Background=Color(d==selected?"#224663":"#132B46"); b.BorderBrush=Color(d==selected?"#42BCAF":"#203956");
                b.Margin=new Thickness(0,0,0,9); b.Padding=new Thickness(10,11,10,7); b.HorizontalAlignment=HorizontalAlignment.Stretch;
                var group=new StackPanel{Width=194};
                group.Children.Add(Label("DISK "+d.Number+"     "+d.BusName+"     "+d.Mounts,12,true,d==selected?"#73ECD6":"#9EB8D7"));
                var n=Label(d.Name,15,true,"#FFFFFF"); n.TextTrimming=TextTrimming.CharacterEllipsis; n.TextWrapping=TextWrapping.NoWrap; group.Children.Add(n);
                var verdict=Result(d).Verdict(d);
                group.Children.Add(Label(Format.Size(d.Size)+"   ·   "+(d.Offline?"Offline":d.Boot?"System":verdict.Title),12,false,verdict.Grade>=Grade.Warning?"#FFAB87":"#C8D9EB"));
                b.Content=group; b.ToolTip=d.Identity; side.Children.Add(b);
            }
            var current=selected;
            Get<TextBlock>("Title").Text=current==null?"No disk selected":current.Name;
            Get<TextBlock>("Title").ToolTip=current==null?"":current.Identity;
            Get<TextBlock>("Info").Text=current==null?"Connect a drive or refresh the list.":current.Short+(current.Boot?"   ·   System":current.ReadOnly?"   ·   Read only":"");
            Get<Button>("Scan").IsEnabled=current!=null && !current.Offline && (active==null || !active.Uses(current)) && (active==null || !active.Exclusive);
            Get<Button>("Clone").IsEnabled=current!=null && (active==null || !active.Exclusive);
            Get<Button>("Virus").IsEnabled=Get<Button>("Scan").IsEnabled;
            DrawMap(); PartitionsPage(); ToolsPage(); overview=""; Progress();
        }
        void DrawMap()
        {
            var map=Get<Grid>("Map"); var legend=Get<WrapPanel>("Legend");
            map.Children.Clear(); map.ColumnDefinitions.Clear(); legend.Children.Clear();
            Get<TextBlock>("LayoutInfo").Text=selected==null?"":selected.Style+"   ·   "+selected.Parts.Count+" partitions   ·   "+selected.Health+" (Windows)";
            if(selected==null) return;
            string[] palette={"#168F83","#5081D7","#8767CB","#DA8A44","#2F6788"};
            int count=0; long at=0;
            Action<long,string,string> segment=(size,color,name)=>{
                if(size<=0) return;
                map.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength((double)size/selected.Size,GridUnitType.Star),MinWidth=name==""?0:3});
                var piece=new Border{Background=Color(color),Margin=new Thickness(0,0,2,0),CornerRadius=new CornerRadius(3),ToolTip=name+"  "+Format.Size(size)};
                Grid.SetColumn(piece,map.ColumnDefinitions.Count-1); map.Children.Add(piece);
                if(name!="") {
                    var item=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,18,0)};
                    item.Children.Add(new Border{Background=Color(color),Width=10,Height=10,CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,6,0)});
                    item.Children.Add(new TextBlock{Text=name+"   "+Format.Size(size),FontSize=13,Foreground=Color("#344D6D")}); legend.Children.Add(item);
                }
            };
            foreach(var p in selected.Parts) {
                segment(p.Offset-at,"#CCD5E1",p.Offset-at>2*Format.MiB?"Gap":"");
                segment(p.Size,palette[count++%palette.Length],p.Title); at=p.Offset+p.Size;
            }
            segment(selected.Size-at,"#C6D2E0",selected.Size-at>2*Format.MiB?(selected.Expected==selected.Parts.Count?"Unallocated / reserved":"Unmapped"):"");
        }
        void Progress()
        {
            Get<TextBlock>("Protection").Text=ProtectionStatus;
            var j=active;
            Get<Button>("Cancel").Visibility=j!=null && !j.Exclusive ? Visibility.Visible:Visibility.Collapsed;
            var meter=Get<ProgressBar>("Meter");
            meter.Visibility=j==null?Visibility.Collapsed:Visibility.Visible;
            meter.IsIndeterminate=j!=null && j.Percent<0; meter.Value=j==null?0:Math.Max(0,j.Percent);
            var status=Get<TextBlock>("Status");
            status.Text=j==null?last:(j.Token.IsCancellationRequested?"Stopping…":j.Name+"   /   "+j.Progress+(j.Percent>=0?"   "+j.Percent+"%":""))+(pending.Count==0?"":"   ·   "+pending.Count+" queued");
            if(exportJob!=null) status.Text="Recovery export   ·   "+exportJob.Progress+"    /    "+status.Text;
            status.ToolTip=status.Text;
            if(selected==null) { Panel("Findings").Children.Clear(); Get<TextBlock>("Summary").Text="Waiting for a drive"; Get<TextBlock>("SummaryDetail").Text=""; Get<TextBlock>("Note").Text=""; return; }
            var r=Result(selected); var verdict=r.Verdict(selected);
            string key=verdict.ToString()+r.Hardware+r.Surface+r.Virus+r.Time;
            if(overview==key) return;
            overview=key;
            Get<TextBlock>("Summary").Text=verdict.Title; Get<TextBlock>("Summary").Foreground=Color(Tone(verdict.Grade));
            Get<TextBlock>("SummaryDetail").Text=verdict.Detail;
            var panel=Panel("Findings"); panel.Children.Clear();
            string[] names={"Hardware","Surface","Malware"};
            int idx=0;
            foreach(var f in new[]{r.Hardware,r.Surface,r.Virus}) {
                var dock=new DockPanel();
                var left=Label(names[idx++],15,true,"#1C3553"); left.Width=108; dock.Children.Add(left);
                var group=new StackPanel(); group.Children.Add(Label(f.Title,15,true,Tone(f.Grade)));
                var info=Label(f.Detail,13); info.Margin=new Thickness(0); group.Children.Add(info); dock.Children.Add(group);
                panel.Children.Add(new Border{Style=(Style)Window.Resources["card"],Child=dock});
            }
            Get<TextBlock>("Note").Text=(r.Time==""?"":r.Time+"   ·   ")+(demo?"Demonstration only":signature)+(selected.Trusted?"":"   ·   Limited inventory. Disk editing disabled.");
        }
    }
}
