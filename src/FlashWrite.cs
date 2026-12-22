using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AurixDesktop
{
    public sealed class FlashWritePlan
    {
        public uint Address { get; private set; }
        public byte[] Data { get; private set; }
        public uint SectorAddress { get; private set; }
        public int SectorLength { get; private set; }
        public bool Dflash { get; private set; }
        public const int MaximumLength=0x20000;
        public static byte[] ParseBytes(string text)
        {
            var compact=new StringBuilder();
            foreach(char c in text??"")
            {
                if(Char.IsWhiteSpace(c))continue;
                if(!Uri.IsHexDigit(c))throw new FormatException("数据只能包含 HEX 字节和空白，例如：44 33 22 11。");
                compact.Append(c);
                if(compact.Length>MaximumLength*2)throw new ArgumentException("单次最多写入 128 KB。");
            }
            if(compact.Length==0||compact.Length%2!=0)throw new FormatException("请输入完整的 HEX 字节，每字节两位。");
            string value=compact.ToString();var bytes=new byte[value.Length/2];
            for(int i=0;i<bytes.Length;i++)bytes[i]=Byte.Parse(value.Substring(i*2,2),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
            return bytes;
        }
        public static FlashWritePlan Create(uint address,byte[] data)
        {
            if(data==null||data.Length==0||data.Length>MaximumLength)throw new ArgumentException("写入数据长度必须为 1～128 KB。");
            // TC36x geometry is checked against the selected flasher's device config before connecting.
            ulong end=(ulong)address+(uint)data.Length;
            bool df=address>=0xAF000000&&end<=0xAF020000;
            bool pf=(address>=0xA0000000&&end<=0xA0200000)||(address>=0xA0300000&&end<=0xA0500000);
            if(!df&&!pf)throw new ArgumentException("仅支持 TC36x 的 PFlash 0/1 和 DFlash；请输入 A0000000/A0300000/AF000000 段地址，不支持 RAM、UCB 或地址空洞。");
            uint size=df?0x1000u:0x4000u,start=address/size*size;
            return new FlashWritePlan{Address=address,Data=(byte[])data.Clone(),Dflash=df,SectorAddress=start,SectorLength=checked((int)(((end+size-1)/size*size)-start))};
        }
        public void ValidateBackend(string executable)
        {
            if(!File.Exists(executable))throw new FileNotFoundException("未找到烧录组件，请在连接设置中选择 AURIXFlasher.exe。",executable);
            var json=new JavaScriptSerializer();
            var device=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(Path.GetDirectoryName(executable),"DeviceConfigs","TC36x_A_step.json"),Encoding.UTF8));
            var memories=((IEnumerable)device["memory"]).Cast<Dictionary<string,object>>();
            var flash=memories.Single(m=>(string)m["memoryName"]==(Dflash?"DataFlash":"ProgramFlash"));
            var sectors=((IEnumerable)flash["logicalSectors"]).Cast<Dictionary<string,object>>().ToList();
            uint size=Dflash?0x1000u:0x4000u;
            for(ulong at=SectorAddress;at<(ulong)SectorAddress+(uint)SectorLength;at+=size)
            {
                var sector=sectors.SingleOrDefault(s=>Convert.ToUInt32((string)s["sectorStartAddress"],16)==at);
                if(sector==null||(bool)sector["restricted"]||Convert.ToUInt32((string)sector["sectorEndAddress"],16)!=at+size-1||Convert.ToUInt32((string)sector["sectorSize"],16)!=size)
                    throw new InvalidDataException("烧录组件的扇区布局与写入范围不一致，未执行写入。");
            }
        }
        public string Summary {get{return "0x"+Address.ToString("X8")+" · "+Data.Length+" B（HEX "+Data.Length.ToString("X")+"）\r\n涉及扇区：0x"+SectorAddress.ToString("X8")+"～0x"+((ulong)SectorAddress+(uint)SectorLength-1).ToString("X8");}}
    }

    public sealed class FlashWriteResult
    {
        public bool Written;
        public string BackupDirectory;
        public byte[] Readback;
    }

    public sealed class FlashWriteService
    {
        readonly Func<IStartupFlagDevice> open;
        readonly Func<FlashStep,Task<int>> execute;
        readonly Action<string> output;
        public FlashWriteService(Func<IStartupFlagDevice> target,Func<FlashStep,Task<int>> runner,Action<string> log){open=target;execute=runner;output=log;}
        public async Task<FlashWriteResult> WriteAsync(FlashWritePlan request,int port,string logRoot)
        {
            // DFlash is backed up and checked as a complete bank, as in the existing startup-flag flow.
            uint backupAddress=request.Dflash?0xAF000000:request.SectorAddress;
            int backupLength=request.Dflash?0x20000:request.SectorLength;
            int offset=checked((int)(request.Address-backupAddress));
            string folder=Path.Combine(logRoot,"flash-write-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));
            Directory.CreateDirectory(folder);
            Action<string> log=line=>{output(line);File.AppendAllText(Path.Combine(folder,"write-audit.txt"),DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+line+Environment.NewLine,Encoding.UTF8);};
            log(request.Summary+"\r\n数据 SHA-256："+MemoryDump.Hash(request.Data)+"\r\n备份目录："+folder);
            byte[] before=null,expected=null;bool same=false;
            await Task.Run(()=>{
                using(var device=open())
                {
                    if(device.Description.IndexOf("TC36",StringComparison.OrdinalIgnoreCase)<0)throw new InvalidOperationException("此写入布局仅支持 TC36x，未执行暂停或写入。");
                    byte[] current=device.Read(request.Address,request.Data.Length);
                    if(current.Length!=request.Data.Length)throw new IOException("写入区域读取不完整，未执行擦写。");
                    if(current.SequenceEqual(request.Data)){same=true;log("目标数据已相同，跳过暂停、擦除和编程。");return;}
                    uint state=device.State();if(state==1||state==2)device.Pause();
                    if(device.State()!=3)throw new IOException("CPU0 未确认调试暂停，未执行擦写。");
                    before=device.Read(backupAddress,backupLength);
                    if(before.Length!=backupLength||!before.SequenceEqual(device.Read(backupAddress,backupLength)))throw new IOException("备份不完整或连续两次读取不一致，未执行擦写。CPU0 保持当前状态。");
                    File.WriteAllBytes(Path.Combine(folder,"before.bin"),before);
                    File.WriteAllText(Path.Combine(folder,"backup-info.txt"),"Address="+backupAddress.ToString("X8")+"\r\nLength="+backupLength.ToString("X")+"\r\nSHA256="+MemoryDump.Hash(before)+"\r\n"+device.Description,Encoding.UTF8);
                    expected=(byte[])before.Clone();Buffer.BlockCopy(request.Data,0,expected,offset,request.Data.Length);
                    int sectorOffset=checked((int)(request.SectorAddress-backupAddress));
                    File.WriteAllText(Path.Combine(folder,"sectors-before.hex"),MemoryDump.IntelHex(request.SectorAddress,before.Skip(sectorOffset).Take(request.SectorLength).ToArray()),Encoding.ASCII);
                    File.WriteAllText(Path.Combine(folder,"sectors-updated.hex"),MemoryDump.IntelHex(request.SectorAddress,expected.Skip(sectorOffset).Take(request.SectorLength).ToArray()),Encoding.ASCII);
                    log("备份完成；保留涉及扇区内的其他字节。CPU0 已暂停。");
                }
            });
            if(same)return new FlashWriteResult{Written=false,Readback=(byte[])request.Data.Clone(),BackupDirectory=folder};
            var preflight=Step(request,port,folder,false);
            if(await execute(preflight)!=0)throw new IOException("写入前地址映射/原数据校验失败，未执行擦写。备份："+folder);
            if(await execute(Step(request,port,folder,true))!=0)throw new IOException("Flash 编程失败，请检查日志及备份："+folder);
            await Task.Run(()=>{
                using(var device=open())
                {
                    byte[] after=device.Read(backupAddress,backupLength);File.WriteAllBytes(Path.Combine(folder,"after.bin"),after);
                    if(!after.SequenceEqual(expected))throw new IOException("Flash 回读与预期不一致，不能判定写入成功。备份："+folder);
                    if(device.State()!=3)throw new IOException("回读正确，但 CPU0 未保持调试暂停，请检查目标板状态。备份："+folder);
                    log("写入及回读校验通过；备份范围内除目标数据外的 "+(backupLength-request.Data.Length)+" B 保持一致。烧写器已使用 RAM 和执行现场，请点击“复位运行”重新启动应用。");
                }
            });
            return new FlashWriteResult{Written=true,Readback=expected.Skip(offset).Take(request.Data.Length).ToArray(),BackupDirectory=folder};
        }
        static FlashStep Step(FlashWritePlan request,int port,string folder,bool program)
        {
            string log=Path.Combine(folder,program?"program.xml":"mapping-verify.xml");
            return new FlashStep{Name=program?"写入 Flash":"校验 Flash 地址及原数据",DflashProfile=request.Dflash,RequireFlashStages=true,Log=log,Arguments=new List<string>{"-id",port.ToString(CultureInfo.InvariantCulture),"-hex",Path.Combine(folder,program?"sectors-updated.hex":"sectors-before.hex"),"-erase",program?"on":"off","-prog",program?"on":"off","-ver","on","-ucb","off","-connect","6","-start","off","-log",log}};
        }
    }
}
