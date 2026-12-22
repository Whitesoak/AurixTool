using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AurixDesktop
{
    public interface IStartupFlagDevice:IDisposable
    {
        string Description{get;}
        byte[] Read(uint address,int length);
        uint State();void Pause();void Resume();void ResetAndRun();uint ProgramCounter();
    }
    public sealed class StartupFlagResult {public bool Written;public string BackupDirectory;}
    public sealed class StartupFlagService
    {
        public const uint Address=0xAF000000,AppEntry=0xA000C000;
        public const int SectorSize=0x1000,BankSize=0x20000;
        public static byte[] Expected{get{return new byte[]{0x44,0x33,0x22,0x11,0x88,0x77,0x66,0x55};}}
        readonly Func<IStartupFlagDevice> open;readonly Func<FlashStep,Task<int>> execute;readonly Action<string> log;
        string auditFile;readonly object logGate=new object();
        public StartupFlagService(Func<IStartupFlagDevice> target,Func<FlashStep,Task<int>> runner,Action<string> output)
        {
            open=target;execute=runner;log=line=>{output(line);if(auditFile!=null)lock(logGate)File.AppendAllText(auditFile,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+line+Environment.NewLine,Encoding.UTF8);};
        }
        public static bool Supports(string app)
        {
            if(String.IsNullOrEmpty(app)||!File.Exists(app))return false;
            using(var input=File.OpenRead(app)){byte[] header=new byte[52];return input.Read(header,0,52)==52&&header[0]==0x7f&&header[4]==1&&header[5]==1&&header[18]==44&&header[19]==0&&BitConverter.ToUInt32(header,24)==AppEntry;}
        }
        public static IStartupFlagDevice Open(int port,Action<string> log)
        {
            var device=new Target(port,log);return device;
        }
        sealed class Target:IStartupFlagDevice
        {
            readonly McdMemoryReader reader=new McdMemoryReader();
            public Target(int port,Action<string> log){try{reader.Trace=log;reader.Connect(port);}catch{reader.Dispose();throw;}}
            public string Description{get{return reader.Description;}}
            public byte[] Read(uint address,int length){return reader.Read(address,length,null,CancellationToken.None);}
            public uint State(){return reader.QueryState();}public void Pause(){reader.SetPaused(true);}public void Resume(){reader.SetPaused(false);}public void ResetAndRun(){reader.ResetAndRun();}public uint ProgramCounter(){return reader.ReadProgramCounter();}public void Dispose(){reader.Dispose();}
        }
        public async Task<StartupFlagResult> EnsureAsync(int port,string logRoot,string stamp)
        {
            Directory.CreateDirectory(logRoot);auditFile=Path.Combine(logRoot,"startup-check-"+stamp+".txt");
            byte[] before=null,sector=null;string folder=null;
            // A matching 8-byte flag returns before pause, backup, erase, programming, or other writes.
            var preparation=await Task.Run(()=>{
                using(var device=open())
                {
                    byte[] flag=device.Read(Address,8);if(flag.Length!=8)throw new IOException("启动标志读取不完整，未执行写入。");
                    log("当前启动标志："+BitConverter.ToString(flag).Replace('-',' '));
                    if(device.Description.IndexOf("TC36",StringComparison.OrdinalIgnoreCase)<0)throw new InvalidOperationException("启动标志配置仅用于当前 TC36x Boot，未对其他型号执行写入或复位。");
                    if(flag.SequenceEqual(Expected)){log("启动标志已满足，跳过擦除和写入。");return new StartupFlagResult{Written=false};}
                    uint state=device.State();if(state==1||state==2)device.Pause();
                    if(device.State()!=3)throw new InvalidOperationException("备份前 CPU0 未确认调试暂停（MCD DEBUG=3），未执行写入。");
                    before=device.Read(Address,BankSize);if(before.Length!=BankSize)throw new IOException("DFlash 备份不完整，未执行写入。");
                    if(!before.SequenceEqual(device.Read(Address,BankSize)))throw new IOException("DFlash 在备份期间发生变化，未执行写入。");
                    if(before.Take(8).SequenceEqual(Expected)){log("备份前标志已满足，跳过写入。");return new StartupFlagResult{Written=false};}
                    folder=Path.Combine(logRoot,"startup-flag-"+stamp);Directory.CreateDirectory(folder);
                    File.WriteAllBytes(Path.Combine(folder,"dflash-before.bin"),before);
                    File.WriteAllText(Path.Combine(folder,"sector-before.hex"),MemoryDump.IntelHex(Address,before.Take(SectorSize).ToArray()),Encoding.ASCII);
                    sector=before.Take(SectorSize).ToArray();Buffer.BlockCopy(Expected,0,sector,0,8);
                    File.WriteAllText(Path.Combine(folder,"sector-updated.hex"),MemoryDump.IntelHex(Address,sector),Encoding.ASCII);
                    File.WriteAllText(Path.Combine(folder,"backup-info.txt"),"TC36x DFlash snapshot\r\nAddress=AF000000 Length=20000\r\nSector=AF000000-AF000FFF\r\nSHA256="+MemoryDump.Hash(before)+"\r\n"+device.Description+"\r\n",Encoding.UTF8);
                    log("已备份完整 DFlash："+folder+"；仅更新首个 4 KB 扇区的前 8 B。");
                    return (StartupFlagResult)null;
                }
            });
            if(preparation!=null)return preparation;
            var preflight=new FlashStep{Name="校验 DFlash 地址映射",DflashProfile=true,Log=Path.Combine(folder,"mapping-verify.xml"),Arguments=new List<string>{"-id",port.ToString(),"-hex",Path.Combine(folder,"sector-before.hex"),"-erase","off","-prog","off","-ver","on","-ucb","off","-connect","6","-start","off","-log",Path.Combine(folder,"mapping-verify.xml")}};
            if(await execute(preflight)!=0)throw new IOException("DFlash 只读映射校验失败，未执行擦除或编程。备份："+folder);
            var step=new FlashStep{Name="写入启动标志",DflashProfile=true,Log=Path.Combine(folder,"program.xml"),Arguments=new List<string>{"-id",port.ToString(),"-hex",Path.Combine(folder,"sector-updated.hex"),"-erase","on","-prog","on","-ver","on","-ucb","off","-connect","6","-start","off","-log",Path.Combine(folder,"program.xml")}};
            if(await execute(step)!=0)throw new IOException("启动标志编程失败，未自动复位。备份："+folder);
            await Task.Run(()=>{
                using(var device=open())
                {
                    byte[] after=device.Read(Address,BankSize),expected=(byte[])before.Clone();Buffer.BlockCopy(Expected,0,expected,0,8);
                    File.WriteAllBytes(Path.Combine(folder,"dflash-after.bin"),after);
                    if(!after.SequenceEqual(expected))throw new IOException("DFlash 回读与预期不一致，未自动复位。备份："+folder);
                    log("启动标志回读一致；其余 "+(BankSize-8)+" 字节与备份完全一致。");
                }
            });
            return new StartupFlagResult{Written=true,BackupDirectory=folder};
        }
        public async Task<string> StartAndObserveAsync()
        {
            return await Task.Run(()=>{
                using(var device=open()){if(device.Description.IndexOf("TC36",StringComparison.OrdinalIgnoreCase)<0)throw new InvalidOperationException("当前启动配置不适用此芯片，未执行复位。");if(!device.Read(Address,8).SequenceEqual(Expected))throw new IOException("复位前启动标志不正确，未执行复位。");device.ResetAndRun();}
                Thread.Sleep(300);var samples=new List<string>();
                using(var device=open())
                {
                    if(device.State()==3){device.Resume();log("复位后 CPU0 仍处于调试暂停，已明确继续运行。");}
                    for(int i=0;i<10;i++)
                    {
                        uint state=device.State(),pc=device.ProgramCounter();samples.Add("state="+state+", PC=0x"+pc.ToString("X8"));
                        uint physical=pc>=0x80000000&&pc<0x80500000?pc+0x20000000:pc;
                        if(state==1&&physical>=AppEntry&&physical<0xA0500000){string observed="复位后已采样到 App 地址：0x"+pc.ToString("X8");log(observed);return observed;}
                        Thread.Sleep(100);
                    }
                }
                string result="已发送复位运行请求，尚未采样到 App Flash 执行地址："+String.Join("；",samples);log(result);return result;
            });
        }
    }
}
