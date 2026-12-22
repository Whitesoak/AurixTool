using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace AurixDesktop
{
    internal sealed class CanProgramSession : IDisposable
    {
        Process helper;
        readonly Action<string> log;
        public bool Connected { get; private set; }
        public CanProgramSession(Action<string> log) { this.log=log; }
        public Task OpenAsync(uint type,uint index,uint channel,byte timing0,byte timing1)
        {
            return Task.Run(() =>
            {
                Dispose();
                string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tools","CanProgram");
                string exe=Path.Combine(folder,"CanProgram.exe");
                if(!File.Exists(exe))throw new FileNotFoundException("CAN programming helper is missing.",exe);
                var info=new ProcessStartInfo(exe){WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
                helper=Process.Start(info);
                try { Command("OPEN "+type+" "+index+" "+channel+" "+timing0+" "+timing1,"OPEN");Connected=true; }
                catch { Dispose();throw; }
            });
        }
        public Task FlashAsync(string file)
        {
            if(!Connected)throw new InvalidOperationException("Connect USB-CAN first.");
            return Task.Run(()=>Command("FLASH "+file,"FLASH"));
        }
        void Command(string command,string expected)
        {
            if(helper==null||helper.HasExited)throw new IOException("CAN programming helper stopped.");
            helper.StandardInput.WriteLine(command);helper.StandardInput.Flush();
            string line;
            while((line=helper.StandardOutput.ReadLine())!=null)
            {
                if(line=="OK "+expected)return;
                if(line.StartsWith("ERR ",StringComparison.Ordinal))throw new IOException(line.Substring(4));
                log(line);
            }
            throw new IOException("CAN programming helper closed unexpectedly."+(helper.HasExited?" Exit="+helper.ExitCode:""));
        }
        public void Dispose()
        {
            Connected=false;
            if(helper==null)return;
            try
            {
                if(!helper.HasExited)
                {
                    helper.StandardInput.WriteLine("QUIT");helper.StandardInput.Flush();
                    if(!helper.WaitForExit(1500))helper.Kill();
                }
            }
            catch(Exception) { try { if(!helper.HasExited)helper.Kill(); } catch(Exception) {} }
            finally { helper.Dispose();helper=null; }
        }
    }
}
