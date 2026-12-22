using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace AurixDesktop
{
    // Bundled, unmodified GNU objdump; license and upstream source information accompany it.
    // Binary input is a bounded live-memory snapshot, not the ELF's potentially stale code bytes.
    public static class Disassembler
    {
        public static string Find(string configured)
        {
            return FindIn(AppDomain.CurrentDomain.BaseDirectory,configured);
        }
        internal static string FindIn(string applicationDirectory,string configured)
        {
            string root=Environment.GetEnvironmentVariable("TRICORE_GCC_ROOT");
            foreach(string candidate in new[]{Path.Combine(applicationDirectory,"tools","tricore-objdump","tricore-elf-objdump.exe"),
                Path.Combine(applicationDirectory,"tools","tricore-elf-objdump.exe"),configured,
                String.IsNullOrEmpty(root)?"":Path.Combine(root,"bin","tricore-elf-objdump.exe"),
                @"D:\AURIX-Studio-1.10.32\tools\Compilers\tricore-gcc11\bin\tricore-elf-objdump.exe"})
                if(!String.IsNullOrEmpty(candidate)&&File.Exists(candidate))return candidate;
            throw new FileNotFoundException("TriCore disassembler is missing. Reinstall Aurix Workbench.");
        }
        public static string Decode(string configured,uint address,byte[] data)
        {
            return DecodeWithTool(Find(configured),address,data);
        }
        internal static string DecodeWithTool(string tool,uint address,byte[] data)
        {
            if(data==null||data.Length==0||data.Length>4096||(address&1)!=0)throw new ArgumentException("反汇编需要偶数地址和 1–4096 字节快照。");
            string file=Path.Combine(Path.GetTempPath(),"AurixCode-"+Guid.NewGuid().ToString("N")+".bin");
            try
            {
                File.WriteAllBytes(file,data);
                var info=new ProcessStartInfo(tool,"-D -b binary -m TriCore:V1_6_2 -EL --adjust-vma=0x"+address.ToString("X8")+" "+FlashPlan.Quote(file))
                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(Path.GetFullPath(tool))};
                using(var process=Process.Start(info))
                {
                    Task<string> stdout=process.StandardOutput.ReadToEndAsync(),stderr=process.StandardError.ReadToEndAsync();
                    if(!process.WaitForExit(15000)){process.Kill();process.WaitForExit();throw new TimeoutException("TriCore objdump 超时，已停止反汇编子进程。");}
                    string text=stdout.GetAwaiter().GetResult(),error=stderr.GetAwaiter().GetResult();
                    if(process.ExitCode!=0)throw new InvalidOperationException("反汇编失败："+error.Trim());
                    return text.Replace(file,"板上代码快照");
                }
            }
            finally{if(File.Exists(file))File.Delete(file);}
        }
    }
}
