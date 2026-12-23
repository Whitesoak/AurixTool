using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace AurixDesktop
{
    internal interface IDebugTarget : IDisposable
    {
        bool Connected {get;}
        string Description {get;}
        void Connect(int port);
        uint State();
        uint Pc();
        void Halt();
        void Run();
        void ResetHalted();
        void Step();
        uint AddBreakpoint(uint address);
        void RemoveBreakpoint(uint id);
        byte[] Read(uint address,int size);
    }
    internal interface IReturnAddressTarget { uint ReturnAddress(); }
    internal interface IInterruptTarget : IReturnAddressTarget
    {
        uint InterruptControl();
        uint VectorBase();
    }
    internal interface IDebugRegisters { uint ReadRegister(string name); }
    internal sealed class McdDebugTarget : IDebugTarget,IInterruptTarget,IDebugRegisters
    {
        readonly McdMemoryReader reader=new McdMemoryReader();
        public McdDebugTarget(Action<string> trace){reader.Trace=trace;}
        public bool Connected {get{return reader.Connected;}}
        public string Description {get{return reader.Description;}}
        public void Connect(int port){reader.Connect(port);}
        public uint State(){return reader.QueryState();}
        public uint Pc(){return reader.ReadProgramCounter();}
        public uint ReadRegister(string name){return reader.ReadDebugRegister(name);}
        public uint ReturnAddress(){return reader.ReadAddressRegister11();}
        public uint InterruptControl(){return reader.ReadDebugRegister("ICR");}
        public uint VectorBase(){return reader.ReadDebugRegister("BIV");}
        public void Halt(){reader.SetPaused(true);}
        public void Run(){reader.DebugRun();}
        public void ResetHalted(){reader.ResetAndHalt();}
        public void Step(){reader.StepInstruction();}
        public uint AddBreakpoint(uint address){return reader.AddCodeBreakpoint(address);}
        public void RemoveBreakpoint(uint id){reader.RemoveCodeBreakpoint(id);}
        public byte[] Read(uint address,int size){return reader.Read(address,size,null,CancellationToken.None);}
        public void Dispose(){try{reader.ClearDebugBreakpoints();}finally{reader.Dispose();}}
    }
    public sealed class DebugBreakpoint
    {
        public uint Address;
        public string File;
        public int Line;
        public override string ToString(){return "● "+Path.GetFileName(File)+":"+Line+"   0x"+Address.ToString("X8");}
    }
    internal sealed class DebugSnapshot
    {
        public uint State;
        public uint? Pc;
        public string Message;
    }
    internal sealed class DebugSession : IDisposable
    {
        readonly IDebugTarget target;
        readonly Dictionary<uint,uint> deployed=new Dictionary<uint,uint>();
        public readonly List<DebugBreakpoint> Breakpoints=new List<DebugBreakpoint>();
        uint? entry;
        bool connectionLost;
        public bool Connected {get{return !connectionLost&&target.Connected;}}
        public bool ConnectionLost {get{return connectionLost;}}
        public void MarkConnectionLost(){connectionLost=true;}
        public static bool IsConnectionLoss(Exception error)
        {
            for(Exception current=error;current!=null;current=current.InnerException)
            {
                string message=current.Message??"";
                if(message.IndexOf("Connection lost",StringComparison.OrdinalIgnoreCase)>=0||
                   message.IndexOf("连接丢失",StringComparison.Ordinal)>=0||
                   message.IndexOf("连接断开",StringComparison.Ordinal)>=0)return true;
            }
            return false;
        }
        public string Description {get{return target.Description;}}
        public DebugSession(IDebugTarget device){target=device;}
        public DebugSnapshot Connect(int port){target.Connect(port);connectionLost=false;return Snapshot();}
        uint ReadState(){try{return target.State();}catch{connectionLost=true;throw;}}
        void RequireHalted(){if(!Connected||ReadState()!=3)throw new InvalidOperationException("请先连接并暂停 CPU0。");}
        void ClearHardware()
        {
            foreach(var pair in deployed.ToArray()){target.RemoveBreakpoint(pair.Value);deployed.Remove(pair.Key);}
        }
        void Deploy()
        {
            RequireHalted();ClearHardware();
            try
            {
                foreach(uint address in Breakpoints.Select(b=>b.Address).Concat(entry.HasValue?new[]{entry.Value}:new uint[0]).Distinct())
                    deployed.Add(address,target.AddBreakpoint(address));
            }
            catch(Exception failure)
            {
                try{ClearHardware();}catch(Exception cleanup){throw new IOException(failure.Message+"；部分断点未能清理："+cleanup.Message,failure);}
                throw new InvalidOperationException("硬件断点部署失败，CPU0 保持暂停。请减少断点或检查连接。"+failure.Message,failure);
            }
        }
        public void Toggle(SourceLocation source)
        {
            if(Connected&&ReadState()!=3)throw new InvalidOperationException("请先暂停 CPU0 再修改断点。");
            var existing=Breakpoints.FirstOrDefault(b=>b.Address==source.Address);
            if(existing!=null)Breakpoints.Remove(existing);
            else Breakpoints.Add(new DebugBreakpoint{Address=source.Address,File=source.File,Line=source.Line});
            // Changes are pending until Continue/Start. Remove the old hardware configuration now.
            if(Connected)ClearHardware();
        }
        public void Remove(DebugBreakpoint breakpoint)
        {
            if(Connected&&ReadState()!=3)throw new InvalidOperationException("请先暂停 CPU0 再删除断点。");
            if(Connected)ClearHardware();Breakpoints.Remove(breakpoint);
        }
        public DebugSnapshot ChangeBreakpoints(Action edit)
        {
            if(edit==null)throw new ArgumentNullException("edit");
            bool resume=Connected&&ReadState()!=3;
            if(resume)target.Halt();
            // A failed edit or hardware deployment intentionally leaves CPU0 halted.
            edit();
            if(resume)return Continue();
            if(Connected)Deploy();
            return Snapshot();
        }
        public DebugSnapshot Start(uint stopAddress,int port)
        {
            MemoryRange.Validate(stopAddress,2);if((stopAddress&1)!=0)throw new ArgumentException("启动停点必须为偶数指令地址。");
            if(!Connected)target.Connect(port);
            if(ReadState()!=3)target.Halt();
            ClearHardware();entry=null;target.ResetHalted();RequireHalted();
            entry=stopAddress;Deploy();target.Run();return Snapshot();
        }
        public DebugSnapshot Continue()
        {
            RequireHalted();uint pc=target.Pc();
            bool onBreakpoint=Breakpoints.Any(b=>DebugSourceMap.Canonical(b.Address)==DebugSourceMap.Canonical(pc));
            ClearHardware();
            // Execute the stopped instruction once with our breakpoints removed, then re-arm them.
            if(onBreakpoint)target.Step();
            Deploy();target.Run();return Snapshot();
        }
        public DebugSnapshot Pause()
        {
            if(!Connected)throw new InvalidOperationException("请先连接。");
            target.Halt();entry=null;ClearHardware();return Snapshot();
        }
        bool StepInstruction(bool ignoreInterrupts,CancellationToken cancel,Stopwatch timer,int limit)
        {
            if(!ignoreInterrupts){target.Step();RequireHalted();return false;}
            var cpu=target as IInterruptTarget;
            if(cpu==null)throw new NotSupportedException("Ignore interrupts requires CPU0 ICR, BIV and A11.");
            uint priority=cpu.InterruptControl()&255;
            target.Step();RequireHalted();
            uint next=cpu.InterruptControl()&255;
            if(next<=priority||cancel.IsCancellationRequested)return false;
            // MTCR can raise priority too. Require the actual interrupt vector PC.
            uint biv=cpu.VectorBase();
            uint vector=(biv&~1u)|(next<<((biv&1)==0?5:3));
            uint pc=target.Pc();
            if(pc!=vector)return false;
            // Never let Step Over mistake an interrupt frame for a function call.
            if(Breakpoints.Any(b=>DebugSourceMap.Canonical(b.Address)==DebugSourceMap.Canonical(pc)))return true;
            uint resume=cpu.ReturnAddress();
            int remaining=limit-(int)timer.ElapsedMilliseconds;
            if(resume==0||(resume&1)!=0||resume==pc||remaining<=0||cancel.IsCancellationRequested)return true;
            RunTo(resume,cancel,remaining);
            return true;
        }
        public DebugSnapshot Step(bool sourceLine,DebugSourceMap map,CancellationToken cancel,bool ignoreInterrupts=false)
        {
            RequireHalted();entry=null;ClearHardware();
            var initial=map==null?null:map.At(target.Pc());var timer=Stopwatch.StartNew();int count=0;
            do
            {
                if(cancel.IsCancellationRequested)break;
                StepInstruction(ignoreInterrupts,cancel,timer,3000);count++;
                uint pc=target.Pc();var current=map==null?null:map.At(pc);
                if(!sourceLine||initial==null||current==null||current.File!=initial.File||current.Line!=initial.Line||Breakpoints.Any(b=>DebugSourceMap.Canonical(b.Address)==DebugSourceMap.Canonical(pc)))break;
            }while(count<2000&&timer.ElapsedMilliseconds<3000);
            var result=Snapshot();result.Message="已执行 "+count+" 条指令"+(cancel.IsCancellationRequested?" · 已取消行步进":sourceLine&&(count>=2000||timer.ElapsedMilliseconds>=3000)?" · 达到步进上限，仍保持暂停":"");return result;
        }
        public DebugSnapshot StepOver(DebugSourceMap map,CancellationToken cancel,bool ignoreInterrupts=false)
        {
            RequireHalted();entry=null;ClearHardware();
            var register=target as IReturnAddressTarget;
            if(register==null)throw new NotSupportedException("This target does not expose A11 for Step Over.");
            var initial=map==null?null:map.At(target.Pc());
            var timer=Stopwatch.StartNew();int count=0;
            do
            {
                if(cancel.IsCancellationRequested)break;
                uint before=target.Pc(),oldReturn=register.ReturnAddress();
                bool interrupted=StepInstruction(ignoreInterrupts,cancel,timer,5000);count++;
                uint after=target.Pc();uint returnAddress=register.ReturnAddress();
                if(!interrupted&&!cancel.IsCancellationRequested&&returnAddress!=oldReturn&&(returnAddress==before+2||returnAddress==before+4)&&after!=returnAddress&&after!=before+2&&after!=before+4)
                    RunTo(returnAddress,cancel,Math.Max(500,5000-(int)timer.ElapsedMilliseconds));
                uint pc=target.Pc();var current=map==null?null:map.At(pc);
                if(initial==null||current==null||current.File!=initial.File||current.Line!=initial.Line||Breakpoints.Any(b=>DebugSourceMap.Canonical(b.Address)==DebugSourceMap.Canonical(pc)))break;
            }while(count<2000&&timer.ElapsedMilliseconds<5000);
            var result=Snapshot();result.Message="Step Over · "+count+" instructions"+(count>=2000||timer.ElapsedMilliseconds>=5000?" · limit reached":"");return result;
        }
        public DebugSnapshot StepReturn(CancellationToken cancel)
        {
            RequireHalted();entry=null;ClearHardware();
            var register=target as IReturnAddressTarget;
            if(register==null)throw new NotSupportedException("This target does not expose A11 for Step Return.");
            uint address=register.ReturnAddress();
            if(address==0||address==target.Pc()||(address&1)!=0)throw new InvalidOperationException("A11 does not contain a valid return address.");
            RunTo(address,cancel,5000);
            var result=Snapshot();result.Message="Step Return · 0x"+address.ToString("X8");return result;
        }
        void RunTo(uint address,CancellationToken cancel,int timeoutMs)
        {
            MemoryRange.Validate(address,2);
            uint id=target.AddBreakpoint(address);
            try
            {
                target.Run();var timer=Stopwatch.StartNew();
                while(ReadState()!=3&&!cancel.IsCancellationRequested&&timer.ElapsedMilliseconds<timeoutMs)Thread.Sleep(10);
                if(ReadState()!=3)target.Halt();
                RequireHalted();
                if(DebugSourceMap.Canonical(target.Pc())!=DebugSourceMap.Canonical(address))
                    throw new TimeoutException("Return address was not reached; CPU0 remains halted.");
            }
            finally
            {
                if(ReadState()==3)target.RemoveBreakpoint(id);
            }
        }
        public DebugSnapshot Snapshot()
        {
            if(!Connected)return new DebugSnapshot{State=0,Message="尚未连接"};
            uint state=ReadState();var result=new DebugSnapshot{State=state};
            // Running PC is not a reliable source location. Only highlight a verified DEBUG snapshot.
            if(state==3)
            {
                result.Pc=target.Pc();
                if(entry.HasValue&&DebugSourceMap.Canonical(result.Pc.Value)==DebugSourceMap.Canonical(entry.Value))
                {
                    uint address=entry.Value;entry=null;
                    uint id;if(!Breakpoints.Any(b=>b.Address==address)&&deployed.TryGetValue(address,out id)){target.RemoveBreakpoint(id);deployed.Remove(address);}
                    result.Message="已到达启动停点";
                }
            }
            else if(state==1&&entry.HasValue)result.Message="正在运行到启动停点 0x"+entry.Value.ToString("X8")+"（可暂停）";
            return result;
        }
        public uint ReadRegister(string name)
        {
            RequireHalted();
            if(name=="PC")return target.Pc();
            var registers=target as IDebugRegisters;
            if(registers==null)throw new NotSupportedException("CPU0 register access unavailable.");
            return registers.ReadRegister(name);
        }
        public byte[] ReadCode(uint pc){RequireHalted();return target.Read(pc,32);}
        public byte[] ReadMemory(uint address,int size){if(!Connected)throw new InvalidOperationException("Connect Debug first.");MemoryRange.Validate(address,size);return target.Read(address,size);}
        public void Disconnect()
        {
            Exception failure=null;
            try
            {
                if(target.Connected&&!connectionLost)
                {
                    bool running=false;
                    try{running=ReadState()!=3;}catch(Exception){}
                    if(!connectionLost)
                    {
                        bool mustHalt=running&&deployed.Count>0;
                        if(mustHalt)target.Halt();
                        ClearHardware();
                        if(mustHalt)target.Run();
                    }
                }
            }
            catch(Exception error){failure=error;}
            try{target.Dispose();}catch(Exception error){if(failure==null)failure=error;}
            finally{entry=null;deployed.Clear();}
            if(failure!=null)
            {
                if(connectionLost||IsConnectionLoss(failure)){connectionLost=true;return;}
                throw failure;
            }
        }
        public void Dispose()
        {
            if(Connected&&deployed.Count>0)
            {
                RequireHalted();ClearHardware();
            }
            target.Dispose();entry=null;
        }
        public static uint ResolveEntry(ElfSymbols symbols,string text,out string actual)
        {
            text=(text??"").Trim();
            var matches=symbols==null?new List<ElfFunction>():symbols.Functions.Where(f=>f.Name==text).GroupBy(f=>f.Address).Select(g=>g.First()).ToList();
            if(matches.Count>1)throw new InvalidOperationException("存在多个同名函数，请填写明确的地址。");
            if(matches.Count==1){actual=text;return matches[0].Address;}
            string hex=text.StartsWith("0x",StringComparison.OrdinalIgnoreCase)?text.Substring(2):text;
            uint address;
            if((text.StartsWith("0x",StringComparison.OrdinalIgnoreCase)||hex.Length==8)&&UInt32.TryParse(hex,System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out address))
            {actual="0x"+address.ToString("X8");return address;}
            throw new InvalidOperationException("ELF 中没有函数“"+text+"”。请选择实际入口函数（例如 core0_main）或填写 0x 开头的地址。");
        }
    }
}
