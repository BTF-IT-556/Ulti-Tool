using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Driveglass
{
    enum Edit { Initialize, Create, Clear, Delete, Label, Letter, Unmount, Active, Format, Resize, Split, Extend }

    sealed class Change
    {
        public Disk Disk;
        public Part Part;
        public Edit Action;
        public string Value="";
        public bool Full;
        public int Cluster;
        public long Amount;
        public void Validate()
        {
            Safety.Identified(Disk,true);
            if(Disk.Fault) throw new IOException("Windows reports a hardware fault. Edits are blocked.");
            if(Part!=null && (!Disk.Parts.Contains(Part) || !Part.Data || Part.Protected || Part.Number<=0)) throw new IOException("Protected or unidentified partition.");
            if((Action==Edit.Initialize || Action==Edit.Create || Action==Edit.Clear)!=(Part==null)) throw new IOException("Invalid target.");
            if(Action==Edit.Clear && Disk.Parts.Any(p=>p.Protected || !p.Data)) throw new IOException("Cannot clear protected or unknown partitions.");
            if(Action==Edit.Initialize && (Disk.Style!="RAW" || Disk.Expected!=0 || (Value!="GPT" && Value!="MBR"))) throw new IOException("Choose GPT or MBR on an uninitialized disk.");
            if(Action==Edit.Active && (Disk.Style!="MBR" || (Value!="Active" && Value!="Inactive"))) throw new IOException("Requires an MBR data partition.");
            if(Action==Edit.Create && (Disk.Style=="RAW" || Amount>Disk.Largest)) throw new IOException("Initialize the disk first and check the free extent.");
            if(Action==Edit.Letter && !Regex.IsMatch(Value,@"\A[D-Z]\z")) throw new IOException("Enter an unused letter from D to Z.");
            if(Action==Edit.Label && !Regex.IsMatch(Value,@"\A[\p{L}\p{N} _-]{1,32}\z")) throw new IOException("Use 1–32 letters, numbers, spaces, hyphens or underscores.");
            if(Action==Edit.Unmount && Part.Letter=="") throw new IOException("No letter to remove.");
            if(Action==Edit.Format && (!new[]{"NTFS","exFAT","FAT32"}.Contains(Value) || !new[]{0,4096,8192,16384,32768,65536,131072,262144,524288,1048576,2097152}.Contains(Cluster))) throw new IOException("Invalid format options.");
            if(Action==Edit.Resize || Action==Edit.Create || Action==Edit.Split) {
                if(Amount<16L*Driveglass.Format.MiB || Amount>Disk.Size || Amount%Driveglass.Format.MiB!=0) throw new IOException("Use a whole MiB size of at least 16 within the disk capacity.");
                if(Action==Edit.Split && Part.Size-Amount<16L*Driveglass.Format.MiB) throw new IOException("Leave at least 16 MiB after the split.");
            }
        }
        static string Literal(string s) { return "[Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('"+Convert.ToBase64String(Encoding.Unicode.GetBytes(s))+"'))"; }
        public string Script()
        {
            Validate();
            var p=Part??new Part();
            string header="$number="+Disk.Number+"\n$path="+Literal(Disk.Path)+"\n$uid="+Literal(Disk.Uid)+"\n$bytes="+Disk.Size+
                "\n$style="+Literal(Disk.Style)+"\n$parts="+Disk.Expected+"\n$part="+p.Number+"\n$offset="+p.Offset+"\n$length="+p.Size+
                "\n$letter="+Literal(p.Letter)+"\n$volume="+Literal(p.Volume)+"\n$action="+Literal(Action.ToString())+"\n$value="+Literal(Value)+
                "\n$amount="+Amount+"\n$cluster="+Cluster+"\n$full=$"+Full+"\n";
            using(var sr=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Storage.ps1"))) return header+sr.ReadToEnd();
        }
        public string Apply(Job j)
        {
            var list=Inventory.Read(true); var d=Inventory.Match(list,Disk);
            Safety.Unique(list,d); Safety.Identified(d,true);
            if(d.Fault || d.Boot || d.Parts.Any(p=>p.Root!="" && (AppDomain.CurrentDomain.BaseDirectory.StartsWith(p.Root,StringComparison.OrdinalIgnoreCase) ||
                Driveglass.Format.Home.StartsWith(p.Root,StringComparison.OrdinalIgnoreCase)))) throw new IOException("Cannot change this disk.");
            if(Part!=null && Part.Letter!="") Device.CheckVolume(d,Part);
            string exe=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            var cmd=Convert.ToBase64String(Encoding.Unicode.GetBytes(Script()));
            j.Show("Applying approved change. Keep the disk connected.");
            int code=Runner.Run(exe,"-NoProfile -NonInteractive -EncodedCommand "+cmd,j.Token,s=>j.Log(Driveglass.Format.Safe(s)),true);
            if(code!=0) throw new IOException("Windows Storage returned "+code+". Check Activity and refresh. Some changes may have been applied.");
            return "Windows completed the request. Check the refreshed partition map.";
        }
    }

    sealed partial class Desktop
    {
        static ComboBox Choices(params string[] choices)
        {
            return new ComboBox{ItemsSource=choices,SelectedIndex=0,Padding=new Thickness(6),Margin=new Thickness(0,3,0,10)};
        }
        void EditDisk(Disk d,Part p,Edit action)
        {
            RequireIdle(); Safety.Identified(d,true);
            if(!Format.Admin) throw new IOException("Close and run as administrator for disk changes.");
            var op=new Change{Disk=d,Part=p,Action=action};
            string impact="";
            bool size=action==Edit.Resize || action==Edit.Split || action==Edit.Create;
            bool text=action==Edit.Label || action==Edit.Letter;
            bool fmt=action==Edit.Format;
            var options=fmt?Choices("NTFS","exFAT","FAT32"):action==Edit.Active?Choices("Inactive","Active"):Choices("GPT","MBR");
            var units=Choices("Windows default","4096","8192","16384","32768","65536","131072","262144","524288","1048576","2097152");
            var full=new CheckBox{Content="Full format (overwrites volume data)",Margin=new Thickness(0,6,0,6)};
            var entry=new TextBox{Padding=new Thickness(8)};
            if(size || text || fmt || action==Edit.Initialize || action==Edit.Active) {
                StackPanel body; var w=Dialog(action.ToString(),out body); body.Children.Add(Label(d.Identity));
                if(p!=null) body.Children.Add(Label(p.Info,15,true));
                if(size || text) {
                    body.Children.Add(Label(size?(action==Edit.Split?"Size to keep on the original partition in MiB":"New size in MiB"):(action==Edit.Letter?"New letter (D–Z)":"New volume label")));
                    body.Children.Add(entry);
                } else {
                    body.Children.Add(options);
                    if(fmt) { body.Children.Add(Label("Allocation unit size in bytes")); body.Children.Add(units); body.Children.Add(full); }
                }
                AddActions(body,Button("Cancel",()=>w.Close()),Button("Review",()=>w.DialogResult=true,true));
                if(w.ShowDialog()!=true) return;
                if(size) {
                    long n; if(!Int64.TryParse(entry.Text,out n) || n<1 || n>Int64.MaxValue/Format.MiB) throw new IOException("Enter a positive size in MiB.");
                    op.Amount=n*Format.MiB;
                } else op.Value=text?entry.Text.Trim():(string)options.SelectedItem;
                if(action==Edit.Letter) op.Value=op.Value.ToUpperInvariant();
                if(fmt) { op.Cluster=units.SelectedIndex==0?0:Int32.Parse((string)units.SelectedItem); op.Full=full.IsChecked==true; }
            }
            op.Validate();
            switch(action) {
                case Edit.Clear: impact="Deletes ALL partitions on this disk and leaves it uninitialized. Data will be lost. This is not a secure erase."; break;
                case Edit.Format: impact="Erases the partition with a "+(op.Full?"full":"quick")+" "+op.Value+" format. Allocation unit: "+units.SelectedItem+"."; break;
                case Edit.Delete: impact="Deletes the selected partition and its contents."; break;
                case Edit.Create: impact="Creates an unformatted partition of "+Format.Size(op.Amount)+" with 1 MiB alignment and requests a letter."; break;
                case Edit.Split: impact="Shrinks to "+Format.Size(op.Amount)+" and creates an unformatted partition in the released space. If creation fails, the shrink remains."; break;
                case Edit.Resize: impact="Resizes the partition and file system to "+Format.Size(op.Amount)+"."; break;
                case Edit.Extend: impact="Extends the selected partition to the maximum size allowed by Windows."; break;
                case Edit.Initialize: impact="Writes a new "+op.Value+" partition table. Existing or recoverable data can be lost."; break;
                case Edit.Unmount: impact="Removes this drive letter. Programs using this path may stop working."; break;
                case Edit.Active: impact="Sets MBR boot flag to "+op.Value+". The disk might no longer boot."; break;
                default: impact="Change "+action.ToString().ToLowerInvariant()+" to "+op.Value+"."; break;
            }
            string target="DISK "+d.Number+(p==null?"":" PART "+p.Number);
            if(!Confirm(action+"   ·   "+target,d.Identity+"\n"+(p==null?String.Join("\n",d.Parts.Select(x=>x.Info)):p.Info+"   ·   Offset "+p.Offset)+"\n\n"+impact+"\n\nBack up first. This operation has no undo and cannot be interrupted.",action.ToString().ToUpperInvariant()+" "+target)) return;
            RequireIdle();
            Start(new Job{Source=d,Name=action+" "+target,Exclusive=true},op.Apply);
        }

        partial void DiskActions(StackPanel panel,Disk d)
        {
            if(!d.Trusted || !d.Eligible || d.ReadOnly) { panel.Children.Add(Label("Editing is limited to identified, writable external data disks.")); return; }
            if(d.Style=="RAW") AddActions(panel,Button("Initialize GPT / MBR",()=>EditDisk(d,null,Edit.Initialize)));
            else AddActions(panel,Button("Create partition",()=>EditDisk(d,null,Edit.Create)),Button("Delete all partitions",()=>EditDisk(d,null,Edit.Clear)));
        }
        partial void VolumeActions(StackPanel panel,Disk d,Part p)
        {
            if(p.Letter!="") {
                AddActions(panel,Button("Explore",()=>{ RequireIdle(); Device.CheckVolume(d,p); Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),p.Root); }),
                    Button("Check file system",()=>ReadTool(d,p,"chkdsk.exe",p.Letter+":","CHKDSK")),
                    Button("BitLocker status",()=>ReadTool(d,p,"manage-bde.exe","-status "+p.Letter+":","BitLocker")));
            }
            if(!d.Trusted || !d.Eligible || d.ReadOnly || p.Protected || !p.Data) return;
            var buttons=new List<Button>();
            foreach(var edit in new[]{Edit.Label, Edit.Letter, Edit.Unmount, Edit.Resize, Edit.Extend, Edit.Split, Edit.Active, Edit.Format, Edit.Delete}) {
                if(edit==Edit.Active && d.Style!="MBR" || edit==Edit.Unmount && p.Letter=="") continue;
                buttons.Add(Button(edit==Edit.Active?"MBR active flag":edit==Edit.Unmount?"Remove letter":edit==Edit.Format?"Format / clusters":edit.ToString(),()=>EditDisk(d,p,edit)));
            }
            AddActions(panel,buttons.ToArray());
        }
        void ReadTool(Disk d,Part p,string tool,string args,string name)
        {
            RequireIdle();
            Start(new Job{Source=d,Name=name},j=>{
                if(p!=null) Device.CheckVolume(d,p);
                j.Show("Running "+name);
                int code=Runner.Run(Path.Combine(Environment.SystemDirectory,tool),args,j.Token,s=>j.Log(Format.Safe(s)));
                if(code!=0) throw new IOException(name+" returned "+code+". Review Activity for details.");
                return name+" finished. See Activity.";
            });
        }
    }
}
