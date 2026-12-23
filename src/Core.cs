using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Serialization;

[assembly: System.Reflection.AssemblyVersion(AurixDesktop.Paths.ReleaseVersion)]

namespace AurixDesktop
{
    public enum OperationMode { Erase, App, BootApp, Memory, ConnectionTest, Convert, Can }

    public static class Paths
    {
        public const string ReleaseVersion = "3.2.0";
        public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AurixTool");
        public static readonly string Settings = Path.Combine(Data, "settings.xml");
        public static readonly string Logs = Path.Combine(Data, "logs");
        public const string OriginalFlasher = @"D:\AURIX-Studio-1.10.32\tools\AurixFlasherSoftwareTool_v3.0.16\AURIXFlasher.exe";

        public static string FindFlasher()
        {
            string packaged = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "backend", "AURIXFlasher.exe");
            return File.Exists(packaged) ? packaged : OriginalFlasher;
        }
    }

    public static class DasLocator
    {
        public static IEnumerable<string> CandidateRoots()
        {
            string configured=Environment.GetEnvironmentVariable("DAS_HOME");
            if(!String.IsNullOrWhiteSpace(configured))yield return configured;
            foreach(string drive in new[]{@"C:\",@"D:\"})
            {
                yield return Path.Combine(drive,"Program Files","DAS64");
                yield return Path.Combine(drive,"Program Files (x86)","DAS64");
                yield return Path.Combine(drive,"Program Files","DAS");
                yield return Path.Combine(drive,"DAS64");
                yield return Path.Combine(drive,"DAS");
            }
        }

        public static string FindInstalledLibrary()
        {
            return FindInstalledLibrary(CandidateRoots(),Environment.Is64BitProcess);
        }

        public static string FindInstalledLibrary(IEnumerable<string> roots,bool is64BitProcess)
        {
            string folder=is64BitProcess?"clients":"win32";
            foreach(string root in roots)
            {
                if(String.IsNullOrWhiteSpace(root))continue;
                string path=Path.Combine(root,folder,"mcdxdas.dll");
                if(File.Exists(path))return path;
            }
            return null;
        }
    }

    public sealed class Preferences
    {
        public OperationMode LastMode { get; set; }
        public string ApplicationElf { get; set; }
        public string BootElf { get; set; }
        public string PairedApplicationElf { get; set; }
        public string Flasher { get; set; }
        public string DasLibrary { get; set; }
        public int DasPort { get; set; }
        public string DasServerName { get; set; }
        public string DasServerHardware { get; set; }
        public string SymbolsElf { get; set; }
        public string ReadAddress { get; set; }
        public string ReadLength { get; set; }
        public string Objdump { get; set; }
        public bool CheckStartupFlag { get; set; }
        public bool RunAfterApp { get; set; }
        public string DebugElf { get; set; }
        public string DebugSourceRoot { get; set; }
        public string DebugEntry { get; set; }
        public string DebugLayout { get; set; }
        public List<string> DebugProjects { get; set; }
        public string ConvertElf { get; set; }
        public string ConvertOutput { get; set; }
        public string EraseBank { get; set; }
        public string CanBin { get; set; }
        public uint CanDeviceType { get; set; }
        public string CanDeviceLabel { get; set; }
        public uint CanDeviceIndex { get; set; }
        public uint CanChannel { get; set; }
        public int CanBitrate { get; set; }
        public Preferences()
        {
            LastMode = OperationMode.App;
            ApplicationElf = BootElf = PairedApplicationElf = "";
            Flasher = Paths.FindFlasher();DasLibrary = "";DasServerName="";DasServerHardware="";
            SymbolsElf = ""; ReadAddress = "A0000000"; ReadLength = "100";
            CheckStartupFlag=true;RunAfterApp=true;
            DebugElf="";DebugSourceRoot="";DebugEntry="main";
            DebugProjects=new List<string>();
            ConvertElf="";ConvertOutput="";EraseBank="PFlash0";
            CanBin="";CanDeviceType=4;CanDeviceLabel="VCI_USBCAN2(II+)";CanDeviceIndex=0;CanChannel=0;CanBitrate=500;
        }
    }

    public sealed class PreferenceStore
    {
        readonly string file;
        public PreferenceStore(string path) { file = path; }
        public Preferences Load()
        {
            try
            {
                using (var input = File.OpenRead(file))
                    return (Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(input);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)) throw;
                return new Preferences();
            }
        }
        public void Save(Preferences value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = File.Create(temp)) new XmlSerializer(typeof(Preferences)).Serialize(output, value);
                if (File.Exists(file))
                {
                    try { File.Replace(temp, file, null); }
                    catch (UnauthorizedAccessException) { File.Copy(temp, file, true); File.Delete(temp); }
                    catch (IOException) { File.Copy(temp, file, true); File.Delete(temp); }
                }
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    public sealed class FlashStep
    {
        public string Name;
        public string Elf;
        public string Log;
        public List<string> Arguments;
        public bool DflashProfile;
        public bool RequireFlashStages;
        public bool RequireEraseStage;
    }

    public sealed class FlashResult
    {
        public bool Success;
        public string FailedStep;
        public int ExitCode;
        public int Completed;
    }

    public static class FlashPlan
    {
        public static void ValidateElf(string file)
        {
            if (String.IsNullOrWhiteSpace(file) || !File.Exists(file)) throw new InvalidOperationException("请选择存在的 ELF 文件。");
            if (!String.Equals(Path.GetExtension(file), ".elf", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请选择 .elf 格式的文件。");
            using (var stream = File.OpenRead(file))
            {
                byte[] header = new byte[20];
                if (stream.Read(header, 0, header.Length) != header.Length || header[0] != 0x7f || header[1] != 'E' || header[2] != 'L' || header[3] != 'F')
                    throw new InvalidOperationException("所选文件不是有效的 ELF：" + Path.GetFileName(file));
                if (header[4] != 1 || header[5] != 1 || header[18] != 44 || header[19] != 0)
                    throw new InvalidOperationException("请选择 AURIX / TriCore 的 ELF32 文件：" + Path.GetFileName(file));
            }
        }

        public static List<FlashStep> Create(Preferences value, string logRoot, string stamp)
        {
            if(value.LastMode==OperationMode.Memory||value.LastMode==OperationMode.ConnectionTest||value.LastMode==OperationMode.Convert) throw new InvalidOperationException("此页面不能创建烧录任务。");
            var steps = new List<FlashStep>();
            if (value.LastMode == OperationMode.Erase) steps.Add(Step(value, "全部擦除", null, Path.Combine(logRoot, "erase-all-" + stamp + ".xml")));
            else if (value.LastMode == OperationMode.App)
            {
                ValidateElf(value.ApplicationElf);
                steps.Add(Step(value, "应用程序刷写", value.ApplicationElf, Path.Combine(logRoot, "flash-app-" + stamp + ".xml")));
            }
            else
            {
                ValidateElf(value.BootElf); ValidateElf(value.PairedApplicationElf);
                if (String.Equals(Path.GetFullPath(value.BootElf), Path.GetFullPath(value.PairedApplicationElf), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Boot 和 App 请选择两个不同的 ELF 文件。");
                steps.Add(Step(value, "Boot 刷写", value.BootElf, Path.Combine(logRoot, "flash-boot-" + stamp + ".xml")));
                steps.Add(Step(value, "App 刷写", value.PairedApplicationElf, Path.Combine(logRoot, "flash-app-" + stamp + ".xml")));
            }
            return steps;
        }

        static FlashStep Step(Preferences value, string name, string elf, string log)
        {
            var args = new List<string> { "-id", value.DasPort.ToString(CultureInfo.InvariantCulture) };
            if (elf != null) args.AddRange(new[] { "-elf", elf });
            args.AddRange(new[] { "-erase", elf == null ? "all" : "on", "-prog", elf == null ? "off" : "on", "-ver", elf == null ? "off" : "on",
                "-ucb", "off", "-connect", "6", "-start", "off", "-log", log });
            return new FlashStep { Name = name, Elf = elf, Log = log, Arguments = args };
        }

        public static async Task<FlashResult> ExecuteAsync(IList<FlashStep> steps, Func<FlashStep, Task<int>> execute, Action<int, FlashStep> starting)
        {
            int completed = 0;
            foreach (FlashStep step in steps)
            {
                starting(completed, step);
                int code = await execute(step);
                if (code != 0) return new FlashResult { FailedStep = step.Name, ExitCode = code, Completed = completed };
                completed++;
            }
            return new FlashResult { Success = true, Completed = completed };
        }

        public static string Quote(string arg)
        {
            // Windows CommandLineToArgvW / CRT quoting, with no shell expansion.
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"', '\r', '\n' }) < 0) return arg;
            var text = new StringBuilder("\""); int slashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { text.Append('\\', slashes * 2 + 1); text.Append(c); slashes = 0; continue; }
                text.Append('\\', slashes); slashes = 0; text.Append(c);
            }
            text.Append('\\', slashes * 2); text.Append('"'); return text.ToString();
        }
        public static string CommandLine(IEnumerable<string> args)
        {
            var quoted = new List<string>(); foreach (string arg in args) quoted.Add(Quote(arg));
            return String.Join(" ", quoted);
        }
    }

    public sealed class FlasherRunner
    {
        readonly string executable;
        readonly Action<string> output;
        public FlasherRunner(string exe, Action<string> line) { executable = exe; output = line; }
        public Task<int> RunAsync(FlashStep step)
        {
            return Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(step.Log));
                string actualExecutable=step.DflashProfile?DflashBackend.Prepare(executable,Path.GetDirectoryName(step.Log)):executable;
                string textLog = Path.ChangeExtension(step.Log, ".txt");
                bool skippedAddress=false,sawVerification=false,sawProgramming=false,sawErase=false;
                object gate = new object();
                using (var transcript = new StreamWriter(textLog, false, new UTF8Encoding(true)))
                using (var process = new Process())
                {
                    Action<string> write = line => { lock (gate) {
                        if(line.IndexOf("reserved",StringComparison.OrdinalIgnoreCase)>=0&&line.IndexOf("skip",StringComparison.OrdinalIgnoreCase)>=0)skippedAddress=true;
                        if(line.StartsWith("::Verifying Flash memory"))sawVerification=true;if(line.StartsWith("::Programming Flash memory"))sawProgramming=true;if(line.StartsWith("::Erasing Flash memory"))sawErase=true;
                        transcript.WriteLine(line); transcript.Flush(); output(line);
                    } };
                    write("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    write(FlashPlan.Quote(actualExecutable) + " " + FlashPlan.CommandLine(step.Arguments));
                    process.StartInfo = new ProcessStartInfo {
                        FileName = actualExecutable, Arguments = FlashPlan.CommandLine(step.Arguments),
                        WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(actualExecutable)),
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                    };
                    process.OutputDataReceived += (s, e) => { if (e.Data != null) write(e.Data); };
                    process.ErrorDataReceived += (s, e) => { if (e.Data != null) write(e.Data); };
                    process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine();
                    process.WaitForExit();
                    write("退出码：" + process.ExitCode);
                    bool strict=step.DflashProfile||step.RequireFlashStages||step.RequireEraseStage;
                    bool expectVerify=step.Arguments[step.Arguments.IndexOf("-ver")+1]=="on";
                    if(strict&&process.ExitCode==0&&(skippedAddress||(expectVerify&&!sawVerification)||(step.Arguments[step.Arguments.IndexOf("-prog")+1]=="on"&&!sawProgramming)||(step.RequireEraseStage&&step.Arguments[step.Arguments.IndexOf("-erase")+1]!="off"&&!sawErase))){write("Flash 请求地址被跳过，或未执行预期的擦除/编程/校验阶段；不接受成功退出码。");return 91;}
                    return process.ExitCode;
                }
            });
        }
    }
}
