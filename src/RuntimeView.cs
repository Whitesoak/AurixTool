using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AurixDesktop
{
    public sealed partial class MemoryView
    {
        readonly RichTextBox diagnosticReport=new RichTextBox(),assembly=new RichTextBox();
        readonly Label executionState=Theme.Label("尚未采样 CPU0 执行位置",11,false,Theme.Blue);
        readonly TextBox codeAddress=new TextBox();
        Control BuildDiagnostic()
        {
            var grid=Grid(1,3);grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var hint=Theme.Label("测试只查询连接、状态、PC 和少量内存，不自动暂停或复位 MCU。",11,false,Theme.Ink);hint.AutoSize=true;hint.Dock=DockStyle.Fill;grid.Controls.Add(hint,0,0);
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=new Padding(0,5,0,5)};buttons.Controls.Add(Action("开始测试",async(s,e)=>await TestConnectionAsync()));grid.Controls.Add(buttons,0,1);
            ConfigureOutput(diagnosticReport);diagnosticReport.Name="ConnectionReport";diagnosticReport.Text="点击“开始测试”，逐项检查：\n\n1. 本机 MCD 驱动\n2. DAS 服务器、调试器、目标内核\n3. CPU0 运行状态与 PC 可读性\n4. 少量 PFlash / DFlash 数据\n\n连接链路：上位机 → MCD → DAS / TAS → USB 调试器 → MCU 调试端口。\n底层 DAP/JTAG 模式由调试器配置；此接口不报告时将标注未知。";grid.Controls.Add(diagnosticReport,0,2);return grid;
        }
        public async Task TestConnectionAsync()
        {
            await Work(async()=>{
                diagnosticReport.Clear();int failed=0;Action<string> line=text=>{diagnosticReport.AppendText(text+Environment.NewLine);log(text);};
                line("连接链路：上位机 → 官方 MCD → DAS / UDAS / TAS → USB 调试器 → MCU 调试端口");
                line("底层 DAP/JTAG 模式：当前 MCD 接口未报告，不能仅凭调试器名称判定。");
                line("驱动："+McdMemoryReader.FindLibrary());
                if(!reader.Connected)await Task.Run(()=>reader.Connect(preferences.DasPort));
                connect.Text="断开连接";line("目标："+reader.Description);line("服务器：localhost；DAS 设备索引："+preferences.DasPort);
                uint before=await Task.Run(()=>reader.QueryState());line("读取前："+State(before));ShowConnection(before);
                try{uint pc=await Task.Run(()=>reader.ReadProgramCounter());line("PC 寄存器：0x"+pc.ToString("X8")+"（运行时可能为最近停机值）");}catch(Exception ex){line("PC 查询不可用："+ex.Message);failed++;}
                foreach(uint start in new uint[]{0xA0000000,0xAF000000})
                {
                    operation.Text="当前操作：连接测试 · 读取 0x"+start.ToString("X8");
                    try{byte[] bytes=await Task.Run(()=>reader.Read(start,16,null,CancellationToken.None));line("读取 0x"+start.ToString("X8")+"：成功 · "+BitConverter.ToString(bytes).Replace('-',' '));}
                    catch(Exception ex){line("读取 0x"+start.ToString("X8")+"：失败 · "+ex.Message);failed++;}
                }
                uint after=await Task.Run(()=>reader.QueryState());line("读取后："+State(after));ShowConnection(after);
                line(failed==0?"结果：连接、状态查询、PC 与抽样内存读取均成功。":"结果：目标已连接；有 "+failed+" 项查询/读取未成功，详见上方，不代表 USB 整体断开。");
                line("本次测试没有调用停止、继续、复位、擦除或编程命令。");result.Text="连接测试完成 · "+DateTime.Now.ToString("HH:mm:ss");
            },false,"逐项测试 MCU 连接");
        }
        Control BuildExecution()
        {
            var grid=Grid(1,4);grid.MinimumSize=new Size(0,260);grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};
            buttons.Controls.Add(Action("刷新 PC",async(s,e)=>await RefreshExecutionAsync(true)));buttons.Controls.Add(Action("暂停 CPU0",async(s,e)=>await ChangeExecution(true)));buttons.Controls.Add(Action("继续 CPU0",async(s,e)=>await ChangeExecution(false)));
            var restart=Action("复位运行",async(s,e)=>await RestartExecutionAsync());restart.Name="ResetAndRun";buttons.Controls.Add(restart);
            buttons.Controls.Add(Caption("地址 HEX"));Input(codeAddress,"");codeAddress.Name="CodeAddress";codeAddress.Width=105;operations.Add(codeAddress);buttons.Controls.Add(codeAddress);buttons.Controls.Add(Action("查看汇编",async(s,e)=>await RefreshExecutionAsync(false)));
            foreach(var button in buttons.Controls.OfType<ModernButton>())button.Width=112;
            var import=new LinkLabel{Text="导入 ELF",AutoSize=true,Font=Theme.Font(10),LinkColor=Theme.Blue,Margin=new Padding(0,12,8,0)};import.LinkClicked+=async(s,e)=>await PickElf();operations.Add(import);buttons.Controls.Add(import);
            var bundled=Theme.Label("反汇编器已内置",10,false,Theme.Muted);bundled.Name="BundledDisassembler";bundled.AutoSize=true;bundled.Margin=new Padding(0,12,0,0);buttons.Controls.Add(bundled);
            grid.Controls.Add(buttons,0,0);
            executionState.Name="ExecutionState";executionState.AutoSize=true;executionState.Dock=DockStyle.Fill;executionState.Margin=new Padding(0,3,0,4);grid.Controls.Add(executionState,0,1);
            ConfigureOutput(assembly);assembly.Name="AssemblyOutput";assembly.Text="连接后点击“刷新 PC”。\n读取板上 PC 地址后的 32 字节，并以 TriCore 1.6.2 指令集反汇编。\n\n也可填入代码地址，独立查看该地址的板上汇编。\n导入匹配的 ELF 后，会显示该地址所属函数。";grid.Controls.Add(assembly,0,2);
            var note=Theme.Label("暂停/继续仅控制 CPU0。“复位运行”会重新启动 MCU，烧写后请使用此按钮。断开不自动继续；运行态 PC 采样不是指令轨迹。",10,false,Theme.Muted);note.Dock=DockStyle.Fill;note.AutoSize=true;note.Margin=new Padding(0,5,0,0);grid.Controls.Add(note,0,3);return grid;
        }
        static void ConfigureOutput(RichTextBox box){box.Dock=DockStyle.Fill;box.ReadOnly=true;box.WordWrap=false;box.Font=new Font("Consolas",10);box.BackColor=Theme.Ground;box.ForeColor=Theme.Ink;box.BorderStyle=BorderStyle.None;box.DetectUrls=false;}
        public async Task RefreshExecutionAsync(bool useProgramCounter)
        {
            await Work(async()=>{await DisplayCode(useProgramCounter);},false,useProgramCounter?"查询 CPU0 PC，读取板上代码并反汇编":"读取指定地址的板上汇编");
        }
        async Task DisplayCode(bool useProgramCounter)
        {
            if(!reader.Connected)throw new InvalidOperationException("请先连接目标板。");
            assembly.Clear();executionState.Text="查询执行位置中…";
            uint state=await Task.Run(()=>reader.QueryState());uint pc=useProgramCounter?await Task.Run(()=>reader.ReadProgramCounter()):ParseHex(codeAddress.Text);
            if((pc&1)!=0)throw new InvalidOperationException("TriCore 指令地址必须为偶数。");
            codeAddress.Text=pc.ToString("X8");
            executionState.Text=State(state)+" · "+(useProgramCounter?"PC 采样":"指定地址")+" 0x"+pc.ToString("X8")+" · "+DateTime.Now.ToString("HH:mm:ss.fff");
            ShowConnection(state);
            // Keep the PC visible and logged even when code lies outside the permitted read ranges
            // (for example the flash loader in PSPR at 0x7010xxxx).
            log("执行位置："+State(state)+"；"+(useProgramCounter?"PC":"地址")+"=0x"+pc.ToString("X8"));
            string function=symbols==null?"未导入 ELF，无法显示所属函数":symbols.FunctionAt(pc);
            byte[] bytes;
            try{bytes=await Task.Run(()=>reader.Read(pc,32,null,CancellationToken.None));}
            catch(Exception ex){assembly.Text="已采样到地址 0x"+pc.ToString("X8")+"，汇编读取失败："+ex.Message+"\r\n烧写后请使用“复位运行”重新启动应用。";throw;}
            operation.Text="当前操作：反汇编板上代码 · 0x"+pc.ToString("X8");
            string decoded=await Task.Run(()=>Disassembler.Decode(preferences.Objdump,pc,bytes));
            uint after=await Task.Run(()=>reader.QueryState());ShowConnection(after);
            string instructions=String.Join(Environment.NewLine,decoded.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Where(line=>Regex.IsMatch(line,@"^\s*[0-9a-fA-F]+:\s+")));
            assembly.Text="来源：板上实际读取的 32 字节 · TriCore 1.6.2 反汇编"+Environment.NewLine+
                "ELF 函数（需与板上固件匹配）："+function+Environment.NewLine+
                (state==1?"运行态 PC 可能为最近停机值；暂停后刷新可稳定定位。":"暂停态位置快照。")+Environment.NewLine+instructions;
            result.Text="汇编快照 · 0x"+pc.ToString("X8")+" · "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            log("汇编快照：0x"+pc.ToString("X8")+"，32 B；"+function+"；前/后状态="+state+"/"+after);
        }
        async Task ChangeExecution(bool pause)
        {
            await Work(async()=>{
                uint actual=await Task.Run(()=>reader.SetPaused(pause));ShowConnection(actual);executionState.Text=pause?"CPU0 已暂停；点击刷新查看停机位置":"CPU0 已继续运行";result.Text=executionState.Text;
                // A disassembly failure must not hide a successful stop; report it separately and leave resume usable.
                if(pause){try{await DisplayCode(true);}catch(Exception ex){assembly.Text="CPU0 已暂停，汇编读取失败："+ex.Message;log(assembly.Text);}}
            },false,pause?"发送 CPU0 暂停请求并核对状态":"发送 CPU0 继续请求并核对状态");
        }
        internal async Task RestartExecutionAsync()
        {
            if(working)return;
            using(var confirmation=new ConfirmDialog("复位运行 MCU？","将复位 MCU，并从启动入口重新运行。\r\n当前任务会重新开始。","DAS 端口："+preferences.DasPort+"\r\n\r\nFlash 烧写后请使用复位运行。\r\n普通调试暂停可使用“继续 CPU0”。"))
            {
                confirmation.Name="ResetConfirmation";
                if(confirmation.ShowDialog(this)!=DialogResult.OK)return;
            }
            await Work(async()=>{
                await Task.Run(()=>reader.Disconnect());connect.Text="连接目标板";connection.Text="正在复位运行";
                var service=new TargetRestartService(()=>StartupFlagService.Open(preferences.DasPort,log),log);
                TargetRestartResult restarted=await service.RestartAsync();
                executionState.Text="已复位 · CPU0 运行中"+(restarted.ProgramCounter.HasValue?" · PC 0x"+restarted.ProgramCounter.Value.ToString("X8"):" · PC 未采样");
                if(restarted.ProgramCounter.HasValue)codeAddress.Text=restarted.ProgramCounter.Value.ToString("X8");
                assembly.Clear();result.Text=executionState.Text+"\n点击“连接目标板”后可刷新 PC，查看当前执行位置。";
                connection.Text="已复位运行 · 调试连接已释放";log(result.Text);
            },false,"复位 MCU 并核对 CPU0 运行状态");
        }
    }
}
