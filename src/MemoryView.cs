using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AurixDesktop
{
    public static class MemoryDump
    {
        public static string Hex(uint address,byte[] bytes,int maximum)
        {
            var result=new StringBuilder();int length=Math.Min(bytes.Length,maximum);
            for(int i=0;i<length;i+=16){int count=Math.Min(16,length-i);result.Append(((ulong)address+(uint)i).ToString("X8")).Append("  ");for(int j=0;j<16;j++)result.Append(j<count?bytes[i+j].ToString("X2")+" ":"   ");result.Append(" ");for(int j=0;j<count;j++){byte b=bytes[i+j];result.Append(b>=32&&b<=126?(char)b:'.');}result.AppendLine();}
            if(length<bytes.Length)result.AppendLine("仅预览前 "+length+" 字节；导出包含本次完整读取数据。");return result.ToString();
        }
        public static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");}
        public static string IntelHex(uint address,byte[] data)
        {
            var result=new StringBuilder();uint? high=null;
            for(int offset=0;offset<data.Length;){uint current=checked(address+(uint)offset),upper=current>>16;if(high!=upper){Record(result,0,4,new[]{(byte)(upper>>8),(byte)upper});high=upper;}int n=Math.Min(16,Math.Min(data.Length-offset,65536-(int)(current&0xffff)));byte[] row=new byte[n];Buffer.BlockCopy(data,offset,row,0,n);Record(result,(ushort)current,0,row);offset+=n;}Record(result,0,1,new byte[0]);return result.ToString();
        }
        static void Record(StringBuilder output,ushort address,byte type,byte[] bytes){int sum=bytes.Length+(address>>8)+(address&255)+type;output.Append(':').Append(bytes.Length.ToString("X2")).Append(address.ToString("X4")).Append(type.ToString("X2"));foreach(byte b in bytes){sum+=b;output.Append(b.ToString("X2"));}output.Append(((byte)(-sum)).ToString("X2")).AppendLine();}
    }

    public sealed partial class MemoryView : UserControl
    {
        readonly Preferences preferences;readonly Action save;readonly Action<string> log;readonly Action<bool> parentBusy;
        readonly McdMemoryReader reader=new McdMemoryReader();
        readonly ModernButton connect=Theme.Button("连接目标板",true),cancel=Theme.Button("取消读取",false);
        readonly Label connection=Theme.Label("尚未连接",11,false,Theme.Muted);
        readonly Label result=Theme.Label("尚未读取",10.5f,false,Theme.Muted);
        readonly Label operation=Theme.Label("当前操作：空闲",11,false,Theme.Blue);
        readonly TextBox address=new TextBox(),length=new TextBox(),search=new TextBox();
        readonly ComboBox regions=new ComboBox(),nvm=new ComboBox();readonly ListBox variables=new ListBox();
        readonly RichTextBox hex=new RichTextBox();readonly DataGridView fields=new DataGridView();readonly Label elfLabel=Theme.Label("请导入与板上固件匹配的 ELF",10.5f,false,Theme.Muted);
        readonly TabControl tabs=new TabControl();
        readonly List<Control> operations=new List<Control>();readonly ModernButton export=Theme.Button("导出数据",false);
        readonly bool compactMode;
        ElfSymbols symbols;CancellationTokenSource cancellation;bool working;byte[] snapshot;uint snapshotAddress;string snapshotDescription;
        static readonly uint[] RegionAddresses={0xA0000000,0xA0300000,0xAF000000,0x70004000};
        static readonly int[] RegionLengths={0x200000,0x200000,0x20000,0x100};
        static readonly string[] NvmTypes={"NVM_Fault_t","NVM_SOH_t","NVM_SOC_t","NVM_SOH_t","NVM_SOC_t","NVM_VEH_t"};
        static readonly uint[] NvmAddresses={0xAF002000,0xAF003000,0xAF004000,0xAF005000,0xAF006000,0xAF007000};
        static readonly int[] NvmSizes={16,72,32,72,32,8};
        public MemoryView(Preferences value,Action persist,Action<string> append,Action<bool> busy,bool diagnostic=false,bool compact=false,Func<bool> mayConnect=null)
        {
            preferences=value;save=persist;parentBusy=busy;compactMode=compact;
            string sessionLog=Path.Combine(Paths.Logs,"memory-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".txt");var logGate=new object();
            log=line=>{append(line);try{lock(logGate){Directory.CreateDirectory(Paths.Logs);File.AppendAllText(sessionLog,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+line+Environment.NewLine,Encoding.UTF8);}}catch(IOException){ }catch(UnauthorizedAccessException){ }};
            Dock=DockStyle.Fill;Margin=Padding.Empty;BackColor=Theme.Dark;ForeColor=Theme.Ink;Font=Theme.Font(10);
            var grid=Grid(1,4);grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));Controls.Add(grid);
            var top=Grid(3,1);top.AutoSize=true;top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,compact?92:155));top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,compact?72:140));
            if(compact){connect.Text="Connect";cancel.Text="Stop";connect.Font=Theme.Font(10);cancel.Font=Theme.Font(10);}
            connect.Dock=DockStyle.Fill;connect.Height=44;top.Controls.Add(connect,0,0);connection.Dock=DockStyle.Fill;connection.AutoSize=false;connection.AutoEllipsis=true;connection.Height=44;connection.Padding=new Padding(10,0,0,0);top.Controls.Add(connection,1,0);
            cancel.Dock=DockStyle.Fill;cancel.Enabled=false;cancel.Height=44;top.Controls.Add(cancel,2,0);grid.Controls.Add(top,0,0);
            connect.Click+=async(s,e)=>await Work(async()=>{
                if(!reader.Connected&&mayConnect!=null&&!mayConnect())throw new InvalidOperationException("Disconnect Debug before connecting Memory.");
                if(reader.Connected){await Task.Run(()=>reader.Disconnect());connection.Text="已断开";log("读取连接已断开。");}
                else{await Task.Run(()=>reader.Connect(preferences.DasPort));ShowConnection(reader.CoreState);log("只读连接："+reader.Description+"；"+State(reader.CoreState));}
                connect.Text=compactMode?(reader.Connected?"Disconnect":"Connect"):(reader.Connected?"断开连接":"连接目标板");
            },false,"连接 / 断开 DAS 目标板");
            cancel.Click+=(s,e)=>{if(cancellation!=null)cancellation.Cancel();};
            reader.Trace=log;
            tabs.Dock=DockStyle.Fill;tabs.Font=Theme.Font(10);tabs.Margin=new Padding(0,10,0,5);Theme.Tabs(tabs);
            if(diagnostic)tabs.TabPages.Add(Page("连接诊断",BuildDiagnostic()));
            else{tabs.TabPages.Add(Page("Flash / RAM",compact?BuildRawCompact():BuildRaw()));tabs.TabPages.Add(Page("ELF Variables",compact?BuildVariablesCompact():BuildVariables()));if(!compact){tabs.TabPages.Add(Page("工程 NVM",BuildNvm()));tabs.TabPages.Add(Page("执行位置 / 汇编",BuildExecution()));}}
            grid.Controls.Add(tabs,0,1);operation.Name="CurrentOperation";operation.Dock=DockStyle.Fill;operation.AutoSize=true;operation.Padding=new Padding(0,4,0,0);grid.Controls.Add(operation,0,2);
            result.Dock=DockStyle.Fill;result.AutoSize=true;result.MaximumSize=new Size(2000,0);result.Padding=new Padding(0,5,0,0);grid.Controls.Add(result,0,3);
        }
        internal void AddWorkbenchTab(TabPage page){tabs.TabPages.Add(page);}
        internal void SetSymbols(ElfSymbols loaded,string path){symbols=loaded;preferences.SymbolsElf=path;elfLabel.Text=Path.GetFileName(path);Filter();}
        static TableLayoutPanel Grid(int columns,int rows){var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=columns,RowCount=rows,Margin=Padding.Empty,Padding=Padding.Empty};if(columns==1)grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));return grid;}
        static TabPage Page(string name,Control child)
        {
            var page=new TabPage(name){BackColor=Theme.Dark,ForeColor=Theme.Ink,Padding=new Padding(10),AutoScroll=true};
            if(child.MinimumSize.Height>0)
            {
                child.Dock=DockStyle.None;
                page.Resize+=(s,e)=>child.SetBounds(page.Padding.Left,page.Padding.Top,Math.Max(1,page.ClientSize.Width-page.Padding.Horizontal),Math.Max(child.MinimumSize.Height,page.ClientSize.Height-page.Padding.Vertical));
            }
            page.Controls.Add(child);return page;
        }
        ModernButton Action(string text,EventHandler handler){var button=Theme.Button(text,false);button.AutoSize=false;button.Width=135;button.Height=40;button.Margin=new Padding(0,3,8,3);button.Click+=handler;operations.Add(button);return button;}
        static void Input(TextBox box,string text){box.Text=text;box.Font=Theme.Font(10);box.Width=125;box.Margin=new Padding(3,8,12,3);box.BackColor=Theme.Ground;box.ForeColor=Theme.Ink;}
        static Label Caption(string text){var label=Theme.Label(text,11,false,Theme.Ink);label.AutoSize=true;label.Margin=new Padding(0,10,3,3);return label;}
        Control BuildRawCompact()
        {
            var grid=Grid(1,4);grid.RowStyles.Add(new RowStyle(SizeType.Absolute,38));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,38));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,44));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            regions.DropDownStyle=ComboBoxStyle.DropDownList;regions.Font=Theme.Font(10);regions.BackColor=Theme.Ground;regions.ForeColor=Theme.Ink;regions.Dock=DockStyle.Fill;regions.Items.AddRange(new object[]{"PFlash0","PFlash1","DFlash0","RAM","Custom"});regions.SelectedIndex=4;
            regions.SelectedIndexChanged+=(s,e)=>{int i=regions.SelectedIndex;if(i>=0&&i<RegionAddresses.Length){address.Text=RegionAddresses[i].ToString("X8");length.Text=RegionLengths[i].ToString("X");}};
            grid.Controls.Add(regions,0,0);operations.Add(regions);
            var row=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1};row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,65));row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,35));
            Input(address,preferences.ReadAddress??"A0000000");Input(length,preferences.ReadLength??"100");address.Dock=DockStyle.Fill;length.Dock=DockStyle.Fill;address.Name="ReadAddress";length.Name="ReadLength";row.Controls.Add(address,0,0);row.Controls.Add(length,1,0);grid.Controls.Add(row,0,1);operations.Add(address);operations.Add(length);
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};var read=Action("Read",async(s,e)=>await ReadRaw());read.Width=85;buttons.Controls.Add(read);
            export.Text="Export";export.Width=85;export.Height=38;export.Enabled=false;export.Click+=(s,e)=>Export();buttons.Controls.Add(export);grid.Controls.Add(buttons,0,2);
            hex.Name="MemoryHex";hex.Dock=DockStyle.Fill;hex.ReadOnly=true;hex.WordWrap=false;hex.Font=new Font("Consolas",9);hex.BackColor=Theme.Ground;hex.ForeColor=Theme.Ink;hex.BorderStyle=BorderStyle.None;grid.Controls.Add(hex,0,3);return grid;
        }
        Control BuildVariablesCompact()
        {
            var grid=Grid(1,4);grid.RowStyles.Add(new RowStyle(SizeType.Absolute,42));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,28));grid.RowStyles.Add(new RowStyle(SizeType.Percent,45));grid.RowStyles.Add(new RowStyle(SizeType.Percent,55));
            var row=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};var import=Action("ELF",async(s,e)=>await PickElf());import.Width=60;row.Controls.Add(import);
            Input(search,"");search.Width=115;search.Name="SymbolSearch";row.Controls.Add(search);search.TextChanged+=(s,e)=>Filter();operations.Add(search);
            var read=Action("Read",async(s,e)=>await ReadVariable());read.Width=70;row.Controls.Add(read);grid.Controls.Add(row,0,0);
            elfLabel.Dock=DockStyle.Fill;elfLabel.AutoEllipsis=true;grid.Controls.Add(elfLabel,0,1);
            variables.Dock=DockStyle.Fill;variables.Font=new Font("Consolas",9);variables.BackColor=Theme.Ground;variables.ForeColor=Theme.Ink;variables.Name="ElfVariables";operations.Add(variables);grid.Controls.Add(variables,0,2);
            fields.Dock=DockStyle.Fill;fields.ReadOnly=true;fields.AllowUserToAddRows=false;fields.AllowUserToDeleteRows=false;fields.RowHeadersVisible=false;fields.BackgroundColor=Theme.Ground;fields.BorderStyle=BorderStyle.None;fields.EnableHeadersVisualStyles=false;
            fields.DefaultCellStyle.BackColor=Theme.Ground;fields.DefaultCellStyle.ForeColor=Theme.Ink;fields.DefaultCellStyle.SelectionBackColor=Theme.Pale;fields.DefaultCellStyle.SelectionForeColor=Theme.Ink;
            fields.ColumnHeadersDefaultCellStyle.BackColor=Theme.Dark;fields.ColumnHeadersDefaultCellStyle.ForeColor=Theme.Muted;fields.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            fields.Columns.Add("Field","Field");fields.Columns.Add("Address","Address");fields.Columns.Add("Type","Type");fields.Columns.Add("Value","Value");grid.Controls.Add(fields,0,3);return grid;
        }
        Control BuildRaw()
        {
            var grid=Grid(1,4);grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var row=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,Margin=Padding.Empty};
            regions.DropDownStyle=ComboBoxStyle.DropDownList;regions.Width=175;regions.Font=Theme.Font(11);regions.Margin=new Padding(0,8,12,3);regions.Items.AddRange(new object[]{"PFlash 0 · 2 MB","PFlash 1 · 2 MB","DFlash 0 · 128 KB","RAM · 自定地址","自定义区间"});regions.SelectedIndex=4;
            Input(address,preferences.ReadAddress??"A0000000");Input(length,preferences.ReadLength??"100");address.Name="ReadAddress";length.Name="ReadLength";
            regions.SelectedIndexChanged+=(s,e)=>{int i=regions.SelectedIndex;if(i>=0&&i<RegionAddresses.Length){address.Text=RegionAddresses[i].ToString("X8");length.Text=RegionLengths[i].ToString("X");}};
            row.Controls.Add(regions);row.Controls.Add(Caption("地址 HEX"));row.Controls.Add(address);row.Controls.Add(Caption("长度 HEX"));row.Controls.Add(length);operations.Add(regions);operations.Add(address);operations.Add(length);grid.Controls.Add(row,0,0);
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};buttons.Controls.Add(Action("读取区域",async(s,e)=>await ReadRaw()));export.Width=135;export.Height=40;export.Enabled=false;export.Margin=new Padding(0,3,8,3);export.Click+=(s,e)=>Export();buttons.Controls.Add(export);
            var write=Action("写入 Flash",async(s,e)=>await WriteFlash());write.Name="WriteFlash";buttons.Controls.Add(write);
            var restart=Action("复位运行",async(s,e)=>await RestartExecutionAsync());restart.Name="RawResetAndRun";buttons.Controls.Add(restart);grid.Controls.Add(buttons,0,1);
            hex.Name="MemoryHex";hex.Dock=DockStyle.Fill;hex.ReadOnly=true;hex.WordWrap=false;hex.Font=new Font("Consolas",10);hex.BackColor=Theme.Ground;hex.ForeColor=Theme.Ink;hex.BorderStyle=BorderStyle.None;grid.Controls.Add(hex,0,2);
            var note=Theme.Label("TC36x 地址布局；一次读取快照，运行中的 RAM 可能变化。整段 Flash 遇到不可读/ECC 错误会报告失败。",10,false,Theme.Muted);note.AutoSize=true;note.Dock=DockStyle.Fill;note.Margin=new Padding(0,5,0,0);grid.Controls.Add(note,0,3);return grid;
        }
        Control BuildVariables()
        {
            var grid=Grid(1,4);grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.Percent,42));grid.RowStyles.Add(new RowStyle(SizeType.Percent,58));
            var row=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};row.Controls.Add(Action("导入 ELF",async(s,e)=>await PickElf()));row.Controls.Add(Caption("搜索变量"));Input(search,"");search.Width=180;search.Name="SymbolSearch";row.Controls.Add(search);row.Controls.Add(Action("读取变量",async(s,e)=>await ReadVariable()));search.TextChanged+=(s,e)=>Filter();operations.Add(search);grid.Controls.Add(row,0,0);
            elfLabel.AutoSize=true;elfLabel.Dock=DockStyle.Fill;elfLabel.Margin=new Padding(0,2,0,7);grid.Controls.Add(elfLabel,0,1);
            variables.Dock=DockStyle.Fill;variables.Font=new Font("Consolas",10);variables.HorizontalScrollbar=true;variables.IntegralHeight=false;variables.Name="ElfVariables";operations.Add(variables);grid.Controls.Add(variables,0,2);
            fields.Dock=DockStyle.Fill;fields.ReadOnly=true;fields.AllowUserToAddRows=false;fields.AllowUserToDeleteRows=false;fields.RowHeadersVisible=false;fields.BackgroundColor=Theme.Ground;fields.BorderStyle=BorderStyle.None;fields.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells;fields.DefaultCellStyle.Font=Theme.Font(10);fields.DefaultCellStyle.BackColor=Theme.Ground;fields.DefaultCellStyle.ForeColor=Theme.Ink;fields.DefaultCellStyle.SelectionBackColor=Theme.Pale;fields.DefaultCellStyle.SelectionForeColor=Theme.Ink;fields.DefaultCellStyle.WrapMode=DataGridViewTriState.True;fields.ColumnHeadersDefaultCellStyle.Font=Theme.Font(10);fields.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize;fields.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            fields.Columns.Add("Field","变量 / 成员");fields.Columns.Add("Address","地址");fields.Columns.Add("Type","ELF 类型");fields.Columns.Add("Value","当前值");fields.Columns[0].FillWeight=160;grid.Controls.Add(fields,0,3);return grid;
        }
        Control BuildNvm()
        {
            var grid=Grid(1,3);grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var note=Theme.Label("项目专用 NVM.h 地址预设\n读取的是 DFlash 保存副本。RAM 影子变量请到“ELF 变量”页读取。",11,false,Theme.Ink);note.AutoSize=true;note.Dock=DockStyle.Fill;note.Margin=new Padding(0,5,0,15);grid.Controls.Add(note,0,0);
            var row=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true};nvm.DropDownStyle=ComboBoxStyle.DropDownList;nvm.Font=Theme.Font(11);nvm.Width=300;nvm.Margin=new Padding(0,8,12,0);nvm.Items.AddRange(new object[]{"故障记录 · AF002000","SOH 副本 1 · AF003000","SOC 副本 1 · AF004000","SOH 副本 2 · AF005000","SOC 副本 2 · AF006000","车辆状态 · AF007000"});nvm.SelectedIndex=0;operations.Add(nvm);row.Controls.Add(nvm);row.Controls.Add(Action("读取 NVM",async(s,e)=>await ReadNvm()));grid.Controls.Add(row,0,1);
            var help=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=Color.White,Font=Theme.Font(11),Text="读取后：原始字节见 Flash / RAM 页，已解析成员见 ELF 变量页。\r\n\r\n先导入匹配的 ELF，可使用 NVM_Fault_t、NVM_SOC_t 等类型解析。\r\n副本的 CRC、计数器和有效标志需结合 NVM 源码判断；此处展示原始保存值，不替应用选择副本。\r\n\r\n需要的文件：\r\n• 与板上固件一致、保留调试信息的 ELF（地址、类型、成员布局）\r\n• MAP、LSL（地址核对和内存布局）\r\n• NVM.h / NVM.c 和数据类型头文件（DFlash 的存储映射与含义）"};grid.Controls.Add(help,0,2);return grid;
        }
        public async Task LoadElfAsync(string path)
        {
            await Work(async()=>{
                var loaded=await Task.Run(()=>ElfSymbols.Load(path));symbols=loaded;preferences.SymbolsElf=path;save();
                elfLabel.Text=Path.GetFileName(path)+" · "+loaded.Variables.Count+" 个变量 · "+(loaded.HasDebugTypes?"含 DWARF 类型":"无类型")+"；请确认与板上固件一致";
                log("ELF 符号："+path+"；变量="+loaded.Variables.Count);if(!String.IsNullOrEmpty(loaded.Warning))log(loaded.Warning);Filter();
            },false,"解析 ELF 符号与数据类型");
        }
        async Task PickElf()
        {
            using(var picker=new OpenFileDialog{Title="选择与板上固件匹配的 ELF",Filter="ELF 文件 (*.elf)|*.elf",CheckFileExists=true,RestoreDirectory=true})
            {
                string previous=preferences.SymbolsElf;if(String.IsNullOrEmpty(previous))previous=preferences.ApplicationElf;
                if(File.Exists(previous)){picker.InitialDirectory=Path.GetDirectoryName(previous);picker.FileName=Path.GetFileName(previous);}
                if(picker.ShowDialog(this)==DialogResult.OK)await LoadElfAsync(picker.FileName);
            }
        }
        void Filter()
        {
            variables.BeginUpdate();variables.Items.Clear();if(symbols!=null){string filter=search.Text.Trim();foreach(var v in symbols.Variables.Where(v=>v.Name.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0).Take(1000))variables.Items.Add(v);}variables.EndUpdate();if(variables.Items.Count>0)variables.SelectedIndex=0;
        }
        static uint ParseHex(string text){return UInt32.Parse(text.Trim().Replace("0x","").Replace("0X",""),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture);}
        async Task ReadRaw()
        {
            await Work(async()=>{uint start=ParseHex(address.Text),count=ParseHex(length.Text);MemoryRange.Validate(start,checked((int)count));preferences.ReadAddress=start.ToString("X8");preferences.ReadLength=count.ToString("X");save();fields.Rows.Clear();await Acquire(start,(int)count,"按地址读取",null);},true,"读取 Flash / RAM 区域");
        }
        async Task WriteFlash()
        {
            if(working)return;
            FlashWritePlan request;
            using(var dialog=new FlashWriteDialog(address.Text))
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                request=dialog.Request;
            }
            await Work(async()=>{
                await Task.Run(()=>request.ValidateBackend(preferences.Flasher));
                // Release the read connection before the writer/flasher takes exclusive ownership of DAS.
                await Task.Run(()=>reader.Disconnect());connect.Text="连接目标板";connection.Text="正在写入 Flash";
                snapshot=null;export.Enabled=false;hex.Clear();fields.Rows.Clear();
                log("写入 Flash 请求："+request.Summary);
                var runner=new FlasherRunner(preferences.Flasher,log);
                var writer=new FlashWriteService(()=>StartupFlagService.Open(preferences.DasPort,log),runner.RunAsync,line=>{
                    log(line);if(!IsDisposed)BeginInvoke((Action)(()=>{if(working)operation.Text="当前操作："+line.Split('\r','\n')[0];}));
                });
                FlashWriteResult written=await writer.WriteAsync(request,preferences.DasPort,Paths.Logs);
                snapshotAddress=request.Address;snapshot=written.Readback;snapshotDescription="Flash 写入后校验数据";
                hex.Text=MemoryDump.Hex(snapshotAddress,snapshot,32768);address.Text=request.Address.ToString("X8");length.Text=snapshot.Length.ToString("X");
                preferences.ReadAddress=address.Text;preferences.ReadLength=length.Text;save();
                result.Text=(written.Written?"Flash 写入成功 · 回读校验通过 · 请点击“复位运行”启动应用":"目标数据相同 · 未执行擦写")+"\n0x"+snapshotAddress.ToString("X8")+" · "+snapshot.Length+" B · SHA-256 "+MemoryDump.Hash(snapshot)+"\n备份 / 日志："+written.BackupDirectory;
                connection.Text="已断开 · 可重新连接查看执行位置";log(result.Text);
            },false,"备份、写入 Flash 并回读校验");
        }
        async Task ReadVariable()
        {
            var variable=variables.SelectedItem as ElfVariable;if(variable==null){log("请先导入 ELF 并选择变量。");return;}
            await Work(async()=>{await Acquire(variable.Address,variable.Size,variable.Name,variable);},true,"读取变量 "+variable.Name);
        }
        async Task ReadNvm()
        {
            int i=nvm.SelectedIndex;await Work(async()=>{
                DebugType type=symbols==null?null:symbols.FindType(NvmTypes[i]);if(type!=null&&type.Size!=NvmSizes[i])throw new InvalidOperationException("ELF 中 NVM 类型大小与工程预设不同，请检查版本，或按实际地址读取。");
                var v=new ElfVariable{Name=NvmTypes[i]+"（DFlash 保存副本）",Address=NvmAddresses[i],Size=NvmSizes[i],Type=type};await Acquire(v.Address,v.Size,v.Name,v);
            },true,"读取并解析 DFlash NVM 副本");
        }
        async Task Acquire(uint start,int count,string description,ElfVariable variable)
        {
            // Drop the old export as soon as a new read starts. A failed/partial read cannot be exported as current data.
            snapshot=null;export.Enabled=false;hex.Clear();fields.Rows.Clear();
            uint before=await Task.Run(()=>reader.QueryState());byte[] bytes=await Task.Run(()=>reader.Read(start,count,(done,total)=>{
                if(!IsDisposed)BeginInvoke((Action)(()=>{operation.Text="当前操作：读取地址 0x"+((ulong)start+(uint)((done-1)/16384*16384)).ToString("X8")+" · "+done+" / "+total+" B";}));
            },cancellation.Token));uint after=await Task.Run(()=>reader.QueryState());
            snapshotAddress=start;snapshot=bytes;snapshotDescription=description;hex.Text=MemoryDump.Hex(start,bytes,32768);
            if(variable!=null)foreach(var row in ElfSymbols.Decode(variable,bytes))fields.Rows.Add(row.Field,row.Address,row.Type,row.Value);
            string hash=MemoryDump.Hash(bytes);result.Text="0x"+start.ToString("X8")+" · "+bytes.Length+" B · "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"\nSHA-256 "+hash;
            log("读取成功："+description+"，0x"+start.ToString("X8")+"，"+bytes.Length+" B；读取前/后："+State(before)+" / "+State(after));log("SHA-256："+hash);ShowConnection(after);
        }
        internal void ReleaseForDebugger()
        {
            if(working)throw new InvalidOperationException("请等待内存操作完成。");
            reader.Disconnect();connection.Text="Released";connect.Text=compactMode?"Connect":"连接目标板";
        }
        void ShowConnection(uint state){connection.Text=reader.Description.Split('/')[0].Trim()+" · DAS "+preferences.DasPort+"\n"+State(state);}
        async Task Work(Func<Task> action,bool cancellable,string description="连接 / 读取请求")
        {
            if(working)return;working=true;operation.Text="当前操作："+description;cancellation=new CancellationTokenSource();parentBusy(true);connect.Enabled=false;export.Enabled=false;foreach(var control in operations)control.Enabled=false;cancel.Enabled=cancellable;
            try{await action();}
            catch(OperationCanceledException){result.Text="读取已取消，未保留不完整数据";log(result.Text);}
            catch(Exception ex){result.Text="失败："+ex.Message;log(result.Text);if(!reader.Connected){connection.Text="尚未连接";connect.Text="连接目标板";}}
            finally{cancellation.Dispose();cancellation=null;working=false;connect.Enabled=true;cancel.Enabled=false;foreach(var control in operations)control.Enabled=true;export.Enabled=snapshot!=null;operation.Text="当前操作：空闲";parentBusy(false);}
        }
        void Export()
        {
            if(snapshot==null)return;
            using(var picker=new SaveFileDialog{Title="导出本次完整读取数据",Filter="二进制文件 (*.bin)|*.bin|Intel HEX (*.hex)|*.hex",FileName="TC36x_"+snapshotAddress.ToString("X8")+"_"+snapshot.Length+"B_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".bin",RestoreDirectory=true})
            {
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                try{if(picker.FilterIndex==2)File.WriteAllText(picker.FileName,MemoryDump.IntelHex(snapshotAddress,snapshot),Encoding.ASCII);else File.WriteAllBytes(picker.FileName,snapshot);log("已导出："+picker.FileName+"；"+snapshotDescription+"；SHA-256 "+MemoryDump.Hash(snapshot));}
                catch(Exception ex){log("导出失败："+ex.Message);result.Text="导出失败："+ex.Message;}
            }
        }
        static string State(uint state){return state==1?"内核运行中":state==2?"内核停机（非调试暂停）":state==3?"内核已暂停（调试态）":"状态未知（"+state+"）";}
        protected override void Dispose(bool disposing){if(disposing){if(cancellation!=null)cancellation.Cancel();reader.Dispose();}base.Dispose(disposing);}
    }
}
