using System;
using System.IO;
using System.Diagnostics;
using System.Windows.Forms;
using System.Security.Cryptography;
using System.Reflection;

static class Launcher
{
    [STAThread] static int Main(string[] args)
    {
        try {
            string[] spec;
            using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("release.txt"))) spec=r.ReadToEnd().Trim().Split('|');
            string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"build");
            var path=Path.Combine(dir,"internal",spec[0]);
            using(var f=File.OpenRead(path))
            using(var hash=SHA256.Create()) {
                if(BitConverter.ToString(hash.ComputeHash(f)).Replace("-","")!=spec[1]) throw new IOException("The application failed its integrity check.");
                bool test=args.Length==1 && args[0]=="--smoke-test";
                bool fixture=args.Length==1 && args[0]=="--offline-test";
                bool demo=args.Length==1 && args[0]=="--demo";
                using(var p=Process.Start(new ProcessStartInfo(path,test?"--smoke-test":fixture?"--offline-test":demo?"--demo":""){WorkingDirectory=dir,UseShellExecute=false})) {
                    if(test || fixture) { p.WaitForExit(); return p.ExitCode; }
                }
            }
            return 0;
        } catch(Exception e) {
            if(args.Length==0) MessageBox.Show(e.Message+"\nKeep the build folder beside Ulti-Tool.exe.","Ulti-Tool");
            return 1;
        }
    }
}
