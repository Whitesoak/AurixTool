using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace AurixDesktop
{
    public sealed partial class McdMemoryReader
    {
        readonly HashSet<uint> debugOwnedTriggers=new HashSet<uint>();
        // MCD 1.1, installed DAS64/include/mcd_api.h: simple IP trigger and instruction stepping.
        // Hardware implementation is mandatory: never patch Flash to emulate a breakpoint.
        [StructLayout(LayoutKind.Sequential)]
        internal struct CodeTrigger
        {
            public uint Size,Type,Option,Action,ActionParameter,Modified,StateMask;
            public Address Start;
            public ulong Range;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct TriggerInfo { public uint Type,Option,Action,Triggers,States,Counters,Software; }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint StepControl(IntPtr handle,uint global,uint type,uint count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint QueryTriggerInfo(IntPtr handle,out TriggerInfo info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint CreateTrigger(IntPtr handle,ref CodeTrigger trigger,out uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint RemoveTrigger(IntPtr handle,uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate uint ReadTrigger(IntPtr handle,uint id,uint size,out CodeTrigger trigger);

        void RequireDebugConnection() { if(!Connected)throw new InvalidOperationException("请先连接目标板。"); }
        void WaitForDebug(string operation)
        {
            var timeout=DateTime.UtcNow.AddSeconds(2);
            do { if(QueryState()==3)return;Thread.Sleep(10); } while(DateTime.UtcNow<timeout);
            throw new InvalidOperationException(operation+"后未确认 CPU0 调试暂停，请检查看门狗或连接。");
        }
        public void DebugRun()
        {
            lock(gate)
            {
                RequireDebugConnection();
                // A nearby breakpoint may stop the core before a RUNNING state can be sampled.
                Check(Function<RunControl>("mcd_run_f")(core,0),"运行 CPU0");
            }
        }
        public void StepInstruction()
        {
            lock(gate)
            {
                RequireDebugConnection();if(QueryState()!=3)throw new InvalidOperationException("单步前请先暂停 CPU0。");
                Check(Function<StepControl>("mcd_step_f")(core,0,2,1),"CPU0 指令单步");WaitForDebug("单步");
            }
        }
        public void ResetAndHalt()
        {
            lock(gate)
            {
                RequireDebugConnection();var options=GetResetOptions();
                var selected=options.FirstOrDefault(o=>o.Item2.IndexOf("system",StringComparison.OrdinalIgnoreCase)>=0)
                    ??options.FirstOrDefault(o=>o.Item2.IndexOf("application",StringComparison.OrdinalIgnoreCase)>=0);
                if(selected==null)throw new InvalidOperationException("DAS 未报告系统/应用复位类型。");
                Check(Function<Reset>("mcd_rst_f")(core,selected.Item1,1),"复位并停机");WaitForDebug("复位");
                if(Trace!=null)Trace("调试复位并停机："+selected.Item2);
            }
        }
        public uint AddCodeBreakpoint(uint address)
        {
            lock(gate)
            {
                RequireDebugConnection();if(QueryState()!=3)throw new InvalidOperationException("设置硬件断点前请先暂停。");
                MemoryRange.Validate(address,2);if((address&1)!=0)throw new ArgumentException("断点地址必须为偶数。");
                TriggerInfo capabilities;Check(Function<QueryTriggerInfo>("mcd_qry_trig_info_f")(core,out capabilities),"查询硬件断点能力");
                if((capabilities.Type&1)==0||(capabilities.Option&1)==0||(capabilities.Action&1)==0)
                    throw new InvalidOperationException("目标未报告可用的硬件执行断点资源；请减少断点或检查调试器。");
                var trigger=new CodeTrigger{Size=(uint)Marshal.SizeOf(typeof(CodeTrigger)),Type=1,Option=1,Action=1,Start=new Address{Value=address,MemorySpace=space.Id}};
                uint previousCount=0;Check(Function<Query>("mcd_qry_trig_set_f")(core,0,ref previousCount,IntPtr.Zero),"检查已有硬件断点");
                uint id;Check(Function<CreateTrigger>("mcd_create_trig_f")(core,ref trigger,out id),"设置硬件断点 0x"+address.ToString("X8"));
                // Only clear an unidentifiable trigger set when it was empty immediately before our creation.
                if(id==0)
                {
                    if(previousCount==0){Check(Function<Close>("mcd_remove_trig_set_f")(core),"清理本窗口无法标识的首个断点");throw new InvalidOperationException("DAS 不支持独立断点 ID；本窗口断点已清理。当前目标不支持此调试方式。");}
                    throw new InvalidOperationException("DAS 返回不可单独移除的断点 ID=0；为保留已有断点，请用 MCD Basic Client 检查并清理。当前接口不支持此目标。");
                }
                debugOwnedTriggers.Add(id);
                try
                {
                    CodeTrigger actual;Check(Function<ReadTrigger>("mcd_qry_trig_f")(core,id,trigger.Size,out actual),"核对硬件断点");
                    if(actual.Type!=1||actual.Option!=1||actual.Action!=1||actual.Start.Value!=address||actual.Start.MemorySpace!=space.Id||actual.Start.AddressSpace!=0||actual.Start.AddressType!=0||actual.Range!=0||actual.StateMask!=0)
                        throw new InvalidOperationException("DAS 未设置精确的硬件执行断点，已拒绝近似断点。");
                    return id;
                }
                catch { RemoveCodeBreakpoint(id);throw; }
            }
        }
        public void RemoveCodeBreakpoint(uint id)
        {
            lock(gate){RequireDebugConnection();Check(Function<RemoveTrigger>("mcd_remove_trig_f")(core,id),"移除本窗口硬件断点");debugOwnedTriggers.Remove(id);}
        }
        internal void ClearDebugBreakpoints()
        {
            lock(gate)
            {
                if(debugOwnedTriggers.Count==0)return;
                RequireDebugConnection();if(QueryState()!=3)throw new InvalidOperationException("请先暂停 CPU0，以清除本窗口的硬件断点。");
                foreach(uint id in debugOwnedTriggers.ToArray())RemoveCodeBreakpoint(id);
            }
        }
    }
}
