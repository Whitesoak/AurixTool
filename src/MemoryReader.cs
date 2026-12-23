using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace AurixDesktop
{
    public sealed class DasServiceInfo
    {
        public int Index {get;set;}
        public string Name {get;set;}
        public string Hardware {get;set;}
        public bool Running {get;set;}
        public int Systems {get;set;}
        public int Devices {get;set;}
        public int Cores {get;set;}
        public string Error {get;set;}
    }
    // Native layouts and C calling convention follow the installed Infineon DAS64/include/mcd_api.h (MCD 1.1).
    // Memory transactions are READ-only. Explicit CPU0 pause/resume use mcd_stop_f/mcd_run_f;
    // connection, diagnostics and memory reads never call run control. No reset or memory-write API.
    public sealed partial class McdMemoryReader : IDisposable
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Ansi)]
        public struct Connection
        {
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Host;
            public uint ServerPort;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string ServerKey;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string SystemKey;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string DeviceKey;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string System;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string SystemInstance;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Hardware;
            public uint DeviceType;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Device;
            public uint DeviceId;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Core;
            public uint CoreType,CoreId;
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Ansi)] struct ServerInfo
        {
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string Name;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string SystemInstance;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string Hardware;
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Ansi)] public struct MemorySpace
        {
            public uint Id;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Name;
            public uint Type,BitsPerMau;
            public byte Invariance;
            public uint Endian;
            public ulong Minimum,Maximum;
            public uint Blocks,Options,ReadMask,WriteMask;
        }
        [StructLayout(LayoutKind.Sequential)]public struct Address {public ulong Value;public uint MemorySpace,AddressSpace,AddressType;}
        [StructLayout(LayoutKind.Sequential)]public struct Transaction
        {
            public Address Address;public uint Access,Options;public byte Width,CoreMode;public IntPtr Data;public uint Bytes,BytesOk;
        }
        [StructLayout(LayoutKind.Sequential)]struct TransactionList {public IntPtr Transactions;public uint Count,CountOk;}
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Ansi)]public struct RegisterGroup
        {
            public uint Id;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Name;public uint Count;
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Ansi)]public struct RegisterInfo
        {
            public Address Address;public uint Group;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Name;
            public uint Bits,ReadMask,WriteMask,ReadSideEffects,WriteSideEffects,Type,Thread;
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint Initialize(IntPtr version,IntPtr implementation);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate void Exit();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Ansi)]delegate uint Servers(string host,uint running,uint start,ref uint count,IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Ansi)]delegate uint OpenServer(string key,string config,out IntPtr server);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint Close(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint Systems(uint start,ref uint count,IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint Children(ref Connection parent,uint start,ref uint count,IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint OpenCore(ref Connection info,out IntPtr core);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint Query(IntPtr core,uint start,ref uint count,IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint Execute(IntPtr core,ref TransactionList list);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate void ErrorInfo(IntPtr core,IntPtr info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint StateInfo(IntPtr core,IntPtr state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint RegisterMap(IntPtr core,uint group,uint start,ref uint count,IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint RunControl(IntPtr core,uint global);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint ResetClasses(IntPtr core,out uint classes);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint ResetInfo(IntPtr core,byte resetClass,IntPtr info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint Reset(IntPtr core,uint classes,uint halt);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr LoadLibraryEx(string path,IntPtr reserved,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Ansi,SetLastError=true)]static extern IntPtr GetProcAddress(IntPtr module,string name);
        [DllImport("kernel32.dll")]static extern bool FreeLibrary(IntPtr module);
        readonly object gate=new object();IntPtr library,server,core;bool initialized;
        Initialize init;Exit exit;Servers servers;OpenServer openServer;Close closeServer,closeCore;Systems systems;Children devices,cores;OpenCore openCore;Query spaces;Execute execute;ErrorInfo error;StateInfo state;
        MemorySpace space;
        RegisterInfo? pcRegister;
        RunControl stopControl,runControl;
        public bool Connected { get {return core!=IntPtr.Zero;} }
        public string Description {get;private set;}
        public uint CoreState {get;private set;}
        public Action<string> Trace {get;set;}
        public static string ConfiguredLibrary {get;set;}
        public static string ConfiguredServerName {get;set;}
        public static string ConfiguredServerHardware {get;set;}
        public List<MemorySpace> Spaces {get;private set;}
        T Function<T>(string name) where T:class
        {
            IntPtr address=GetProcAddress(library,name);if(address==IntPtr.Zero)throw new InvalidOperationException("DAS 接口缺少 "+name);
            return Marshal.GetDelegateForFunctionPointer(address,typeof(T)) as T;
        }
        public static string FindLibrary()
        {
            if(!String.IsNullOrWhiteSpace(ConfiguredLibrary)&&File.Exists(ConfiguredLibrary))return Path.GetFullPath(ConfiguredLibrary);
            return FindInstalledLibrary();
        }
        public static string FindInstalledLibrary()
        {
            string path=DasLocator.FindInstalledLibrary();
            if(path!=null)return path;
            throw new InvalidOperationException("未找到 DAS 的 mcdxdas.dll，请先安装 DAS。读取功能需要本机 DAS 驱动。");
        }
        void Load()
        {
            if(library!=IntPtr.Zero)return;
            string path=FindLibrary();if(Trace!=null)Trace("DAS library: "+path);
            library=LoadLibraryEx(path,IntPtr.Zero,8);
            if(library==IntPtr.Zero)throw new InvalidOperationException("无法加载 DAS 接口，错误码 "+Marshal.GetLastWin32Error());
            init=Function<Initialize>("mcd_initialize_f");exit=Function<Exit>("mcd_exit_f");servers=Function<Servers>("mcd_qry_servers_f");
            openServer=Function<OpenServer>("mcd_open_server_f");closeServer=Function<Close>("mcd_close_server_f");systems=Function<Systems>("mcd_qry_systems_f");
            devices=Function<Children>("mcd_qry_devices_f");cores=Function<Children>("mcd_qry_cores_f");openCore=Function<OpenCore>("mcd_open_core_f");closeCore=Function<Close>("mcd_close_core_f");
            spaces=Function<Query>("mcd_qry_mem_spaces_f");execute=Function<Execute>("mcd_execute_txlist_f");error=Function<ErrorInfo>("mcd_qry_error_info_f");state=Function<StateInfo>("mcd_qry_state_f");
        }
        void Check(uint code,string operation)
        {
            if(code==0)return;
            IntPtr buffer=Marshal.AllocHGlobal(300);try{
                error(core,buffer);string message=Marshal.PtrToStringAnsi(IntPtr.Add(buffer,12));
                throw new InvalidOperationException(operation+"失败（"+code+"）："+message);
            }finally{Marshal.FreeHGlobal(buffer);}
        }
        delegate uint GetItems(ref uint count,IntPtr data);
        List<T> Items<T>(GetItems get,string label) where T:struct
        {
            if(Trace!=null)Trace(label+"：查询数量");
            uint count=0;Check(get(ref count,IntPtr.Zero),label);
            if(Trace!=null)Trace(label+"：数量="+count);
            if(count>4096)throw new InvalidOperationException(label+"返回数量异常");
            var result=new List<T>();if(count==0)return result;
            uint capacity=count;int size=Marshal.SizeOf(typeof(T));IntPtr buffer=Marshal.AllocHGlobal(checked(size*(int)count));
            try{Check(get(ref count,buffer),label);if(count>capacity)throw new InvalidOperationException(label+"的设备列表发生变化，请重连。");for(int i=0;i<count;i++)result.Add((T)Marshal.PtrToStructure(IntPtr.Add(buffer,i*size),typeof(T)));return result;}
            finally{Marshal.FreeHGlobal(buffer);}
        }
        void InitializeMcd()
        {
            IntPtr version=Marshal.AllocHGlobal(36),implementation=Marshal.AllocHGlobal(128);
            try{Marshal.Copy(new byte[36],0,version,36);Marshal.WriteInt16(version,0,1);Marshal.WriteInt16(version,2,1);
                var author=System.Text.Encoding.ASCII.GetBytes("SPRINT Release\0");Marshal.Copy(author,0,IntPtr.Add(version,4),author.Length);
                Check(init(version,implementation),"初始化 MCD");initialized=true;}
            finally{Marshal.FreeHGlobal(version);Marshal.FreeHGlobal(implementation);}
        }
        List<ServerInfo> AvailableServers()
        {
            var running=Items<ServerInfo>((ref uint n,IntPtr data)=>servers("localhost",1,0,ref n,data),"枚举运行中的 DAS 服务");
            List<ServerInfo> installed;
            try{installed=Items<ServerInfo>((ref uint n,IntPtr data)=>servers("localhost",0,0,ref n,data),"枚举已安装的 DAS 服务");}
            catch{if(running.Count==0)throw;installed=new List<ServerInfo>();}
            var result=new List<ServerInfo>(running);
            foreach(var item in installed)
                if(!result.Any(x=>String.Equals(x.Name,item.Name,StringComparison.OrdinalIgnoreCase)&&
                    String.Equals(x.Hardware,item.Hardware,StringComparison.OrdinalIgnoreCase)))result.Add(item);
            return result;
        }
        static string ServerConfig(ServerInfo info)
        {
            string config="McdHostName=\"localhost\" McdServerName=\""+info.Name+"\"";
            if(!String.IsNullOrEmpty(info.Hardware))config+=" McdAccHw=\""+info.Hardware+"\"";
            return config;
        }
        public List<DasServiceInfo> ScanServices()
        {
            lock(gate)
            {
                if(Connected)throw new InvalidOperationException("Disconnect DAS before scanning services.");
                Load();
                try
                {
                    InitializeMcd();
                    var running=Items<ServerInfo>((ref uint n,IntPtr data)=>servers("localhost",1,0,ref n,data),"枚举运行中的 DAS 服务");
                    var available=AvailableServers();var result=new List<DasServiceInfo>();
                    for(int i=0;i<available.Count;i++)
                    {
                        var item=available[i];var row=new DasServiceInfo{Index=i,Name=item.Name,Hardware=item.Hardware,
                            Running=running.Any(x=>String.Equals(x.Name,item.Name,StringComparison.OrdinalIgnoreCase)&&
                                String.Equals(x.Hardware,item.Hardware,StringComparison.OrdinalIgnoreCase))};
                        result.Add(row);
                        try
                        {
                            Check(openServer("",ServerConfig(item),out server),"打开 DAS 服务");
                            var found=Items<Connection>((ref uint n,IntPtr data)=>systems(0,ref n,data),"枚举系统");
                            row.Systems=found.Count;
                            foreach(var systemValue in found)
                            {
                                var system=systemValue;
                                var foundDevices=Items<Connection>((ref uint n,IntPtr data)=>devices(ref system,0,ref n,data),"枚举芯片");
                                row.Devices+=foundDevices.Count;
                                foreach(var deviceValue in foundDevices)
                                {
                                    var device=deviceValue;
                                    row.Cores+=Items<Connection>((ref uint n,IntPtr data)=>cores(ref device,0,ref n,data),"枚举内核").Count;
                                }
                            }
                        }
                        catch(Exception exception){row.Error=exception.Message;}
                        finally{if(server!=IntPtr.Zero){closeServer(server);server=IntPtr.Zero;}}
                    }
                    return result;
                }
                finally{Disconnect();}
            }
        }
        public void Connect(int port)
        {
            lock(gate)
            {
                if(Connected)return;Load();
                InitializeMcd();
                try
                {
                    var available=AvailableServers();
                    if(Trace!=null)for(int i=0;i<available.Count;i++)Trace("DAS["+i+"]: "+available[i].Name+" / "+available[i].Hardware);
                    ServerInfo selected;
                    if(!String.IsNullOrWhiteSpace(ConfiguredServerName))
                    {
                        var matches=available.Where(x=>String.Equals(x.Name,ConfiguredServerName,StringComparison.OrdinalIgnoreCase)&&
                            String.Equals(x.Hardware??"",ConfiguredServerHardware??"",StringComparison.OrdinalIgnoreCase)).ToList();
                        if(matches.Count==0)throw new InvalidOperationException("未找到已选择的 DAS 服务："+ConfiguredServerName+" / "+ConfiguredServerHardware+"。请在 Settings 中重新扫描。");
                        selected=matches[0];
                    }
                    else
                    {
                        if(port<0||port>=available.Count)throw new InvalidOperationException("未找到 DAS 端口 "+port+"。当前可用连接数量："+available.Count+"。");
                        selected=available[port];
                    }
                    if(Trace!=null)Trace("选择服务器："+selected.Name+" / "+selected.Hardware);
                    string config=ServerConfig(selected);
                    if(Trace!=null)Trace("准备打开服务器");Check(openServer("",config,out server),"连接 DAS 服务器");if(Trace!=null)Trace("服务器已打开");
                    var allSystems=Items<Connection>((ref uint n,IntPtr data)=>systems(0,ref n,data),"枚举系统");
                    if(allSystems.Count==0)throw new InvalidOperationException("DAS 服务已打开，但目标系统数为 0；尚未探测到 MCU。请检查板卡供电和复位、调试口连接，并用 MCD Basic Client 对照。当前服务："+selected.Name+" / "+selected.Hardware);
                    var allCores=new List<Connection>();
                    int deviceCount=0;
                    foreach(var systemValue in allSystems)
                    {
                        var system=systemValue;
                        var allDevices=Items<Connection>((ref uint n,IntPtr data)=>devices(ref system,0,ref n,data),"枚举芯片");
                        deviceCount+=allDevices.Count;
                        foreach(var deviceValue in allDevices){var device=deviceValue;allCores.AddRange(Items<Connection>((ref uint n,IntPtr data)=>cores(ref device,0,ref n,data),"枚举内核"));}
                    }
                    if(deviceCount==0)throw new InvalidOperationException("DAS 发现目标系统，但芯片设备数为 0；请检查目标芯片与调试口、DAS 目标配置。当前服务："+selected.Name+" / "+selected.Hardware);
                    if(allCores.Count==0)throw new InvalidOperationException("DAS 发现 "+deviceCount+" 个芯片设备，但内核数为 0；请检查芯片型号、调试访问权限和 DAS 版本。当前服务："+selected.Name+" / "+selected.Hardware);
                    var chosen=allCores.FirstOrDefault(c=>c.CoreType==44&&(c.Core.Contains("0")||c.Core.IndexOf("CPU0",StringComparison.OrdinalIgnoreCase)>=0));
                    if(String.IsNullOrEmpty(chosen.Core))chosen=allCores.FirstOrDefault(c=>c.CoreType==44);
                    if(String.IsNullOrEmpty(chosen.Core))throw new InvalidOperationException("当前设备不是可识别的 TriCore 内核。");
                    Check(openCore(ref chosen,out core),"连接 MCU");
                    Spaces=Items<MemorySpace>((ref uint n,IntPtr data)=>spaces(core,0,ref n,data),"读取地址空间");
                    var possible=Spaces.Where(s=>(s.Type&9)==0&&s.BitsPerMau==8).ToList();
                    if(possible.Count==0)throw new InvalidOperationException("没有可读取的字节地址空间。");
                    space=possible.OrderByDescending(s=>s.Maximum-s.Minimum).First();
                    Description=chosen.Device+" / "+chosen.Core+" / "+chosen.Hardware;
                    CoreState=QueryState();
                }
                catch{Disconnect();throw;}
            }
        }
        public uint QueryState()
        {
            lock(gate){if(!Connected)return 0;IntPtr buffer=Marshal.AllocHGlobal(528);try{Check(state(core,buffer),"读取运行状态");return (uint)Marshal.ReadInt32(buffer);}finally{Marshal.FreeHGlobal(buffer);}}
        }
        public uint ReadProgramCounter()
        {
            lock(gate)
            {
                if(!Connected)throw new InvalidOperationException("请先连接目标板。");
                if(!pcRegister.HasValue)
                {
                    var groupsFn=Function<Query>("mcd_qry_reg_groups_f");var map=Function<RegisterMap>("mcd_qry_reg_map_f");
                    var groups=Items<RegisterGroup>((ref uint n,IntPtr data)=>groupsFn(core,0,ref n,data),"枚举寄存器组");
                    foreach(var group in groups)
                    {
                        var registers=Items<RegisterInfo>((ref uint n,IntPtr data)=>map(core,group.Id,0,ref n,data),"枚举寄存器 "+group.Name);
                        var match=registers.FirstOrDefault(r=>String.Equals(r.Name,"PC",StringComparison.OrdinalIgnoreCase)&&r.Bits==32&&r.ReadSideEffects==0);
                        if(!String.IsNullOrEmpty(match.Name)){pcRegister=match;break;}
                    }
                    if(!pcRegister.HasValue)throw new InvalidOperationException("当前 MCD 实现没有提供可安全读取的 32 位 PC 寄存器。");
                }
                IntPtr dataBuffer=Marshal.AllocHGlobal(4),tx=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Transaction)));
                try{
                    var transaction=new Transaction{Address=pcRegister.Value.Address,Access=1,Width=4,Data=dataBuffer,Bytes=4};
                    Marshal.StructureToPtr(transaction,tx,false);var list=new TransactionList{Transactions=tx,Count=1};Check(execute(core,ref list),"读取 PC（运行中可能不支持，请手动暂停后再试）");
                    transaction=(Transaction)Marshal.PtrToStructure(tx,typeof(Transaction));
                    if(list.CountOk!=1||transaction.BytesOk!=4)throw new IOException("PC 读取不完整，未显示无效的指令地址。");
                    return unchecked((uint)Marshal.ReadInt32(dataBuffer));
                }finally{Marshal.FreeHGlobal(dataBuffer);Marshal.FreeHGlobal(tx);}
            }
        }
        readonly Dictionary<string,RegisterInfo> debugRegisters=new Dictionary<string,RegisterInfo>(StringComparer.OrdinalIgnoreCase);
        public uint ReadAddressRegister11(){return ReadDebugRegister("A11");}
        internal uint ReadDebugRegister(string name)
        {
            lock(gate)
            {
                if(!Connected||QueryState()!=3)throw new InvalidOperationException("CPU0 must be halted before reading "+name+".");
                RegisterInfo found;
                if(!debugRegisters.TryGetValue(name,out found))
                {
                    var groupsFn=Function<Query>("mcd_qry_reg_groups_f");var map=Function<RegisterMap>("mcd_qry_reg_map_f");
                    var groups=Items<RegisterGroup>((ref uint n,IntPtr data)=>groupsFn(core,0,ref n,data),"enumerate register groups");
                    found=new RegisterInfo();
                    foreach(var group in groups)
                    {
                        var registers=Items<RegisterInfo>((ref uint n,IntPtr data)=>map(core,group.Id,0,ref n,data),"enumerate registers");
                        // Cache descriptors, never values. Preserve the first safe match across groups.
                        foreach(var r in registers)
                            if(r.Bits==32&&r.ReadSideEffects==0&&!String.IsNullOrEmpty(r.Name)&&!debugRegisters.ContainsKey(r.Name))
                                debugRegisters.Add(r.Name,r);
                        if(debugRegisters.TryGetValue(name,out found))break;
                    }
                    if(String.IsNullOrEmpty(found.Name))throw new InvalidOperationException("MCD does not expose a safe CPU0 "+name+" register.");
                }
                IntPtr buffer=Marshal.AllocHGlobal(4),tx=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Transaction)));
                try
                {
                    var transaction=new Transaction{Address=found.Address,Access=1,Width=4,Data=buffer,Bytes=4};
                    Marshal.StructureToPtr(transaction,tx,false);var list=new TransactionList{Transactions=tx,Count=1};
                    Check(execute(core,ref list),"read CPU0 "+name);
                    transaction=(Transaction)Marshal.PtrToStructure(tx,typeof(Transaction));
                    if(list.CountOk!=1||transaction.BytesOk!=4)throw new IOException(name+" register read was incomplete.");
                    return unchecked((uint)Marshal.ReadInt32(buffer));
                }
                finally{Marshal.FreeHGlobal(buffer);Marshal.FreeHGlobal(tx);}
            }
        }
        // global=0 intentionally controls CPU0 only. Other cores and external watchdogs continue independently.
        public uint SetPaused(bool paused)
        {
            lock(gate)
            {
                if(!Connected)throw new InvalidOperationException("请先连接目标板。");
                if(paused&&stopControl==null)stopControl=Function<RunControl>("mcd_stop_f");
                if(!paused&&runControl==null)runControl=Function<RunControl>("mcd_run_f");
                var control=paused?stopControl:runControl;Check(control(core,0),paused?"暂停 CPU0":"继续 CPU0");
                uint expected=paused?3u:1u,current=0;var deadline=DateTime.UtcNow.AddSeconds(2);
                do{current=QueryState();if(current==expected){CoreState=current;if(Trace!=null)Trace(paused?"用户请求：CPU0 已暂停。":"用户请求：CPU0 已继续运行。");return current;}Thread.Sleep(20);}while(DateTime.UtcNow<deadline);
                throw new InvalidOperationException("已发送"+(paused?"暂停":"继续")+"请求，但 CPU0 未保持预期状态；当前状态="+current+"。请检查看门狗、复位或其他调试客户端。");
            }
        }
        public List<Tuple<uint,string>> GetResetOptions()
        {
            lock(gate)
            {
                if(!Connected)throw new InvalidOperationException("请先连接目标板。");
                uint available;Check(Function<ResetClasses>("mcd_qry_rst_classes_f")(core,out available),"查询复位能力");
                var info=Function<ResetInfo>("mcd_qry_rst_class_info_f");var options=new List<Tuple<uint,string>>();IntPtr buffer=Marshal.AllocHGlobal(260);
                try{for(byte bit=0;bit<32;bit++)if((available&(1u<<bit))!=0){Marshal.Copy(new byte[260],0,buffer,260);Check(info(core,bit,buffer),"查询复位类型");uint vector=unchecked((uint)Marshal.ReadInt32(buffer));if(vector==0||(vector&available)!=vector)throw new InvalidOperationException("DAS 返回无效复位向量。");options.Add(Tuple.Create(vector,Marshal.PtrToStringAnsi(IntPtr.Add(buffer,4))));}return options;}
                finally{Marshal.FreeHGlobal(buffer);}
            }
        }
        public void ResetAndRun()
        {
            lock(gate)
            {
                var options=GetResetOptions();var selected=options.FirstOrDefault(o=>o.Item2.IndexOf("system",StringComparison.OrdinalIgnoreCase)>=0);
                if(selected==null)selected=options.FirstOrDefault(o=>o.Item2.IndexOf("application",StringComparison.OrdinalIgnoreCase)>=0);
                if(selected==null)throw new InvalidOperationException("DAS 未报告明确的系统/应用复位类型，未自动复位。请手动重新上电。");
                Check(Function<Reset>("mcd_rst_f")(core,selected.Item1,0),"复位运行");if(Trace!=null)Trace("复位运行请求："+selected.Item2+"，vector=0x"+selected.Item1.ToString("X"));
            }
        }
        public byte[] Read(uint address,int length,Action<int,int> progress,CancellationToken cancellation)
        {
            MemoryRange.Validate(address,length);
            lock(gate)
            {
                if(!Connected)throw new InvalidOperationException("请先连接目标板。");
                byte[] result=new byte[length];IntPtr data=Marshal.AllocHGlobal(16384),tx=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Transaction)));
                try
                {
                    for(int offset=0;offset<length;)
                    {
                        cancellation.ThrowIfCancellationRequested();int size=Math.Min(16384,length-offset);
                        var transaction=new Transaction {Address=new Address{Value=(ulong)address+(uint)offset,MemorySpace=space.Id},Access=1,Options=space.Options&2,Data=data,Bytes=(uint)size};
                        Marshal.StructureToPtr(transaction,tx,false);var list=new TransactionList{Transactions=tx,Count=1};
                        Check(execute(core,ref list),"读取 0x"+((ulong)address+(uint)offset).ToString("X8"));
                        transaction=(Transaction)Marshal.PtrToStructure(tx,typeof(Transaction));
                        if(list.CountOk!=1||transaction.BytesOk!=size)throw new IOException("读取不完整，块地址 0x"+((ulong)address+(uint)offset).ToString("X8")+"，请求 "+size+" B，返回 "+transaction.BytesOk+" B，完成事务 "+list.CountOk+"/1。未将缺失数据替换为 00 或 FF。");
                        Marshal.Copy(data,result,offset,size);offset+=size;if(progress!=null)progress(offset,length);
                    }
                    return result;
                }
                finally{Marshal.FreeHGlobal(data);Marshal.FreeHGlobal(tx);}
            }
        }
        public void Disconnect()
        {
            lock(gate)
            {
                if(core!=IntPtr.Zero){closeCore(core);core=IntPtr.Zero;}
                if(server!=IntPtr.Zero){closeServer(server);server=IntPtr.Zero;}
                if(initialized){exit();initialized=false;}
                pcRegister=null;debugRegisters.Clear();Description=null;if(Trace!=null)Trace("DAS 连接已清理（未改变 CPU 运行状态）");
            }
        }
        public void Dispose(){Disconnect();/* DAS owns worker threads; keep its module mapped until process exit. */}
    }
    public static class MemoryRange
    {
        public static void Validate(uint start,int length)
        {
            if(length<=0||length>8*1024*1024)throw new ArgumentException("读取长度应为 1 字节至 8 MB。");
            ulong end=(ulong)start+(uint)length;
            uint[,] ranges={{0x80000000,0x80200000},{0x80300000,0x80500000},{0xA0000000,0xA0200000},{0xA0300000,0xA0500000},
                {0xAF000000,0xAF020000},{0x60000000,0x60030000},{0x70000000,0x70030000},{0x90000000,0x90020000},{0xB0000000,0xB0020000}};
            for(int i=0;i<ranges.GetLength(0);i++)if(start>=ranges[i,0]&&end<=ranges[i,1])return;
            throw new ArgumentException("请选择 TC36x 的有效 PFlash、DFlash 或 RAM 区间；不读取外设寄存器或地址空洞。");
        }
    }
}
