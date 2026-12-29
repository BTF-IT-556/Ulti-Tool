using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Driveglass
{
    sealed partial class Desktop
    {
        Window Dialog(string name,out StackPanel panel,bool prompt=false)
        {
            panel=new StackPanel{Margin=new Thickness(24)};
            var w=new Window{Width=530,MaxHeight=SystemParameters.WorkArea.Height-30,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
                Title="Ulti-Tool  •  "+name,FontFamily=Window.FontFamily,FontSize=14,Background=Color("#F4F7FB"),WindowStartupLocation=prompt?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner,
                Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
            if(!prompt) w.Owner=Window;
            else { w.Topmost=true; w.ShowActivated=false; w.ShowInTaskbar=true; }
            panel.Children.Add(Label(name,22,true,"#142F50")); return w;
        }
        void ClosePrompt(Disk d)
        {
            int n=asking.Count;
            while(n-->0) { string key=asking.Dequeue(); if(key!=d.Key) asking.Enqueue(key); }
            Window w; if(prompts.TryGetValue(d.Key,out w)) w.Close();
        }
        void Ask(Disk d)
        {
            if(Mode!=Policy.Ask || prompts.ContainsKey(d.Key) || asking.Contains(d.Key)) return;
            asking.Enqueue(d.Key); ShowNext();
        }
        void ShowNext()
        {
            if(closing || Mode!=Policy.Ask || prompts.Count!=0) return;
            Disk d=null;
            while(asking.Count!=0 && d==null) {
                var key=asking.Dequeue();
                d=disks.Find(x=>x.Key==key && x.Eligible);
            }
            if(d==null) return;
            StackPanel body;
            var w=Dialog("External drive connected",out body,true);
            prompts[d.Key]=w;
            w.Closed+=(s,e)=>{ prompts.Remove(d.Key); if(!closing) Window.Dispatcher.BeginInvoke(new Action(ShowNext)); };
            body.Children.Add(Label(d.Identity,15,true));
            bool virus=VirusOnly;
            body.Children.Add(Label(virus?"Scan mounted files with "+Providers.Display+" only?":"Check hardware, sample sectors and scan mounted files with "+Providers.Display+"?"));
            var skip=Button("Skip",()=>w.Close());
            w.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape) w.Close();};
            AddActions(body,Button("Scan now",()=>{ w.Close(); var disk=disks.Find(x=>x.Key==d.Key && x.Eligible); if(disk!=null && Mode==Policy.Ask) StartScan(disk,true,virus); },true),skip);
            if(!demo) w.Show();
        }
        void RequireLive()
        {
            if(demo) throw new InvalidOperationException("Simulation only. Open the regular launcher to work with disks.");
        }
        void RequireIdle()
        {
            RequireLive();
            if(active!=null || exportJob!=null) throw new InvalidOperationException("Wait for the current job or cancel it first.");
        }
        void Enqueue(Disk disk,bool virus,bool full)
        {
            if(!pending.Any(x=>x.Item1.Key==disk.Key)) pending.Enqueue(Tuple.Create(disk,virus,full));
        }
        void StartScan(Disk d,bool quick,bool virus=false,bool? full=null)
        {
            RequireLive(); if(d==null || d.Offline) return;
            seen.Silence(d); ClosePrompt(d);
            if(active!=null || exportJob!=null) {
                if(active==null || !active.Uses(d)) { Enqueue(d,virus,!quick && Get<ComboBox>("Full").SelectedIndex==1); Log(d.Short+" queued"); }
                return;
            }
            var r=new Report{VirusOnly=virus,Full=full??(!quick && Get<ComboBox>("Full").SelectedIndex==1),Running=true};
            if(virus) r.Hardware=r.Surface=new Finding(Grade.Idle,"Not requested","Virus scan only");
            results[d.Key]=r;
            selected=d; Get<TabControl>("Tabs").SelectedIndex=0;
            Start(new Job{Source=d,Name="Disk "+d.Number+(virus?" virus scan":" checks"),Scan=true},j=>Checks.Run(j,r));
        }
        void Dispatch()
        {
            while(active==null && exportJob==null && pending.Count>0 && !closing) {
                var queued=pending.Dequeue();
                var current=disks.Find(d=>d.Key==queued.Item1.Key && !d.Offline);
                if(current!=null) StartScan(current,true,queued.Item2,queued.Item3);
            }
        }
        async void Start(Job j,Func<Job,string> run,Action after=null)
        {
            if(demo || active!=null || closing) return;
            if(j.Source!=null) { seen.Silence(j.Source); ClosePrompt(j.Source); }
            if(j.Target!=null) { seen.Silence(j.Target); ClosePrompt(j.Target); }
            active=j; j.Log=s=>Log(j.Name+"  ·  "+s);
            j.Log("Started"+(j.Source==null?"":"  ·  "+j.Source.Short));
            Draw(); bool ok=false;
            try {
                string answer=await Task.Run(()=>{
                    if(j.Source!=null) Inventory.Match(Inventory.Read(),j.Source);
                    j.Token.ThrowIfCancellationRequested(); return run(j);
                });
                j.Token.ThrowIfCancellationRequested(); ok=true;
                last=j.Name+"   ·   "+answer.Split('\n')[0]; j.Log(answer);
            } catch(Exception ex) {
                if(j.Scan) { Result(j.Source).Running=false; Result(j.Source).Interrupted=true; }
                last=j.Name+"   ·   "+(j.Token.IsCancellationRequested?j.Reason:"Incomplete. "+Format.Error(ex)); Log(last);
            }
            if(j.Exclusive && j.Source!=null) { results.Remove(j.Source.Key); if(j.Target!=null) results.Remove(j.Target.Key); }
            active=null; j.Stop.Dispose(); next=DateTime.MinValue; Setup(); Draw();
            if(!Window.IsVisible || j.Scan) Notify(j.Name,last);
            if(ok && after!=null) Guard(after);
            if(!j.Scan && after==null) Get<TabControl>("Tabs").SelectedIndex=4;
            Dispatch();
        }
        bool Confirm(string title,string detail,string phrase)
        {
            StackPanel body;
            var w=Dialog(title,out body);
            body.Children.Add(Label(detail)); body.Children.Add(Label("Type "+phrase+" to confirm",15,true,"#A13611"));
            var entry=new TextBox{Padding=new Thickness(8)}; body.Children.Add(entry);
            var apply=Button("Confirm",()=>w.DialogResult=true,true); apply.IsEnabled=false;
            entry.TextChanged+=(s,e)=>apply.IsEnabled=entry.Text==phrase;
            AddActions(body,Button("Cancel",()=>w.Close()),apply);
            return w.ShowDialog()==true;
        }
        void Clone()
        {
            RequireLive();
            if(active!=null && active.Scan) {
                if(MessageBox.Show(Window,"Stop scanning and clear queued scans to open the clone tool?","Clone disk",MessageBoxButton.YesNo)==MessageBoxResult.Yes) {
                    pending.Clear(); active.Cancel("Stopped for cloning");
                    var check=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
                    var from=selected;
                    check.Tick+=(s,e)=>{ if(active==null) { check.Stop(); if(!closing && selected==from) Guard(Clone); else if(!closing && selected!=null && selected.Key==from.Key) Guard(Clone); } }; check.Start();
                }
                return;
            }
            RequireIdle(); var src=selected;
            if(!Format.Admin) throw new IOException("Close and run Ulti-Tool as administrator to clone disks.");
            Safety.Identified(src,false);
            StackPanel body; var w=Dialog("Clone disk",out body);
            body.Children.Add(Label("Source   ·   "+src.Identity,15,true));
            body.Children.Add(Label("Choose a different, uninitialized USB disk with no partitions. Match logical sector sizes. GPT requires equal capacity. Close open files first."));
            var dest=new ComboBox{ItemsSource=disks.Where(d=>d.Number!=src.Number && d.External).ToList(),Padding=new Thickness(6)};
            body.Children.Add(dest);
            Disk target=null;
            AddActions(body,Button("Cancel",()=>w.Close()),Button("Review",()=>{
                var b=dest.SelectedItem as Disk; if(b==null) return;
                Copying.CheckPair(src,b); target=b; w.DialogResult=true;
            },true));
            if(w.ShowDialog()!=true) return;
            if(!Confirm("Overwrite destination?","FROM\n"+src.Identity+"\n\nTO\n"+target.Identity+"\n\nAll existing data on the destination is at risk, even if Windows shows RAW. The source volumes will be locked. The copy includes disk IDs. Interruption can leave an incomplete copy. This operation cannot be cancelled.","OVERWRITE DISK "+target.Number)) return;
            RequireIdle();
            Start(new Job{Source=src,Target=target,Name="Clone disk "+src.Number+" to "+target.Number,Exclusive=true},Copying.Clone);
        }
        void ImageDisk(Disk d,Part p)
        {
            RequireIdle();
            var dialog=new SaveFileDialog{Title="New image on another physical disk",Filter="Raw image|*.img",FileName="Disk-"+d.Number+(p==null?"":"-Part-"+p.Number)+".img"};
            if(dialog.ShowDialog(Window)!=true) return;
            if(!Confirm("Create live image",d.Identity+"\n"+(p==null?"Whole disk":p.Info)+"\n\nWrite a new file at "+dialog.FileName+"? This is a live, unencrypted image and may be inconsistent. Interrupted exports leave a .partial file.","SAVE")) return;
            RequireIdle();
            Start(new Job{Source=d,Name="Image export"},j=>Copying.Image(j,p,dialog.FileName));
        }
        void PartitionsPage()
        {
            var parent=Panel("Partitions"); parent.Children.Clear();
            var d=selected; if(d==null) return;
            var main=Card(parent,d.Name,d.Identity+"\n"+d.Sector+" B logical   ·   "+d.PhysicalSector+" B physical   ·   Largest free extent "+Format.Size(d.Largest));
            DiskActions(main,d);
            foreach(var p in d.Parts) {
                var section=Card(parent,p.Info,"Partition "+p.Number+"   ·   "+p.Type+"   ·   Offset "+p.Offset.ToString("N0")+" B   ·   "+(p.Offset%4096==0?"4K aligned":"4K misaligned")+(p.Free>=0?"   ·   "+Format.Size(p.Free)+" free":""));
                AddActions(section,Button("Surface test",()=>{ RequireIdle(); Start(new Job{Source=d,Name="Partition "+p.Number+" surface"},j=>{
                    using(var r=Device.Reader(d,j.Token)) return Surface.Test(j,r,p.Offset,p.Size,d.Sector,true).ToString();
                }); }),Button("Save image",()=>ImageDisk(d,p)));
                VolumeActions(section,d,p);
            }
        }
        partial void DiskActions(StackPanel panel,Disk d);
        partial void VolumeActions(StackPanel panel,Disk d,Part p);
        partial void MoreTools(StackPanel panel,Disk d);
        void ToolsPage()
        {
            var parent=Panel("Tools"); parent.Children.Clear(); var d=selected;
            if(d!=null) {
                var panel=Card(parent,"Copy and performance","Work with "+d.Short+". Select individual volumes under Partitions.");
                AddActions(panel,Button("Clone disk",Clone),Button("Save disk image",()=>ImageDisk(d,null)),Button("Read benchmark",()=>{
                    RequireIdle(); Start(new Job{Source=d,Name="Disk "+d.Number+" benchmark"},j=>{using(var r=Device.Reader(d,j.Token)) return Surface.Benchmark(j,r,d.Size,d.Sector);});
                }));
            }
            MoreTools(parent,d);
        }
        void Setup()
        {
            var parent=Panel("Setup"); parent.Children.Clear();
            var provider=Card(parent,"Virus scanner","Applies to Virus scan, combined checks and future connections. No automatic downloads.");
            var choose=Choices("Portable ClamAV 1.5.5","Installed ClamAV (Program Files)","Microsoft Defender (installed)");
            choose.SelectedIndex=(int)Providers.Choice; choose.IsEnabled=active==null && exportJob==null;
            provider.Children.Add(choose);
            choose.SelectionChanged+=(s,e)=>{
                if(active!=null || exportJob!=null) { Setup(); return; }
                Providers.Choice=(Provider)choose.SelectedIndex; SaveOptions();
                asking.Clear(); foreach(var w in prompts.Values.ToList()) w.Close();
                Setup(); Draw();
            };
            if(Providers.Choice==Provider.Defender) {
                signature="Microsoft Defender   ·   Status verified at scan time";
                provider.Children.Add(Label("Custom scan with remediation disabled. Administrator required. Windows security policies, real-time protection and cloud reporting remain independent. Use ClamAV for fully offline screening. Review command output in Activity."));
            } else {
            var c=demo?new Clam{Status="Simulation mode"}:Clam.Inspect();
            signature=c.Status;
            var card=Card(parent,"ClamAV   /   "+(c.Ready?"Signatures present":"Setup"),c.Status+"\n"+(c.Database==""?Clam.Folder:c.Database));
            if(Providers.Choice==Provider.Portable && !Engine.Bundled) AddActions(card,Button("Get portable ClamAV…",()=>{
                RequireIdle();
                if(MessageBox.Show(Window,"Download the official ClamAV 1.5.5 x64 ZIP (about 215 MiB), verify its SHA-256 and extract the runtime into local app data? Signatures are updated separately.","Portable setup",MessageBoxButton.OKCancel)==MessageBoxResult.OK)
                    Start(new Job{Name="ClamAV setup"},Providers.Download);
            },true));
            card.Children.Add(Label((Providers.Choice==Provider.Portable?"Portable ClamAV uses standard mode for setup and updates.":"Install the official Windows x64 ClamAV package in Program Files\\ClamAV.")+" FreshClam downloads signatures into local app data. Daily signatures older than seven days are rejected."));
            if(Engine.OfflineKit) {
                card.Children.Add(Label("Offline kit. Copy the refreshed, verified signatures folder from a trusted connected PC. See OFFLINE.md. Online updating is disabled here."));
                AddActions(card,Button("Check again",()=>{Setup(); Draw();}));
            } else AddActions(card,Button("Update signatures",()=>{RequireIdle(); Start(new Job{Name="FreshClam"},Clam.Update);},true),Button("Check again",()=>{Setup(); Draw();}));
            }
            var alerts=Card(parent,"BadUSB warnings","Input and storage combinations can be legitimate. Alerts can arrive too late to prevent input. No blocking, key logging, command lines or uploads. Off stops monitoring. Skip declines the scan only.");
            var input=new CheckBox{Content="Warn on new input interfaces",IsChecked=deviceAlerts,Margin=new Thickness(0,4,0,8)};
            var hosts=new CheckBox{Content="Flag script hosts started within 12 seconds of a device arrival",IsChecked=timing,Margin=new Thickness(0,4,0,8)};
            alerts.Children.Add(input); alerts.Children.Add(hosts);
            RoutedEventHandler apply=(s,e)=>{deviceAlerts=input.IsChecked==true; timing=hosts.IsChecked==true; SaveOptions(); ConfigureAlerts(); Progress();};
            input.Click+=apply; hosts.Click+=apply;
            Card(parent,"Connection checks","Ask each time waits for Scan now. Skip or close leaves the drive idle until reconnection. Always runs quick checks after detection. Manual only never starts an insertion check. Drives already attached at startup remain idle.\n\nHide in system tray keeps monitoring active. Close exits. Run as administrator for raw reads, disk edits and cloning. Scans never remove files or attempt repairs.");
        }
    }
}
