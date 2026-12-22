using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AurixDesktop
{
    public sealed class DebugForm : Form
    {
        readonly Preferences preferences;
        readonly Action save;
        readonly Action<string> externalLog;
        readonly DebugSession session;
        readonly TextBox elfPath=new TextBox(),filter=new TextBox();
        readonly ComboBox entry=new ComboBox();
        readonly Label stateLabel=Theme.Label("尚未连接 · 打开窗口不会控制目标板",11,true,Theme.Blue);
        readonly Label sourceLabel=Theme.Label("导入 ELF 后选择源码",10,false,Theme.Muted);
        readonly ListBox files=new ListBox(),breakpoints=new ListBox();
        readonly TreeView projects=new TreeView();
        readonly TabControl documents=new TabControl();
        readonly Dictionary<string,TabPage> openDocuments=new Dictionary<string,TabPage>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,int> scrollPositions=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        MemoryView memory;
        bool changingDocument;
        readonly SourceCodeView source=new SourceCodeView();
        readonly RichTextBox assembly=new RichTextBox(),transcript=new RichTextBox();
        readonly List<Control> idleControls=new List<Control>();
        readonly System.Windows.Forms.Timer poll=new System.Windows.Forms.Timer{Interval=400};
        readonly ModernButton connect=Theme.Button("连接",false),start=Theme.Button("启动调试",true),resume=Theme.Button("继续 F5",false),pause=Theme.Button("暂停 F6",false),lineStep=Theme.Button("行步进 F11",false),instructionStep=Theme.Button("指令步进",false);
        ElfSymbols symbols;DebugSourceMap map;
        string displayedFile;
        string[] sourceLines=new string[0];
        Dictionary<int,uint> lineAddresses=new Dictionary<int,uint>();
        readonly Dictionary<string,string> locatedFiles=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        CancellationTokenSource stepping;
        bool working,sourceStepping,closing,polling,closeWhenIdle;
        Task pollingTask=Task.FromResult(0);
        string lastPollingError;
        DebugSnapshot last=new DebugSnapshot();
        public DebugForm(Preferences value,Action persist,Action<string> log)
            :this(value,persist,log,null){}
        internal DebugForm(Preferences value,Action persist,Action<string> log,IDebugTarget target)
        {
            SuspendLayout();
            preferences=value;save=persist;externalLog=log;
            session=new DebugSession(target??new McdDebugTarget(QueueTrace));
            Text="Aurix Workbench · Debug";Name="DebugWindow";Font=Theme.Font(10);BackColor=Theme.Ground;
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(1500,900);MinimumSize=new Size(1000,650);StartPosition=FormStartPosition.CenterParent;KeyPreview=true;
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(8),BackColor=Theme.Ground};
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<4;i++)grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));Controls.Add(grid);
            var config=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,AutoSize=true};
            config.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,45));config.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));config.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,110));config.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,135));
            config.Controls.Add(new Label{Text="ELF",AutoSize=true,ForeColor=Theme.Ink,Margin=new Padding(0,12,0,0)},0,0);
            elfPath.ReadOnly=true;elfPath.Dock=DockStyle.Fill;elfPath.Margin=new Padding(0,8,6,4);elfPath.Name="DebugElfPath";config.Controls.Add(elfPath,1,0);
            config.Controls.Add(Button("Import ELF",async()=>await PickElf()),2,0);config.Controls.Add(Button("Source Root",()=>{PickSourceRoot();return Task.FromResult(0);}),3,0);grid.Controls.Add(config,0,0);
            var launch=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true};
            launch.Controls.Add(new Label{Text="Entry",AutoSize=true,ForeColor=Theme.Ink,Margin=new Padding(0,12,6,0)});
            entry.Name="DebugEntry";entry.DropDownStyle=ComboBoxStyle.DropDown;entry.Width=310;entry.Text=String.IsNullOrWhiteSpace(preferences.DebugEntry)?"main":preferences.DebugEntry;entry.Margin=new Padding(0,7,10,3);idleControls.Add(entry);launch.Controls.Add(entry);
            grid.Controls.Add(launch,0,1);
            var toolbar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=false,Height=42,WrapContents=false,AutoScroll=false};
            foreach(var button in new[]{connect,start,resume,pause,lineStep,instructionStep}){button.Font=Theme.Font(15);button.Height=36;button.Width=54;button.Margin=new Padding(0,2,4,2);toolbar.Controls.Add(button);}
            connect.Text="⌁";start.Text="▶";resume.Text="▷";pause.Text="Ⅱ";lineStep.Text="↓";instructionStep.Text="·→";
            string[] tips={"Connect / Disconnect","Start at entry","Continue (F5)","Pause (F6)","Step Into (F11)","Instruction Step"};int tipIndex=0;
            foreach(var button in new[]{connect,start,resume,pause,lineStep,instructionStep})new ToolTip().SetToolTip(button,tips[tipIndex++]);
            connect.Name="DebugConnect";start.Name="DebugStart";pause.Name="DebugPause";resume.Name="DebugContinue";
            var restart=Button("↻",async()=>await StartAsync());restart.Name="DebugRestart";restart.Width=54;restart.Font=Theme.Font(16);toolbar.Controls.Add(restart);new ToolTip().SetToolTip(restart,"Restart");
            var stepOver=Button("⇥",async()=>await StepOverAsync());stepOver.Name="DebugStepOver";stepOver.Width=54;stepOver.Font=Theme.Font(16);toolbar.Controls.Add(stepOver);new ToolTip().SetToolTip(stepOver,"Step Over");
            var stepOut=Button("↰",async()=>await StepOutAsync());stepOut.Name="DebugStepReturn";stepOut.Width=54;stepOut.Font=Theme.Font(16);toolbar.Controls.Add(stepOut);new ToolTip().SetToolTip(stepOut,"Step Return");
            grid.Controls.Add(toolbar,0,2);
            stateLabel.Dock=DockStyle.Fill;stateLabel.AutoSize=true;stateLabel.Padding=new Padding(0,8,0,8);stateLabel.Name="DebugState";grid.Controls.Add(stateLabel,0,3);
            var split=new SplitContainer{Dock=DockStyle.Fill,FixedPanel=FixedPanel.Panel1,SplitterDistance=250,Size=new Size(1400,700),Panel1MinSize=180,Panel2MinSize=600};grid.Controls.Add(split,0,4);
            var browser=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,BackColor=Theme.Dark};browser.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));browser.RowStyles.Add(new RowStyle(SizeType.Absolute,32));browser.RowStyles.Add(new RowStyle(SizeType.Absolute,36));browser.RowStyles.Add(new RowStyle(SizeType.Percent,100));split.Panel1.Controls.Add(browser);
            browser.Controls.Add(Theme.Label("PROJECT",10,true,Theme.Muted),0,0);
            filter.Dock=DockStyle.Fill;filter.Name="SourceFilter";filter.BackColor=Theme.Ground;filter.ForeColor=Theme.Ink;filter.TextChanged+=(s,e)=>FilterFiles();browser.Controls.Add(filter,0,1);
            files.SelectedIndexChanged+=(s,e)=>{if(!changingDocument)ShowFile(files.SelectedItem as string);};
            files.FormattingEnabled=true;files.Format+=(s,e)=>{string path=e.ListItem as string;if(path!=null)e.Value=Path.GetFileName(path)+"   ["+Path.GetDirectoryName(path)+"]";};
            projects.Dock=DockStyle.Fill;projects.Name="ProjectTree";projects.BackColor=Theme.Dark;projects.ForeColor=Theme.Ink;projects.BorderStyle=BorderStyle.None;projects.Font=Theme.Font(10);
            projects.ShowLines=false;projects.ShowRootLines=false;projects.ShowPlusMinus=true;projects.FullRowSelect=true;projects.HideSelection=false;projects.ItemHeight=25;
            var projectMenu=new ContextMenuStrip();
            projectMenu.Items.Add("Import Project",null,(s,e)=>ImportProject());
            projectMenu.Items.Add("Remove Project",null,(s,e)=>RemoveProject());
            projects.AfterSelect+=(s,e)=>{var path=e.Node.Tag as string;if(path!=null&&File.Exists(path))ShowFile(path);};
            projects.NodeMouseClick+=(s,e)=>{projects.SelectedNode=e.Node;if(e.Button==MouseButtons.Right)projectMenu.Show(projects,e.Location);};
            browser.Controls.Add(projects,0,2);
            var right=new SplitContainer{Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,Size=new Size(1100,700),SplitterDistance=500,Panel1MinSize=220,Panel2MinSize=100};split.Panel2.Controls.Add(right);
            var upper=new SplitContainer{Dock=DockStyle.Fill,SplitterDistance=680,Size=new Size(1100,500),Panel1MinSize=300,Panel2MinSize=280};right.Panel1.Controls.Add(upper);
            var code=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,BackColor=Theme.Dark};code.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));code.RowStyles.Add(new RowStyle(SizeType.AutoSize));code.RowStyles.Add(new RowStyle(SizeType.Percent,100));upper.Panel1.Controls.Add(code);
            var sourceHeader=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true};sourceLabel.AutoSize=true;sourceLabel.Margin=new Padding(0,12,10,3);sourceHeader.Controls.Add(sourceLabel);
            sourceHeader.Controls.Add(Button("Locate File",()=>{LocateSource();return Task.FromResult(0);}));code.Controls.Add(sourceHeader,0,0);
            ConfigureSource();documents.Dock=DockStyle.Fill;documents.Name="SourceTabs";Theme.Tabs(documents);documents.SelectedIndexChanged+=(s,e)=>{if(changingDocument||documents.SelectedTab==null)return;string path=documents.SelectedTab.Tag as string;if(path!=null&&path!=displayedFile)ShowFile(path);};code.Controls.Add(documents,0,1);
            var welcome=new TabPage("Welcome"){BackColor=Theme.Dark};welcome.Controls.Add(Theme.Label("Import an ELF to open source files.",11,false,Theme.Muted));documents.TabPages.Add(welcome);
            memory=new MemoryView(preferences,save,Log,isBusy=>{if(isBusy)stateLabel.Text="Memory operation running";},false,true,()=>!session.Connected);
            upper.Panel2.Controls.Add(memory);
            var breakpointPage=new TabPage("Breakpoints"){BackColor=Theme.Dark};var breakpointLayout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};breakpointLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));breakpointLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            breakpoints.Dock=DockStyle.Fill;breakpoints.Name="DebugBreakpoints";breakpoints.HorizontalScrollbar=true;breakpoints.DoubleClick+=(s,e)=>NavigateBreakpoint();breakpointLayout.Controls.Add(breakpoints,0,1);
            breakpointLayout.Controls.Add(Button("Remove",()=>RemoveSelectedBreakpoint()),0,1);breakpointPage.Controls.Add(breakpointLayout);memory.AddWorkbenchTab(breakpointPage);
            Output(assembly);Output(transcript);
            var consoleTabs=new TabControl{Dock=DockStyle.Fill};Theme.Tabs(consoleTabs);consoleTabs.TabPages.Add(Page("Console",transcript));right.Panel2.Controls.Add(consoleTabs);
            connect.Click+=async(s,e)=>await Work(async()=>{if(session.Connected){session.Dispose();ApplySnapshot(new DebugSnapshot());}else{memory.ReleaseForDebugger();ApplySnapshot(await Task.Run(()=>session.Connect(preferences.DasPort)));}});
            start.Click+=async(s,e)=>await StartAsync();resume.Click+=async(s,e)=>await Work(async()=>{ApplySnapshot(await Task.Run(()=>session.Continue()));await ShowStoppedCode();});
            pause.Click+=async(s,e)=>{if(sourceStepping){if(stepping!=null)stepping.Cancel();return;}await Work(async()=>{ApplySnapshot(await Task.Run(()=>session.Pause()));await ShowStoppedCode();});};
            lineStep.Click+=async(s,e)=>await StepAsync(true);instructionStep.Click+=async(s,e)=>await StepAsync(false);
            // Background observation must not enter Work: disabling the focused source grid on
            // every timer tick drops keyboard focus and repeatedly repaints the entire window.
            poll.Tick+=(s,e)=>{if(!working&&!polling&&!closing&&session.Connected)pollingTask=PollAsync();};
            Shown+=async(s,e)=>{
                Rectangle area=Screen.FromControl(this).WorkingArea;
                if(Width>area.Width-30||Height>area.Height-30){MinimumSize=new Size(Math.Min(MinimumSize.Width,area.Width-30),Math.Min(MinimumSize.Height,area.Height-30));Size=new Size(Math.Min(Width,area.Width-30),Math.Min(Height,area.Height-30));CenterToScreen();}
                split.SplitterDistance=Math.Min((int)(230*CurrentAutoScaleDimensions.Width/96f),split.Width/3);
                upper.SplitterDistance=Math.Max(upper.Panel1MinSize,Math.Min((int)(upper.Width*0.63),upper.Width-upper.Panel2MinSize-4));
                right.SplitterDistance=Math.Max(right.Panel1MinSize,Math.Min((int)(right.Height*0.73),right.Height-right.Panel2MinSize-4));
                string previous=preferences.DebugElf;
                if(String.IsNullOrWhiteSpace(previous))previous=preferences.SymbolsElf;
                if(String.IsNullOrWhiteSpace(previous))previous=preferences.ApplicationElf;
                if(!String.IsNullOrWhiteSpace(previous)&&File.Exists(previous))await LoadElfAsync(previous);
                RebuildProjects();
                poll.Start();
            };
            KeyDown+=async(s,e)=>{
                if(e.KeyCode==Keys.F9){e.Handled=e.SuppressKeyPress=true;await ToggleSelectedLine();}
                else if(e.KeyCode==Keys.F5){e.Handled=e.SuppressKeyPress=true;if(resume.Enabled)resume.PerformClick();}
                else if(e.KeyCode==Keys.F6){e.Handled=e.SuppressKeyPress=true;if(pause.Enabled)pause.PerformClick();}
                else if(e.KeyCode==Keys.F11){e.Handled=e.SuppressKeyPress=true;await StepAsync(true);}
            };
            FormClosing+=(s,e)=>{
                if(working){e.Cancel=true;Log("请等待当前操作结束；行步进可按暂停取消。");return;}
                if(polling){e.Cancel=true;closeWhenIdle=true;poll.Stop();return;}
                try{session.Dispose();closing=true;poll.Stop();preferences.DebugEntry=entry.Text;save();}
                catch(Exception ex){e.Cancel=true;closeWhenIdle=false;poll.Start();stateLabel.Text="关闭失败："+ex.Message+" 请先暂停再关闭。";Log(stateLabel.Text);}
            };
            FormClosed+=(s,e)=>poll.Dispose();UpdateButtons();
            AutoScaleDimensions=new SizeF(96,96);ResumeLayout(false);PerformAutoScale();
            float scale=CurrentAutoScaleDimensions.Width/96f;
            source.Font=new Font("Consolas",10.5f*scale);
        }
        ModernButton Button(string text,Func<Task> action)
        {
            var button=Theme.Button(text,false);button.Font=Theme.Font(10.5f);button.Height=38;button.Width=125;button.Margin=new Padding(0,3,6,3);
            button.Click+=async(s,e)=>{try{await action();}catch(Exception ex){Report(ex);}};idleControls.Add(button);return button;
        }
        static TabPage Page(string text,Control control){var page=new TabPage(text){BackColor=Theme.Dark};page.Controls.Add(control);return page;}
        static void Output(RichTextBox box){box.Dock=DockStyle.Fill;box.ReadOnly=true;box.Font=new Font("Consolas",10);box.WordWrap=false;box.DetectUrls=false;box.BackColor=Theme.Ground;box.ForeColor=Theme.Ink;}
        void ConfigureSource()
        {
            source.Dock=DockStyle.Fill;source.Name="DebugSource";
            source.HasBreakpoint=line=>session.Breakpoints.Any(b=>b.File==displayedFile&&b.Line==line);
            source.IsExecutable=line=>lineAddresses.ContainsKey(line);
            source.BreakpointRequested+=async line=>await ToggleLine(line);
        }
        void QueueTrace(string message)
        {
            if(IsDisposed||closing)return;
            if(InvokeRequired){if(IsHandleCreated)try{BeginInvoke((Action)(()=>Log(message)));}catch(InvalidOperationException){}return;}Log(message);
        }
        void Log(string message)
        {
            if(closing||IsDisposed)return;
            if(InvokeRequired){if(IsHandleCreated)try{BeginInvoke((Action)(()=>Log(message)));}catch(InvalidOperationException){}return;}
            if(transcript.TextLength>200000){transcript.Select(0,100000);transcript.SelectedText="";}
            transcript.AppendText(DateTime.Now.ToString("HH:mm:ss.fff")+" "+message+Environment.NewLine);externalLog("[调试] "+message);
        }
        void Report(Exception error){stateLabel.Text="失败："+error.Message;Log(error.ToString());}
        Task OnUiAsync(Action action)
        {
            if(!InvokeRequired){action();return Task.FromResult(0);}
            var done=new TaskCompletionSource<int>();
            BeginInvoke((Action)(()=>{try{action();done.SetResult(0);}catch(Exception error){done.SetException(error);}}));
            return done.Task;
        }
        async Task Work(Func<Task> action)
        {
            if(working||closing)return;working=true;UpdateButtons();
            Exception failure=null;
            try{await pollingTask;await action();}
            catch(Exception ex){failure=ex;}
            if(failure!=null)await OnUiAsync(()=>Report(failure));
            await OnUiAsync(()=>{working=false;UpdateButtons();});
        }
        async Task PollAsync()
        {
            polling=true;
            try{await RefreshAsync(false);lastPollingError=null;}
            catch(Exception ex){if(lastPollingError!=ex.Message){lastPollingError=ex.Message;Report(ex);}}
            finally
            {
                polling=false;
                if(closeWhenIdle&&!working&&!IsDisposed)BeginInvoke((Action)(()=>Close()));
            }
        }
        void UpdateButtons()
        {
            bool halted=session.Connected&&last.State==3;bool running=session.Connected&&last.State==1;
            foreach(var control in idleControls)control.Enabled=!working&&(!running||control.Name=="DebugRestart");
            connect.Enabled=!working;connect.Text=session.Connected?"×":"⌁";
            start.Enabled=!working;resume.Enabled=!working&&halted;pause.Enabled=sourceStepping||(!working&&session.Connected);
            lineStep.Enabled=!working&&halted&&map!=null;instructionStep.Enabled=!working&&halted;
            foreach(var control in idleControls)if(control.Name=="DebugStepOver"||control.Name=="DebugStepReturn")control.Enabled=!working&&halted;
            filter.Enabled=!working;files.Enabled=!working;projects.Enabled=!working;source.Enabled=!working;
        }
        void ApplySnapshot(DebugSnapshot snapshot)
        {
            DisplaySnapshot(snapshot,true);
        }
        void DisplaySnapshot(DebugSnapshot snapshot,bool navigate)
        {
            last=snapshot;
            string state=snapshot.State==3?"CPU0 已暂停":snapshot.State==1?"CPU0 运行中":snapshot.State==0?"未连接":"CPU0 状态 "+snapshot.State;
            stateLabel.Text=state+(snapshot.Pc.HasValue?" · PC 0x"+snapshot.Pc.Value.ToString("X8"):"")+(String.IsNullOrWhiteSpace(snapshot.Message)?"":" · "+snapshot.Message);
            if(snapshot.State==1){assembly.Text="CPU0 运行中；暂停或命中断点后刷新汇编与源码位置。";source.CurrentPcLine=0;source.RefreshGutter();}
            if(snapshot.State==3&&snapshot.Pc.HasValue&&map!=null)
            {
                var location=map.At(snapshot.Pc.Value);
                if(location!=null){if(navigate){if(displayedFile!=location.File){files.SelectedItem=location.File;if(displayedFile!=location.File)ShowFile(location.File);}SelectLine(location.Line);}source.CurrentPcLine=displayedFile==location.File?location.Line:0;}
                else sourceLabel.Text="PC 无源码行映射 · 0x"+snapshot.Pc.Value.ToString("X8");
                source.RefreshGutter();
            }
        }
        async Task RefreshAsync(bool force)
        {
            DebugSnapshot snapshot=await Task.Run(()=>session.Snapshot());
            bool positionChanged=snapshot.State!=last.State||snapshot.Pc!=last.Pc;
            if(force||positionChanged||snapshot.Message!=last.Message)
            {
                DisplaySnapshot(snapshot,force||positionChanged);
                if(snapshot.State==3&&(force||positionChanged)){Log(stateLabel.Text);await ShowStoppedCode();}
                if(positionChanged)UpdateButtons();
            }
        }
        async Task ShowStoppedCode()
        {
            if(last.State!=3||!last.Pc.HasValue)return;uint pc=last.Pc.Value;
            try{byte[] bytes=await Task.Run(()=>session.ReadCode(pc));string code=await Task.Run(()=>Disassembler.Decode(preferences.Objdump,pc,bytes));assembly.Text="板上实际读取的 32 字节 · "+(symbols==null?"未导入函数符号":symbols.FunctionAt(pc))+Environment.NewLine+code;}
            catch(Exception ex){assembly.Text="PC 0x"+pc.ToString("X8")+" · CPU0 已暂停；汇编读取失败："+ex.Message;Log(assembly.Text);}
        }
        async Task StartAsync()
        {
            if(working)return;
            await Work(async()=>{
                string actual;uint address=DebugSession.ResolveEntry(symbols,entry.Text,out actual);
                preferences.DebugEntry=entry.Text;save();Log("复位 MCU，运行至 "+actual+" · 0x"+address.ToString("X8"));
                ApplySnapshot(await Task.Run(()=>session.Start(address,preferences.DasPort)));await ShowStoppedCode();
            });
        }
        async Task StepAsync(bool sourceLine)
        {
            if(working||!session.Connected||last.State!=3)return;
            stepping=new CancellationTokenSource();sourceStepping=sourceLine;
            try{await Work(async()=>{ApplySnapshot(await Task.Run(()=>session.Step(sourceLine,map,stepping.Token)));Log(stateLabel.Text);await ShowStoppedCode();});}
            finally{sourceStepping=false;stepping.Dispose();stepping=null;UpdateButtons();}
        }
        async Task StepOverAsync()
        {
            if(working||!session.Connected||last.State!=3)return;
            stepping=new CancellationTokenSource();sourceStepping=true;
            try{await Work(async()=>{ApplySnapshot(await Task.Run(()=>session.StepOver(map,stepping.Token)));Log(stateLabel.Text);await ShowStoppedCode();});}
            finally{sourceStepping=false;stepping.Dispose();stepping=null;UpdateButtons();}
        }
        async Task StepOutAsync()
        {
            if(working||!session.Connected||last.State!=3)return;
            stepping=new CancellationTokenSource();sourceStepping=true;
            try{await Work(async()=>{ApplySnapshot(await Task.Run(()=>session.StepReturn(stepping.Token)));Log(stateLabel.Text);await ShowStoppedCode();});}
            finally{sourceStepping=false;stepping.Dispose();stepping=null;UpdateButtons();}
        }
        async Task PickElf()
        {
            using(var picker=new OpenFileDialog{Title="选择与板上程序一致、带调试信息的 ELF",Filter="ELF (*.elf)|*.elf",CheckFileExists=true,RestoreDirectory=true})
                if(picker.ShowDialog(this)==DialogResult.OK)await LoadElfAsync(picker.FileName);
        }
        internal async Task LoadElfAsync(string path)
        {
            await Work(async()=>{
                if(session.Connected)throw new InvalidOperationException("更换 ELF 前请先暂停并断开调试连接。");
                var loaded=await Task.Run(()=>ElfSymbols.Load(path));var mapping=await Task.Run(()=>DebugSourceMap.Load(path,preferences.Objdump));
                await OnUiAsync(()=>{
                    symbols=loaded;map=mapping;memory.SetSymbols(loaded,path);locatedFiles.Clear();session.Breakpoints.Clear();UpdateBreakpointList();
                    preferences.DebugElf=path;save();elfPath.Text=path;
                    string previous=entry.Text;entry.Items.Clear();entry.Items.AddRange(symbols.Functions.Select(f=>f.Name).Distinct().OrderBy(n=>n).Cast<object>().ToArray());entry.Text=previous;
                    FilterFiles();
                    string actual;try{uint address=DebugSession.ResolveEntry(symbols,entry.Text,out actual);var location=map.At(address);if(location!=null){files.SelectedItem=location.File;SelectLine(location.Line);}}
                    catch(InvalidOperationException){Log("未找到默认 main；请从启动停点列表选择实际函数，例如 core0_main。");}
                    Log("已导入 "+symbols.Functions.Count+" 个函数、"+map.Lines.Count+" 条源码行映射。请确保 ELF 和源码与板上固件为同一次构建。");
                    if(map.Lines.Count==0)Log("ELF 无可用源码行信息，请带 -g 重新构建；仍可用函数/地址启动和指令步进。");
                });
            });
        }
        void FilterFiles()
        {
            if(map==null)return;string previous=files.SelectedItem as string;
            files.BeginUpdate();files.Items.Clear();files.Items.AddRange(map.Lines.Select(l=>l.File).Distinct(StringComparer.OrdinalIgnoreCase).Where(f=>f.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0).OrderBy(f=>f).Cast<object>().ToArray());files.EndUpdate();
            if(previous!=null&&files.Items.Contains(previous))files.SelectedItem=previous;
            RebuildProjects();
        }
        void PickSourceRoot()
        {
            using(var picker=new FolderBrowserDialog{Description="选择包含源码的工程根目录",SelectedPath=preferences.DebugSourceRoot??""})
            {if(picker.ShowDialog(this)!=DialogResult.OK)return;preferences.DebugSourceRoot=picker.SelectedPath;save();if(displayedFile!=null)ShowFile(displayedFile);}
        }
        void LocateSource()
        {
            if(displayedFile==null)return;
            using(var picker=new OpenFileDialog{Title="定位 "+displayedFile,Filter="源码文件|*.c;*.h;*.cpp;*.hpp;*.s;*.src|所有文件|*.*",CheckFileExists=true,RestoreDirectory=true})
            {if(picker.ShowDialog(this)!=DialogResult.OK)return;locatedFiles[displayedFile]=picker.FileName;ShowFile(displayedFile);}
        }
        void ImportProject()
        {
            using(var dialog=new FolderBrowserDialog{Description="Select project folder"})
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                if(preferences.DebugProjects==null)preferences.DebugProjects=new List<string>();
                if(!preferences.DebugProjects.Contains(dialog.SelectedPath,StringComparer.OrdinalIgnoreCase))preferences.DebugProjects.Add(dialog.SelectedPath);
                preferences.DebugSourceRoot=dialog.SelectedPath;save();RebuildProjects();
            }
        }
        void RemoveProject()
        {
            var node=projects.SelectedNode;
            while(node!=null&&node.Parent!=null)node=node.Parent;
            if(node==null||preferences.DebugProjects==null)return;
            string path=node.Tag as string;
            if(path==null)return;
            preferences.DebugProjects.RemoveAll(p=>String.Equals(p,path,StringComparison.OrdinalIgnoreCase));save();RebuildProjects();
        }
        void RebuildProjects()
        {
            if(projects.IsDisposed)return;
            projects.BeginUpdate();projects.Nodes.Clear();
            var elf=new TreeNode("ELF Sources");projects.Nodes.Add(elf);
            if(map!=null)foreach(string path in map.Lines.Select(l=>l.File).Distinct(StringComparer.OrdinalIgnoreCase).Where(p=>p.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0).OrderBy(p=>p))
                elf.Nodes.Add(new TreeNode(Path.GetFileName(path)){Tag=path,ToolTipText=path});
            elf.Expand();
            if(preferences.DebugProjects!=null)foreach(string root in preferences.DebugProjects.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var project=new TreeNode(Path.GetFileName(root.TrimEnd('\\','/'))){Tag=root,ToolTipText=root};projects.Nodes.Add(project);
                AddProjectFiles(project,root,0,new int[]{0});project.Expand();
            }
            projects.EndUpdate();
        }
        void AddProjectFiles(TreeNode parent,string folder,int depth,int[] total)
        {
            if(depth>12||total[0]>5000)return;
            try
            {
                foreach(string directory in Directory.GetDirectories(folder).OrderBy(p=>p))
                {
                    if(total[0]>5000)break;
                    var info=new DirectoryInfo(directory);
                    if((info.Attributes&FileAttributes.ReparsePoint)!=0||new[]{".git","obj","bin","node_modules"}.Contains(info.Name,StringComparer.OrdinalIgnoreCase))continue;
                    var node=new TreeNode(info.Name);AddProjectFiles(node,directory,depth+1,total);
                    if(node.Nodes.Count>0)parent.Nodes.Add(node);
                }
                foreach(string file in Directory.GetFiles(folder).Where(p=>new[]{".c",".h",".cpp",".hpp",".s",".S"}.Contains(Path.GetExtension(p),StringComparer.OrdinalIgnoreCase)).OrderBy(p=>p))
                {
                    if(total[0]++>5000)break;
                    if(file.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0)parent.Nodes.Add(new TreeNode(Path.GetFileName(file)){Tag=file,ToolTipText=file});
                }
            }
            catch(UnauthorizedAccessException){}catch(IOException){}
        }
        void ShowFile(string file)
        {
            if(file==null)return;
            if(displayedFile!=null&&source.LineCount>0)scrollPositions[displayedFile]=source.ScrollLine;
            displayedFile=file;source.SetLines(new string[0]);sourceLines=new string[0];lineAddresses.Clear();
            try
            {
                string path;if(!locatedFiles.TryGetValue(file,out path))path=File.Exists(file)?file:map==null?null:map.ResolveFile(file,preferences.DebugSourceRoot);
                if(path==null){sourceLabel.Text=file+" · 找不到源码，请选择根目录或定位源码文件";return;}
                if(new FileInfo(path).Length>4*1024*1024)throw new IOException("源码文件超过 4 MB 显示上限。");
                sourceLines=File.ReadAllLines(path);if(sourceLines.Length>100000)throw new IOException("源码超过 100000 行显示上限。");
                if(map!=null)lineAddresses=map.Lines.Where(l=>l.File==file).GroupBy(l=>l.Line).ToDictionary(g=>g.Key,g=>map.BreakpointAt(file,g.Key).Address);
                sourceLabel.Text=path;
                TabPage page;if(!openDocuments.TryGetValue(file,out page))
                {page=new TabPage(Path.GetFileName(path)){Tag=file,BackColor=Theme.Ground,ToolTipText=path};openDocuments.Add(file,page);documents.TabPages.Add(page);}
                changingDocument=true;page.Controls.Add(source);documents.SelectedTab=page;changingDocument=false;
                source.SetLines(sourceLines);source.RefreshGutter();
                int top;if(scrollPositions.TryGetValue(file,out top)&&source.LineCount>0)source.ScrollToLine(Math.Min(top,source.LineCount));
            }
            catch(Exception ex){Report(ex);}
        }
        void SelectLine(int line)
        {
            if(line<1||line>source.LineCount)return;
            source.SelectLine(line);
        }
        async Task ToggleSelectedLine()
        {
            await ToggleLine(source.CurrentLine);
        }
        async Task ToggleLine(int line)
        {
            if(working||map==null||displayedFile==null||line<1||line>source.LineCount)return;
            try
            {
                var location=map.BreakpointAt(displayedFile,line);
                await Work(()=>{session.Toggle(location);UpdateBreakpointList();source.RefreshGutter();Log("断点列表已更新："+location+"；继续/启动时部署。");return Task.FromResult(0);});
            }
            catch(Exception ex){Report(ex);}
        }
        void UpdateBreakpointList(){breakpoints.Items.Clear();breakpoints.Items.AddRange(session.Breakpoints.Cast<object>().ToArray());}
        async Task RemoveSelectedBreakpoint()
        {
            var item=breakpoints.SelectedItem as DebugBreakpoint;if(item==null)return;
            await Work(()=>{session.Remove(item);UpdateBreakpointList();source.RefreshGutter();return Task.FromResult(0);});
        }
        void NavigateBreakpoint(){var item=breakpoints.SelectedItem as DebugBreakpoint;if(item==null)return;files.SelectedItem=item.File;ShowFile(item.File);SelectLine(item.Line);}
    }
}
