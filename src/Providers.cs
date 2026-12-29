using System;
using System.IO;
using System.Net;
using System.Linq;
using System.IO.Compression;
using System.Collections.Generic;
using System.Reflection;
using System.Management;
using System.Threading;
using System.Text;

namespace Driveglass
{
    enum Provider { Portable, Installed, Defender }

    static class Providers
    {
        public static Provider Choice=Provider.Portable;
        public static string Display { get { return Choice==Provider.Defender?"Microsoft Defender":Choice==Provider.Installed?"Installed ClamAV":"Portable ClamAV"; } }
        public const string Digest="90169F5E551010BFBD0208B50D9B2FA8988EF396CCCBD46B0CC8CAE03E22A4A4";
        public const string ReleaseUrl="https://www.clamav.net/downloads/production/clamav-1.5.5.win.x64.zip";
        public static string Download(Job j)
        {
            if(Format.Admin) throw new IOException("Use a standard, non-administrator session for portable setup.");
            if(Directory.Exists(Engine.Personal)) throw new IOException("The private ClamAV directory already exists. Existing files were left alone.");
            Directory.CreateDirectory(Format.Home);
            string work=Path.Combine(Format.Home,"package-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(work);
            string zip=Path.Combine(work,"download.zip");
            try {
                var req=(HttpWebRequest)WebRequest.Create(ReleaseUrl);
                req.Timeout=45000; req.ReadWriteTimeout=45000;
                using(j.Token.Register(req.Abort))
                using(var response=(HttpWebResponse)req.GetResponse())
                using(var input=response.GetResponseStream())
                using(var output=new FileStream(zip,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)) {
                    if(response.ResponseUri.Scheme!="https") throw new IOException("Secure download required.");
                    var buf=new byte[131072]; int n;
                    while((n=input.Read(buf,0,buf.Length))>0) {
                        j.Token.ThrowIfCancellationRequested(); output.Write(buf,0,n);
                        if(output.Length>225800047) throw new IOException("Unexpected package size.");
                        j.Show("Downloading ClamAV   ·   "+Format.Size(output.Length),(int)(output.Length*100/225800047));
                    }
                    output.Position=0;
                    if(!Engine.Verified(output,Digest)) throw new IOException("ClamAV ZIP did not match the official SHA-256. No engine was installed.");
                    output.Position=0;
                    string folder=Path.Combine(work,"verified"); Directory.CreateDirectory(folder);
                    using(var archive=new ZipArchive(output,ZipArchiveMode.Read,true)) {
                        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"COPYING.txt","README.md"};
                        using(var lines=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("engine.sha256"))) {
                            string line;
                            while((line=lines.ReadLine())!=null) {
                                string relative=line.Substring(65);
                                if(!relative.EndsWith(".exe") || relative=="clamscan.exe" || relative=="freshclam.exe") names.Add(relative);
                            }
                        }
                        foreach(var item in archive.Entries) {
                            string path=item.FullName.Replace('/','\\');
                            int k=path.IndexOf('\\'); if(k>=0) path=path.Substring(k+1);
                            if(item.Name=="" || (!names.Contains(path) && !path.StartsWith("COPYING\\"))) continue;
                            if(path.Contains("..") || path.Contains(":") || Path.IsPathRooted(path)) throw new IOException("Invalid package path.");
                            string target=Path.Combine(folder,path); Directory.CreateDirectory(Path.GetDirectoryName(target));
                            using(var dest=File.Open(target,FileMode.CreateNew,FileAccess.Write))
                            using(var source=item.Open()) source.CopyTo(dest);
                            names.Remove(path);
                        }
                        if(names.Count!=0) throw new IOException("Missing runtime components.");
                    }
                    j.Token.ThrowIfCancellationRequested(); Directory.Move(folder,Engine.Personal);
                }
                return "ClamAV verified. Use Update signatures before scanning.";
            } finally {
                if(File.Exists(zip)) File.Delete(zip);
                if(!Directory.EnumerateFileSystemEntries(work).Any()) Directory.Delete(work);
            }
        }
        public static string DefenderPath { get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Windows Defender\MpCmdRun.exe");} }
        public static string DefenderArguments(string root)
        {
            if(root.Length!=3 || root[0]<'A' || root[0]>'Z' || root.Substring(1)!=@":\") throw new IOException("Invalid volume root.");
            return "-Scan -ScanType 3 -DisableRemediation -File "+root;
        }
        public static Finding Defender(Job j)
        {
            if(!File.Exists(DefenderPath)) return new Finding(Grade.Limited,"Defender unavailable","Microsoft Defender command line was not found in Program Files.");
            if(!Format.Admin) return new Finding(Grade.Limited,"Defender requires administrator","Relaunch as administrator or choose ClamAV.");
            string stamp="";
            using(var query=new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender","SELECT AntivirusEnabled,AntivirusSignatureAge,AntivirusSignatureVersion FROM MSFT_MpComputerStatus"))
            using(var rows=query.Get()) foreach(ManagementObject row in rows) {
                if(Convert.ToBoolean(row["AntivirusEnabled"]) && row["AntivirusSignatureAge"]!=null && Convert.ToUInt32(row["AntivirusSignatureAge"])<=7)
                    stamp=Convert.ToString(row["AntivirusSignatureVersion"]);
            }
            if(stamp=="") return new Finding(Grade.Limited,"Defender unavailable","Check Defender protection and intelligence freshness in Windows Security.");
            j.Log("Defender signatures "+stamp);
            int count=0;
            foreach(var part in j.Source.Parts.Where(p=>p.Letter!="")) {
                Device.CheckVolume(j.Source,part); j.Show("Defender custom scan   ·   "+part.Title);
                int code=Runner.Run(DefenderPath,DefenderArguments(part.Root),j.Token,s=>j.Log(Format.Safe(s)));
                if(code!=0) return new Finding(Grade.Warning,"Defender alert or error","Exit "+code+". Review command output in Activity. Scanning may be incomplete.");
                count++;
            }
            return new Finding(Grade.Limited,count==0?"No accessible volumes":"Defender command completed",count+" volumes. Review Activity. Exit status alone does not confirm coverage or absence of threats.");
        }
    }
}
