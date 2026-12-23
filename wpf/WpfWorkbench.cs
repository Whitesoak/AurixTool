using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Path=System.IO.Path;
using AurixCanProgram;

namespace AurixDesktop
{
    internal sealed partial class WpfWorkbench : Window
    {
        PreferenceStore store;
        readonly Preferences preferences;
        McdMemoryReader connection=new McdMemoryReader();
        readonly Grid shell=new Grid(),content=new Grid();
        readonly TextBox console=new TextBox();
        readonly TextBlock heading=WpfUi.Text("Aurix Workbench",22,true),description=WpfUi.Text("",12,false);
        readonly Border toast=new Border{Width=450,Height=76,CornerRadius=new CornerRadius(13),Visibility=Visibility.Collapsed,
            BorderThickness=new Thickness(1),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        readonly TextBlock toastText=WpfUi.Text("",16,true);
        readonly DispatcherTimer toastTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(0.5)};
        int toastGeneration;
        readonly DispatcherTimer saveTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
        readonly Button connectButton;
        readonly Dictionary<string,Button> navigation=new Dictionary<string,Button>();
        TextBox appElf,bootElf,pairedElf,convertElf,convertOutput;
        TextBox canBin;
        Button canConnectButton,canRunButton,canSettingsButton;
        TextBlock canStatus,canBinInfo,canProgressText;
        ListBox canPreview;
        TextBox canTraffic;
        ProgressBar canProgress;
        readonly DispatcherTimer canPreviewTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(450)};
        readonly DispatcherTimer canTraceTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
        readonly Queue<string> canTraceQueue=new Queue<string>();
        StreamWriter canLogWriter;
        int canPreviewGeneration;
        CanProgramSession canSession;
        readonly object canLogGate=new object();
        string canLogFile;
        string selectedEraseBank;
        bool busy;
        public WpfWorkbench()
        {
            string portable=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"workbench.settings.xml");
            store=new PreferenceStore(File.Exists(portable)?portable:Paths.Settings);
            preferences=store.Load();
            if(!File.Exists(preferences.Flasher)&&File.Exists(Paths.FindFlasher()))preferences.Flasher=Paths.FindFlasher();
            McdMemoryReader.ConfiguredLibrary=preferences.DasLibrary;
            McdMemoryReader.ConfiguredServerName=preferences.DasServerName;
            McdMemoryReader.ConfiguredServerHardware=preferences.DasServerHardware;
            Title="Aurix Workbench";Width=800;Height=600;MinWidth=760;MinHeight=550;WindowStartupLocation=WindowStartupLocation.CenterScreen;
            WpfUi.DarkTitlebar(this);
            Background=WpfUi.Window;Foreground=WpfUi.Ink;FontFamily=new FontFamily("Segoe UI");
            shell.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(80)});
            shell.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});Content=shell;
            BuildSidebar();BuildMain();
            toast.Child=toastText;toastText.TextAlignment=TextAlignment.Center;toastText.TextWrapping=TextWrapping.Wrap;
            Grid.SetColumnSpan(toast,2);Panel.SetZIndex(toast,20);shell.Children.Add(toast);
            toastTimer.Tick+=(s,e)=>{toastTimer.Stop();FadeToast();};
            saveTimer.Tick+=(s,e)=>{saveTimer.Stop();Save();};
            canPreviewTimer.Tick+=(s,e)=>{canPreviewTimer.Stop();PreviewCanBin();};
            canTraceTimer.Tick+=(s,e)=>FlushCanTrace();canTraceTimer.Start();
            Closed+=(s,e)=>{toastTimer.Stop();canPreviewTimer.Stop();canTraceTimer.Stop();FlushCanTrace();CloseCanLog();toast.BeginAnimation(UIElement.OpacityProperty,null);if(saveTimer.IsEnabled){saveTimer.Stop();Save();}connection.Dispose();if(canSession!=null)canSession.Dispose();};
            Closing+=(s,e)=>{if(busy){e.Cancel=true;Toast("Please wait for the current operation",false);}};
            connectButton=WpfUi.Button("Connect",true);
            connectButton.Width=72;connectButton.FontSize=11;connectButton.Padding=new Thickness(3);connectButton.Margin=new Thickness(4,0,4,12);
            connectButton.Click+=async(s,e)=>await ToggleConnection();
            var side=(Grid)shell.Children[0];Grid.SetRow(connectButton,1);side.Children.Add(connectButton);
            SetPage(preferences.LastMode==OperationMode.Convert?"Convert":"Program");
            ContentRendered+=CheckUpdates;
        }
        void BuildSidebar()
        {
            var side=new Grid{Background=WpfUi.Side};side.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            side.RowDefinitions.Add(new RowDefinition{Height=new GridLength(58)});shell.Children.Add(side);AddVersion(side);
            var buttons=new StackPanel{Margin=new Thickness(6,14,6,0)};side.Children.Add(buttons);
            var brand=WpfUi.Text("AW",18,true);brand.Foreground=WpfUi.Blue;brand.HorizontalAlignment=HorizontalAlignment.Center;brand.Margin=new Thickness(0,2,0,25);buttons.Children.Add(brand);
            Nav(buttons,"Program","chip",()=>SetPage("Program"));
            Nav(buttons,"Convert","convert",()=>SetPage("Convert"));
            Nav(buttons,"Debug","debug",()=>OpenDebugger());
            Nav(buttons,"Settings","settings",()=>OpenSettings());
        }
        void Nav(Panel parent,string key,string icon,Action action)
        {
            var button=WpfUi.Button("");button.Content=NavigationIcon(icon);button.Width=52;button.Height=48;
            button.Padding=new Thickness(0);button.Margin=new Thickness(4,0,4,7);button.BorderThickness=new Thickness(0);
            button.ToolTip=key;button.Click+=(s,e)=>action();parent.Children.Add(button);navigation[key]=button;
        }
        UIElement NavigationIcon(string kind)
        {
            var canvas=new Canvas{Width=28,Height=28};
            if(kind=="chip")
            {
                canvas.Children.Add(new Rectangle{Width=19,Height=19,Stroke=WpfUi.Ink,StrokeThickness=2});Canvas.SetLeft(canvas.Children[0],4.5);Canvas.SetTop(canvas.Children[0],4.5);
                for(int i=0;i<3;i++){double p=8+i*6;AddLine(canvas,p,0,p,4);AddLine(canvas,p,24,p,28);AddLine(canvas,0,p,4,p);AddLine(canvas,24,p,28,p);}
            }
            else if(kind=="debug")
            {
                var body=new Ellipse{Width=16,Height=19,Stroke=WpfUi.Ink,StrokeThickness=2};Canvas.SetLeft(body,6);Canvas.SetTop(body,8);canvas.Children.Add(body);
                var head=new Ellipse{Width=8,Height=7,Stroke=WpfUi.Ink,StrokeThickness=2};Canvas.SetLeft(head,10);Canvas.SetTop(head,3);canvas.Children.Add(head);
                AddLine(canvas,6,13,0,9);AddLine(canvas,22,13,28,9);AddLine(canvas,6,21,0,23);AddLine(canvas,22,21,28,23);
            }
            else if(kind=="convert")
            {
                AddLine(canvas,3,9,24,9);AddLine(canvas,24,9,19,4);AddLine(canvas,24,9,19,14);
                AddLine(canvas,25,20,4,20);AddLine(canvas,4,20,9,15);AddLine(canvas,4,20,9,25);
            }
            else
            {
                var outline=new StreamGeometry();
                using(var shape=outline.Open())for(int k=0;k<32;k++)
                {
                    double angle=-Math.PI/2+k*Math.PI/16;
                    double radius=k%4==1||k%4==2?13:10;
                    var point=new Point(14+Math.Cos(angle)*radius,14+Math.Sin(angle)*radius);
                    if(k==0)shape.BeginFigure(point,true,true);else shape.LineTo(point,true,false);
                }
                var gear=new GeometryGroup{FillRule=FillRule.EvenOdd};gear.Children.Add(outline);
                gear.Children.Add(new EllipseGeometry(new Point(14,14),3.4,3.4));
                canvas.Children.Add(new System.Windows.Shapes.Path{Data=gear,Fill=WpfUi.Ink});
            }
            return canvas;
        }
        static void AddLine(Canvas canvas,double x1,double y1,double x2,double y2)
        {canvas.Children.Add(new Line{X1=x1,Y1=y1,X2=x2,Y2=y2,Stroke=WpfUi.Ink,StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});}
        void BuildMain()
        {
            content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(78)});
            content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(5)});
            content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(164)});
            content.Margin=new Thickness(12,12,14,12);Grid.SetColumn(content,1);shell.Children.Add(content);
            var header=new StackPanel();header.Children.Add(heading);description.Foreground=WpfUi.Muted;description.Margin=new Thickness(0,4,0,0);header.Children.Add(description);content.Children.Add(header);
            var divider=new GridSplitter{Height=5,Background=WpfUi.Line,HorizontalAlignment=HorizontalAlignment.Stretch};Grid.SetRow(divider,2);content.Children.Add(divider);
            console.IsReadOnly=true;console.Background=WpfUi.Editor;console.Foreground=WpfUi.Ink;
            console.FontFamily=new FontFamily("Consolas");console.FontSize=12;console.TextWrapping=TextWrapping.NoWrap;
            console.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;console.BorderThickness=new Thickness(0);console.Padding=new Thickness(10);
            var logs=new WpfTabs();logs.Add("CONSOLE",console);var card=WpfUi.Card(logs,6);Grid.SetRow(card,3);content.Children.Add(card);
        }
        Border programFrame,convertFrame,activeFrame;
        OperationMode programMode;
        void SetPage(string page)
        {
            bool convert=page=="Convert";
            if(activeFrame!=null&&activeFrame==(convert?convertFrame:programFrame))return;
            if(activeFrame!=null)activeFrame.Visibility=Visibility.Collapsed;
            if(convert)
            {
                if(convertFrame==null)convertFrame=BuildConvert();
                activeFrame=convertFrame;preferences.LastMode=OperationMode.Convert;
            }
            else
            {
                if(programFrame==null)
                {
                    programMode=preferences.LastMode==OperationMode.Convert?OperationMode.App:preferences.LastMode;
                    programFrame=BuildProgram();
                }
                activeFrame=programFrame;preferences.LastMode=programMode;
            }
            if(activeFrame.Parent==null){Grid.SetRow(activeFrame,1);content.Children.Add(activeFrame);}
            activeFrame.Visibility=Visibility.Visible;WpfUi.Reveal(activeFrame);
            description.Text=convert?"Convert · ELF → BIN":"Program · TC36x";
            foreach(var pair in navigation)pair.Value.Background=pair.Key==page?WpfUi.Brush("#304f69"):WpfUi.Brush("#2b2d30");
            ScheduleSave();
        }
        Border BuildProgram()
        {
            var tabs=new WpfTabs();tabs.Add("Erase",ErasePage());tabs.Add("Single Program",SinglePage());tabs.Add("Boot + App",PairedPage());tabs.Add("CAN Program",CanProgramPage());
            tabs.SelectedChanged+=key=>{programMode=preferences.LastMode=key=="Erase"?OperationMode.Erase:key=="Boot + App"?OperationMode.BootApp:key=="CAN Program"?OperationMode.Can:OperationMode.App;ScheduleSave();};
            tabs.Select(preferences.LastMode==OperationMode.Erase?"Erase":preferences.LastMode==OperationMode.BootApp?"Boot + App":preferences.LastMode==OperationMode.Can?"CAN Program":"Single Program");
            return WpfUi.Card(tabs,7);
        }
        UIElement ErasePage()
        {
            var panel=PagePanel();panel.Children.Add(Label("Flash bank"));
            selectedEraseBank=new[]{"PFlash0","DFlash0","All"}.Contains(preferences.EraseBank)?preferences.EraseBank:"PFlash0";
            var banks=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,18)};
            var pflash=WpfUi.Button("PFlash0");var dflash=WpfUi.Button("DFlash0");var all=WpfUi.Button("Erase All");
            pflash.Width=dflash.Width=110;all.Width=120;
            Action update=()=>{pflash.Background=selectedEraseBank=="PFlash0"?WpfUi.Brush("#1769aa"):WpfUi.Brush("#2b2d30");
                dflash.Background=selectedEraseBank=="DFlash0"?WpfUi.Brush("#1769aa"):WpfUi.Brush("#2b2d30");
                all.Background=selectedEraseBank=="All"?WpfUi.Brush("#1769aa"):WpfUi.Brush("#2b2d30");};
            pflash.Click+=(s,e)=>{selectedEraseBank=preferences.EraseBank="PFlash0";Save();update();};
            dflash.Click+=(s,e)=>{selectedEraseBank=preferences.EraseBank="DFlash0";Save();update();};
            all.Click+=(s,e)=>{selectedEraseBank=preferences.EraseBank="All";Save();update();};
            update();banks.Children.Add(pflash);banks.Children.Add(dflash);banks.Children.Add(all);panel.Children.Add(banks);
            var run=WpfUi.Button("Erase",true);run.Width=150;run.HorizontalAlignment=HorizontalAlignment.Left;
            run.Click+=async(s,e)=>await Program(OperationMode.Erase);panel.Children.Add(run);return panel;
        }
        UIElement SinglePage()
        {
            var panel=PagePanel();panel.Children.Add(Label("Application ELF"));
            appElf=FileRow(panel,preferences.ApplicationElf,value=>preferences.ApplicationElf=value);
            var run=WpfUi.Button("Single Program",true);run.Width=170;run.HorizontalAlignment=HorizontalAlignment.Left;run.Margin=new Thickness(0,18,0,0);
            run.Click+=async(s,e)=>await Program(OperationMode.App);panel.Children.Add(run);return panel;
        }
        UIElement PairedPage()
        {
            var panel=PagePanel();panel.Children.Add(Label("Boot ELF"));
            bootElf=FileRow(panel,preferences.BootElf,value=>preferences.BootElf=value);
            panel.Children.Add(Label("Application ELF"));pairedElf=FileRow(panel,preferences.PairedApplicationElf,value=>preferences.PairedApplicationElf=value);
            var run=WpfUi.Button("Boot + App",true);run.Width=170;run.HorizontalAlignment=HorizontalAlignment.Left;run.Margin=new Thickness(0,18,0,0);
            run.Click+=async(s,e)=>await Program(OperationMode.BootApp);panel.Children.Add(run);return panel;
        }
        UIElement CanProgramPage()
        {
            var page=new Grid{Margin=new Thickness(16,10,16,12)};
            page.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            page.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            page.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            page.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            var top=new Grid{Margin=new Thickness(0,0,0,10)};
            top.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            top.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            top.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            canConnectButton=WpfUi.Button(canSession!=null&&canSession.Connected?"Disconnect USB-CAN":"Connect USB-CAN",true);
            canConnectButton.Width=175;canConnectButton.Click+=async(s,e)=>await ToggleCanConnection();top.Children.Add(canConnectButton);
            canStatus=WpfUi.Text(CanConnectionSummary(),12,false);canStatus.Foreground=WpfUi.Muted;canStatus.Margin=new Thickness(8,0,8,0);
            Grid.SetColumn(canStatus,1);top.Children.Add(canStatus);
            canSettingsButton=WpfUi.Button("USB-CAN Settings");canSettingsButton.Margin=new Thickness(0);
            canSettingsButton.Click+=(s,e)=>{var window=new WpfCanSettings(preferences,Save){Owner=this};
                if(window.ShowDialog()==true){canStatus.Text=CanConnectionSummary();CanLog("USB-CAN settings · "+canStatus.Text);}};
            Grid.SetColumn(canSettingsButton,2);top.Children.Add(canSettingsButton);page.Children.Add(top);
            var input=new StackPanel();input.Children.Add(Label("Application BIN"));
            canBin=FileRow(input,preferences.CanBin,value=>{preferences.CanBin=value;canPreviewTimer.Stop();canPreviewTimer.Start();},".bin");
            canBinInfo=WpfUi.Text("Select a BIN file",12,false);canBinInfo.Foreground=WpfUi.Muted;
            canBinInfo.Margin=new Thickness(0,-7,0,9);input.Children.Add(canBinInfo);
            Grid.SetRow(input,1);page.Children.Add(input);
            var action=new Grid{Margin=new Thickness(0,0,0,10)};
            action.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            action.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            canRunButton=WpfUi.Button("Program BIN",true);canRunButton.Width=145;
            canRunButton.IsEnabled=canSession!=null&&canSession.Connected;canRunButton.Click+=async(s,e)=>await ProgramCan();action.Children.Add(canRunButton);
            var progressRow=new Grid{Margin=new Thickness(12,3,0,3)};
            progressRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            progressRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(82)});
            canProgress=new ProgressBar{Minimum=0,Maximum=100,Value=0,Height=16,VerticalAlignment=VerticalAlignment.Center,
                Background=WpfUi.Editor,Foreground=WpfUi.Brush("#1687d9"),BorderBrush=WpfUi.Line};
            progressRow.Children.Add(canProgress);
            canProgressText=WpfUi.Text("0%",12,true);canProgressText.Foreground=WpfUi.Blue;
            canProgressText.HorizontalAlignment=HorizontalAlignment.Right;Grid.SetColumn(canProgressText,1);progressRow.Children.Add(canProgressText);
            Grid.SetColumn(progressRow,1);action.Children.Add(progressRow);Grid.SetRow(action,2);page.Children.Add(action);
            var panes=new Grid();panes.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            panes.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(6)});
            panes.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            var left=new Grid();left.RowDefinitions.Add(new RowDefinition{Height=new GridLength(27)});
            left.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            left.Children.Add(PaneTitle("BIN CONTENT"));
            canPreview=new ListBox{Background=WpfUi.Editor,Foreground=WpfUi.Ink,BorderBrush=WpfUi.Line,
                FontFamily=new FontFamily("Consolas"),FontSize=11,Padding=new Thickness(5)};
            VirtualizingStackPanel.SetIsVirtualizing(canPreview,true);
            VirtualizingStackPanel.SetVirtualizationMode(canPreview,VirtualizationMode.Recycling);
            ScrollViewer.SetHorizontalScrollBarVisibility(canPreview,ScrollBarVisibility.Auto);
            Grid.SetRow(canPreview,1);left.Children.Add(canPreview);panes.Children.Add(left);
            var splitter=new GridSplitter{Width=6,Background=WpfUi.Line,HorizontalAlignment=HorizontalAlignment.Stretch};
            Grid.SetColumn(splitter,1);panes.Children.Add(splitter);
            var right=new Grid();right.RowDefinitions.Add(new RowDefinition{Height=new GridLength(27)});
            right.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            right.Children.Add(PaneTitle("CAN TRANSFER"));
            canTraffic=new TextBox{IsReadOnly=true,Background=WpfUi.Editor,Foreground=WpfUi.Ink,BorderBrush=WpfUi.Line,
                FontFamily=new FontFamily("Consolas"),FontSize=11,Padding=new Thickness(7),TextWrapping=TextWrapping.NoWrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
            Grid.SetRow(canTraffic,1);right.Children.Add(canTraffic);Grid.SetColumn(right,2);panes.Children.Add(right);
            Grid.SetRow(panes,3);page.Children.Add(panes);
            canPreviewTimer.Stop();canPreviewTimer.Start();return page;
        }
        TextBlock PaneTitle(string value){var title=WpfUi.Text(value,11,true);title.Foreground=WpfUi.Muted;return title;}
        string CanConnectionSummary(){return (!String.IsNullOrWhiteSpace(preferences.CanDeviceLabel)?preferences.CanDeviceLabel:CanSettingsData.TypeName(preferences.CanDeviceType))+" · index "+preferences.CanDeviceIndex+
            " · CAN"+preferences.CanChannel+" · "+(preferences.CanBitrate==0?500:preferences.CanBitrate)+" kbps";}
        async Task ToggleCanConnection()
        {
            if(busy)return;
            if(canSession!=null&&canSession.Connected)
            {
                canSession.Dispose();canSession=null;canConnectButton.Content="Connect USB-CAN";canRunButton.IsEnabled=false;
                canSettingsButton.IsEnabled=true;
                Toast("USB-CAN disconnected",true);CanLog("USB-CAN disconnected");CloseCanLog();return;
            }
            busy=true;canConnectButton.IsEnabled=false;
            try
            {
                CloseCanLog();
                canLogFile=Path.Combine(Paths.Logs,"can-program-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".log");
                CanLog("Log · "+canLogFile);
                byte timing0,timing1;CanSettingsData.Timing(preferences.CanBitrate==0?500:preferences.CanBitrate,out timing0,out timing1);
                canSession=new CanProgramSession(CanLog);
                await canSession.OpenAsync(preferences.CanDeviceType,preferences.CanDeviceIndex,preferences.CanChannel,timing0,timing1);
                canConnectButton.Content="Disconnect USB-CAN";canRunButton.IsEnabled=true;
                canSettingsButton.IsEnabled=false;
                Toast("USB-CAN connected",true);CanLog("USB-CAN connected · "+CanConnectionSummary());
            }
            catch(Exception error)
            {
                if(canSession!=null){canSession.Dispose();canSession=null;}
                canSettingsButton.IsEnabled=true;
                Toast("USB-CAN connection failed · "+error.Message,false);CanLog("USB-CAN connection failed · "+error);
            }
            finally{busy=false;canConnectButton.IsEnabled=true;}
        }
        async Task ProgramCan()
        {
            if(busy)return;
            string file=preferences.CanBin;
            if(canSession==null||!canSession.Connected){Toast("Connect USB-CAN first",false);return;}
            if(!File.Exists(file)||!Path.GetExtension(file).Equals(".bin",StringComparison.OrdinalIgnoreCase)){Toast("Select an existing BIN",false);return;}
            var size=new FileInfo(file).Length;
            if(size==0||size>0xB0000){Toast("BIN size is outside the app slot ending at A00BC000",false);return;}
            string message="Program "+Path.GetFileName(file)+" ("+size+" bytes) to the TC367 application area at A000C000 over CAN?\n\nThe bootloader erases the application before transfer.";
            if(MessageBox.Show(this,message,"CAN Program",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
            if(connection.Connected){connection.Disconnect();connectButton.Content="Connect";connectButton.Background=WpfUi.Brush("#1769aa");}
            busy=true;canRunButton.IsEnabled=false;canConnectButton.IsEnabled=false;
            try
            {
                canProgress.Value=0;canProgressText.Text="0%";
                CanLog("CAN Program · "+file+" · "+size+" bytes · type "+preferences.CanDeviceType);
                await canSession.FlashAsync(file);
                canProgress.Value=100;canProgressText.Text="100%";
                Toast("CAN program complete",true);CanLog("CAN program complete");
            }
            catch(Exception error){Toast("CAN program failed · "+error.Message,false);CanLog("CAN program failed · "+error);}
            finally{lock(canLogGate){if(canLogWriter!=null)canLogWriter.Flush();}FlushCanTrace();busy=false;canConnectButton.IsEnabled=true;canRunButton.IsEnabled=canSession!=null&&canSession.Connected;}
        }
        void CanLog(string line)
        {
            if(line.StartsWith("PROGRESS ",StringComparison.Ordinal))
            {
                string[] parts=line.Split(' ');int done,total;
                if(parts.Length==3&&Int32.TryParse(parts[1],out done)&&Int32.TryParse(parts[2],out total)&&total>0)
                    Dispatcher.BeginInvoke((Action)(()=>{if(canProgress!=null){canProgress.Value=done*100.0/total;canProgressText.Text=done+"/"+total+" · "+Math.Round(done*100.0/total)+"%";}}));
            }
            try
            {
                lock(canLogGate)
                {
                    string stamped=DateTime.Now.ToString("HH:mm:ss.fff")+"  "+line;
                    if(!String.IsNullOrEmpty(canLogFile))
                    {
                        if(canLogWriter==null){Directory.CreateDirectory(Path.GetDirectoryName(canLogFile));
                            canLogWriter=new StreamWriter(new FileStream(canLogFile,FileMode.Append,FileAccess.Write,FileShare.Read,65536),Encoding.UTF8,65536);}
                        canLogWriter.WriteLine(stamped);
                    }
                    canTraceQueue.Enqueue(stamped);
                    while(canTraceQueue.Count>3000)canTraceQueue.Dequeue();
                }
            }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
        }
        void FlushCanTrace()
        {
            var batch=new StringBuilder();
            lock(canLogGate)
            {
                for(int count=0;count<600&&canTraceQueue.Count>0;count++)batch.AppendLine(canTraceQueue.Dequeue());
                if(canLogWriter!=null)canLogWriter.Flush();
            }
            if(batch.Length==0)return;
            if(canTraffic!=null){canTraffic.AppendText(batch.ToString());
                if(canTraffic.Text.Length>120000)canTraffic.Text=canTraffic.Text.Substring(canTraffic.Text.Length-90000);
                canTraffic.ScrollToEnd();}
            console.AppendText(batch.ToString());
            if(console.Text.Length>250000)console.Text=console.Text.Substring(console.Text.Length-180000);
            console.ScrollToEnd();
        }
        void CloseCanLog(){lock(canLogGate){if(canLogWriter!=null){canLogWriter.Dispose();canLogWriter=null;}canLogFile=null;}}
        async void PreviewCanBin()
        {
            if(canPreview==null||canBinInfo==null)return;
            string file=preferences.CanBin;int generation=++canPreviewGeneration;
            if(String.IsNullOrWhiteSpace(file)||!File.Exists(file)){canPreview.ItemsSource=null;canBinInfo.Text="Select a BIN file";return;}
            canBinInfo.Text="Parsing BIN…";
            try
            {
                var result=await Task.Run(()=>{
                    var image=CanImage.Load(file);var rows=new List<string>(image.Data.Length/7+image.Blocks*3+4);
                    rows.Add("TX  10 01 FF FF 00 00 00 00    Handshake");
                    rows.Add("TX  36 01 FF FF 00 00 00 00    Erase application");
                    for(int block=0;block<image.Blocks;block++)
                    {
                        int offset=block*1024,length=Math.Min(1024,image.Data.Length-offset);
                        bool last=block==image.Blocks-1;uint address=(uint)(0x8000+offset);
                        rows.Add("BLOCK "+(block+1)+"/"+image.Blocks+"  @ A"+(0x0000C000+offset).ToString("X7"));
                        rows.Add("TX  FD 01 "+(last?"FE":"FF")+" "+(last?((byte)(length>>8)).ToString("X2"):"FF")+" "+(last?((byte)length).ToString("X2"):"00")+
                            " "+((byte)(address>>16)).ToString("X2")+" "+((byte)(address>>8)).ToString("X2")+" "+((byte)address).ToString("X2"));
                        int sequence=0;
                        for(int i=0;i<length;i+=7)
                        {
                            var frame=new byte[8];frame[0]=(byte)sequence++;
                            Array.Copy(image.Data,offset+i,frame,1,Math.Min(7,length-i));
                            rows.Add("TX  "+BitConverter.ToString(frame).Replace('-',' ')+"    A"+(0x0000C000+offset+i).ToString("X7"));
                        }
                        ushort crc=CanBootProtocol.Crc(image.Data,offset,length);
                        rows.Add("TX  FE 01 FF FF 00 00 "+((byte)(crc>>8)).ToString("X2")+" "+((byte)crc).ToString("X2")+"    CRC");
                    }
                    rows.Add("TX  37 01 FF FF 00 00 00 00    Finish");
                    return Tuple.Create(rows,image.Data.Length,image.Blocks);
                });
                if(generation!=canPreviewGeneration||file!=preferences.CanBin)return;
                canPreview.ItemsSource=result.Item1;
                canBinInfo.Text=Path.GetFileName(file)+" · "+result.Item2.ToString("N0")+" bytes · "+result.Item3+" blocks · A000C000–A"+(0x0000C000+result.Item2).ToString("X7");
            }
            catch(Exception error){if(generation!=canPreviewGeneration)return;canPreview.ItemsSource=null;canBinInfo.Text=error.Message;}
        }
        Border BuildConvert()
        {
            var panel=PagePanel();panel.Children.Add(Label("ELF"));convertElf=FileRow(panel,preferences.ConvertElf,value=>{
                preferences.ConvertElf=value;
                if(File.Exists(value)&&Path.GetExtension(value).Equals(".elf",StringComparison.OrdinalIgnoreCase))
                {string folder=Path.GetDirectoryName(Path.GetFullPath(value));if(convertOutput!=null)convertOutput.Text=folder;else preferences.ConvertOutput=folder;}
            });
            panel.Children.Add(Label("Output directory"));
            var row=new Grid{Margin=new Thickness(0,7,0,0)};row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(95)});
            convertOutput=WpfUi.Input(String.IsNullOrWhiteSpace(preferences.ConvertOutput)&&File.Exists(preferences.ConvertElf)?Path.GetDirectoryName(Path.GetFullPath(preferences.ConvertElf)):preferences.ConvertOutput);
            preferences.ConvertOutput=convertOutput.Text;convertOutput.TextChanged+=(s,e)=>{preferences.ConvertOutput=convertOutput.Text;ScheduleSave();};row.Children.Add(convertOutput);
            var browse=WpfUi.Button("Browse");browse.Margin=new Thickness(9,0,0,0);browse.Click+=(s,e)=>{
                using(var dialog=new System.Windows.Forms.FolderBrowserDialog())if(dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK)convertOutput.Text=dialog.SelectedPath;};
            Grid.SetColumn(browse,1);row.Children.Add(browse);panel.Children.Add(row);
            var run=WpfUi.Button("Convert",true);run.Width=150;run.HorizontalAlignment=HorizontalAlignment.Left;run.Margin=new Thickness(0,18,0,0);
            run.Click+=async(s,e)=>await ConvertElf();panel.Children.Add(run);return WpfUi.Card(panel,7);
        }
        StackPanel PagePanel(){return new StackPanel{Margin=new Thickness(22,20,22,20)};}
        TextBlock Label(string text){var label=WpfUi.Text(text,13,true);label.Margin=new Thickness(0,0,0,3);return label;}
        TextBox FileRow(Panel parent,string value,Action<string> changed,string extension=".elf")
        {
            var row=new Grid{Margin=new Thickness(0,5,0,15)};row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(95)});
            var box=WpfUi.Input(value??"");box.TextChanged+=(s,e)=>{changed(box.Text.Trim().Trim('"'));ScheduleSave();};row.Children.Add(box);
            row.AllowDrop=true;box.AllowDrop=true;
            DragEventHandler over=(s,e)=>{string[] files=e.Data.GetData(DataFormats.FileDrop) as string[];
                e.Effects=files!=null&&files.Length==1&&File.Exists(files[0])&&Path.GetExtension(files[0]).Equals(extension,StringComparison.OrdinalIgnoreCase)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
            DragEventHandler drop=(s,e)=>{string[] files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files!=null&&files.Length==1&&File.Exists(files[0])&&Path.GetExtension(files[0]).Equals(extension,StringComparison.OrdinalIgnoreCase))box.Text=files[0];e.Handled=true;};
            row.PreviewDragOver+=over;box.PreviewDragOver+=over;row.PreviewDrop+=drop;box.PreviewDrop+=drop;
            var browse=WpfUi.Button("Browse");browse.Margin=new Thickness(9,0,0,0);browse.Click+=(s,e)=>{
                var picker=new OpenFileDialog{Filter=extension==".bin"?"BIN (*.bin)|*.bin":"ELF (*.elf)|*.elf",CheckFileExists=true};if(picker.ShowDialog()==true)box.Text=picker.FileName;};
            Grid.SetColumn(browse,1);row.Children.Add(browse);parent.Children.Add(row);return box;
        }
        async Task ToggleConnection()
        {
            if(busy)return;
            if(connection.Connected){connection.Disconnect();connectButton.Content="Connect";connectButton.Background=WpfUi.Brush("#1769aa");Toast("Disconnected",true);Log("Disconnected");return;}
            var connectionTrace=new StringBuilder();
            connection.Trace=line=>{lock(connectionTrace)connectionTrace.AppendLine(line);};
            busy=true;connectButton.IsEnabled=false;try
            {
                await Task.Run(()=>connection.Connect(preferences.DasPort));
                connectButton.Content="Disconnect";connectButton.Background=WpfUi.Brush("#a83434");Toast("Connected",true);Log("Connected · "+connection.Description);
            }
            catch(Exception error)
            {
                string file=ConnectionLost(error,connectionTrace.ToString());Toast("Connection failed · "+error.Message,false);Log("Connection failed · "+error.Message+" · "+file);
            }
            finally{connection.Trace=null;busy=false;connectButton.IsEnabled=true;}
        }
        string ConnectionLost(Exception error,string trace)
        {
            string name="connectionlost-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".log";
            foreach(string folder in new[]{Paths.Logs,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"log"),Path.Combine(Path.GetTempPath(),"AurixWorkbench","log")})
            {try{Directory.CreateDirectory(folder);string file=Path.Combine(folder,name);File.WriteAllText(file,"DAS connection trace:"+Environment.NewLine+trace+Environment.NewLine+error);return file;}catch(IOException){}catch(UnauthorizedAccessException){}}
            return "Log unavailable";
        }
        void Toast(string text,bool success)
        {
            toastGeneration++;toast.BeginAnimation(UIElement.OpacityProperty,null);toast.Opacity=1;
            toastText.Text=text;toast.Background=WpfUi.Brush(success?"#205b3c":"#773037");
            toast.BorderBrush=WpfUi.Brush(success?"#64c486":"#f0848b");toast.Visibility=Visibility.Visible;
            toastTimer.Stop();toastTimer.Start();
        }
        void FadeToast()
        {
            int generation=toastGeneration;
            var fade=new DoubleAnimation(1,0,new Duration(TimeSpan.FromSeconds(1.5)));
            fade.Completed+=(s,e)=>{
                if(generation!=toastGeneration)return;
                toast.Visibility=Visibility.Collapsed;toast.BeginAnimation(UIElement.OpacityProperty,null);toast.Opacity=1;
            };
            toast.BeginAnimation(UIElement.OpacityProperty,fade);
        }
        void OpenDebugger()
        {
            if(busy)return;if(connection.Connected){connection.Disconnect();connectButton.Content="Connect";connectButton.Background=WpfUi.Brush("#1769aa");}
            var window=new WpfDebugWindow(preferences,Save,Log){Owner=this};window.ShowDialog();
        }
        void OpenSettings()
        {
            string previous=preferences.DasLibrary,previousService=preferences.DasServerName,previousHardware=preferences.DasServerHardware;
            var window=new WpfSettings(preferences,Save){Owner=this};window.ShowDialog();
            if(!String.Equals(previous,preferences.DasLibrary,StringComparison.OrdinalIgnoreCase)||
                !String.Equals(previousService,preferences.DasServerName,StringComparison.OrdinalIgnoreCase)||
                !String.Equals(previousHardware,preferences.DasServerHardware,StringComparison.OrdinalIgnoreCase))
            {
                connection.Dispose();connection=new McdMemoryReader();
                connectButton.Content="Connect";connectButton.Background=WpfUi.Brush("#1769aa");
            }
        }
        void Save()
        {
            try{store.Save(preferences);}
            catch(IOException){SavePortable();}
            catch(UnauthorizedAccessException){SavePortable();}
        }
        void ScheduleSave(){saveTimer.Stop();saveTimer.Start();}
        void SavePortable()
        {
            try{store=new PreferenceStore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"workbench.settings.xml"));store.Save(preferences);}
            catch(Exception error){Log("Settings: "+error.Message);}
        }
        void Log(string line)
        {
            if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke((Action)(()=>Log(line)));return;}
            console.AppendText(DateTime.Now.ToString("HH:mm:ss")+"  "+line+Environment.NewLine);
            if(console.Text.Length>250000)console.Text=console.Text.Substring(125000);console.ScrollToEnd();
        }
        async Task ConvertElf()
        {
            if(busy)return;string elf=preferences.ConvertElf,folder=preferences.ConvertOutput;
            try
            {
                FlashPlan.ValidateElf(elf);if(String.IsNullOrWhiteSpace(folder))folder=Path.GetDirectoryName(elf);
                Directory.CreateDirectory(folder);string tool=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tools","AurixElf2Bin","AurixElf2Bin.exe");
                if(!File.Exists(tool))throw new FileNotFoundException("Converter missing",tool);
                string output=Path.Combine(folder,Path.GetFileNameWithoutExtension(elf)+".bin");
                if(File.Exists(output)&&MessageBox.Show(this,"Replace "+Path.GetFileName(output)+"?","Convert",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
                busy=true;Log("Converting · "+Path.GetFileName(elf));
                int code=await Task.Run(()=>{
                    var info=new ProcessStartInfo(tool,"--convert "+FlashPlan.Quote(elf)+" --output "+FlashPlan.Quote(folder))
                        {WorkingDirectory=Path.GetDirectoryName(tool),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                    using(var process=new Process{StartInfo=info}){process.OutputDataReceived+=(s,e)=>{if(e.Data!=null)Log(e.Data);};
                        process.ErrorDataReceived+=(s,e)=>{if(e.Data!=null)Log(e.Data);};process.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();process.WaitForExit();return process.ExitCode;}
                });
                if(code!=0||!File.Exists(output))throw new IOException("Converter failed. Exit="+code);
                Toast("Conversion complete",true);Log("BIN · "+output);
            }
            catch(Exception error){Toast(error.Message,false);Log("Convert failed · "+error);}
            finally{busy=false;}
        }
        async Task Program(OperationMode mode)
        {
            if(busy)return;List<FlashStep> steps;
            try
            {
                if(!File.Exists(preferences.Flasher))throw new FileNotFoundException("Flasher missing",preferences.Flasher);
                preferences.LastMode=mode;Save();string stamp=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                steps=mode==OperationMode.Erase?new List<FlashStep>{BankErasePlan.Create(preferences,Paths.Logs,stamp)}:FlashPlan.Create(preferences,Paths.Logs,stamp);
            }
            catch(Exception error){Toast(error.Message,false);Log("Program validation · "+error.Message);return;}
            string summary=String.Join(Environment.NewLine,steps.Select(x=>x.Name+" · "+(x.Elf??preferences.EraseBank)));
            if(mode==OperationMode.Erase&&preferences.EraseBank=="All")summary+="\n\nFull Flash erase removes the target firmware and stored data.";
            if(MessageBox.Show(this,summary+Environment.NewLine+Environment.NewLine+"Continue?","Program",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
            if(connection.Connected){connection.Disconnect();connectButton.Content="Connect";connectButton.Background=WpfUi.Brush("#1769aa");}
            busy=true;Log("Program started");var runner=new FlasherRunner(preferences.Flasher,Log);
            try
            {
                var result=await FlashPlan.ExecuteAsync(steps,runner.RunAsync,(index,step)=>Log("Step "+(index+1)+" · "+step.Name));
                if(!result.Success)throw new IOException(result.FailedStep+" failed · exit "+result.ExitCode);
                string appElf=mode==OperationMode.App?preferences.ApplicationElf:preferences.PairedApplicationElf;
                if(mode!=OperationMode.Erase&&preferences.CheckStartupFlag&&StartupFlagService.Supports(appElf))
                {
                    var startup=new StartupFlagService(()=>StartupFlagService.Open(preferences.DasPort,Log),runner.RunAsync,Log);
                    var flag=await startup.EnsureAsync(preferences.DasPort,Paths.Logs,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                    Log(flag.Written?"Startup flag updated":"Startup flag already correct");
                    if(preferences.RunAfterApp)Log(await startup.StartAndObserveAsync());
                }
                Toast(mode==OperationMode.Erase?"Erase complete":"Program complete",true);Log("Complete");
            }
            catch(Exception error){Toast("Program failed · "+error.Message,false);Log(error.ToString());}
            finally{busy=false;}
        }
    }

    internal sealed class WpfSettings : Window
    {
        public WpfSettings(Preferences preferences,Action save)
        {
            Title="Settings";Width=760;Height=600;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;
            WpfUi.DarkTitlebar(this);
            Background=WpfUi.Window;Foreground=WpfUi.Ink;FontFamily=new FontFamily("Segoe UI");
            var panel=new StackPanel{Margin=new Thickness(22)};
            Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            panel.Children.Add(WpfUi.Text("Settings",21,true));
            var port=WpfUi.Input(preferences.DasPort.ToString());port.Width=100;port.HorizontalAlignment=HorizontalAlignment.Left;
            panel.Children.Add(SettingLabel("DAS port"));panel.Children.Add(port);
            var flasher=WpfUi.Input(preferences.Flasher);flasher.Name="FlasherPath";
            panel.Children.Add(SettingLabel("Flasher path"));panel.Children.Add(PathRow(flasher,"AURIXFlasher.exe","AURIXFlasher.exe"));
            string dasValue=preferences.DasLibrary;
            if(!File.Exists(dasValue))try{dasValue=McdMemoryReader.FindInstalledLibrary();}catch(InvalidOperationException){dasValue="";}
            var das=WpfUi.Input(dasValue??"");das.Name="DasLibraryPath";
            panel.Children.Add(SettingLabel("DAS path"));panel.Children.Add(PathRow(das,"mcdxdas.dll","mcdxdas.dll"));
            var serviceHeader=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,10,0,5)};
            serviceHeader.Children.Add(WpfUi.Text("DAS service",13,true));
            var scan=WpfUi.Button("Search services");scan.Name="SearchDasServices";
            scan.Margin=new Thickness(15,0,0,0);serviceHeader.Children.Add(scan);panel.Children.Add(serviceHeader);
            var serviceStatus=WpfUi.Text("Choose a service after searching",11,false);
            serviceStatus.Foreground=WpfUi.Muted;serviceStatus.Margin=new Thickness(0,0,0,5);panel.Children.Add(serviceStatus);
            var services=new ListBox{Height=92,Width=640,HorizontalAlignment=HorizontalAlignment.Left,
                Background=WpfUi.Editor,Foreground=WpfUi.Ink,BorderBrush=WpfUi.Line,FontSize=12};
            panel.Children.Add(services);
            string selectedService=preferences.DasServerName,selectedHardware=preferences.DasServerHardware;
            Action addManual=()=>services.Items.Add(new ListBoxItem{Content="Use DAS port index",Foreground=WpfUi.Ink,Background=WpfUi.Editor});
            addManual();
            if(!String.IsNullOrWhiteSpace(selectedService))
            {
                var current=new DasServiceInfo{Index=preferences.DasPort,Name=selectedService,Hardware=selectedHardware};
                services.Items.Add(ServiceItem(current));services.SelectedIndex=1;
            }
            else services.SelectedIndex=0;
            services.SelectionChanged+=(s,e)=>{
                var item=services.SelectedItem as ListBoxItem;var selected=item==null?null:item.Tag as DasServiceInfo;
                selectedService=selected==null?"":selected.Name;selectedHardware=selected==null?"":selected.Hardware;
                if(selected!=null)port.Text=selected.Index.ToString();
            };
            scan.Click+=async(s,e)=>{
                scan.IsEnabled=false;serviceStatus.Text="Searching DAS services…";
                try
                {
                    string library=das.Text.Trim().Trim('"');
                    var found=await Task.Run(()=>SearchDasServices(library));
                    string previousName=selectedService,previousHardware=selectedHardware;
                    services.Items.Clear();addManual();
                    foreach(var item in found)services.Items.Add(ServiceItem(item));
                    int best=found.FindIndex(x=>x.Cores>0);
                    if(best<0)best=found.FindIndex(x=>String.Equals(x.Name,previousName,StringComparison.OrdinalIgnoreCase)&&
                        String.Equals(x.Hardware,previousHardware,StringComparison.OrdinalIgnoreCase));
                    services.SelectedIndex=best<0?0:best+1;
                    serviceStatus.Text=found.Count==0?"No DAS services found":best>=0&&found[best].Cores>0?
                        "Found MCU on "+found[best].Name:"Found "+found.Count+" DAS service(s); no MCU core detected";
                }
                catch(Exception error){serviceStatus.Text="Search failed · "+error.Message;}
                finally{scan.IsEnabled=true;}
            };
            var findRow=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,12,0,0)};
            var findResult=WpfUi.Text("",12,false);findResult.Foreground=WpfUi.Muted;findResult.Margin=new Thickness(8,0,0,0);
            var find=WpfUi.Button("Auto Find");find.Name="AutoFind";find.Click+=(s,e)=>{
                string discoveredFlasher=Paths.FindFlasher();if(File.Exists(discoveredFlasher))flasher.Text=discoveredFlasher;
                bool foundFlasher=File.Exists(flasher.Text);
                try{das.Text=McdMemoryReader.FindInstalledLibrary();}catch(InvalidOperationException){}
                bool foundDas=File.Exists(das.Text);
                findResult.Text=foundFlasher&&foundDas?"Flasher and DAS found":foundFlasher?"DAS not found":foundDas?"Flasher not found":"Flasher and DAS not found";
            };findRow.Children.Add(find);
            findRow.Children.Add(findResult);
            panel.Children.Add(findRow);
            var flag=new CheckBox{Content="Check startup flag",Foreground=WpfUi.Ink,IsChecked=preferences.CheckStartupFlag,Margin=new Thickness(0,16,0,8)};panel.Children.Add(flag);
            var run=new CheckBox{Content="Reset and run after program",Foreground=WpfUi.Ink,IsChecked=preferences.RunAfterApp};panel.Children.Add(run);
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,20,0,0)};
            var help=WpfUi.Button("Help");help.Name="OpenHelp";help.Click+=(s,e)=>new WpfHelp{Owner=this}.ShowDialog();row.Children.Add(help);
            var saveButton=WpfUi.Button("Save",true);saveButton.Name="SaveSettings";saveButton.Click+=(s,e)=>{
                int number;if(!Int32.TryParse(port.Text,out number)||number<0||number>255){MessageBox.Show(this,"DAS port must be 0..255.");return;}
                string selectedFlasher=flasher.Text.Trim().Trim('"'),selectedDas=das.Text.Trim().Trim('"');
                if(selectedFlasher.Length>0&&!File.Exists(selectedFlasher)){MessageBox.Show(this,"Flasher file not found.");return;}
                if(selectedDas.Length>0&&(!File.Exists(selectedDas)||!Path.GetFileName(selectedDas).Equals("mcdxdas.dll",StringComparison.OrdinalIgnoreCase)))
                {MessageBox.Show(this,"Select a valid mcdxdas.dll file.");return;}
                preferences.DasPort=number;preferences.Flasher=selectedFlasher;preferences.DasLibrary=selectedDas;
                preferences.DasServerName=selectedService;preferences.DasServerHardware=selectedHardware;
                McdMemoryReader.ConfiguredLibrary=selectedDas;
                McdMemoryReader.ConfiguredServerName=selectedService;
                McdMemoryReader.ConfiguredServerHardware=selectedHardware;
                preferences.CheckStartupFlag=flag.IsChecked==true;preferences.RunAfterApp=run.IsChecked==true;save();Close();};row.Children.Add(saveButton);
            var link=WpfUi.Button(GitHubUpdate.Home);
            link.Foreground=WpfUi.Blue;link.Background=Brushes.Transparent;link.BorderThickness=new Thickness(0);
            link.ToolTip="Open GitHub repository";
            link.Click+=(s,e)=>{
                try{Process.Start(new ProcessStartInfo(GitHubUpdate.Home){UseShellExecute=true});}
                catch(Exception error){MessageBox.Show(this,error.Message,"GitHub");}
            };
            row.Children.Add(link);
            panel.Children.Add(row);
        }
        static ListBoxItem ServiceItem(DasServiceInfo value)
        {
            string details=value.Error==null?value.Systems+" systems · "+value.Devices+" devices · "+value.Cores+" cores":value.Error;
            return new ListBoxItem{Content=value.Index+"  "+value.Name+" / "+value.Hardware+"   ·   "+details,
                Tag=value,Foreground=WpfUi.Ink,Background=WpfUi.Editor,Padding=new Thickness(5,3,5,3)};
        }
        static List<DasServiceInfo> SearchDasServices(string library)
        {
            string helper=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tools","ConnectionSmoke.exe");
            if(!File.Exists(helper))throw new FileNotFoundException("DAS scanner is missing.",helper);
            var start=new ProcessStartInfo(helper,"--scan "+FlashPlan.Quote(library))
                {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(helper),RedirectStandardOutput=true};
            using(var process=Process.Start(start))
            {
                if(!process.WaitForExit(15000)){process.Kill();throw new TimeoutException("DAS service search timed out (15 s).");}
                string output=process.StandardOutput.ReadToEnd().Trim();
                if(process.ExitCode!=0)throw new IOException(output.Length==0?"DAS scanner exited with code "+process.ExitCode:output);
                return new JavaScriptSerializer().Deserialize<List<DasServiceInfo>>(output)??new List<DasServiceInfo>();
            }
        }
        static Grid PathRow(TextBox input,string fileName,string filter)
        {
            input.MinWidth=0;
            var row=new Grid{Width=640,HorizontalAlignment=HorizontalAlignment.Left};
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(96)});
            row.Children.Add(input);
            var browse=WpfUi.Button("Browse");browse.Margin=new Thickness(8,0,0,0);Grid.SetColumn(browse,1);row.Children.Add(browse);
            browse.Click+=(s,e)=>{
                var picker=new OpenFileDialog{Filter=fileName+"|"+filter+"|All files|*.*",CheckFileExists=true};
                if(File.Exists(input.Text))picker.InitialDirectory=Path.GetDirectoryName(input.Text);
                if(picker.ShowDialog()==true)input.Text=picker.FileName;
            };
            return row;
        }
        static TextBlock SettingLabel(string text){var label=WpfUi.Text(text,13,true);label.Margin=new Thickness(0,12,0,6);return label;}
    }

    internal static class WpfProgram
    {
        [STAThread]static void Main(string[] args)
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            var application=new System.Windows.Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            if(args.Length>0&&args[0]=="--apply-update"){GitHubUpdate.RunHelper(application,args);return;}
            GitHubUpdate.Cleanup(args);
            application.Run(new WpfWorkbench());
        }
    }
}
