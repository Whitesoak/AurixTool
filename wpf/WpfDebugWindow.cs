using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path=System.IO.Path;

namespace AurixDesktop
{
    internal sealed class ExpressionItem
    {
        public string Name {get;set;}
        public string Value {get;set;}
        public string Address {get;set;}
        public string Type {get;set;}
        public readonly List<ExpressionItem> Children=new List<ExpressionItem>();
    }
    internal sealed class WpfSourcePane : Grid
    {
        readonly Canvas gutter=new Canvas{Width=62,Background=WpfUi.Editor};
        readonly TextBox code=new TextBox();
        readonly Canvas syntaxMarks=new Canvas{IsHitTestVisible=false,ClipToBounds=true};
        readonly Canvas searchMarks=new Canvas{IsHitTestVisible=false,ClipToBounds=true};
        string[] lines=new string[0];
        List<SourceColorSpan>[] syntaxLines=new List<SourceColorSpan>[0];
        int syntaxFirst=-1,syntaxLast=-1;
        double syntaxHorizontal=-1,syntaxVertical=-1;
        Regex searchPattern;
        int navigationRequest;
        readonly List<Tuple<double,int>> gutterLines=new List<Tuple<double,int>>();
        public event Action<int> BreakpointRequested;
        public Func<int,bool> HasBreakpoint,IsExecutable;
        readonly Polygon pointer=new Polygon{Points=new PointCollection{new Point(2,2),new Point(2,17),new Point(16,9.5)},Fill=WpfUi.Blue};
        int pcLine;
        public int PcLine
        {
            get{return pcLine;}
            set
            {
                if(pcLine==value)return;
                navigationRequest++;
                pcLine=value;
                gutter.Children.Remove(pointer);
                DrawGutter();
            }
        }
        public int CurrentLine{get{return code.GetLineIndexFromCharacterIndex(code.CaretIndex)+1;}}
        public int LineCount{get{return lines.Length;}}
        public string SelectedSearchText{get{string value=code.SelectedText;
            return !String.IsNullOrWhiteSpace(value)&&value.IndexOfAny(new[]{'\r','\n'})<0?value:null;}}
        public WpfSourcePane()
        {
            ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(62)});ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            Children.Add(gutter);SetColumn(code,1);Children.Add(code);SetColumn(syntaxMarks,1);Children.Add(syntaxMarks);SetColumn(searchMarks,1);Children.Add(searchMarks);
            code.Background=WpfUi.Editor;code.Foreground=Brushes.Transparent;code.CaretBrush=WpfUi.Ink;code.BorderThickness=new Thickness(0);code.Padding=new Thickness(12,7,8,7);
            code.SelectionBrush=WpfUi.Brush("#3a5c78");code.SelectionOpacity=0.55;code.IsInactiveSelectionHighlightEnabled=true;
            code.FontFamily=new FontFamily("Consolas");code.FontSize=14;code.IsReadOnly=true;code.TextWrapping=TextWrapping.NoWrap;
            code.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;code.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
            code.AcceptsReturn=false;code.AcceptsTab=false;
            code.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>DrawGutter()));
            code.SizeChanged+=(s,e)=>DrawGutter();code.SelectionChanged+=(s,e)=>DrawGutter();
            code.PreviewMouseLeftButtonDown+=(s,e)=>{if(e.ClickCount!=2)return;
                int index=code.GetCharacterIndexFromPoint(e.GetPosition(code),true);
                if(SelectIdentifierAt(index))e.Handled=true;};
            code.Loaded+=(s,e)=>DrawGutter();
            gutter.MouseLeftButtonDown+=(s,e)=>{
                double y=e.GetPosition(gutter).Y;var hit=gutterLines.OrderBy(x=>Math.Abs(x.Item1-y)).FirstOrDefault();
                if(hit!=null&&Math.Abs(hit.Item1-y)<19&&BreakpointRequested!=null)BreakpointRequested(hit.Item2);
            };
        }
        public void SetText(string[] value)
        {
            navigationRequest++;
            lines=value??new string[0];syntaxLines=WpfSyntaxColor.Parse(lines);syntaxFirst=-1;
            code.Text=String.Join("\n",lines);code.CaretIndex=0;
            Dispatcher.BeginInvoke((Action)DrawGutter,DispatcherPriority.Background);
        }
        public void GoTo(int line)
        {
            GoTo(line,1,0);
        }
        public void GoTo(int line,int column,int matchLength)
        {
            if(line<1||line>lines.Length)return;
            int request=++navigationRequest;
            Dispatcher.BeginInvoke((Action)(()=>{
                if(request!=navigationRequest||!IsVisible)return;
                int index=code.GetCharacterIndexFromLineIndex(line-1);
                if(index<0)return;
                int offset=Math.Min(lines[line-1].Length,Math.Max(0,column-1));
                int length=matchLength>0?Math.Min(matchLength,lines[line-1].Length-offset):line==PcLine?0:lines[line-1].Length;
                if(matchLength>0&&length>0&&lines[line-1].Skip(offset).Take(length).All(IsIdentifierCharacter))
                {
                    while(offset>0&&IsIdentifierCharacter(lines[line-1][offset-1])){offset--;length++;}
                    while(offset+length<lines[line-1].Length&&IsIdentifierCharacter(lines[line-1][offset+length]))length++;
                }
                code.Select(index+offset,length);
                code.ScrollToLine(line-1);
                code.UpdateLayout();
                Rect position=code.GetRectFromCharacterIndex(index+offset);
                if(!position.IsEmpty&&code.ViewportHeight>0)
                    code.ScrollToVerticalOffset(Math.Max(0,code.VerticalOffset+position.Top-code.ViewportHeight/2));
                DrawGutter();
            }),DispatcherPriority.ContextIdle);
        }
        public void Refresh(){DrawGutter();}
        void DrawSyntax()
        {
            if(!IsLoaded||code.LineCount==0)return;
            int first=Math.Max(0,code.GetFirstVisibleLineIndex()),last=Math.Min(lines.Length-1,code.GetLastVisibleLineIndex());
            if(first==syntaxFirst&&last==syntaxLast&&Math.Abs(code.HorizontalOffset-syntaxHorizontal)<0.01&&Math.Abs(code.VerticalOffset-syntaxVertical)<0.01)return;
            syntaxFirst=first;syntaxLast=last;syntaxHorizontal=code.HorizontalOffset;syntaxVertical=code.VerticalOffset;
            syntaxMarks.Children.Clear();
            for(int line=first;line<=last;line++)
            {
                string value=lines[line];if(String.IsNullOrEmpty(value))continue;
                int character=code.GetCharacterIndexFromLineIndex(line);if(character<0)continue;
                Rect rect=code.GetRectFromCharacterIndex(character);if(rect.IsEmpty)continue;
                var display=new TextBlock{FontFamily=code.FontFamily,FontSize=code.FontSize,Foreground=WpfUi.Ink,
                    TextWrapping=TextWrapping.NoWrap,FontWeight=code.FontWeight};
                int position=0;
                foreach(var span in syntaxLines[line])
                {
                    if(span.Start>position)display.Inlines.Add(new Run(value.Substring(position,span.Start-position)));
                    display.Inlines.Add(new Run(value.Substring(span.Start,span.Length)){Foreground=span.Color});
                    position=span.Start+span.Length;
                }
                if(position<value.Length)display.Inlines.Add(new Run(value.Substring(position)));
                Canvas.SetLeft(display,rect.Left);Canvas.SetTop(display,rect.Top);
                syntaxMarks.Children.Add(display);
            }
        }
        static bool IsIdentifierCharacter(char value){return Char.IsLetterOrDigit(value)||value=='_';}
        bool SelectIdentifierAt(int index)
        {
            string text=code.Text;
            if(index<0||index>=text.Length||!IsIdentifierCharacter(text[index]))
            {
                if(index<=0||index>text.Length||!IsIdentifierCharacter(text[index-1]))return false;
                index--;
            }
            int start=index,end=index+1;
            while(start>0&&IsIdentifierCharacter(text[start-1]))start--;
            while(end<text.Length&&IsIdentifierCharacter(text[end]))end++;
            code.Select(start,end-start);return true;
        }
        public void SetSearch(string query,bool matchCase,bool regex)
        {
            searchPattern=null;
            if(!String.IsNullOrEmpty(query))
                try{searchPattern=new Regex(regex?query:Regex.Escape(query),RegexOptions.CultureInvariant|(matchCase?RegexOptions.None:RegexOptions.IgnoreCase),TimeSpan.FromMilliseconds(200));}
                catch(ArgumentException){}
            DrawSearchHighlights();
        }
        void DrawSearchHighlights()
        {
            searchMarks.Children.Clear();
            if(!IsLoaded||searchPattern==null||code.LineCount==0)return;
            int first=Math.Max(0,code.GetFirstVisibleLineIndex()),last=Math.Min(lines.Length-1,code.GetLastVisibleLineIndex());
            for(int line=first;line<=last;line++)
            {
                int baseIndex=code.GetCharacterIndexFromLineIndex(line);if(baseIndex<0)continue;
                try
                {
                    int shown=0;
                    foreach(Match match in searchPattern.Matches(lines[line]))
                    {
                        if(!match.Success||match.Length==0||shown++>=80)continue;
                        Rect start=code.GetRectFromCharacterIndex(baseIndex+match.Index);
                        Rect end=code.GetRectFromCharacterIndex(baseIndex+match.Index+match.Length-1,true);
                        if(start.IsEmpty||end.IsEmpty||end.Right<=start.Left)continue;
                        var mark=new Rectangle{Width=end.Right-start.Left,Height=Math.Max(14,start.Height),Fill=WpfUi.Brush("#665E4621"),Stroke=WpfUi.Brush("#C89A42"),StrokeThickness=1};
                        Canvas.SetLeft(mark,start.Left);Canvas.SetTop(mark,start.Top);searchMarks.Children.Add(mark);
                    }
                }
                catch(RegexMatchTimeoutException){}
            }
        }
        bool drawingGutter;
        void DrawGutter()
        {
            if(drawingGutter)return;
            drawingGutter=true;
            try{RenderGutter();}
            finally{drawingGutter=false;}
        }
        void RenderGutter()
        {
            if(!IsLoaded||code.LineCount==0)return;
            DrawSyntax();
            DrawSearchHighlights();
            gutter.Children.Clear();gutterLines.Clear();
            int first=Math.Max(0,code.GetFirstVisibleLineIndex());int last=Math.Min(lines.Length-1,code.GetLastVisibleLineIndex());
            for(int index=first;index<=last;index++)
            {
                int character=code.GetCharacterIndexFromLineIndex(index);if(character<0)continue;
                Rect rect=code.GetRectFromCharacterIndex(character);if(rect.IsEmpty)continue;
                double y=rect.Top;int line=index+1;gutterLines.Add(Tuple.Create(y+9,line));
                if(PcLine==line)
                {
                    var shade=new Rectangle{Width=62,Height=19,Fill=WpfUi.Brush("#263d51")};
                    Canvas.SetTop(shade,y);gutter.Children.Add(shade);
                    Canvas.SetTop(pointer,y);gutter.Children.Add(pointer);
                }
                if(HasBreakpoint!=null&&HasBreakpoint(line))
                {
                    var mark=new Ellipse{Width=10,Height=10,Fill=WpfUi.Red};Canvas.SetLeft(mark,16);Canvas.SetTop(mark,y+4);gutter.Children.Add(mark);
                }
                else if(PcLine!=line&&IsExecutable!=null&&IsExecutable(line))
                {
                    var mark=new Ellipse{Width=4,Height=4,Fill=WpfUi.Muted};Canvas.SetLeft(mark,9);Canvas.SetTop(mark,y+7);gutter.Children.Add(mark);
                }
                var number=WpfUi.Text(line.ToString(),12,false);number.Width=31;number.TextAlignment=TextAlignment.Right;number.Foreground=WpfUi.Muted;
                Canvas.SetLeft(number,29);Canvas.SetTop(number,y);gutter.Children.Add(number);
            }
        }
    }

    internal sealed class WpfDebugWindow : Window
    {
        internal static WpfDebugWindow ActiveWindow;
        readonly Preferences preferences;
        readonly Action save;
        readonly Action<string> externalLog;
        readonly DebugSession session;
        readonly DispatcherTimer poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
        readonly TreeView projects=new TreeView();
        readonly WpfTabs documents=new WpfTabs(),rightTabs=new WpfTabs();
        readonly TextBox elfPath=WpfUi.Input(),entry=WpfUi.Input("main"),console=new TextBox(),address=WpfUi.Input("A0000000"),length=WpfUi.Input("100");
        readonly TextBlock state=WpfUi.Text("Disconnected",13,true);
        WpfSourcePane source=new WpfSourcePane();
        readonly ListBox breakpoints=new ListBox();
        readonly TreeView expressions=new TreeView();
        readonly TextBox expressionSearch=WpfUi.Input();
        readonly ListBox expressionMatches=new ListBox();
        readonly DispatcherTimer expressionSearchDelay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
        int expressionSearchVersion;
        readonly List<ExpressionItem> expressionRoots=new List<ExpressionItem>();
        readonly TextBox memoryOutput=new TextBox();
        readonly StackPanel elfLocations=new StackPanel();
        readonly List<ElfFlashRange> flashRanges=new List<ElfFlashRange>();
        readonly Dictionary<string,string> actualToMap=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,TreeViewItem> projectRoots=new Dictionary<string,TreeViewItem>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> closedProjects=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,int> scrollLines=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,WpfSourcePane> openFiles=new Dictionary<string,WpfSourcePane>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,string> mapKeys=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<int,uint> executable=new Dictionary<int,uint>();
        readonly List<Button> controls=new List<Button>();
        Button connectButton,startButton,continueButton,pauseButton,intoButton,overButton,returnButton;
        ElfSymbols symbols;DebugSourceMap map;DebugSnapshot last=new DebugSnapshot();
        string currentMapFile,currentActualFile;
        bool working,polling,closing,closeRequested,refreshingExpressions,recoveringConnection;
        CancellationTokenSource stepping;
        WpfSourceSearch searchWindow;
        Popup activeMenu;
        string searchText="";
        bool searchMatchCase,searchRegex;
        public WpfDebugWindow(Preferences value,Action persist,Action<string> log):this(value,persist,log,null){}
        internal WpfDebugWindow(Preferences value,Action persist,Action<string> log,IDebugTarget target)
        {
            preferences=value;save=persist;externalLog=log;session=new DebugSession(target??new McdDebugTarget(Log));
            address.Text=String.IsNullOrWhiteSpace(preferences.ReadAddress)?"A0000000":preferences.ReadAddress;
            length.Text=String.IsNullOrWhiteSpace(preferences.ReadLength)?"100":preferences.ReadLength;
            Title="Aurix Workbench · Debug";Width=800;Height=600;MinWidth=760;MinHeight=550;
            WpfUi.DarkTitlebar(this);
            Background=WpfUi.Window;Foreground=WpfUi.Ink;FontFamily=new FontFamily("Segoe UI");WindowStartupLocation=WindowStartupLocation.CenterOwner;
            var root=new Grid{Margin=new Thickness(7)};root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(148)});
            root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(5)});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(120)});Content=root;
            BuildToolbar(root);BuildWorkspace(root);
            var splitter=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch,Background=WpfUi.Line};Grid.SetRow(splitter,2);root.Children.Add(splitter);
            console.IsReadOnly=true;console.TextWrapping=TextWrapping.NoWrap;console.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            console.Background=WpfUi.Editor;console.Foreground=WpfUi.Ink;console.BorderThickness=new Thickness(0);
            console.FontFamily=new FontFamily("Consolas");console.FontSize=12;console.Padding=new Thickness(9);
            var bottom=new WpfTabs();bottom.Add("CONSOLE",console);
            var bottomCard=WpfUi.Card(bottom,5);Grid.SetRow(bottomCard,3);root.Children.Add(bottomCard);
            documents.SelectedChanged+=path=>{WpfSourcePane pane;if(openFiles.TryGetValue(path,out pane)){
                source=pane;currentActualFile=path;mapKeys.TryGetValue(path,out currentMapFile);
                source.SetSearch(searchText,searchMatchCase,searchRegex);RebuildExecutable();}else{currentActualFile=null;currentMapFile=null;}};
            documents.PageClosed+=path=>{openFiles.Remove(path);mapKeys.Remove(path);};
            projects.SelectedItemChanged+=(s,e)=>{var node=e.NewValue as TreeViewItem;if(node==null)return;
                string path=node.Tag as string;if(path!=null&&File.Exists(path))OpenFile(path);};
            poll.Tick+=async(s,e)=>await Poll();
            Loaded+=async(s,e)=>{ActiveWindow=this;BuildProjects();string path=preferences.DebugElf;
                if(String.IsNullOrWhiteSpace(path))path=preferences.SymbolsElf;
                if(!String.IsNullOrWhiteSpace(path)&&File.Exists(path))await LoadElf(path);poll.Start();};
            Closing+=async(s,e)=>{
                if(closing)return;
                e.Cancel=true;if(closeRequested)return;
                closeRequested=true;poll.Stop();UpdateButtons();
                try
                {
                    var wait=System.Diagnostics.Stopwatch.StartNew();
                    while((working||polling||recoveringConnection)&&wait.ElapsedMilliseconds<2500)await Task.Delay(20);
                    if(!working&&!polling&&!recoveringConnection)
                    {
                        var disconnect=Task.Run(()=>session.Disconnect());
                        if(await Task.WhenAny(disconnect,Task.Delay(2500))==disconnect)
                            await disconnect;
                        else Log("DAS did not respond during disconnect; closing Debug window.");
                    }
                    else Log("DAS operation did not finish; closing Debug window.");
                }
                catch(Exception error){Log("Disconnect: "+error.Message);}
                finally
                {
                    try{preferences.DebugEntry=entry.Text;preferences.ReadAddress=address.Text.Trim();preferences.ReadLength=length.Text.Trim();save();}
                    catch(Exception error){Log("Save settings: "+error.Message);}
                    closing=true;var scheduledClose=Dispatcher.BeginInvoke((Action)(()=>Close()),DispatcherPriority.Background);
                }
            };
            Closed+=(s,e)=>{if(ActiveWindow==this)ActiveWindow=null;};
            KeyDown+=(s,e)=>{if(e.Key==Key.F9){e.Handled=true;BeginToggle();}else if(e.Key==Key.F5&&continueButton.IsEnabled){e.Handled=true;continueButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
            PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F&&(Keyboard.Modifiers&ModifierKeys.Control)!=0){e.Handled=true;OpenSearch((Keyboard.Modifiers&ModifierKeys.Shift)!=0);}};
            PreviewMouseWheel+=(s,e)=>{if((Keyboard.Modifiers&ModifierKeys.Control)==0)return;
                var element=e.OriginalSource as DependencyObject;
                while(element!=null&&!(element is ScrollViewer))element=VisualTreeHelper.GetParent(element);
                var viewer=element as ScrollViewer;if(viewer==null)return;
                viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset-(e.Delta/120.0)*45);e.Handled=true;};
        }
        void BuildToolbar(Grid root)
        {
            var top=new Grid();top.RowDefinitions.Add(new RowDefinition{Height=new GridLength(26)});
            top.RowDefinitions.Add(new RowDefinition{Height=new GridLength(40)});
            top.RowDefinitions.Add(new RowDefinition{Height=new GridLength(43)});top.RowDefinitions.Add(new RowDefinition{Height=new GridLength(31)});
            Grid.SetRow(top,0);root.Children.Add(top);
            var menuBar=new StackPanel{Orientation=Orientation.Horizontal,Background=WpfUi.Window};
            MenuButton(menuBar,"File",Tuple.Create("Open Project...",(Action)(()=>ImportProject())),
                Tuple.Create("Close Project",(Action)(()=>RemoveProject())));
            MenuButton(menuBar,"View",Tuple.Create("Search                         Ctrl+F",(Action)(()=>OpenSearch(false))),
                Tuple.Create("Search in Projects   Ctrl+Shift+F",(Action)(()=>OpenSearch(true))));
            top.Children.Add(menuBar);
            var pick=new Grid();pick.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(36)});
            pick.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            pick.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(82)});
            pick.Children.Add(WpfUi.Text("ELF",12,true));elfPath.IsReadOnly=true;elfPath.Margin=new Thickness(0,1,8,3);Grid.SetColumn(elfPath,1);pick.Children.Add(elfPath);
            var import=WpfUi.Button("Import");import.Padding=new Thickness(9,5,9,5);import.Margin=new Thickness(0,1,0,3);import.ToolTip="Import ELF";
            import.Click+=async(s,e)=>{var dialog=new OpenFileDialog{Filter="ELF (*.elf)|*.elf",CheckFileExists=true};if(dialog.ShowDialog()==true)await LoadElf(dialog.FileName);};
            Grid.SetColumn(import,2);pick.Children.Add(import);
            Grid.SetRow(pick,1);top.Children.Add(pick);
            var bar=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};Grid.SetRow(bar,2);top.Children.Add(bar);
            bar.Children.Add(WpfUi.Text("Entry",12,true));entry.Width=125;entry.Margin=new Thickness(6,0,6,0);
            entry.Text=String.IsNullOrWhiteSpace(preferences.DebugEntry)?"main":preferences.DebugEntry;bar.Children.Add(entry);
            var choose=WpfUi.Button("Pick");choose.Padding=new Thickness(7,4,7,4);choose.ToolTip="Select entry";choose.Click+=(s,e)=>ChooseEntry();bar.Children.Add(choose);
            connectButton=Tool(bar,"Connect",async()=>{if(session.Connected){await Run(async()=>{await Task.Run(()=>session.Disconnect());UpdateState(new DebugSnapshot());});}
                else await Run(async()=>UpdateState(await Task.Run(()=>session.Connect(preferences.DasPort))));});
            startButton=Tool(bar,"▶",Start);startButton.ToolTip="Start from entry";
            continueButton=Tool(bar,"▷",async()=>await Run(async()=>UpdateState(await Task.Run(()=>session.Continue()))));continueButton.ToolTip="Continue";
            pauseButton=Tool(bar,"Ⅱ",async()=>await Run(async()=>UpdateState(await Task.Run(()=>session.Pause()))));pauseButton.ToolTip="Pause";
            intoButton=Tool(bar,"↓",async()=>await Step(ignore=>session.Step(true,map,stepping.Token,ignore)));intoButton.ToolTip="Step Into";
            overButton=Tool(bar,"⇥",async()=>await Step(ignore=>session.StepOver(map,stepping.Token,ignore)));overButton.ToolTip="Step Over";
            returnButton=Tool(bar,"↰",async()=>await Step(ignore=>session.StepReturn(stepping.Token)));returnButton.ToolTip="Step Return";
            bar.Children.Add(ignoreInterrupts);
            state.Foreground=WpfUi.Blue;state.Margin=new Thickness(2,4,0,0);Grid.SetRow(state,3);top.Children.Add(state);
            UpdateButtons();
        }
        Button MenuButton(Panel parent,string title,params Tuple<string,Action>[] actions)
        {
            var button=WpfUi.Button(title);button.Background=WpfUi.Window;button.BorderThickness=new Thickness(0);
            button.Foreground=WpfUi.Muted;button.FontSize=12;button.FontWeight=FontWeights.Normal;
            button.Padding=new Thickness(11,2,11,2);button.MinHeight=24;button.Margin=new Thickness(0);
            var entries=new StackPanel();
            var border=new Border{Background=WpfUi.Brush("#252526"),BorderBrush=WpfUi.Brush("#454545"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(5),Padding=new Thickness(4),Child=entries};
            var popup=new Popup{PlacementTarget=button,Placement=PlacementMode.Bottom,StaysOpen=false,AllowsTransparency=true,PopupAnimation=PopupAnimation.Fade,Child=border};
            foreach(var action in actions)
            {
                var row=new Button{Content=action.Item1,Background=Brushes.Transparent,Foreground=WpfUi.Ink,
                    BorderThickness=new Thickness(0),Padding=new Thickness(12,7,20,7),MinWidth=235,
                    HorizontalContentAlignment=HorizontalAlignment.Left,FontSize=12,Cursor=Cursors.Hand};
                var template=new ControlTemplate(typeof(Button));
                var shape=new FrameworkElementFactory(typeof(Border));shape.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Button.BackgroundProperty));
                shape.SetValue(Border.CornerRadiusProperty,new CornerRadius(3));
                var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(ContentPresenter.MarginProperty,new TemplateBindingExtension(Button.PaddingProperty));
                content.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Left);shape.AppendChild(content);template.VisualTree=shape;row.Template=template;
                row.MouseEnter+=(s,e)=>row.Background=WpfUi.Brush("#373B40");
                row.MouseLeave+=(s,e)=>row.Background=Brushes.Transparent;
                row.Click+=(s,e)=>{popup.IsOpen=false;action.Item2();};entries.Children.Add(row);
            }
            button.Click+=(s,e)=>{if(activeMenu!=null&&activeMenu!=popup)activeMenu.IsOpen=false;
                popup.IsOpen=!popup.IsOpen;activeMenu=popup;};
            parent.Children.Add(button);return button;
        }
        static ContextMenu PopupMenu(params MenuItem[] items)
        {
            var menu=new ContextMenu{Background=WpfUi.Side,Foreground=WpfUi.Ink,BorderBrush=WpfUi.Line};
            foreach(var item in items)menu.Items.Add(item);
            return menu;
        }
        static MenuItem MenuAction(string label,Action action)
        {
            var item=new MenuItem{Header=label,Background=WpfUi.Side,Foreground=WpfUi.Ink,Padding=new Thickness(8,5,16,5)};
            item.Click+=(s,e)=>action();return item;
        }
        void OpenSearch(bool global)
        {
            if(searchWindow==null)
            {
                searchWindow=new WpfSourceSearch(this,()=>currentActualFile,()=>projectRoots.Keys.ToList(),hit=>{
                    if(!File.Exists(hit.File))return;
                    OpenFile(hit.File);source.SetSearch(searchText,searchMatchCase,searchRegex);source.GoTo(hit.Line,hit.Column,hit.Length);Activate();
                });
                searchWindow.SearchChanged+=(text,matchCase,regex)=>{searchText=text;searchMatchCase=matchCase;searchRegex=regex;
                    foreach(var pane in openFiles.Values)pane.SetSearch(text,matchCase,regex);};
                searchWindow.Closed+=(s,e)=>searchWindow=null;
            }
            searchWindow.ShowScope(global,currentActualFile==null?null:source.SelectedSearchText);
        }
        Button Tool(Panel parent,string label,Func<Task> action)
        {
            var button=WpfUi.Button(label);button.Padding=new Thickness(6,4,6,4);button.MinWidth=30;button.Margin=new Thickness(0,0,3,0);button.Click+=async(s,e)=>{try{await action();}catch(Exception error){Report(error);}};
            parent.Children.Add(button);controls.Add(button);return button;
        }
        void BuildWorkspace(Grid root)
        {
            var area=new Grid();area.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(125)});
            area.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5)});
            area.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            area.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5)});
            area.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(385)});
            Grid.SetRow(area,1);root.Children.Add(area);
            var left=new DockPanel{Background=WpfUi.Side};var title=WpfUi.Text("  PROJECT",12,true);title.Height=34;
            DockPanel.SetDock(title,Dock.Top);left.Children.Add(title);
            projects.Background=WpfUi.Side;projects.Foreground=WpfUi.Ink;projects.BorderThickness=new Thickness(0);projects.FontSize=13;
            projects.ContextMenu=PopupMenu(MenuAction("Open Project...",()=>ImportProject()),MenuAction("Close Project",()=>RemoveProject()));
            projects.PreviewMouseRightButtonDown+=(s,e)=>{
                var node=e.OriginalSource as DependencyObject;
                while(node!=null&&!(node is TreeViewItem))node=VisualTreeHelper.GetParent(node);
                var item=node as TreeViewItem;if(item!=null)item.IsSelected=true;
            };
            left.Children.Add(projects);area.Children.Add(WpfUi.Card(left,6));
            var leftSplit=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Stretch,Background=WpfUi.Window};
            Grid.SetColumn(leftSplit,1);area.Children.Add(leftSplit);
            documents.Add("Welcome",new Border{Background=WpfUi.Editor,Child=new TextBlock{Text="Import an ELF or select a source file in PROJECT.",Foreground=WpfUi.Muted,Margin=new Thickness(24)}});
            var documentCard=WpfUi.Card(documents,6);Grid.SetColumn(documentCard,2);area.Children.Add(documentCard);
            var rightSplit=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Stretch,Background=WpfUi.Window};
            Grid.SetColumn(rightSplit,3);area.Children.Add(rightSplit);
            BuildRightPane();var rightCard=WpfUi.Card(rightTabs,6);Grid.SetColumn(rightCard,4);area.Children.Add(rightCard);
        }
        void BuildRightPane()
        {
            var memory=new StackPanel{Margin=new Thickness(12)};
            memory.Children.Add(WpfUi.Text("Flash / RAM",14,true));
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,14,0,10)};
            address.Width=120;length.Width=72;length.Margin=new Thickness(8,0,8,0);row.Children.Add(address);row.Children.Add(length);
            var read=WpfUi.Button("Read",true);read.Click+=async(s,e)=>await ReadMemory();row.Children.Add(read);memory.Children.Add(row);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,10)};
            var write=WpfUi.Button("Write Flash");write.Click+=async(s,e)=>await WriteFlash();actions.Children.Add(write);
            var restart=WpfUi.Button("Reset & Run");restart.Click+=async(s,e)=>await ResetAndRun();actions.Children.Add(restart);
            memory.Children.Add(actions);
            var startupFlag=WpfUi.Button("Write Boot → App Flag");startupFlag.HorizontalAlignment=HorizontalAlignment.Left;
            startupFlag.Margin=new Thickness(0,0,0,10);startupFlag.ToolTip="AF000000 · 44 33 22 11 88 77 66 55";
            startupFlag.Click+=async(s,e)=>await WriteStartupFlag();memory.Children.Add(startupFlag);
            memoryOutput.IsReadOnly=true;memoryOutput.Background=WpfUi.Editor;memoryOutput.Foreground=WpfUi.Ink;memoryOutput.BorderThickness=new Thickness(0);
            memoryOutput.FontFamily=new FontFamily("Consolas");memoryOutput.FontSize=12;memoryOutput.TextWrapping=TextWrapping.Wrap;
            memoryOutput.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;memoryOutput.Height=135;
            memory.Children.Add(memoryOutput);
            var locationsTitle=WpfUi.Text("ELF flash locations",12,true);locationsTitle.Margin=new Thickness(0,12,0,6);memory.Children.Add(locationsTitle);
            memory.Children.Add(elfLocations);
            rightTabs.Add("Flash / RAM",new ScrollViewer{Content=memory,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            var symbolPanel=new DockPanel{Margin=new Thickness(5)};
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,5)};
            var refresh=ExpressionButton("↻","Refresh expressions");refresh.Click+=async(s,e)=>await RefreshExpressions();buttons.Children.Add(refresh);
            var addExpression=ExpressionButton("+","Add expression");addExpression.Click+=(s,e)=>InsertExpressionEditor();buttons.Children.Add(addExpression);
            var removeExpression=ExpressionButton("×","Remove selected expression");removeExpression.Click+=(s,e)=>RemoveSelectedExpression();buttons.Children.Add(removeExpression);
            var clearExpressions=ExpressionButton("××","Remove all expressions");clearExpressions.Click+=(s,e)=>{expressionRoots.Clear();expressions.Items.Clear();};buttons.Children.Add(clearExpressions);
            DockPanel.SetDock(buttons,Dock.Top);symbolPanel.Children.Add(buttons);
            var searchLabel=WpfUi.Text("Search ELF signals",11,false);searchLabel.Margin=new Thickness(1,1,0,3);
            DockPanel.SetDock(searchLabel,Dock.Top);symbolPanel.Children.Add(searchLabel);
            expressionSearch.ToolTip="Search ELF variable or member name, then press Enter or double-click a result";
            expressionSearch.Margin=new Thickness(0,0,0,4);
            expressionSearch.TextChanged+=(s,e)=>{expressionSearchVersion++;expressionMatches.Items.Clear();expressionMatches.Visibility=Visibility.Collapsed;
                expressionSearchDelay.Stop();expressionSearchDelay.Start();};
            expressionSearch.KeyDown+=async(s,e)=>{if(e.Key!=Key.Enter)return;e.Handled=true;
                string name=expressionSearch.Text.Trim();if(name.Length==0)return;
                if(!KnownExpression(name)&&expressionMatches.Items.Count>0)name=expressionMatches.Items[0] as string;
                if(!String.IsNullOrEmpty(name))await AddExpression(name,expressionRoots.Count,new TreeViewItem());};
            expressionSearchDelay.Tick+=async(s,e)=>{expressionSearchDelay.Stop();await UpdateExpressionMatches();};
            DockPanel.SetDock(expressionSearch,Dock.Top);symbolPanel.Children.Add(expressionSearch);
            expressionMatches.Height=118;expressionMatches.Visibility=Visibility.Collapsed;
            expressionMatches.Background=WpfUi.Editor;expressionMatches.Foreground=WpfUi.Ink;
            expressionMatches.BorderBrush=WpfUi.Line;expressionMatches.FontFamily=new FontFamily("Consolas");expressionMatches.FontSize=11;
            expressionMatches.MouseDoubleClick+=async(s,e)=>{string name=expressionMatches.SelectedItem as string;
                if(!String.IsNullOrEmpty(name))await AddExpression(name,expressionRoots.Count,new TreeViewItem());};
            DockPanel.SetDock(expressionMatches,Dock.Top);symbolPanel.Children.Add(expressionMatches);
            var header=ExpressionRow("Expression","Value","Address","Type",true);
            DockPanel.SetDock(header,Dock.Top);symbolPanel.Children.Add(header);
            expressions.Background=WpfUi.Editor;expressions.Foreground=WpfUi.Ink;expressions.BorderThickness=new Thickness(0);
            expressions.FontFamily=new FontFamily("Consolas");expressions.FontSize=10;
            expressions.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Hidden);
            expressions.Resources[SystemColors.HighlightBrushKey]=WpfUi.Brush("#174d7a");
            expressions.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=WpfUi.Brush("#174d7a");
            expressions.Resources[SystemColors.HighlightTextBrushKey]=WpfUi.Ink;
            expressions.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=WpfUi.Ink;
            symbolPanel.Children.Add(expressions);
            rightTabs.Add("Expressions",symbolPanel);
            var breakpointPanel=new DockPanel{Margin=new Thickness(8)};var remove=WpfUi.Button("Remove Selected");
            remove.Click+=async(s,e)=>{var selected=breakpoints.SelectedItem as DebugBreakpoint;if(selected==null)return;
                await Run(async()=>{UpdateState(await Task.Run(()=>session.ChangeBreakpoints(()=>session.Remove(selected))));UpdateBreakpoints();source.Refresh();});};
            DockPanel.SetDock(remove,Dock.Bottom);breakpointPanel.Children.Add(remove);
            breakpoints.Background=WpfUi.Editor;breakpoints.Foreground=WpfUi.Ink;breakpoints.BorderThickness=new Thickness(0);breakpointPanel.Children.Add(breakpoints);
            rightTabs.Add("Breakpoints",breakpointPanel);
        }
        async Task UpdateExpressionMatches()
        {
            int version=expressionSearchVersion;string query=expressionSearch.Text.Trim();ElfSymbols current=symbols;
            if(current==null||query.Length==0){expressionMatches.Items.Clear();expressionMatches.Visibility=Visibility.Collapsed;return;}
            var found=await Task.Run(()=>current.SearchExpressions(query,80));
            if(version!=expressionSearchVersion||current!=symbols)return;
            expressionMatches.Items.Clear();foreach(string path in found)expressionMatches.Items.Add(path);
            expressionMatches.Visibility=found.Count==0?Visibility.Collapsed:Visibility.Visible;
        }
        Button ExpressionButton(string icon,string hint)
        {
            var button=WpfUi.Button(icon);button.Width=31;button.Height=29;button.MinHeight=29;
            button.Padding=new Thickness(0);button.Margin=new Thickness(0,0,2,0);
            button.FontSize=icon=="××"?13:17;button.Foreground=WpfUi.Blue;button.ToolTip=hint;
            return button;
        }
        Grid ExpressionRow(string name,string value,string addressText,string type,bool header=false)
        {
            var row=new Grid{Height=header?24:23,Background=header?WpfUi.Brush("#263e54"):Brushes.Transparent};
            foreach(int width in new[]{header?140:120,60,90,85})row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(width)});
            string[] cells={name,value,addressText,type};
            for(int i=0;i<cells.Length;i++)
            {
                var text=WpfUi.Text(cells[i]??"",header?10:9,header);text.FontFamily=new FontFamily("Consolas");
                text.Foreground=header?WpfUi.Brush("#b7d8f4"):WpfUi.Ink;
                text.Margin=new Thickness(3,0,4,0);text.TextTrimming=TextTrimming.CharacterEllipsis;
                text.ToolTip=cells[i];Grid.SetColumn(text,i);row.Children.Add(text);
            }
            return row;
        }
        TreeViewItem ExpressionNode(ExpressionItem item,string label,HashSet<string> expanded)
        {
            var node=new TreeViewItem{Header=ExpressionRow(label,item.Value,item.Address,item.Type),Tag=item,
                Foreground=WpfUi.Ink,Background=WpfUi.Editor,FontSize=11,Padding=new Thickness(0),Margin=new Thickness(0)};
            node.IsExpanded=expanded.Contains(item.Name);
            foreach(var child in item.Children)node.Items.Add(ExpressionNode(child,child.Name.Substring(item.Name.Length).TrimStart('.'),expanded));
            return node;
        }
        void SaveExpanded(ItemsControl parent,HashSet<string> names)
        {
            foreach(TreeViewItem node in parent.Items.OfType<TreeViewItem>())
            {
                var item=node.Tag as ExpressionItem;if(item!=null&&node.IsExpanded)names.Add(item.Name);
                SaveExpanded(node,names);
            }
        }
        void RenderExpressions()
        {
            var expanded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);SaveExpanded(expressions,expanded);
            expressions.Items.Clear();foreach(var item in expressionRoots)expressions.Items.Add(ExpressionNode(item,item.Name,expanded));
        }
        void RemoveSelectedExpression()
        {
            var selected=expressions.SelectedItem as TreeViewItem;if(selected==null)return;
            while(selected.Parent is TreeViewItem)selected=(TreeViewItem)selected.Parent;
            var item=selected.Tag as ExpressionItem;
            if(item!=null){expressionRoots.Remove(item);RenderExpressions();}
            else expressions.Items.Remove(selected);
        }
        void InsertExpressionEditor()
        {
            int index=expressionRoots.Count;
            var selected=expressions.SelectedItem as TreeViewItem;
            if(selected!=null){while(selected.Parent is TreeViewItem)selected=(TreeViewItem)selected.Parent;
                var current=selected.Tag as ExpressionItem;if(current!=null)index=expressionRoots.IndexOf(current)+1;}
            var editor=new TreeViewItem{Background=WpfUi.Editor,Foreground=WpfUi.Ink};
            var input=WpfUi.Input();input.Width=165;input.Height=25;input.Padding=new Thickness(4,1,4,1);
            input.ToolTip="Enter, Tab, or click away to apply · Esc to cancel";editor.Header=input;
            bool completed=false;
            MouseButtonEventHandler clickAway=null;
            Func<Task> commit=async()=>{if(completed)return;completed=true;PreviewMouseDown-=clickAway;await AddExpression(input.Text,index,editor);};
            input.KeyDown+=async(s,e)=>{
                if(e.Key==Key.Escape){e.Handled=true;completed=true;PreviewMouseDown-=clickAway;expressions.Items.Remove(editor);}
                else if(e.Key==Key.Enter||e.Key==Key.Tab){e.Handled=true;await commit();}
            };
            input.LostKeyboardFocus+=async(s,e)=>await commit();
            clickAway=(s,e)=>{
                var target=e.OriginalSource as DependencyObject;
                if(target==null||target==input||input.IsAncestorOf(target))return;
                Dispatcher.BeginInvoke(new Action(async()=>await commit()),DispatcherPriority.Background);
            };
            PreviewMouseDown+=clickAway;
            expressions.Items.Insert(Math.Min(index,expressions.Items.Count),editor);
            editor.IsSelected=true;input.Focus();Keyboard.Focus(input);
        }
        static bool IsDescendant(string field,string parent)
        {
            return field.StartsWith(parent+".",StringComparison.OrdinalIgnoreCase)||field.StartsWith(parent+"[",StringComparison.OrdinalIgnoreCase);
        }
        ExpressionItem BuildExpressionItem(string name,bool read)
        {
            if(!SimpleExpression(name))
            {
                string evaluated;var cache=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
                if(!DebugExpression.TryEvaluate(name,n=>{
                    string value=SymbolValue(n,read,cache);return !read&&value!=null?"1":value;
                },out evaluated))return null;
                return new ExpressionItem{Name=name,Value=read?evaluated:"",Address="",Type="number"};
            }
            var variable=ExpressionVariable(name);if(variable==null||variable.Size<1||variable.Size>65536)return null;
            byte[] bytes=read?session.ReadMemory(variable.Address,variable.Size):new byte[variable.Size];
            var decoded=ElfSymbols.Decode(variable,bytes,16384);
            var exact=decoded.FirstOrDefault(x=>x.Field.Equals(name,StringComparison.OrdinalIgnoreCase));
            var children=decoded.Where(x=>IsDescendant(x.Field,name)).ToArray();
            if(exact==null&&children.Length==0&&!name.Equals(variable.Name,StringComparison.OrdinalIgnoreCase))return null;
            var root=new ExpressionItem{Name=name,Value=exact==null&&children.Length>0?"{…}":exact==null?"":exact.Value,
                Address=exact==null?(name.Equals(variable.Name,StringComparison.OrdinalIgnoreCase)?"0x"+variable.Address.ToString("X8"):children.Length==0?"":children[0].Address):exact.Address,
                Type=exact==null?(name.Equals(variable.Name,StringComparison.OrdinalIgnoreCase)?variable.TypeName:"struct"):exact.Type};
            var nodes=new Dictionary<string,ExpressionItem>(StringComparer.OrdinalIgnoreCase){{name,root}};
            foreach(var row in children)
            {
                string suffix=row.Field.Substring(name.Length),prefix=name;
                while(suffix.Length>0)
                {
                    string part;
                    if(suffix[0]=='['){int end=suffix.IndexOf(']');if(end<0)break;part=suffix.Substring(0,end+1);}
                    else {int end=1;while(end<suffix.Length&&suffix[end]!='.'&&suffix[end]!='[')end++;part=suffix.Substring(0,end);}
                    suffix=suffix.Substring(part.Length);string path=prefix+part;
                    ExpressionItem node;
                    if(!nodes.TryGetValue(path,out node))
                    {
                        bool leaf=suffix.Length==0;
                        node=new ExpressionItem{Name=path,Value=leaf?row.Value:"{…}",Address=row.Address,
                            Type=leaf?row.Type:(suffix.StartsWith("[")?"array":"struct")};
                        nodes.Add(path,node);nodes[prefix].Children.Add(node);
                    }
                    prefix=path;
                }
            }
            return root;
        }
        void BuildProjects()
        {
            projects.Items.Clear();projectRoots.Clear();
            var roots=new List<string>();if(preferences.DebugProjects!=null)roots.AddRange(preferences.DebugProjects);
            if(!String.IsNullOrWhiteSpace(preferences.DebugSourceRoot))roots.Insert(0,preferences.DebugSourceRoot);
            else if(!String.IsNullOrWhiteSpace(preferences.DebugElf))
            {
                string directory=Path.GetDirectoryName(preferences.DebugElf);
                if(Path.GetFileName(directory).StartsWith("TriCore Debug",StringComparison.OrdinalIgnoreCase))directory=Path.GetDirectoryName(directory);
                roots.Insert(0,directory);
            }
            foreach(string path in roots.Where(Directory.Exists).Where(x=>!closedProjects.Contains(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var node=FolderNode(path);node.IsExpanded=true;projects.Items.Add(node);projectRoots[path]=node;
            }
        }
        TreeViewItem FolderNode(string path)
        {
            var node=new TreeViewItem{Header=Path.GetFileName(path.TrimEnd('\\','/')),Tag=path,Foreground=WpfUi.Ink};
            node.Items.Add(new TreeViewItem{Header="…"});
            node.Expanded+=(s,e)=>{if(e.OriginalSource!=node)return;LoadFolder(node,path);};
            node.MouseDoubleClick+=(s,e)=>{if(e.OriginalSource==node){node.IsExpanded=!node.IsExpanded;e.Handled=true;}};
            return node;
        }
        void LoadFolder(TreeViewItem node,string path)
        {
            if(node.Items.Count!=1||((TreeViewItem)node.Items[0]).Header.ToString()!="…")return;
            node.Items.Clear();try
            {
                foreach(string folder in Directory.GetDirectories(path).OrderBy(x=>x))
                {
                    var info=new DirectoryInfo(folder);if((info.Attributes&FileAttributes.ReparsePoint)!=0||
                        new[]{".git","node_modules","obj","bin"}.Contains(info.Name,StringComparer.OrdinalIgnoreCase))continue;
                    node.Items.Add(FolderNode(folder));
                }
                foreach(string file in Directory.GetFiles(path).Where(x=>new[]{".c",".h",".cpp",".hpp",".s"}.Contains(Path.GetExtension(x),StringComparer.OrdinalIgnoreCase)).OrderBy(x=>x))
                    node.Items.Add(new TreeViewItem{Header=Path.GetFileName(file),Tag=file,Foreground=WpfUi.Ink});
            }
            catch(Exception error){Log("Project: "+error.Message);}
        }
        void ImportProject()
        {
            using(var picker=new System.Windows.Forms.FolderBrowserDialog{Description="Select project folder"})
                if(picker.ShowDialog()==System.Windows.Forms.DialogResult.OK)
                {
                    if(preferences.DebugProjects==null)preferences.DebugProjects=new List<string>();
                    if(!preferences.DebugProjects.Contains(picker.SelectedPath,StringComparer.OrdinalIgnoreCase))preferences.DebugProjects.Add(picker.SelectedPath);
                    closedProjects.Remove(picker.SelectedPath);
                    preferences.DebugSourceRoot=picker.SelectedPath;save();RebuildSourceLookup();BuildProjects();
                }
        }
        void RemoveProject()
        {
            var item=projects.SelectedItem as TreeViewItem;while(item!=null&&item.Parent is TreeViewItem)item=(TreeViewItem)item.Parent;
            string path=item==null?(projectRoots.Count==1?projectRoots.Keys.FirstOrDefault():null):item.Tag as string;
            if(path==null||!projectRoots.ContainsKey(path)){Log("Select a project in PROJECT to close it.");return;}
            closedProjects.Add(path);
            if(preferences.DebugProjects!=null)preferences.DebugProjects.RemoveAll(x=>String.Equals(x,path,StringComparison.OrdinalIgnoreCase));
            if(String.Equals(preferences.DebugSourceRoot,path,StringComparison.OrdinalIgnoreCase))preferences.DebugSourceRoot="";
            save();BuildProjects();
        }
        async Task LoadElf(string path)
        {
            if(session.Connected){Report(new InvalidOperationException("Disconnect Debug before changing ELF."));return;}
            await Run(async()=>{
                var loaded=await Task.Run(()=>ElfSymbols.Load(path));var mapping=await Task.Run(()=>DebugSourceMap.Load(path,preferences.Objdump));
                var locations=await Task.Run(()=>ElfFlashLayout.Read(path));
                symbols=loaded;map=mapping;preferences.DebugElf=path;closedProjects.Clear();save();elfPath.Text=path;
                foreach(string opened in openFiles.Keys.ToArray())documents.Remove(opened);
                expressionRoots.Clear();expressions.Items.Clear();expressionSearch.Text="";expressionMatches.Items.Clear();expressionMatches.Visibility=Visibility.Collapsed;
                flashRanges.Clear();flashRanges.AddRange(locations);ShowElfLocations();
                RebuildSourceLookup();
                BuildProjects();Log("ELF loaded · "+symbols.Functions.Count+" functions · "+map.Lines.Count+" source locations");
                try{string actual;uint address=DebugSession.ResolveEntry(symbols,entry.Text,out actual);var location=map.At(address);
                    if(location!=null){string file=map.ResolveFile(location.File,preferences.DebugSourceRoot);if(file!=null){OpenFile(file);source.GoTo(location.Line);}}}
                catch(InvalidOperationException){Log("Entry main not found. Choose the board's entry function, e.g. core0_main.");}
            });
        }
        void ShowElfLocations()
        {
            elfLocations.Children.Clear();
            foreach(var bank in new[]{new{Name="PFlash0",Start=0xA0000000UL,End=0xA0200000UL},new{Name="DFlash0",Start=0xAF000000UL,End=0xAF020000UL}})
            {
                if(bank.Name=="DFlash0"&&!flashRanges.Any(x=>x.Bank==bank.Name))continue;
                var line=WpfUi.Text(bank.Name+"  0x"+bank.Start.ToString("X8")+"–0x"+(bank.End-1).ToString("X8"),11,false);
                line.Foreground=WpfUi.Blue;line.Margin=new Thickness(0,5,0,3);elfLocations.Children.Add(line);
            }
        }
        void RebuildSourceLookup()
        {
            actualToMap.Clear();if(map==null)return;
            foreach(string file in map.Lines.Select(x=>x.File).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string actual=map.ResolveFile(file,preferences.DebugSourceRoot);
                if(actual!=null&&!actualToMap.ContainsKey(actual))actualToMap.Add(actual,file);
            }
        }
        void ChooseEntry()
        {
            if(symbols==null)return;
            var window=new Window{Title="Select Entry",Owner=this,Width=520,Height=550,MinWidth=400,MinHeight=350,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=WpfUi.Window,Foreground=WpfUi.Ink};
            WpfUi.DarkTitlebar(window);
            var panel=new DockPanel{Margin=new Thickness(14)};window.Content=panel;
            var search=WpfUi.Input();search.Margin=new Thickness(0,0,0,10);DockPanel.SetDock(search,Dock.Top);panel.Children.Add(search);
            var list=new ListBox{Background=WpfUi.Editor,Foreground=WpfUi.Ink,BorderBrush=WpfUi.Line};panel.Children.Add(list);
            Action filter=()=>{list.Items.Clear();foreach(string name in symbols.Functions.Select(x=>x.Name).Distinct().Where(x=>x.IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0).Take(300))list.Items.Add(name);};
            search.TextChanged+=(s,e)=>filter();list.MouseDoubleClick+=(s,e)=>{if(list.SelectedItem==null)return;entry.Text=list.SelectedItem.ToString();window.Close();};
            filter();window.ShowDialog();
        }
        void OpenFile(string path)
        {
            if(!File.Exists(path))return;
            if(new FileInfo(path).Length>4*1024*1024){Log("File exceeds 4 MB viewer limit.");return;}
            WpfSourcePane pane;if(!openFiles.TryGetValue(path,out pane))
            {
                pane=new WpfSourcePane();pane.SetText(File.ReadAllLines(path));pane.PcLine=0;
                string mapped;actualToMap.TryGetValue(path,out mapped);mapKeys[path]=mapped;
                string captured=mapped;
                var lines=map==null||captured==null?new HashSet<int>():new HashSet<int>(map.Lines.Where(x=>x.File==captured).Select(x=>x.Line));
                pane.HasBreakpoint=line=>session.Breakpoints.Any(b=>b.File==captured&&b.Line==line);
                pane.IsExecutable=line=>lines.Contains(line);
                pane.BreakpointRequested+=async line=>{documents.Select(path);await ToggleBreakpoint(line);};
                openFiles.Add(path,pane);documents.Add(path,pane,true,Path.GetFileName(path));
            }
            documents.Select(path);
        }
        void RebuildExecutable()
        {
            executable.Clear();if(map==null||currentMapFile==null)return;
            foreach(var item in map.Lines.Where(x=>x.File==currentMapFile).GroupBy(x=>x.Line))
                {try{executable[item.Key]=map.BreakpointAt(currentMapFile,item.Key).Address;}catch(InvalidOperationException){}}
            source.Refresh();
        }
        async Task ToggleBreakpoint(int line)
        {
            if(map==null||currentMapFile==null)return;
            try{var location=map.BreakpointAt(currentMapFile,line);
                await Run(async()=>{UpdateState(await Task.Run(()=>session.ChangeBreakpoints(()=>session.Toggle(location))));UpdateBreakpoints();source.Refresh();});}
            catch(Exception error){Report(error);}
        }
        void BeginToggle(){var ignored=ToggleBreakpoint(source.CurrentLine);}
        void UpdateBreakpoints(){breakpoints.Items.Clear();foreach(var item in session.Breakpoints)breakpoints.Items.Add(item);}
        async Task Start()
        {
            await Run(async()=>{string actual;uint address=DebugSession.ResolveEntry(symbols,entry.Text,out actual);
                preferences.DebugEntry=entry.Text;save();UpdateState(await Task.Run(()=>session.Start(address,preferences.DasPort)));});
        }
        readonly CheckBox ignoreInterrupts=new CheckBox{
            Content="Ignore interrupts",Foreground=WpfUi.Ink,VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(8,0,0,0),ToolTip="Step Into / Over: run detected interrupts to their return address. ISR code still runs."};
        async Task Step(Func<bool,DebugSnapshot> action)
        {
            bool ignore=ignoreInterrupts.IsChecked==true;
            stepping=new CancellationTokenSource();
            try
            {
                await Run(async()=>{
                    Exception failure=null;
                    try{UpdateState(await Task.Run(()=>action(ignore)));}
                    catch(Exception error){failure=error;}
                    if(failure==null)return;
                    if(session.Connected&&!DebugSession.IsConnectionLoss(failure))
                        UpdateState(await Task.Run(()=>session.Snapshot()));
                    throw failure;
                });
            }
            finally{stepping.Dispose();stepping=null;}
        }
        async Task ReadMemory()
        {
            await Run(async()=>{
                uint start=Convert.ToUInt32(address.Text.Trim().Replace("0x",""),16);int count=Convert.ToInt32(length.Text.Trim().Replace("0x",""),16);
                if(count<1||count>4096)throw new ArgumentOutOfRangeException("length","Read 1..4096 bytes.");
                preferences.ReadAddress=start.ToString("X8");preferences.ReadLength=count.ToString("X");save();
                byte[] data;
                if(session.Connected)data=await Task.Run(()=>session.ReadMemory(start,count));
                else data=await Task.Run(()=>{using(var reader=new McdMemoryReader()){reader.Connect(preferences.DasPort);return reader.Read(start,count,null,CancellationToken.None);}});
                memoryOutput.Text=MemoryDump.Hex(start,data,4096);
            });
        }
        async Task WriteFlash()
        {
            var dialog=new WpfFlashWriteDialog(address.Text){Owner=this};if(dialog.ShowDialog()!=true)return;
            FlashWritePlan request=dialog.Request;
            await Run(async()=>{
                await Task.Run(()=>request.ValidateBackend(preferences.Flasher));
                await ReleaseDebugConnection();
                var runner=new FlasherRunner(preferences.Flasher,Log);
                var writer=new FlashWriteService(()=>StartupFlagService.Open(preferences.DasPort,Log),runner.RunAsync,Log);
                FlashWriteResult result=await writer.WriteAsync(request,preferences.DasPort,Paths.Logs);
                address.Text=request.Address.ToString("X8");length.Text=result.Readback.Length.ToString("X");
                memoryOutput.Text=MemoryDump.Hex(request.Address,result.Readback,4096);
                Log((result.Written?"Flash write and readback verified":"Flash already matched; no write")+" · backup: "+result.BackupDirectory);
            });
        }
        async Task WriteStartupFlag()
        {
            await Run(async()=>{
                var request=FlashWritePlan.Create(StartupFlagService.Address,StartupFlagService.Expected);
                await Task.Run(()=>request.ValidateBackend(preferences.Flasher));
                await ReleaseDebugConnection();
                var runner=new FlasherRunner(preferences.Flasher,Log);
                var writer=new StartupFlagService(()=>StartupFlagService.Open(preferences.DasPort,Log),runner.RunAsync,Log);
                var result=await writer.EnsureAsync(preferences.DasPort,Paths.Logs,DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                address.Text=StartupFlagService.Address.ToString("X8");length.Text="8";
                memoryOutput.Text=MemoryDump.Hex(StartupFlagService.Address,StartupFlagService.Expected,8);
                Log(result.Written?"Boot → App flag written and verified · backup: "+result.BackupDirectory:"Boot → App flag already valid; no write needed.");
            });
        }
        async Task ResetAndRun()
        {
            await Run(async()=>{
                await ReleaseDebugConnection();
                var restarter=new TargetRestartService(()=>StartupFlagService.Open(preferences.DasPort,Log),Log);
                var result=await restarter.RestartAsync();
                Log("CPU0 running"+(result.ProgramCounter.HasValue?" · PC 0x"+result.ProgramCounter.Value.ToString("X8"):""));
            });
        }
        async Task ReleaseDebugConnection()
        {
            if(!session.Connected)return;
            await Task.Run(()=>{session.Pause();session.Dispose();});
            UpdateState(new DebugSnapshot());
        }
        ElfVariable ExpressionVariable(string name)
        {
            if(symbols==null)return null;
            return symbols.Variables.Where(v=>name.Equals(v.Name,StringComparison.OrdinalIgnoreCase)||
                name.StartsWith(v.Name+".",StringComparison.OrdinalIgnoreCase)||name.StartsWith(v.Name+"[",StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(v=>v.Name.Length).FirstOrDefault();
        }
        string SymbolValue(string name,bool read,Dictionary<string,byte[]> cache)
        {
            ElfVariable variable=ExpressionVariable(name);if(variable==null||variable.Size<1||variable.Size>65536)return null;
            byte[] data;
            if(!cache.TryGetValue(variable.Name,out data))
            {
                data=read?session.ReadMemory(variable.Address,variable.Size):new byte[variable.Size];
                cache[variable.Name]=data;
            }
            var rows=ElfSymbols.Decode(variable,data,16384);
            var decoded=rows.FirstOrDefault(x=>x.Field.Equals(name,StringComparison.OrdinalIgnoreCase));
            if(decoded!=null)return decoded.Value;
            if(name.Equals(variable.Name,StringComparison.OrdinalIgnoreCase)||rows.Any(x=>IsDescendant(x.Field,name)))return "{…}";
            return null;
        }
        static bool SimpleExpression(string value)
        {
            return !String.IsNullOrWhiteSpace(value)&&(Char.IsLetter(value[0])||value[0]=='_')&&
                value.All(c=>Char.IsLetterOrDigit(c)||c=='_'||c=='.'||c=='['||c==']');
        }
        bool KnownExpression(string value)
        {
            if(SimpleExpression(value))return SymbolValue(value,false,new Dictionary<string,byte[]>())!=null;
            string ignored;
            return DebugExpression.TryEvaluate(value,name=>SymbolValue(name,false,new Dictionary<string,byte[]>())==null?null:"1",out ignored);
        }
        async Task AddExpression(string text,int index,TreeViewItem editor)
        {
            string name=text.Trim();if(name.Length==0||symbols==null){expressions.Items.Remove(editor);return;}
            try
            {
                if(expressionRoots.Any(x=>x.Name.Equals(name,StringComparison.OrdinalIgnoreCase))){expressions.Items.Remove(editor);return;}
                var item=BuildExpressionItem(name,false);
                if(item==null){expressions.Items.Remove(editor);Log("Expression not found in ELF: "+name);return;}
                expressionRoots.Insert(Math.Max(0,Math.Min(index,expressionRoots.Count)),item);RenderExpressions();
                if(session.Connected)await RefreshExpressions();
            }
            catch(Exception error){expressions.Items.Remove(editor);Log("Expression: "+error.Message);}
        }
        async Task RefreshExpressions()
        {
            if(expressionRoots.Count==0)return;
            if(!session.Connected){Log("Connect Debug to read expressions.");return;}
            refreshingExpressions=true;
            try{await Run(async()=>{
                for(int i=0;i<expressionRoots.Count;i++)
                {
                    var item=expressionRoots[i];
                    try
                    {
                        var updated=await Task.Run(()=>BuildExpressionItem(item.Name,true));
                        if(updated!=null)expressionRoots[i]=updated;
                    }
                    catch(Exception error){item.Value="";Log("Expression "+item.Name+": "+error.Message);}
                }
                RenderExpressions();
            });}
            finally{refreshingExpressions=false;}
        }
        async Task Poll()
        {
            if(polling||working||closing||closeRequested||!session.Connected)return;polling=true;
            bool refresh=false;Exception failure=null;
            try{var snapshot=await Task.Run(()=>session.Snapshot());if(snapshot.State!=last.State||snapshot.Pc!=last.Pc){refresh=snapshot.State==3;UpdateState(snapshot);}}
            catch(Exception error){failure=error;}
            finally{polling=false;}
            if(failure!=null)
            {
                poll.Stop();
                if(session.ConnectionLost)await HandleLostConnection(failure);
                else Report(failure);
            }
            if(refresh)await RefreshExpressions();
        }
        async Task HandleLostConnection(Exception error)
        {
            poll.Stop();recoveringConnection=true;
            UpdateState(new DebugSnapshot());state.Text="Disconnected · "+error.Message;state.Foreground=WpfUi.Red;
            Log("DAS disconnected: "+error.Message);UpdateButtons();
            try{await Task.Run(()=>session.Disconnect());}
            catch(Exception cleanup){Log("DAS cleanup: "+cleanup.Message);}
            finally{recoveringConnection=false;UpdateButtons();}
        }
        void UpdateState(DebugSnapshot snapshot)
        {
            last=snapshot;state.Foreground=WpfUi.Ink;state.Text=snapshot.State==3?"Paused · PC 0x"+snapshot.Pc.GetValueOrDefault().ToString("X8"):
                snapshot.State==1?"CPU0 running":"Disconnected";
            foreach(var pane in openFiles.Values)
            {
                pane.PcLine=0;
            }
            if(snapshot.State==3&&snapshot.Pc.HasValue&&map!=null)
            {
                var location=map.At(snapshot.Pc.Value);if(location!=null){string path=map.ResolveFile(location.File,preferences.DebugSourceRoot);
                    if(path!=null)
                    {
                        if(path!=currentActualFile)OpenFile(path);
                        WpfSourcePane stopped;
                        if(openFiles.TryGetValue(path,out stopped)&&location.Line>0&&location.Line<=stopped.LineCount)
                        {
                            stopped.PcLine=location.Line;
                            stopped.GoTo(location.Line);
                        }
                    }}
            }
            UpdateButtons();
        }
        void UpdateButtons()
        {
            if(connectButton==null)return;bool halted=session.Connected&&last.State==3;
            ignoreInterrupts.IsEnabled=!working&&!recoveringConnection&&!closeRequested;
            connectButton.Content=session.Connected?"Disconnect":"Connect";
            connectButton.Background=session.Connected?WpfUi.Brush("#a83434"):WpfUi.Brush("#1769aa");
            foreach(var button in controls)button.IsEnabled=!working&&!recoveringConnection&&!closeRequested;
            startButton.IsEnabled=!working&&!recoveringConnection&&!closeRequested&&symbols!=null;
            continueButton.IsEnabled=!working&&!recoveringConnection&&!closeRequested&&halted;pauseButton.IsEnabled=!working&&!recoveringConnection&&!closeRequested&&session.Connected;
            intoButton.IsEnabled=!working&&!recoveringConnection&&!closeRequested&&halted&&map!=null;overButton.IsEnabled=!working&&!recoveringConnection&&!closeRequested&&halted;returnButton.IsEnabled=!working&&!recoveringConnection&&!closeRequested&&halted;
            foreach(var button in new[]{startButton,continueButton,pauseButton,intoButton,overButton,returnButton})
            {
                button.Background=button.IsEnabled?WpfUi.Brush("#111315"):WpfUi.Brush("#3b3e42");
                button.Foreground=button.IsEnabled?WpfUi.Ink:WpfUi.Brush("#a3aab2");
                button.BorderBrush=button.IsEnabled?WpfUi.Brush("#4b5056"):WpfUi.Brush("#3b3e42");
            }
        }
        async Task Run(Func<Task> action)
        {
            if(working||recoveringConnection||closeRequested)return;working=true;UpdateButtons();bool refresh=false;Exception failure=null;
            try{while(polling)await Task.Delay(10);await action();}
            catch(Exception error){failure=error;}
            finally{working=false;UpdateButtons();refresh=!refreshingExpressions&&!closing&&!closeRequested&&session.Connected&&last.State==3&&expressionRoots.Count>0;}
            if(failure!=null)
            {
                if(!session.ConnectionLost&&DebugSession.IsConnectionLoss(failure))session.MarkConnectionLost();
                if(session.ConnectionLost)await HandleLostConnection(failure);
                else Report(failure);
            }
            if(refresh)await RefreshExpressions();
        }
        void Log(string message)
        {
            if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke((Action)(()=>Log(message)));return;}
            if(closing)return;console.AppendText(DateTime.Now.ToString("HH:mm:ss")+"  "+message+Environment.NewLine);
            if(console.Text.Length>200000)console.Text=console.Text.Substring(100000);
            console.ScrollToEnd();if(externalLog!=null)externalLog("[Debug] "+message);
        }
        void Report(Exception error){state.Text="Error · "+error.Message;state.Foreground=WpfUi.Red;Log(error.ToString());}
    }
}
