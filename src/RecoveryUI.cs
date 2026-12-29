using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Driveglass
{
    sealed partial class Desktop
    {
        Job recoveryJob,exportJob;
        void RecoveryPage()
        {
            var parent=Panel("Recovery"); parent.Children.Clear();
            var panel=Card(parent,"Recovery workspace","Choose a raw disk or partition image. Create one under Tools or Partitions. Quick finds deleted FAT entries. Deep searches contiguous JPEG, PNG and PDF data. Results may include existing files or fragments.");
            AddActions(panel,Button("Quick FAT",()=>OpenImage("Quick")),Button("Deep search",()=>Search(true),true),Button("Find volumes",()=>Search(false)),Button("Load results",()=>OpenImage("Load")));
        }
        void Search(bool files) { OpenImage(files?"Deep":"Volumes"); }
        static TextBox Filter(WrapPanel parent,string name,int width)
        {
            var panel=new StackPanel{Margin=new Thickness(0,0,10,6)};
            panel.Children.Add(Label(name,12,true));
            var box=new TextBox{Padding=new Thickness(4),Width=width}; AutomationProperties.SetName(box,name);
            panel.Children.Add(box); parent.Children.Add(panel); return box;
        }
        void OpenImage(string mode)
        {
            RequireIdle();
            var dialog=new OpenFileDialog{Title="Choose the source image",Filter="Disk images|*.img;*.dd;*.raw;*.bin|All files|*.*"};
            if(dialog.ShowDialog(Window)!=true) return;
            string file=dialog.FileName, resultsFile="";
            if(mode=="Load") {
                var load=new OpenFileDialog{Title="Choose results for this image",Filter="Ulti-Tool results|*.dgr"};
                if(load.ShowDialog(Window)!=true) return;
                resultsFile=load.FileName;
            }
            RequireIdle(); RecoveryPage();
            var panel=Card(Panel("Recovery"),mode+"   ·   "+Path.GetFileName(file),"Choose a result below. Unknown dates are excluded when a date filter is set.");
            var filters=new WrapPanel(); panel.Children.Add(filters);
            var keyword=Filter(filters,"Name or type",150); var min=Filter(filters,"Min bytes",105); var max=Filter(filters,"Max bytes",105);
            var after=new DatePicker{Width=142,Margin=new Thickness(0,20,0,5),ToolTip="Modified on or after"}; AutomationProperties.SetName(after,"Modified on or after");
            filters.Children.Add(after);
            var rows=new ObservableCollection<Candidate>();
            var view=System.Windows.Data.CollectionViewSource.GetDefaultView(rows);
            var count=Label("Searching…",13,true); panel.Children.Add(count);
            var list=new ListBox{Height=165,ItemsSource=view,SelectionMode=SelectionMode.Extended}; panel.Children.Add(list);
            AutomationProperties.SetName(list,"Recovery candidates");
            Action refresh=()=>{
                long lo=0,hi=Int64.MaxValue;
                if((min.Text!="" && !Int64.TryParse(min.Text,out lo)) || (max.Text!="" && !Int64.TryParse(max.Text,out hi)) || lo<0 || hi<lo) { count.Text="Check the byte range."; return; }
                string q=keyword.Text.Trim(); var date=after.SelectedDate;
                view.Filter=o=>{ var c=(Candidate)o; return c.Size>=lo && c.Size<=hi && (c.Type+" "+c.Name).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0 &&
                    (!date.HasValue || (c.Modified.HasValue && c.Modified.Value>=date.Value)); };
                count.Text=list.Items.Count+" shown of "+rows.Count;
            };
            keyword.TextChanged+=(s,e)=>refresh(); min.TextChanged+=(s,e)=>refresh(); max.TextChanged+=(s,e)=>refresh(); after.SelectedDateChanged+=(s,e)=>refresh();
            string fingerprint="";
            Func<ImageReader> open=()=>{
                var r=new ImageReader(file);
                try {
                    string key=RecoveryData.Fingerprint(r,File.GetLastWriteTimeUtc(file));
                    if(fingerprint!="" && key!=fingerprint) throw new IOException("Image metadata or sampled content changed.");
                    fingerprint=key; return r;
                } catch { r.Dispose(); throw; }
            };
            AddActions(panel,Button("Preview",()=>{
                var c=list.SelectedItem as Candidate; if(c==null) return;
                using(var src=open()) PreviewItem(src,c);
            }),Button("Export selected",()=>{
                var items=list.SelectedItems.Cast<Candidate>().ToArray();
                if(items.Length==0 || exportJob!=null) return;
                if(active!=null && active!=recoveryJob) throw new IOException("Wait for the other disk job.");
                using(var folder=new System.Windows.Forms.FolderBrowserDialog{Description="Choose a different disk from the damaged original"}) {
                    if(folder.ShowDialog()!=System.Windows.Forms.DialogResult.OK) return;
                    string dest=folder.SelectedPath;
                    if(!Confirm("Export recovered data",items.Length+" items from "+file+"\n\nCreate new .bin files in "+dest+"? Choose a different disk from the damaged original. Inspect recovered content before opening it.","EXPORT")) return;
                    if(active==null || active==recoveryJob) ExportItems(open,file,items,dest,count);
                }
            },true),Button("Save results",()=>{
                if(fingerprint=="") return;
                var save=new SaveFileDialog{Filter="Ulti-Tool results|*.dgr",FileName="Recovery.dgr"};
                if(save.ShowDialog(Window)!=true || !Confirm("Save recovery index","Save the current "+rows.Count+" results, names and byte ranges to "+save.FileName+"? The original image will still be needed.","SAVE")) return;
                RecoveryData.Save(save.FileName,fingerprint,rows); Log("Saved current recovery results.");
            }),Button("Stop export",()=>{ if(exportJob!=null) exportJob.Cancel("Export stopped"); }));
            panel.Children.Add(Label("Use Ctrl or Shift to select several items. Files are exported as raw .bin data. No changes are made to the image.",13));
            recoveryJob=new Job{Name=mode+" recovery"};
            Start(recoveryJob,j=>{
                using(var r=open()) {
                    var batch=new List<Candidate>(); int total=0;
                    Action send=()=>{
                        var pendingRows=batch.ToArray(); batch.Clear();
                        Window.Dispatcher.Invoke(new Action(()=>{ foreach(var item in pendingRows) rows.Add(item); count.Text=list.Items.Count+" shown of "+rows.Count; }));
                    };
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    Action<Candidate> add=c=>{ batch.Add(c); total++; if(total==1 || batch.Count>=128 || watch.ElapsedMilliseconds>250) { send(); watch.Restart(); } };
                    try {
                        if(mode=="Quick") RecoveryData.Fat(j,r,r.Length,add);
                        else if(mode=="Load") RecoveryData.Load(resultsFile,fingerprint,r.Length,j,add);
                        else Recovery.Search(j,r,r.Length,mode=="Deep",add);
                    } finally { send(); }
                    return total+" candidates. Review before exporting.";
                }
            },refresh);
        }
        async void ExportItems(Func<ImageReader> open,string file,Candidate[] items,string folder,TextBlock label)
        {
            var job=new Job{Name="Recovery export",Log=Log}; exportJob=job;
            try {
                string prefix="Recovered-"+Guid.NewGuid().ToString("N").Substring(0,8)+"-";
                await Task.Run(()=>{
                    Safety.OutputFolder(folder,null,file);
                    using(var r=open()) for(int i=0;i<items.Length;i++) {
                        var item=items[i];
                        string dest=Path.Combine(folder,prefix+i+"-"+item.At+".bin");
                        Log(Copying.Export(job,r,item.At,item.Size,dest));
                    }
                });
                last="Exported "+items.Length+" items to "+folder;
            } catch(Exception e) { last="Export incomplete. "+Format.Error(e); }
            finally { exportJob=null; job.Stop.Dispose(); }
            Log(last); label.Text=last; Dispatch();
        }
        void PreviewItem(ImageReader r,Candidate c)
        {
            StackPanel body; var w=Dialog("Candidate preview",out body);
            body.Children.Add(Label(c.ToString()));
            bool photo=(c.Type=="JPEG" || c.Type=="PNG") && c.Size<=16L*Format.MiB && !Format.Admin;
            var bytes=new byte[(int)Math.Min(c.Size,photo?16L*Format.MiB:4096)];
            r.Read(c.At,bytes,bytes.Length);
            if(photo) {
                try {
                    var bitmap=new BitmapImage();
                    using(var stream=new MemoryStream(bytes)) {
                        bitmap.BeginInit(); bitmap.CacheOption=BitmapCacheOption.OnLoad; bitmap.DecodePixelWidth=430; bitmap.StreamSource=stream; bitmap.EndInit(); bitmap.Freeze();
                    }
                    body.Children.Add(new Image{Source=bitmap,MaxHeight=320});
                } catch(Exception) { body.Children.Add(Label("Could not decode this candidate.")); }
            }
            body.Children.Add(Label("Header bytes and text excerpt. Photo decoding is limited to standard mode and images up to 16 MiB.",13));
            body.Children.Add(new TextBox{IsReadOnly=true,Height=120,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Text=BitConverter.ToString(bytes,0,Math.Min(bytes.Length,32))+"\n"+Format.Safe(Encoding.ASCII.GetString(bytes,0,Math.Min(4096,bytes.Length)))});
            AddActions(body,Button("Close",()=>w.Close())); w.ShowDialog();
        }
    }
}
