using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AurixDesktop
{
    public sealed class TargetRestartResult
    {
        public uint State;
        public uint? ProgramCounter;
    }

    // Flash loaders use target RAM and CPU registers. Starting the application afterwards
    // requires a reset; mcd_run_f alone only resumes the loader's current execution context.
    // See Infineon's AURIX Flasher capabilities KBA (-start) and UDE Memtool manual, p. 27.
    public sealed class TargetRestartService
    {
        readonly Func<IStartupFlagDevice> open;
        readonly Action<string> log;
        public TargetRestartService(Func<IStartupFlagDevice> target,Action<string> output){open=target;log=output;}
        public async Task<TargetRestartResult> RestartAsync()
        {
            await Task.Run(()=>{
                using(var device=open())
                {
                    log("用户请求复位运行："+device.Description);
                    device.ResetAndRun();
                }
            });
            await Task.Delay(300);
            return await Task.Run(()=>{
                using(var device=open())
                {
                    uint state=device.State();
                    if(state==3){device.Resume();log("复位后 CPU0 处于调试暂停，已发送继续请求。");}
                    var deadline=DateTime.UtcNow.AddSeconds(2);
                    do
                    {
                        state=device.State();
                        if(state==1)
                        {
                            var result=new TargetRestartResult{State=state};
                            try{result.ProgramCounter=device.ProgramCounter();}
                            catch(Exception ex){log("CPU0 已运行，PC 采样失败："+ex.Message);}
                            log("复位完成，已确认 CPU0 运行"+(result.ProgramCounter.HasValue?"；PC=0x"+result.ProgramCounter.Value.ToString("X8"):"。"));
                            return result;
                        }
                        Thread.Sleep(50);
                    }while(DateTime.UtcNow<deadline);
                    throw new IOException("已发送复位运行请求，但 CPU0 未保持运行，当前状态="+state+"。请检查启动程序和目标板状态。");
                }
            });
        }
    }
}
