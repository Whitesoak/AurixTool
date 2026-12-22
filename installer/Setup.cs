using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using AurixDesktop;

namespace AurixSetup
{
    internal static class FrameworkPrerequisite
    {
        // Microsoft documents 528040 as the minimum Release value for .NET Framework 4.8.
        internal const int MinimumRelease = 528040;
        internal const string WebInstallerUrl = "https://go.microsoft.com/fwlink/?LinkId=2085155";

        internal static bool MeetsRequirement(int release) { return release >= MinimumRelease; }

        internal static int InstalledRelease()
        {
            using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry32))
            using(var framework=machine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
            {
                object release=framework==null?null:framework.GetValue("Release");
                return release is int?(int)release:0;
            }
        }

        internal static async Task EnsureInstalledAsync(IWin32Window owner,Action<string> status)
        {
            if(MeetsRequirement(InstalledRelease()))return;
            var answer=MessageBox.Show(owner,
                "Aurix Workbench needs .NET Framework 4.8. Setup will download and start Microsoft's official installer. Windows administrator approval is required. Continue?",
                ".NET Framework 4.8 required",MessageBoxButtons.YesNo,MessageBoxIcon.Information);
            if(answer!=DialogResult.Yes)throw new InvalidOperationException(".NET Framework 4.8 installation was declined. Aurix Workbench was not installed.");
            string installer=Path.Combine(Path.GetTempPath(),"AurixWorkbench-net48-"+Guid.NewGuid().ToString("N")+".exe");
            try
            {
                status("Downloading .NET Framework 4.8...");
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using(var client=new WebClient())await client.DownloadFileTaskAsync(new Uri(WebInstallerUrl),installer);
                status("Installing .NET Framework 4.8...");
                int exitCode;
                try
                {
                    using(var process=Process.Start(new ProcessStartInfo(installer){UseShellExecute=true,Verb="runas"}))
                    {
                        if(process==null)throw new InvalidOperationException("The .NET Framework installer could not be started.");
                        await Task.Run(()=>process.WaitForExit());
                        exitCode=process.ExitCode;
                    }
                }
                catch(System.ComponentModel.Win32Exception ex)
                {
                    if(ex.NativeErrorCode==1223)throw new InvalidOperationException("Administrator approval was canceled. .NET Framework 4.8 was not installed.",ex);
                    throw;
                }
                if(exitCode==3010||exitCode==1641)
                    throw new InvalidOperationException(".NET Framework 4.8 installation needs a Windows restart. Restart, then run Aurix Workbench Setup again.");
                if(exitCode!=0)throw new InvalidOperationException(".NET Framework 4.8 installer failed (exit code "+exitCode+").");
                if(!MeetsRequirement(InstalledRelease()))throw new InvalidOperationException(".NET Framework 4.8 was not detected after installation. Restart Windows and run Setup again.");
            }
            finally { try { if(File.Exists(installer))File.Delete(installer); } catch(IOException){} catch(UnauthorizedAccessException){} }
        }
    }

    public static class InstallService
    {
        public static readonly string DefaultTarget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","AurixWorkbench");
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AurixTool";
        public static string NormalizeTarget(string target)
        {
            if(String.IsNullOrWhiteSpace(target)) throw new InvalidOperationException("请选择或输入安装文件夹。");
            string value=Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
            if(!Path.IsPathRooted(value) || value.StartsWith("/",StringComparison.Ordinal) && !value.StartsWith("//",StringComparison.Ordinal)
                || value.StartsWith("\\",StringComparison.Ordinal) && !value.StartsWith("\\\\",StringComparison.Ordinal)
                || value.Length>=2 && value[1]==':' && (value.Length<3 || value[2]!='\\' && value[2]!='/'))
                throw new InvalidOperationException("请输入完整的安装路径，例如 D:\\AurixTool。");
            string root=Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            if(String.Equals(root,Path.GetPathRoot(root).TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请选择磁盘中的文件夹，不要直接安装到磁盘根目录。");
            if(File.Exists(root)) throw new InvalidOperationException("此位置是文件，请选择一个文件夹。");
            return root;
        }
        public static string PreferredTarget()
        {
            string registered=RegisteredTarget();
            if(!String.IsNullOrWhiteSpace(registered))
                try{return NormalizeTarget(registered);}catch(ArgumentException){}catch(InvalidOperationException){}catch(NotSupportedException){}
            return DefaultTarget;
        }
        static string RegisteredTarget()
        {
            using(var key=Registry.CurrentUser.OpenSubKey(UninstallKey))
                return key==null?null:key.GetValue("InstallLocation") as string;
        }
        internal static string ResolveUninstallTarget(string executable,string registered)
        {
            // A copied uninstaller belongs to its own folder, even after a later install elsewhere.
            if(String.Equals(Path.GetFileName(executable),"卸载.exe",StringComparison.OrdinalIgnoreCase))
                return NormalizeTarget(Path.GetDirectoryName(executable));
            if(String.IsNullOrWhiteSpace(registered)) throw new InvalidOperationException("未找到当前用户的安装记录。");
            return NormalizeTarget(registered);
        }
        static bool Within(string path,string folder)
        {
            return String.Equals(path,folder,StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(folder.TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        }
        public static void ExtractPayload(string target)
        {
            string root=Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            Directory.CreateDirectory(root);
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("AurixPayload.zip"))
            {
                if(stream==null) throw new InvalidOperationException("安装文件不完整，请重新生成安装包。");
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Read))
                foreach(var entry in archive.Entries)
                {
                    string path=Path.GetFullPath(Path.Combine(root,entry.FullName));
                    if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("安装包包含无效路径。");
                    if(String.IsNullOrEmpty(entry.Name)) {Directory.CreateDirectory(path);continue;}
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using(var input=entry.Open())using(var output=File.Create(path))input.CopyTo(output);
                }
            }
        }
        public static void Install(string target, bool desktopShortcut)
        {
            // The internal installer carries the complete vendor backend in its payload.
            string root=InstallFiles(target,null,Assembly.GetExecutingAssembly().Location);
            string uninstall=Path.Combine(root,"卸载.exe");
            string app=Path.Combine(root,"AurixTool.exe");
            string startMenu=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Aurix Workbench");
            Directory.CreateDirectory(startMenu);
            Shortcut(Path.Combine(startMenu,"Aurix Workbench.lnk"),app,null);
            Shortcut(Path.Combine(startMenu,"卸载.lnk"),uninstall,"--uninstall");
            if(desktopShortcut) Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Aurix Workbench.lnk"),app,null);
            string oldMenu=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"AURIX 烧录工作台");
            foreach(string oldLink in new[]{Path.Combine(oldMenu,"AURIX 烧录工作台.lnk"),Path.Combine(oldMenu,"卸载.lnk"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"AURIX 烧录工作台.lnk")})
                if(File.Exists(oldLink))File.Delete(oldLink);
            if(Directory.Exists(oldMenu)&&Directory.GetFileSystemEntries(oldMenu).Length==0)Directory.Delete(oldMenu);
            using(var key=Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName","Aurix Workbench"); key.SetValue("DisplayVersion",Paths.ReleaseVersion);
                key.SetValue("Publisher","Aurix Workbench"); key.SetValue("InstallLocation",root);
                key.SetValue("UninstallString",FlashPlan.Quote(uninstall)+" --uninstall");
                key.SetValue("DisplayIcon",app); key.SetValue("NoModify",1,RegistryValueKind.DWord); key.SetValue("NoRepair",1,RegistryValueKind.DWord);
            }
        }
        internal static string InstallFiles(string target,string backend,string setup)
        {
            string root=NormalizeTarget(target);
            string source=File.Exists(backend)?Path.GetDirectoryName(Path.GetFullPath(backend)):null;
            string destination=Path.Combine(root,"backend");
            bool copy=source!=null && !String.Equals(source,destination,StringComparison.OrdinalIgnoreCase);
            if(copy && (Within(destination,source)||Within(source,destination)))
                throw new InvalidOperationException("安装文件夹不能与烧录组件的源文件夹相互包含，请选择其他位置。");
            ExtractPayload(root);
            if(copy) CopyFolder(source,destination);
            if(!File.Exists(Path.Combine(destination,"AURIXFlasher.exe")))
                throw new InvalidOperationException("安装包缺少 AURIXFlasher.exe，无法完成烧录功能安装。");
            string uninstall=Path.Combine(root,"卸载.exe");
            if(!String.Equals(Path.GetFullPath(setup),uninstall,StringComparison.OrdinalIgnoreCase)) File.Copy(setup,uninstall,true);
            return root;
        }
        internal static bool DasAvailable()
        {
            return DasLocator.FindInstalledLibrary()!=null;
        }
        internal static string ResolveDasLibrary(string selected)
        {
            if(String.IsNullOrWhiteSpace(selected))throw new InvalidOperationException("DAS not found. Select the installed DAS folder or mcdxdas.dll.");
            string path=Path.GetFullPath(Environment.ExpandEnvironmentVariables(selected.Trim().Trim('"')));
            if(File.Exists(path)&&Path.GetFileName(path).Equals("mcdxdas.dll",StringComparison.OrdinalIgnoreCase))return path;
            if(Directory.Exists(path))
            {
                string found=DasLocator.FindInstalledLibrary(new[]{path},Environment.Is64BitProcess);
                if(found!=null)return found;
                string direct=Path.Combine(path,"mcdxdas.dll");
                if(File.Exists(direct))return direct;
            }
            throw new InvalidOperationException("DAS path is invalid. Select the installed DAS folder containing clients\\mcdxdas.dll.");
        }
        internal static string ConfigureDas(string selected,string settingsFile)
        {
            string library=ResolveDasLibrary(selected);
            var store=new PreferenceStore(settingsFile);var preferences=store.Load();
            preferences.DasLibrary=library;store.Save(preferences);
            return library;
        }
        static void CopyFolder(string source,string target)
        {
            Directory.CreateDirectory(target);
            foreach(string file in Directory.GetFiles(source)) File.Copy(file,Path.Combine(target,Path.GetFileName(file)),true);
            foreach(string sub in Directory.GetDirectories(source))
            {
                if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)!=0) continue;
                CopyFolder(sub,Path.Combine(target,Path.GetFileName(sub)));
            }
        }
        static void Shortcut(string destination,string target,string arguments)
        {
            Type shellType=Type.GetTypeFromProgID("WScript.Shell");
            object shell=Activator.CreateInstance(shellType);
            object shortcut=null;
            try
            {
                shortcut=shellType.InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{destination});
                var type=shortcut.GetType();
                type.InvokeMember("TargetPath",BindingFlags.SetProperty,null,shortcut,new object[]{target});
                type.InvokeMember("WorkingDirectory",BindingFlags.SetProperty,null,shortcut,new object[]{Path.GetDirectoryName(target)});
                if(arguments!=null) type.InvokeMember("Arguments",BindingFlags.SetProperty,null,shortcut,new object[]{arguments});
                type.InvokeMember("Save",BindingFlags.InvokeMethod,null,shortcut,null);
            }
            finally { if(shortcut!=null)Marshal.FinalReleaseComObject(shortcut);Marshal.FinalReleaseComObject(shell); }
        }
        public static void Uninstall()
        {
            string registered=RegisteredTarget();
            string root=ResolveUninstallTarget(Assembly.GetExecutingAssembly().Location,registered);
            if(!File.Exists(Path.Combine(root,"AurixTool.exe"))) throw new InvalidOperationException("未找到当前用户的安装。");
            string confirmation="Uninstall Aurix Workbench?\r\nSettings and logs will remain.";
            if(MessageBox.Show(confirmation,"卸载",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            foreach(var process in Process.GetProcessesByName("AurixTool"))
            {
                bool ours=false;
                try{ours=process.MainModule.FileName.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);}catch(System.ComponentModel.Win32Exception){}
                process.Dispose();if(ours)throw new InvalidOperationException("Close Aurix Workbench before uninstalling.");
            }
            if(!String.IsNullOrWhiteSpace(registered)&&String.Equals(root,NormalizeTarget(registered),StringComparison.OrdinalIgnoreCase))
            {
                string menu=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Aurix Workbench");
                foreach(string item in new[]{Path.Combine(menu,"Aurix Workbench.lnk"),Path.Combine(menu,"卸载.lnk"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Aurix Workbench.lnk")})
                    if(File.Exists(item))File.Delete(item);
                if(Directory.Exists(menu)&&Directory.GetFileSystemEntries(menu).Length==0)Directory.Delete(menu);
                Registry.CurrentUser.DeleteSubKeyTree(UninstallKey,false);
            }
            // Delete only files installed by this package, keep unrelated user files.
            using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("AurixPayload.zip"))
            using(var zip=new ZipArchive(input,ZipArchiveMode.Read))
            foreach(var entry in zip.Entries)
            {
                string file=Path.GetFullPath(Path.Combine(root,entry.FullName));
                if(file.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&File.Exists(file))File.Delete(file);
            }
            // Keep the uninstaller for recovery; package files, including the backend, are removed.
            MessageBox.Show("已卸载。设置与日志已保留。","卸载完成",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
    }

    sealed class SetupForm : Form
    {
        readonly ModernButton install=Theme.Button("开始安装",true);
        readonly ModernButton browse=Theme.Button("浏览…",false);
        readonly ModernButton browseDas=Theme.Button("Browse",false);
        readonly ModernButton autoFindDas=Theme.Button("Auto Find",false);
        readonly TextBox address=new TextBox {BorderStyle=BorderStyle.FixedSingle,BackColor=Theme.Ground,ForeColor=Theme.Ink,Font=Theme.Font(12)};
        readonly TextBox dasPath=new TextBox {BorderStyle=BorderStyle.FixedSingle,BackColor=Theme.Ground,ForeColor=Theme.Ink,Font=Theme.Font(12)};
        readonly Label dasStatus=Theme.Label("",11,false,Theme.Muted);
        readonly Label status=Theme.Label("",14,false,Theme.Muted);
        readonly CheckBox desktop=new CheckBox { Text="创建桌面快捷方式",Checked=true,Font=Theme.Font(14),ForeColor=Theme.Ink,AutoSize=true };
        readonly CheckBox launch=new CheckBox { Text="完成后打开工作台",Checked=true,Font=Theme.Font(14),ForeColor=Theme.Ink,AutoSize=true };
        readonly Func<string,string> chooseFolder;
        readonly Func<string,string> chooseDasFolder;
        bool completed;
        bool installing;
        string installedTarget;
        public SetupForm() : this(null,null) {}
        internal SetupForm(Func<string,string> folderPicker) : this(folderPicker,null) {}
        internal SetupForm(Func<string,string> folderPicker,Func<string,string> dasFolderPicker)
        {
            chooseFolder=folderPicker??PickFolder;chooseDasFolder=dasFolderPicker??PickDasFolder;
            SuspendLayout();Text="Aurix Workbench Setup";BackColor=Theme.Ground;ForeColor=Theme.Ink;
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;StartPosition=FormStartPosition.CenterScreen;ClientSize=new Size(760,590);
            var stripe=new Panel{BackColor=Theme.Blue,Dock=DockStyle.Top,Height=8};Controls.Add(stripe);
            var brand=Theme.Label("Aurix Workbench",26,true,Theme.Ink);brand.SetBounds(32,30,696,68);Controls.Add(brand);
            var hint=Theme.Label("为当前用户安装，可自行选择安装文件夹",14,false,Theme.Muted);hint.SetBounds(34,107,690,44);Controls.Add(hint);
            var title=Theme.Label("安装位置",16,true,Theme.Ink);title.SetBounds(34,151,680,38);Controls.Add(title);
            address.Name="InstallPath";address.Text=InstallService.PreferredTarget();address.AccessibleName="安装文件夹";address.SetBounds(36,197,545,36);Controls.Add(address);
            browse.Name="BrowseFolder";browse.SetBounds(595,191,126,48);browse.Click+=(s,e)=>{string selected=chooseFolder(address.Text);if(selected!=null)address.Text=selected;};Controls.Add(browse);
            var pathHint=Theme.Label("可直接修改路径，或点击“浏览”选择有写入权限的文件夹。",11,false,Theme.Muted);pathHint.SetBounds(34,242,688,28);Controls.Add(pathHint);
            var dasTitle=Theme.Label("Existing DAS path",16,true,Theme.Ink);dasTitle.SetBounds(34,277,680,35);Controls.Add(dasTitle);
            string remembered=new PreferenceStore(Paths.Settings).Load().DasLibrary;
            try{dasPath.Text=InstallService.ResolveDasLibrary(remembered);}catch(Exception){dasPath.Text=DasLocator.FindInstalledLibrary()??"";}
            dasPath.Name="DasPath";dasPath.AccessibleName="Installed DAS folder or mcdxdas.dll";dasPath.SetBounds(36,318,545,36);Controls.Add(dasPath);
            browseDas.Name="BrowseDas";browseDas.SetBounds(595,312,126,48);
            browseDas.Click+=(s,e)=>{string selected=chooseDasFolder(dasPath.Text);if(selected!=null){dasPath.Text=selected;ShowDasStatus();}};Controls.Add(browseDas);
            autoFindDas.Name="AutoFindDas";autoFindDas.SetBounds(36,367,140,42);
            autoFindDas.Click+=(s,e)=>{string found=DasLocator.FindInstalledLibrary();if(found!=null)dasPath.Text=found;ShowDasStatus();};Controls.Add(autoFindDas);
            dasStatus.SetBounds(190,370,529,38);Controls.Add(dasStatus);ShowDasStatus();
            desktop.Location=new Point(34,425);launch.Location=new Point(34,461);
            Controls.Add(desktop);Controls.Add(launch);
            install.SetBounds(451,509,270,64);install.Click+=async(s,e)=>await InstallAsync();Controls.Add(install);
            status.SetBounds(34,507,397,70);Controls.Add(status);
            Shown+=(s,e)=>{address.SelectionLength=0;if(dasPath.Text.Length==0)dasPath.Focus();else install.Focus();};
            FormClosing+=(s,e)=>{if(installing)e.Cancel=true;};
            AutoScaleDimensions=new SizeF(96,96);ResumeLayout(false);PerformAutoScale();
        }
        string PickFolder(string current)
        {
            using(var dialog=new FolderBrowserDialog { Description="Select Aurix Workbench install folder",ShowNewFolderButton=true,RootFolder=Environment.SpecialFolder.MyComputer })
            {
                try
                {
                    string folder=InstallService.NormalizeTarget(current);
                    while(!Directory.Exists(folder)&&!String.IsNullOrEmpty(folder))folder=Path.GetDirectoryName(folder);
                    if(!String.IsNullOrEmpty(folder))dialog.SelectedPath=folder;
                }
                catch(ArgumentException){}catch(InvalidOperationException){}catch(NotSupportedException){}catch(System.Security.SecurityException){}
                return dialog.ShowDialog(this)==DialogResult.OK?dialog.SelectedPath:null;
            }
        }
        string PickDasFolder(string current)
        {
            using(var dialog=new FolderBrowserDialog { Description="Select the existing DAS installation folder",ShowNewFolderButton=false,RootFolder=Environment.SpecialFolder.MyComputer })
            {
                string folder=current;
                if(File.Exists(folder))folder=Path.GetDirectoryName(folder);
                if(Directory.Exists(folder))dialog.SelectedPath=folder;
                return dialog.ShowDialog(this)==DialogResult.OK?dialog.SelectedPath:null;
            }
        }
        void ShowDasStatus()
        {
            try{InstallService.ResolveDasLibrary(dasPath.Text);dasStatus.Text="DAS found";dasStatus.ForeColor=Theme.Blue;}
            catch(Exception){dasStatus.Text="Not found · enter the installed DAS folder";dasStatus.ForeColor=Color.FromArgb(230,110,116);}
        }
        async Task InstallAsync()
        {
            if(completed){if(launch.Checked)Process.Start(Path.Combine(installedTarget,"AurixTool.exe"));Close();return;}
            installing=true;install.Enabled=address.Enabled=browse.Enabled=dasPath.Enabled=browseDas.Enabled=autoFindDas.Enabled=desktop.Enabled=launch.Enabled=false;status.Text="正在安装…";
            bool shortcut=desktop.Checked;
            try
            {
                string target=InstallService.NormalizeTarget(address.Text);
                string selectedDas=InstallService.ResolveDasLibrary(dasPath.Text);
                await FrameworkPrerequisite.EnsureInstalledAsync(this,text=>status.Text=text);
                await Task.Run(()=>InstallService.Install(target,shortcut));
                InstallService.ConfigureDas(selectedDas,Paths.Settings);
                installedTarget=target;address.Text=target;
                completed=true;status.ForeColor=Theme.Blue;
                status.Text="安装完成";
                install.Text=launch.Checked?"打开工作台":"完成";
            }
            catch(Exception ex){status.Text="安装失败";string message=ex is UnauthorizedAccessException?"无法写入所选文件夹，请选择当前用户有写入权限的位置。\r\n"+ex.Message:ex.Message;MessageBox.Show(this,message,"安装失败",MessageBoxButtons.OK,MessageBoxIcon.Error);}
            finally{installing=false;install.Enabled=true;address.Enabled=browse.Enabled=dasPath.Enabled=browseDas.Enabled=autoFindDas.Enabled=desktop.Enabled=launch.Enabled=!completed;}
        }
    }
    static class SetupProgram
    {
        [STAThread]static int Main(string[] args)
        {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                if(args.Length==2&&args[0]=="--extract-only") {InstallService.ExtractPayload(args[1]);Console.WriteLine("Payload extracted.");return 0;}
                if(args.Length==1&&args[0]=="--verify-payload")
                {
                    using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("AurixPayload.zip"))
                    using(var zip=new ZipArchive(input,ZipArchiveMode.Read))
                    {
                        foreach(string required in new[]{"AurixTool.exe","WORKBENCH.md","backend/AURIXFlasher.exe","backend/ConversionLayerdll.dll","backend/DeviceConfigs/TC36x_A_step.json","backend/license/AurixFlasher/SLA_IFAG_Click_License.docx","tools/ConnectionSmoke.exe","tools/CanProgram/CanProgram.exe","tools/CanProgram/ControlCAN.dll","tools/CanProgram/kerneldlls/usbcan.dll","tools/CanProgram/kerneldlls/kerneldll.ini","tools/AurixElf2Bin/AurixElf2Bin.exe","tools/AurixElf2Bin/tools/tricore-elf-objcopy.exe","tools/tricore-objdump/tricore-elf-objdump.exe","tools/tricore-objdump/COPYING3.txt","tools/tricore-objdump/UPSTREAM-SOURCE.txt","tools/tricore-objdump/COMPONENT.txt"})
                            if(zip.GetEntry(required)==null)throw new InvalidOperationException("Missing payload: "+required);
                        if(zip.Entries.Any(entry=>entry.FullName.StartsWith("drivers/",StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("DAS driver installer must not be bundled.");
                        foreach(var entry in zip.Entries)using(var data=entry.Open())data.CopyTo(Stream.Null);
                    }
                    return 0;
                }
                if(args.Length==1&&args[0]=="--uninstall") {InstallService.Uninstall();return 0;}
                Application.Run(new SetupForm());return 0;
            }
            catch(Exception ex){MessageBox.Show(ex.Message,"Aurix Workbench Setup",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
        }
    }
}
