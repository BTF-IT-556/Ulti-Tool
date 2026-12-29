using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace Driveglass
{
    // No PATH lookup. For an elevated scan, execute only verified bytes from a fresh,
    // protected directory, never an executable in the user's writable project folder.
    sealed class Engine : IDisposable
    {
        static readonly string Base=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory).Name=="internal"?Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')).FullName:AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Kit=Path.Combine(Base,"engine","clamav-1.5.5.win.x64");
        public static readonly string Personal=Path.Combine(Format.Home,"clamav-1.5.5.win.x64");
        public static string Portable { get { return File.Exists(Path.Combine(Kit,"clamscan.exe"))?Kit:Personal; } }
        public static readonly string BundledDb=Path.Combine(Base,"signatures");
        public static bool OfflineKit { get { return File.Exists(Path.Combine(Base,"offline.flag")); } }
        public static bool Bundled { get { return Providers.Choice!=Provider.Installed && File.Exists(Path.Combine(Portable,"clamscan.exe")); } }
        public string PathToExe;
        string staging;
        readonly List<FileStream> held=new List<FileStream>();
        readonly List<string> copies=new List<string>();
        public static bool Verified(Stream file,string expected)
        {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")==expected;
        }
        public Engine(string name,Job j)
        {
            if(name!="clamscan.exe" && name!="freshclam.exe") throw new ArgumentException();
            PathToExe=Path.Combine(Clam.Folder,name);
            if(Providers.Choice==Provider.Installed) return;
            if(!Bundled) throw new IOException("Portable engine missing. Choose Setup.");
            j.Show("Verifying portable ClamAV 1.5.5");
            try {
                if(Format.Admin) {
                    if(name=="freshclam.exe") throw new IOException("Update portable signatures in a standard, non-administrator session.");
                    var acl=new DirectorySecurity(); acl.SetAccessRuleProtection(true,false);
                    var admins=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);
                    acl.SetOwner(admins);
                    acl.AddAccessRule(new FileSystemAccessRule(admins,FileSystemRights.FullControl,InheritanceFlags.ObjectInherit|InheritanceFlags.ContainerInherit,PropagationFlags.None,AccessControlType.Allow));
                    string folder=Path.Combine(Path.GetTempPath(),"Driveglass-"+Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(folder,acl); staging=folder; Directory.CreateDirectory(Path.Combine(folder,"certs"));
                }
                using(var lines=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("engine.sha256"))) {
                    string line;
                    while((line=lines.ReadLine())!=null) {
                        j.Token.ThrowIfCancellationRequested();
                        string relative=line.Substring(65);
                        if(relative.EndsWith(".exe") && relative!=name) continue;
                        string src=Path.Combine(Portable,relative);
                        FileStream f=File.Open(src,FileMode.Open,FileAccess.Read,FileShare.Read);
                        held.Add(f);
                        if(!Verified(f,line.Substring(0,64))) throw new IOException("ClamAV integrity check failed for "+relative);
                        if(staging!=null) {
                            string target=Path.Combine(staging,relative);
                            using(var w=File.Open(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { copies.Add(target); f.Position=0; f.CopyTo(w); }
                        }
                    }
                }
                PathToExe=Path.Combine(staging??Portable,name);
            } catch { Dispose(); throw; }
        }
        public void Dispose()
        {
            foreach(var f in held) f.Dispose(); held.Clear();
            if(staging!=null) {
                try {
                    foreach(string path in copies) File.Delete(path);
                    Directory.Delete(Path.Combine(staging,"certs")); Directory.Delete(staging);
                } catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
        }
    }
}
