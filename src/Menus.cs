using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Media;
using System.Reflection;
using System.Diagnostics;

namespace Driveglass
{
    sealed partial class Desktop
    {
        MenuItem Group(string name,string icon)
        {
            var menu=Get<Menu>("Commands");
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(6,7,6,7)};
            row.Children.Add(new TextBlock{Text=icon,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=16,VerticalAlignment=VerticalAlignment.Center,Foreground=Color("#006C61")});
            row.Children.Add(new AccessText{Text=name,Margin=new Thickness(7,0,5,0),FontWeight=FontWeights.SemiBold});
            row.Children.Add(new TextBlock{Text="\uE70D",FontFamily=new FontFamily("Segoe MDL2 Assets"),VerticalAlignment=VerticalAlignment.Center,FontSize=10});
            var item=new MenuItem{Header=row};
            AutomationProperties.SetName(item,name.Replace("_","")); menu.Items.Add(item); return item;
        }
        void Command(MenuItem menu,string label,Action action,string keys="")
        {
            var item=new MenuItem{Header=label,InputGestureText=keys,Padding=new Thickness(8,6,12,6)};
            item.Click+=(s,e)=>Guard(action); menu.Items.Add(item);
        }
        void Page(int index) { var tabs=Get<TabControl>("Tabs"); tabs.SelectedIndex=index; ((TabItem)tabs.Items[index]).Focus(); }
        void MenuBar()
        {
            var disk=Group("_Disks","\uEDA2");
            Command(disk,"Drive overview",()=>Page(0));
            Command(disk,"Manage partitions",()=>Page(1));
            Command(disk,"Clone selected disk…",()=>{if(selected!=null) Clone();});
            Command(disk,"Save disk image…",()=>{if(selected!=null) ImageDisk(selected,null);});
            Command(disk,"Refresh disk list",()=>next=DateTime.MinValue,"F5");
            var check=Group("_Check","\uE9D9");
            Command(check,"Virus scan only",()=>StartScan(selected,true,true));
            Command(check,"Quick check",()=>StartScan(selected,true));
            Command(check,"Full check…",()=>{ Get<ComboBox>("Full").SelectedIndex=1; Page(0); Get<Button>("Scan").Focus(); });
            Command(check,"View activity",()=>Page(4));
            var recover=Group("_Recover","\uE777");
            Command(recover,"Recovery workspace",()=>Page(3));
            Command(recover,"Find lost volumes in an image…",()=>{Page(3); Search(false);});
            Command(recover,"Find files in an image…",()=>{Page(3); Search(true);});
            var expert=Group("_Advanced","\uE90F");
            Command(expert,"Diagnostics and storage tools",()=>Page(2));
            Command(expert,"Partition operations",()=>Page(1));
            Command(expert,"Windows Disk Management…",()=>WindowsTool("mmc.exe","diskmgmt.msc"));
            Command(expert,"BitLocker control panel…",()=>WindowsTool("control.exe","/name Microsoft.BitLockerDriveEncryption"));
            Command(expert,"Windows Recovery Drive…",()=>WindowsTool("RecoveryDrive.exe",""));
            var settings=Group("_Settings","\uE713");
            Command(settings,"Scan on connection",()=>Get<Button>("Switch").Focus());
            Command(settings,"Choose connection behavior",()=>{var m=Get<ComboBox>("Mode"); m.Focus(); m.IsDropDownOpen=true;});
            Command(settings,"Choose virus scanner",()=>Page(5));
            Command(settings,"Hide in system tray",()=>Get<Button>("Tray").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)));
            var help=Group("_Help","\uE897");
            Command(help,"Getting started",Intro,"F1");
            Command(help,"Readme",()=>ReadGuide("README.md"));
            Command(help,"Features and limitations",()=>ReadGuide("COVERAGE.md"));
            Command(help,"ClamAV updates and setup",()=>Page(5));
            Command(help,"Patch notes",()=>ReadGuide("CHANGELOG.md"));
            Command(help,"About and app updates",()=>MessageBox.Show(Window,"Ulti-Tool "+Release.Version+"\nBuild "+Assembly.GetExecutingAssembly().GetName().Name+"\n\nThis local project has no online app update service. Rebuild from updated source using build.ps1 -Test -Publish. ClamAV signature updates are separate under Setup.","App updates"));
            Window.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.F5) { next=DateTime.MinValue; e.Handled=true; }
                if(e.Key==Key.F1) { Intro(); e.Handled=true; }
            };
            AutomationProperties.SetName(Get<ComboBox>("Mode"),"When a drive connects");
            AutomationProperties.SetName(Get<ComboBox>("Full"),"Manual sector coverage");
            AutomationProperties.SetName(Get<TextBox>("Log"),"Activity this session");
        }
        void Intro()
        {
            StackPanel panel; var w=Dialog("Welcome to Ulti-Tool",out panel);
            panel.Children.Add(Label("1   Choose a disk",16,true));
            panel.Children.Add(Label("Match the number, drive letters and size in the sidebar. Use Partitions to see the hardware ID, volumes and available actions."));
            panel.Children.Add(Label("2   Choose when to scan",16,true));
            panel.Children.Add(Label("Ask each time waits for your choice. Skip keeps this connection idle. Off stops new prompts and automatic checks. Scan now still works."));
            panel.Children.Add(Label("3   Review the evidence",16,true));
            panel.Children.Add(Label("Quick samples sectors. Full reads the entire disk. Run as administrator for physical reads. Missing evidence and warnings appear separately in Overview and Activity."));
            panel.Children.Add(Label("4   Protect your data",16,true));
            panel.Children.Add(Label("Image a disk before editing it. Use Recovery on a copy. Never write recovery results back to the source disk. Press Alt for menus, F5 to refresh and F1 for this guide."));
            AddActions(panel,Button("Got it",()=>w.Close(),true)); w.ShowDialog();
        }
        void ReadGuide(string name)
        {
            StackPanel panel; var w=Dialog(name,out panel); w.Width=Math.Min(820,SystemParameters.WorkArea.Width-40);
            using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name))) {
                panel.Children.Add(new TextBox{IsReadOnly=true,Text=reader.ReadToEnd(),TextWrapping=TextWrapping.Wrap,Padding=new Thickness(14),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Height=Math.Min(540,SystemParameters.WorkArea.Height-210)});
            }
            AddActions(panel,Button("Close",()=>w.Close())); w.ShowDialog();
        }
        void WindowsTool(string file,string args)
        {
            RequireIdle();
            if(MessageBox.Show(Window,"Open "+file+"? Windows manages its own selections and confirmations. Keep Ulti-Tool jobs stopped while editing disks in another tool.","Windows tools",MessageBoxButton.OKCancel)==MessageBoxResult.OK)
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,file),args){WorkingDirectory=Environment.SystemDirectory,UseShellExecute=true});
        }
    }
}
