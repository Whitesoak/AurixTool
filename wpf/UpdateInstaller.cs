using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace AurixDesktop
{
    internal sealed partial class GitHubUpdate
    {
        static readonly string Folder=AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Target=Path.Combine(Folder,"AurixTool.exe");

        internal static void StartHelper(GitHubUpdate release)
        {
            if(!String.Equals(Assembly.GetExecutingAssembly().Location,Target,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Run AurixTool.exe to update.");
            string helper=Path.Combine(Folder,"AurixUpdate-"+Guid.NewGuid().ToString("N")+".exe");
            File.Copy(Target,helper);
            try
            {
                Process.Start(new ProcessStartInfo(helper,"--apply-update "+Process.GetCurrentProcess().Id+" "+release.tag_name+" "+release.Hash)
                    {WorkingDirectory=Folder,UseShellExecute=false});
            }
            catch{File.Delete(helper);throw;}
        }

        internal static void RunHelper(Application app,string[] args)
        {
            int pid;
            if(args.Length!=4||!Int32.TryParse(args[1],out pid))return;
            var window=new Window{Title="Aurix Workbench",Width=360,Height=145,Background=WpfUi.Window,
                ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterScreen};
            WpfUi.DarkTitlebar(window);
            var panel=new StackPanel{Margin=new Thickness(22)};
            panel.Children.Add(WpfUi.Text("Updating Aurix Workbench…",16,true));
            panel.Children.Add(new ProgressBar{Height=5,IsIndeterminate=true,Foreground=WpfUi.Blue,Margin=new Thickness(0,18,0,0)});
            window.Content=panel;
            bool done=false;
            window.Closing+=(s,e)=>e.Cancel=!done;
            window.Loaded+=async(s,e)=>{
                try
                {
                    await Task.Run(()=>Apply(pid,args[2],args[3]));
                }
                catch(Exception ex)
                {
                    MessageBox.Show(window,ex.Message,"Update failed",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
                finally{done=true;window.Close();}
            };
            app.Run(window);
        }

        static void Apply(int pid,string tag,string expected)
        {
            Process parent=null;
            try{parent=Process.GetProcessById(pid);}catch(ArgumentException){}
            using(parent)
                if(parent!=null&&!parent.WaitForExit(30000))throw new IOException("Aurix Workbench is still running.");
            string stage=Assembly.GetExecutingAssembly().Location+".new";
            string backup=stage+".bak";
            try
            {
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                var release=Latest();
                if(release==null||release.tag_name!=tag||release.Hash!=expected)
                    throw new InvalidDataException("Release changed. Please check again.");
                var request=(HttpWebRequest)WebRequest.Create(release.Download);
                request.UserAgent="AurixTool/"+Paths.ReleaseVersion;
                request.Timeout=30000;
                request.ReadWriteTimeout=30000;
                using(var response=request.GetResponse())
                using(var stream=response.GetResponseStream())
                using(var zip=new MemoryStream())
                {
                    var buffer=new byte[65536];
                    int count;
                    while((count=stream.Read(buffer,0,buffer.Length))>0)
                    {
                        if(zip.Length+count>16777216)throw new InvalidDataException("Package too large.");
                        zip.Write(buffer,0,count);
                    }
                    Extract(zip,expected,tag,stage);
                }
                if(AssemblyName.GetAssemblyName(Target).Version>=AssemblyName.GetAssemblyName(stage).Version)
                    throw new IOException("Installed version has changed.");
                File.Replace(stage,Target,backup);
                try{Restart();}
                catch{File.Replace(backup,Target,null);throw;}
                try{File.Delete(backup);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            catch
            {
                if(File.Exists(Target))Restart();
                throw;
            }
            finally{if(File.Exists(stage))File.Delete(stage);}
        }

        static void Restart()
        {
            var helper=Path.GetFileName(Assembly.GetExecutingAssembly().Location);
            Process.Start(new ProcessStartInfo(Target,"--updated "+helper){WorkingDirectory=Folder,UseShellExecute=false});
        }

        internal static void Cleanup(string[] args)
        {
            if(args.Length!=2||args[0]!="--updated"||
               !System.Text.RegularExpressions.Regex.IsMatch(args[1],@"\AAurixUpdate-[a-f0-9]{32}\.exe\z"))return;
            Task.Run(async()=>{
                for(int i=0;i<60;i++)
                {
                    await Task.Delay(1000);
                    try{File.Delete(Path.Combine(Folder,args[1]));return;}
                    catch(IOException){}catch(UnauthorizedAccessException){}
                }
            });
        }

        internal static void Extract(MemoryStream zip,string expected,string tag,string stage)
        {
            zip.Position=0;
            using(var sha=SHA256.Create())
                if(!String.Equals(BitConverter.ToString(sha.ComputeHash(zip)).Replace("-",""),expected,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Download checksum mismatch.");
            zip.Position=0;
            using(var archive=new ZipArchive(zip,ZipArchiveMode.Read))
            {
                var entry=archive.GetEntry("AurixTool.exe");
                if(entry==null||entry.Length>33554432)throw new InvalidDataException("Invalid package.");
                using(var input=entry.Open())
                using(var output=new FileStream(stage,FileMode.CreateNew,FileAccess.Write))
                    input.CopyTo(output);
            }
            var name=AssemblyName.GetAssemblyName(stage);
            if(name.Name!="AurixTool"||"v"+name.Version.ToString(3)!=tag)
                throw new InvalidDataException("Wrong application version.");
        }
    }
}
