using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Text;
using System.Windows.Forms;

namespace AurixDesktop
{
    public sealed class MainForm : Form
    {
        readonly PreferenceStore store;
        readonly Preferences preferences;
        readonly Func<ConfirmDialog,DialogResult> confirmOperation;
        readonly string logRoot;
        readonly TableLayoutPanel layout = new TableLayoutPanel();
        readonly Card files = new Card();
        readonly Label title = Theme.Label("", 24, true, Theme.Ink);
        readonly Label subtitle = Theme.Label("", 11.5f, false, Theme.Muted);
        readonly Label status = Theme.Label("Ready", 12, false, Theme.Blue);
        readonly Label connection = Theme.Label("", 13, true, Color.White);
        readonly RichTextBox transcript = new RichTextBox();
        readonly ModernButton[] navigation = new ModernButton[4];
        readonly ModernButton execute = Theme.Button("开始刷写", true);
        readonly ModernButton settings = Theme.Button("连接设置", false);
        readonly ModernButton debugger = Theme.Button("源码调试", false);
        readonly ProgressBar progress = new ProgressBar();
        readonly List<Control> fileControls = new List<Control>();
        readonly ConcurrentQueue<string> pendingLines = new ConcurrentQueue<string>();
        readonly Timer logTimer = new Timer { Interval = 80 };
        readonly Timer toastTimer = new Timer { Interval = 4500 };
        readonly McdMemoryReader connectionReader = new McdMemoryReader();
        readonly RoundedToast toast = new RoundedToast();
        readonly ModernButton connectButton = Theme.Button("Connect",true);
        bool busy;
        float dpi = 1;
        public Preferences CurrentPreferences { get { return preferences; } }
        public int ExecutionConfirmations { get; private set; }

        public MainForm() : this(new PreferenceStore(Paths.Settings)) { }
        public MainForm(PreferenceStore preferenceStore) : this(preferenceStore,null,Paths.Logs) { }
        internal MainForm(PreferenceStore preferenceStore,Func<ConfirmDialog,DialogResult> confirmation,string logs)
        {
            SuspendLayout();
            confirmOperation=confirmation; logRoot=logs;
            store = preferenceStore; preferences = store.Load();
            if (!File.Exists(preferences.Flasher) && File.Exists(Paths.FindFlasher())) preferences.Flasher = Paths.FindFlasher();
            Text = "Aurix Workbench"; Font = Theme.Font(11); BackColor = Theme.Ground;
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1180, 760); MinimumSize = new Size(940, 580);
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (ArgumentException) { }
            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104)); shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); Controls.Add(shell);
            shell.Controls.Add(BuildSidebar(), 0, 0);
            layout.Dock = DockStyle.Fill; layout.Padding = new Padding(18, 12, 18, 16); layout.Margin = Padding.Empty;
            layout.ColumnCount = 1; layout.RowCount = 4;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 238));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.Controls.Add(layout, 1, 0);
            layout.Resize+=(s,e)=>{if(preferences.LastMode==OperationMode.Memory||preferences.LastMode==OperationMode.ConnectionTest)layout.RowStyles[3].Height=Math.Min(145*dpi,Math.Max(130*dpi,layout.ClientSize.Height*0.20f));};
            layout.Controls.Add(BuildHeader(), 0, 0);
            files.Dock = DockStyle.Fill; files.Margin = Padding.Empty; layout.Controls.Add(files, 0, 1);
            layout.Controls.Add(BuildAction(), 0, 2);
            layout.Controls.Add(BuildLog(), 0, 3);
            FormClosing += (s, e) => {
                if (busy) { e.Cancel = true; status.Text = "正在执行，请等待完成后关闭"; }
                else Persist();
            };
            Shown += (s,e) => {
                Rectangle area=Screen.FromControl(this).WorkingArea;
                if(Width>area.Width-40 || Height>area.Height-40) {
                    MinimumSize=new Size(Math.Min(MinimumSize.Width,area.Width-40),Math.Min(MinimumSize.Height,area.Height-40));
                    Size=new Size(Math.Min(Width,area.Width-40),Math.Min(Height,area.Height-40));
                    Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
                }
                SelectMode(preferences.LastMode);
            };
            SelectMode(preferences.LastMode);
            AutoScaleDimensions = new SizeF(96,96);
            ResumeLayout(false); PerformAutoScale();
            dpi = CurrentAutoScaleDimensions.Width / 96f;
            logTimer.Tick+=(s,e)=>DrainLog(); logTimer.Start();
            toast.SetBounds((ClientSize.Width-430)/2,(ClientSize.Height-88)/2,430,88);Controls.Add(toast);toast.BringToFront();
            Resize+=(s,e)=>toast.SetBounds((ClientSize.Width-430)/2,(ClientSize.Height-88)/2,430,88);
            toastTimer.Tick+=(s,e)=>{toastTimer.Stop();toast.Visible=false;};
            FormClosed+=(s,e)=>{logTimer.Stop();logTimer.Dispose();toastTimer.Dispose();connectionReader.Dispose();};
        }

        Control BuildSidebar()
        {
            var panel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Dark, Margin = Padding.Empty, Padding = new Padding(8,16,8,8) };
            var brand = Theme.Label("AW", 18, true, Theme.Blue); brand.SetBounds(16,16,60,38); panel.Controls.Add(brand);
            string[] names = { "", "", "", "" };
            string[] tips = { "Program", "Convert", "Debug", "Settings" };
            string[] icons = { "chip", "convert", "debug", "settings" };
            for (int i=0;i<navigation.Length;i++)
            {
                var button = new ModernButton { Text = names[i], IconKind=icons[i], Font = Theme.Font(22), Navigation = true, Cursor = Cursors.Hand, Name = "Nav" + tips[i], AccessibleName=tips[i] };
                button.SetBounds(14,76+i*62,76,54); int mode = i;
                button.Click += (s,e) => {if(mode==0)SelectMode(OperationMode.App);else if(mode==1)SelectMode(OperationMode.Convert);else if(mode==2)OpenDebugger();else ShowSettings();};
                new ToolTip().SetToolTip(button,tips[i]);navigation[i] = button; panel.Controls.Add(button);
            }
            connectButton.SetBounds(8,0,88,44);connectButton.Font=Theme.Font(9,true);connectButton.Name="ConnectTarget";
            connectButton.Click+=(s,e)=>{if(connectionReader.Connected)DisconnectTarget();else ConnectAsync();};
            panel.Controls.Add(connectButton);
            panel.Resize+=(s,e)=>connectButton.Top=Math.Max(404,panel.Height-58);
            return panel;
        }

        Control BuildHeader()
        {
            var panel = new TableLayoutPanel { Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=2,RowCount=2,Margin=new Padding(0,0,0,14) };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,330));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            title.Name="PageTitle";title.AutoSize=true;title.Anchor=AnchorStyles.Left;title.Margin=Padding.Empty;
            subtitle.Name="PageSubtitle";subtitle.AutoSize=true;subtitle.Dock=DockStyle.Fill;subtitle.Margin=new Padding(0,8,0,0);
            title.Text="Aurix Workbench";title.Font=Theme.Font(19,true);
            panel.Controls.Add(title,0,0);panel.Controls.Add(subtitle,0,1);panel.SetColumnSpan(subtitle,2);
            return panel;
        }

        void OpenDebugger()
        {
            if(busy)return;
            DisconnectTarget();
            foreach(Control control in files.Controls){var view=control as MemoryView;if(view!=null)view.ReleaseForDebugger();}
            // A separate modal window gives the debug session exclusive ownership of this process's DAS client.
            var window=new WpfDebugWindow(preferences,Persist,Append);
            new System.Windows.Interop.WindowInteropHelper(window).Owner=Handle;
            window.ShowDialog();
        }

        async void ConnectAsync()
        {
            if(busy||connectionReader.Connected)return;
            busy=true;SetBusy(true);
            try
            {
                await Task.Run(()=>connectionReader.Connect(preferences.DasPort));
                connectButton.Text="Disconnect";connectButton.Primary=false;connectButton.Danger=true;connectButton.Invalidate();
                Toast("Connected",true);Append("Connected · "+connectionReader.Description);
            }
            catch(Exception ex)
            {
                string path=WriteConnectionLost(ex);
                Toast("Connection failed · "+ex.Message,false);Append("Connection failed · "+ex.Message+" · "+path);
                try{connectionReader.Disconnect();}catch(Exception){}
            }
            finally{busy=false;SetBusy(false);}
        }

        string WriteConnectionLost(Exception error)
        {
            string name="connectionlost-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".log";
            foreach(string folder in new[]{logRoot,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"log"),Path.Combine(Path.GetTempPath(),"AurixWorkbench","log")})
            {
                try{Directory.CreateDirectory(folder);string path=Path.Combine(folder,name);File.WriteAllText(path,error.ToString(),Encoding.UTF8);return path;}
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return "Log unavailable";
        }

        void DisconnectTarget()
        {
            if(!connectionReader.Connected)return;
            try{connectionReader.Disconnect();connectButton.Text="Connect";connectButton.Primary=true;connectButton.Danger=false;connectButton.Invalidate();Toast("Disconnected",true);Append("Disconnected");}
            catch(Exception ex){Toast("Disconnect failed · "+ex.Message,false);Append(ex.ToString());}
        }

        void Toast(string message,bool success)
        {
            toast.Text=message;toast.Success=success;toast.Visible=true;toast.BringToFront();toast.Invalidate();
            status.Text=message;status.ForeColor=success?Color.FromArgb(153,226,165):Color.FromArgb(255,176,176);toastTimer.Stop();toastTimer.Start();
        }

        Control BuildAction()
        {
            var panel = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            execute.Width = 176; execute.Height = 44; execute.Top = 10; execute.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            execute.Name = "Execute"; execute.Click += async (s,e) => await ExecuteSelectionAsync();
            status.SetBounds(0,10,600,34); status.Name = "Status";
            progress.SetBounds(2,50,500,4); progress.Style = ProgressBarStyle.Marquee; progress.Visible = false;
            panel.Controls.Add(execute); panel.Controls.Add(status); panel.Controls.Add(progress);
            panel.Resize += (s,e) => { execute.Left = panel.Width-execute.Width; status.Width = Math.Max(100,execute.Left-22); progress.Width = status.Width; };
            return panel;
        }

        Control BuildLog()
        {
            var card = new Card { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(18,10,18,12) };
            var grid=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty};grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,42));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var top = new Panel { Dock = DockStyle.Fill, Margin=Padding.Empty };
            var heading = Theme.Label("Console", 13, true, Theme.Ink); heading.Dock = DockStyle.Left; heading.Width = 140;
            var open = Theme.Button("Logs", false); open.Dock = DockStyle.Right; open.Width = 82; open.Height = 36;
            open.Click += (s,e) => { Directory.CreateDirectory(logRoot); System.Diagnostics.Process.Start("explorer.exe", FlashPlan.Quote(logRoot)); };
            top.Controls.Add(heading);top.Controls.Add(open);
            transcript.Name="Transcript";transcript.Dock = DockStyle.Fill; transcript.Font = new Font("Consolas", 10.5f); transcript.BorderStyle = BorderStyle.None;transcript.Margin=new Padding(0,8,0,0);
            transcript.ReadOnly = true; transcript.BackColor = Theme.Ground; transcript.ForeColor = Theme.Ink; transcript.DetectUrls = false; transcript.WordWrap = false;
            transcript.Text = "";
            grid.Controls.Add(top,0,0);grid.Controls.Add(transcript,0,1);card.Controls.Add(grid); return card;
        }

        public void SelectMode(OperationMode mode)
        {
            if (busy) return;
            preferences.LastMode = mode; Persist();
            connection.Text = "DAS " + preferences.DasPort;
            if(!Enum.IsDefined(typeof(OperationMode),mode)) mode=OperationMode.App;
            for(int i=0;i<navigation.Length;i++) { navigation[i].Active = i==(mode==OperationMode.Convert?1:0); navigation[i].Invalidate(); }
            files.SuspendLayout(); files.Padding=new Padding((int)(16*dpi));
            while (files.Controls.Count>0) files.Controls[0].Dispose(); fileControls.Clear();
            bool memory=mode==OperationMode.Memory||mode==OperationMode.ConnectionTest||mode==OperationMode.Convert;
            layout.RowStyles[1].SizeType=memory?SizeType.Percent:SizeType.Absolute;
            layout.RowStyles[1].Height=memory?100:160*dpi;
            layout.RowStyles[2].Height=memory?0:64*dpi;
            layout.RowStyles[3].SizeType=memory?SizeType.Absolute:SizeType.Percent;
            layout.RowStyles[3].Height=memory?Math.Min(145*dpi,Math.Max(130*dpi,layout.ClientSize.Height*0.20f)):100;
            execute.Parent.Visible=!memory;
            if(mode==OperationMode.Convert)
            {
                subtitle.Text="Convert  ·  ELF → BIN";
                var converter=new ConvertView(preferences,Persist,Append,value=>{busy=value;SetBusy(value);});
                files.Controls.Add(converter);files.ResumeLayout(true);return;
            }
            var hint=Controls.Find("ConnectionHint",true);
            if(hint.Length>0)hint[0].Text=memory?"TC36x · 诊断与调试":mode!=OperationMode.Erase&&preferences.CheckStartupFlag&&preferences.RunAfterApp?"TC367 · 完成后复位运行":"TC36x · 复位并停机";
            if(memory)
            {
                bool diagnostic=mode==OperationMode.ConnectionTest;
                subtitle.Text=diagnostic?"Connection":"Memory";
                var view=new MemoryView(preferences,Persist,Append,value=>{busy=value;SetBusy(value);},diagnostic);
                if(dpi!=1)view.Scale(new SizeF(dpi,dpi));
                files.Controls.Add(view);files.ResumeLayout(true);return;
            }
            var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = mode==OperationMode.BootApp ? 2 : 1, Margin = Padding.Empty };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            if(mode == OperationMode.Erase)
            {
                subtitle.Text = "Program  ·  Erase";
                execute.Text = "Erase"; layout.RowStyles[1].Height = 130*dpi;
                var target=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Font=Theme.Font(12),BackColor=Theme.Ground,ForeColor=Theme.Ink,Width=220,Name="EraseBank"};
                target.Items.AddRange(new object[]{"PFlash0","DFlash0"});target.SelectedItem=preferences.EraseBank=="DFlash0"?"DFlash0":"PFlash0";
                target.SelectedIndexChanged+=(s,e)=>{preferences.EraseBank=target.SelectedItem.ToString();Persist();};
                var row=new FlowLayoutPanel{Dock=DockStyle.Fill,BackColor=Theme.Dark};
                var label=Theme.Label("Bank",12,false,Theme.Ink);label.Width=80;label.Height=34;row.Controls.Add(label);row.Controls.Add(target);
                content.RowStyles.Add(new RowStyle(SizeType.Percent,100));content.Controls.Add(row,0,0);fileControls.Add(target);
            }
            else
            {
                bool pair = mode==OperationMode.BootApp;
                subtitle.Text = pair ? "Program  ·  Boot + App" : "Program  ·  Single Program";
                execute.Text = "Program";
                layout.RowStyles[1].Height = (pair ? 180 : 120)*dpi;
                content.RowStyles.Add(new RowStyle(SizeType.Percent,pair?50:100));
                if(pair)
                {
                    content.RowStyles.Add(new RowStyle(SizeType.Percent,50));
                    content.Controls.Add(FileRow("Boot ELF", preferences.BootElf, v=>preferences.BootElf=v),0,0);
                    content.Controls.Add(FileRow("App ELF", preferences.PairedApplicationElf, v=>preferences.PairedApplicationElf=v),0,1);
                }
                else content.Controls.Add(FileRow("App ELF",preferences.ApplicationElf,v=>preferences.ApplicationElf=v),0,0);
            }
            Control fileContent=content;
            if(dpi!=1) fileContent.Scale(new SizeF(dpi,dpi));
            var programTabs=new TabControl{Dock=DockStyle.Fill,Name="ProgramTabs",Font=Theme.Font(11)};
            Theme.Tabs(programTabs);
            programTabs.TabPages.Add(new TabPage("Erase"){BackColor=Theme.Dark});
            programTabs.TabPages.Add(new TabPage("Single Program"){BackColor=Theme.Dark});
            programTabs.TabPages.Add(new TabPage("Boot + App"){BackColor=Theme.Dark});
            int selected=mode==OperationMode.Erase?0:mode==OperationMode.BootApp?2:1;
            fileContent.Dock=DockStyle.Fill;programTabs.TabPages[selected].Controls.Add(fileContent);programTabs.SelectedIndex=selected;
            programTabs.SelectedIndexChanged+=(s,e)=>{int index=programTabs.SelectedIndex;SelectMode(index==0?OperationMode.Erase:index==2?OperationMode.BootApp:OperationMode.App);};
            files.Controls.Add(programTabs); files.ResumeLayout(true);
            status.Text = "Ready"; status.ForeColor = Theme.Blue;
        }

        Control FileRow(string caption,string value,Action<string> changed)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount=2, RowCount=2, Margin=new Padding(0,3,0,2) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,114));
            row.RowStyles.Add(new RowStyle(SizeType.Absolute,24)); row.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var label=Theme.Label(caption,13,false,Theme.Ink); label.Dock=DockStyle.Fill; row.Controls.Add(label,0,0); row.SetColumnSpan(label,2);
            var field=new Panel { Dock=DockStyle.Fill,BackColor=Theme.Ground,Margin=new Padding(0,1,14,1) };
            var text=new TextBox { Text=value??"",Font=Theme.Font(11.5f),ForeColor=Theme.Ink,BackColor=Theme.Ground,BorderStyle=BorderStyle.None,Multiline=false,Name=caption+"Path" };
            field.Controls.Add(text);
            field.Resize+=(s,e)=>text.SetBounds((int)(12*dpi),Math.Max(0,(field.Height-text.PreferredHeight)/2),Math.Max(20,field.Width-(int)(24*dpi)),text.PreferredHeight);
            field.Paint+=(s,e)=>{ using(var pen=new Pen(Theme.Line)) e.Graphics.DrawRectangle(pen,0,0,field.Width-1,field.Height-1); };
            text.TextChanged+=(s,e)=>{ changed(text.Text.Trim().Trim('"')); Persist(); };
            var browse=Theme.Button("Browse",false); browse.Dock=DockStyle.Fill; browse.Margin=new Padding(0,0,0,0);
            browse.Click+=(s,e)=>{
                using(var picker=new OpenFileDialog { Title="选择 "+caption,Filter="ELF 固件文件 (*.elf)|*.elf",CheckFileExists=true,Multiselect=false,RestoreDirectory=true })
                {
                    string previous=text.Text.Trim().Trim('"');
                    if(!String.IsNullOrEmpty(previous))
                    {
                        try {
                            string directory=Path.GetDirectoryName(Path.GetFullPath(previous));
                            if(Directory.Exists(directory)) picker.InitialDirectory=directory;
                            if(File.Exists(previous)) picker.FileName=Path.GetFileName(previous);
                        } catch(ArgumentException) { } catch(NotSupportedException) { }
                    }
                    if(picker.ShowDialog(this)==DialogResult.OK) text.Text=picker.FileName;
                }
            };
            row.Controls.Add(field,0,1); row.Controls.Add(browse,1,1); fileControls.Add(text); fileControls.Add(browse); return row;
        }

        void Persist()
        {
            try { store.Save(preferences); }
            catch(Exception ex) { if(!(ex is IOException || ex is UnauthorizedAccessException)) throw; status.Text="偏好保存失败，请检查用户目录权限"; }
        }

        void ShowSettings()
        {
            using(var dialog=new ConnectionDialog(preferences))
                if(dialog.ShowDialog(this)==DialogResult.OK) { preferences.Flasher=dialog.Flasher; preferences.DasPort=dialog.Port; preferences.CheckStartupFlag=dialog.CheckStartupFlag;preferences.RunAfterApp=dialog.RunAfterApp;Persist();connection.Text="DAS "+preferences.DasPort;SelectMode(preferences.LastMode); }
        }

        internal async Task ExecuteSelectionAsync()
        {
            if(busy || preferences.LastMode==OperationMode.Memory||preferences.LastMode==OperationMode.ConnectionTest) return;
            List<FlashStep> steps;
            try
            {
                if(!File.Exists(preferences.Flasher)) throw new InvalidOperationException("未找到烧录组件，请在“连接设置”中选择 AURIXFlasher.exe。");
                string stamp=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                steps=preferences.LastMode==OperationMode.Erase?new List<FlashStep>{BankErasePlan.Create(preferences,logRoot,stamp)}:FlashPlan.Create(preferences,logRoot,stamp);
            }
            catch(Exception ex) { status.Text=ex.Message; status.ForeColor=Color.FromArgb(185,64,64); Append("检查失败："+ex.Message); return; }
            var details=new List<string>(); foreach(var step in steps) details.Add(step.Name+"\r\n"+(step.Elf??"当前目标板全部 Flash"));
            string explanation=preferences.LastMode==OperationMode.Erase ? "Erase "+preferences.EraseBank+" only. Target will remain halted." : preferences.LastMode==OperationMode.BootApp ? "先写入 Boot，成功后自动写入 App。\r\n整个流程只需确认这一次。" : "将写入并校验所选的应用 ELF 文件。";
            string appElf=preferences.LastMode==OperationMode.App?preferences.ApplicationElf:preferences.PairedApplicationElf;
            bool startup=preferences.LastMode!=OperationMode.Erase&&preferences.CheckStartupFlag&&StartupFlagService.Supports(appElf);
            if(startup)explanation+="\r\nApp 校验通过后先读启动标志：相同则不改，不同则备份并更新。"+(preferences.RunAfterApp?"\r\n标志确认后复位运行。":"\r\n完成后保持停机。");
            using(var confirmation=new ConfirmDialog(execute.Text+"？",explanation,String.Join("\r\n\r\n",details)))
            { ExecutionConfirmations++; if((confirmOperation==null?confirmation.ShowDialog(this):confirmOperation(confirmation))!=DialogResult.OK) return; }
            Persist(); busy=true; SetBusy(true); transcript.Clear();
            DisconnectTarget();
            string oldLine; while(pendingLines.TryDequeue(out oldLine)) { }
            var runner=new FlasherRunner(preferences.Flasher,line=>Append(line));
            var started=DateTime.Now;
            try
            {
                var result=await FlashPlan.ExecuteAsync(steps,runner.RunAsync,(index,step)=>{
                    status.Text=steps.Count==1 ? "正在"+step.Name+"…" : "正在"+step.Name+"（"+(index+1)+" / "+steps.Count+"）";
                    Append("\n━━ "+step.Name+" ━━");
                });
                if(result.Success)
                {
                    string startupStatus="";
                    if(startup)
                    {
                        status.Text="App 校验通过 · 正在检查启动标志…";
                        var service=new StartupFlagService(()=>StartupFlagService.Open(preferences.DasPort,Append),runner.RunAsync,Append);
                        var flag=await service.EnsureAsync(preferences.DasPort,logRoot,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                        startupStatus=flag.Written?" · 启动标志已更新":" · 启动标志正确，未改写";
                        if(preferences.RunAfterApp){status.Text="启动标志已确认 · 正在复位并观察执行位置…";string observed=await service.StartAndObserveAsync();startupStatus+=observed.StartsWith("复位后已采样到")?" · 已复位，PC 已进入 App":" · 已请求复位，请查看执行位置";}
                    }
                    else if(preferences.LastMode!=OperationMode.Erase&&preferences.CheckStartupFlag)Append("此 ELF 入口不是 TC367 Boot 的 0xA000C000，未执行本项目启动标志步骤，完成后保持停机。");
                    status.Text=preferences.LastMode==OperationMode.Erase ? "擦除完成 · 目标板已保持停机" : "刷写完成 · 校验通过";
                    status.Text+=startupStatus;
                    status.ForeColor=Theme.Blue; Append("\n全部完成，用时 "+(DateTime.Now-started).TotalSeconds.ToString("F1")+" 秒。");
                }
                else
                {
                    status.Text=result.FailedStep+"失败 · 已停止后续操作"; status.ForeColor=Color.FromArgb(185,64,64);
                    Append("\n操作失败，退出码 "+result.ExitCode+"；完成 "+result.Completed+" / "+steps.Count+" 步。");
                }
                foreach(var step in steps) if(File.Exists(Path.ChangeExtension(step.Log,".txt"))) Append("日志："+step.Log);
            }
            catch(Exception ex) { status.Text="执行失败 · 请查看记录"; status.ForeColor=Color.FromArgb(185,64,64); Append("执行失败："+ex.Message); }
            finally { DrainLog(); busy=false; SetBusy(false); }
        }

        void SetBusy(bool value)
        {
            execute.Enabled=!value; settings.Enabled=!value;debugger.Enabled=!value;connectButton.Enabled=!value; foreach(var button in navigation) button.Enabled=!value;
            foreach(var control in fileControls) control.Enabled=!value;
            if(!value)foreach(var control in fileControls)if(control.Name=="RunAfterApp")control.Enabled=preferences.CheckStartupFlag;
            progress.Visible=value; if(value) status.ForeColor=Theme.Blue;
        }

        void Append(string line)
        {
            if(IsDisposed || Disposing) return;
            pendingLines.Enqueue(line);
        }
        void DrainLog()
        {
            if(IsDisposed || Disposing) return;
            string line; var batch=new StringBuilder();
            for(int i=0;i<500 && pendingLines.TryDequeue(out line);i++)batch.AppendLine(line);
            if(batch.Length==0)return;
            if(transcript.TextLength>400000) { transcript.Select(0,200000); transcript.SelectedText=""; }
            transcript.AppendText(batch.ToString()); transcript.SelectionStart=transcript.TextLength; transcript.ScrollToCaret();
        }
    }

    sealed class ConnectionDialog : Form
    {
        readonly TextBox path = new TextBox(); readonly NumericUpDown port = new NumericUpDown();
        readonly CheckBox startup=new CheckBox(),runAfter=new CheckBox();
        public string Flasher { get { return path.Text.Trim().Trim('"'); } }
        public int Port { get { return (int)port.Value; } }
        public bool CheckStartupFlag {get{return startup.Checked;}}
        public bool RunAfterApp {get{return runAfter.Checked;}}
        public ConnectionDialog(Preferences value)
        {
            SuspendLayout();
            Text="Settings"; BackColor=Theme.Ground; ForeColor=Theme.Ink;Font=Theme.Font(11); AutoScaleMode=AutoScaleMode.Dpi;
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(720,400); FormBorderStyle=FormBorderStyle.FixedDialog; StartPosition=FormStartPosition.CenterParent; MaximizeBox=MinimizeBox=false;
            var heading=Theme.Label("Settings",20,true,Theme.Ink); heading.SetBounds(26,14,600,44); Controls.Add(heading);
            var portLabel=Theme.Label("DAS Port",11,false,Theme.Ink); portLabel.SetBounds(28,73,180,36); Controls.Add(portLabel);
            port.Font=Theme.Font(11); port.Minimum=0; port.Maximum=255; port.Value=Math.Max(0,Math.Min(255,value.DasPort)); port.SetBounds(180,74,120,32); Controls.Add(port);
            var fileLabel=Theme.Label("Flasher",11,false,Theme.Ink); fileLabel.SetBounds(28,124,600,34); Controls.Add(fileLabel);
            path.Font=Theme.Font(10);path.BackColor=Theme.Dark;path.ForeColor=Theme.Ink; path.Text=value.Flasher; path.SetBounds(28,163,550,32); Controls.Add(path);
            var browse=Theme.Button("…",false); browse.SetBounds(592,160,90,38);
            browse.Click+=(s,e)=>{ using(var picker=new OpenFileDialog { Filter="烧录组件 (AURIXFlasher.exe)|AURIXFlasher.exe",CheckFileExists=true }) if(picker.ShowDialog(this)==DialogResult.OK) path.Text=picker.FileName; }; Controls.Add(browse);
            startup.Text="Check startup flag";startup.Checked=value.CheckStartupFlag;startup.ForeColor=Theme.Ink;startup.AutoSize=true;startup.SetBounds(30,220,270,30);Controls.Add(startup);
            runAfter.Text="Reset and run after program";runAfter.Checked=value.RunAfterApp;runAfter.Enabled=startup.Checked;runAfter.ForeColor=Theme.Ink;runAfter.AutoSize=true;runAfter.SetBounds(30,254,310,30);Controls.Add(runAfter);startup.CheckedChanged+=(s,e)=>runAfter.Enabled=startup.Checked;
            var help=Theme.Button("Help",false);help.SetBounds(28,328,104,42);help.Click+=(s,e)=>{string guide=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WORKBENCH.md");if(File.Exists(guide))System.Diagnostics.Process.Start(guide);};Controls.Add(help);
            var cancel=Theme.Button("Cancel",false); cancel.SetBounds(416,328,120,42); cancel.DialogResult=DialogResult.Cancel; Controls.Add(cancel);
            var save=Theme.Button("Save",true); save.SetBounds(552,328,130,42);
            save.Click+=(s,e)=>DialogResult=DialogResult.OK;Controls.Add(save);
            AcceptButton=save; CancelButton=cancel;
            AutoScaleDimensions=new SizeF(96,96); ResumeLayout(false); PerformAutoScale();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try { Application.Run(new MainForm()); }
            catch(Exception ex) { MessageBox.Show("Startup failed: "+ex.Message,"Aurix Workbench",MessageBoxButtons.OK,MessageBoxIcon.Error); }
        }
    }
}
