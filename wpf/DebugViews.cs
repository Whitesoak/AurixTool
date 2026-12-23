using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace AurixDesktop
{
    internal sealed partial class WpfDebugWindow
    {
        readonly CheckBox scrollConsole=new CheckBox{Content="Auto-scroll",Foreground=WpfUi.Muted,IsChecked=true,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,6,0)};
        readonly TextBox variableSearch=WpfUi.Input(),variableValue=OutputBox();
        readonly ListBox variables=DataList(),outline=DataList();
        readonly TextBlock variableStatus=WpfUi.Text("Import an ELF to browse variables",12,false);
        readonly TextBlock debugInfo=WpfUi.Text("",12,false);
        readonly Button readVariable=DebugIcons.Button("Refresh","Read selected variable while paused","Read");
        static TextBox OutputBox()
        {
            return new TextBox{IsReadOnly=true,Background=WpfUi.Editor,Foreground=WpfUi.Ink,FontFamily=new FontFamily("Consolas"),
                FontSize=13,Padding=new Thickness(8,5,8,5),BorderThickness=new Thickness(0),
                HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        }
        static ListBox DataList()
        {
            var list=new ListBox{Background=WpfUi.Editor,Foreground=WpfUi.Ink,BorderThickness=new Thickness(0),FontFamily=new FontFamily("Consolas"),FontSize=13};
            VirtualizingPanel.SetIsVirtualizing(list,true);
            VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
            list.Resources[SystemColors.HighlightBrushKey]=WpfUi.Brush("#174d7a");
            list.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=WpfUi.Brush("#334356");
            list.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=WpfUi.Ink;
            return list;
        }
        static Grid SearchBox(TextBox input,string label)
        {
            var panel=new Grid();
            var hint=WpfUi.Text(label,12,false);hint.IsHitTestVisible=false;hint.Foreground=WpfUi.Muted;
            hint.Margin=new Thickness(input.Margin.Left+8,0,0,0);hint.TextTrimming=TextTrimming.CharacterEllipsis;
            input.TextChanged+=(s,e)=>hint.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            panel.Children.Add(input);panel.Children.Add(hint);return panel;
        }
        static DockPanel View(out DockPanel bar)
        {
            var panel=new DockPanel{Background=WpfUi.Editor};
            bar=new DockPanel{Background=WpfUi.Side,Height=30,LastChildFill=false};
            DockPanel.SetDock(bar,Dock.Top);panel.Children.Add(bar);
            return panel;
        }
        UIElement Welcome()
        {
            var panel=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(16)};
            panel.Children.Add(DebugIcons.Icon("Debug",32));
            var title=WpfUi.Text("Start debugging",18,true);title.HorizontalAlignment=HorizontalAlignment.Center;title.Margin=new Thickness(0,8,0,12);panel.Children.Add(title);
            var import=DebugIcons.Button("Import","Import an ELF with symbols","Import ELF…");
            import.Click+=(s,e)=>importButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));panel.Children.Add(import);
            var folder=DebugIcons.Button("Project","Open a source project","Open Project…");folder.Click+=(s,e)=>ImportProject();panel.Children.Add(folder);
            var text=WpfUi.Text("Ctrl+F   Search     ·     F9   Breakpoint",12,false);
            text.TextWrapping=TextWrapping.Wrap;text.Foreground=WpfUi.Muted;text.Margin=new Thickness(0,14,0,0);panel.Children.Add(text);
            return new Border{Background=WpfUi.Editor,Child=panel};
        }
        void BuildViews()
        {
            dock.Register("Console",ConsoleView());
            dock.Register("Variables",VariableView());
            dock.Register("Registers",Inspector("Registers"));
            dock.Register("SFR",Inspector("SFR"));
            dock.Register("Disassembly",Inspector("Disassembly"));
            outline.MouseDoubleClick+=(s,e)=>OpenFunction();
            outline.KeyDown+=(s,e)=>{if(e.Key==Key.Enter)OpenFunction();};
            dock.Register("Outline",outline);
            debugInfo.Margin=new Thickness(10);debugInfo.TextWrapping=TextWrapping.Wrap;
            var debug=new StackPanel();debug.Children.Add(debugInfo);
            var show=DebugIcons.Button("PC","Show current instruction","Show PC");show.Click+=(s,e)=>ShowPC();debug.Children.Add(show);
            dock.Register("Debug",new ScrollViewer{Content=debug,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            UpdateInspectors();
        }
        UIElement ConsoleView()
        {
            DockPanel bar;var panel=View(out bar);
            var clear=DebugIcons.Button("Clear","Clear console");clear.Click+=(s,e)=>console.Clear();
            var copy=DebugIcons.Button("File","Copy selection or entire console");
            copy.Click+=(s,e)=>{
                try{if(console.Text.Length>0)Clipboard.SetText(console.SelectionLength>0?console.SelectedText:console.Text);}
                catch(System.Runtime.InteropServices.ExternalException){Log("Clipboard is busy.");}
            };
            bar.Children.Add(clear);bar.Children.Add(copy);bar.Children.Add(scrollConsole);
            scrollConsole.Checked+=(s,e)=>console.ScrollToEnd();
            console.IsReadOnly=true;console.TextWrapping=TextWrapping.NoWrap;console.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            console.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
            console.Background=WpfUi.Editor;console.Foreground=WpfUi.Ink;console.BorderThickness=new Thickness(0);
            console.FontFamily=new FontFamily("Consolas");console.FontSize=12;console.Padding=new Thickness(8,4,8,4);
            panel.Children.Add(console);return panel;
        }
        UIElement BreakpointView()
        {
            DockPanel bar;var panel=View(out bar);
            var go=DebugIcons.Button("PC","Show breakpoint in source","Go to");
            var remove=DebugIcons.Button("Remove","Remove selected breakpoint","Remove");
            var clear=DebugIcons.Button("Clear","Remove all breakpoints");
            go.Click+=(s,e)=>OpenBreakpoint();
            remove.Click+=async(s,e)=>await RemoveBreakpoints(false);
            clear.Click+=async(s,e)=>await RemoveBreakpoints(true);
            bar.Children.Add(go);bar.Children.Add(remove);bar.Children.Add(clear);
            breakpoints.MouseDoubleClick+=(s,e)=>OpenBreakpoint();
            breakpoints.KeyDown+=async(s,e)=>{if(e.Key==Key.Enter)OpenBreakpoint();else if(e.Key==Key.Delete)await RemoveBreakpoints(false);};
            breakpoints.BorderThickness=new Thickness(0);breakpoints.Foreground=WpfUi.Ink;breakpoints.Background=WpfUi.Editor;
            panel.Children.Add(breakpoints);return panel;
        }
        void OpenBreakpoint()
        {
            var bp=breakpoints.SelectedItem as DebugBreakpoint;
            if(bp!=null)Navigate(ActualFile(bp.File),bp.Line);
        }
        async Task RemoveBreakpoints(bool all)
        {
            var selected=breakpoints.SelectedItem as DebugBreakpoint;
            if((!all&&selected==null)||breakpoints.Items.Count==0)return;
            await Run(async()=>{
                try
                {
                    var snapshot=await Task.Run(()=>session.ChangeBreakpoints(()=>{
                        if(all)foreach(var item in session.Breakpoints.ToArray())session.Remove(item);
                        else session.Remove(selected);
                    }));
                    UpdateState(snapshot);
                }
                finally{UpdateBreakpoints();}
            });
        }
        sealed class VariableRow
        {
            public ElfVariable Variable;
            public string Name {get{return Variable.Name;}}
            public string Address {get{return "0x"+Variable.Address.ToString("X8");}}
            public string Size {get{return Variable.Size+" B";}}
            public string Type {get{return Variable.TypeName;}}
        }
        ElfVariable SelectedVariable
        {
            get{var row=variables.SelectedItem as VariableRow;return row==null?null:row.Variable;}
        }
        void VariableColumns(DockPanel panel)
        {
            var header=new StackPanel{Orientation=Orientation.Horizontal,Background=WpfUi.Brush("#263e54"),Height=24};
            var row=new FrameworkElementFactory(typeof(StackPanel));
            row.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
            string[] fields={"Name","Address","Size","Type"};int[] widths={174,90,58,130};
            for(int i=0;i<fields.Length;i++)
            {
                var title=WpfUi.Text(fields[i],11,true);title.Width=widths[i];title.Foreground=WpfUi.Brush("#b7d8f4");
                title.Padding=new Thickness(4,0,0,0);header.Children.Add(title);
                var cell=new FrameworkElementFactory(typeof(TextBlock));
                cell.SetValue(WidthProperty,(double)widths[i]);cell.SetValue(FontSizeProperty,12.0);
                cell.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);
                cell.SetBinding(TextBlock.TextProperty,new Binding(fields[i]));
                cell.SetBinding(ToolTipProperty,new Binding(fields[i]));row.AppendChild(cell);
            }
            variables.ItemTemplate=new DataTemplate{VisualTree=row};
            variables.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>{
                if(e.HorizontalChange!=0)header.RenderTransform=new TranslateTransform(-e.HorizontalOffset,0);
            }));
            DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        }
        UIElement VariableView()
        {
            DockPanel bar;var panel=View(out bar);bar.LastChildFill=true;
            var watch=DebugIcons.Button("Add","Add selected variable to Expressions","Watch");
            watch.Click+=async(s,e)=>await WatchVariable();bar.Children.Add(watch);
            readVariable.Click+=async(s,e)=>await ReadVariable();bar.Children.Add(readVariable);
            variableSearch.Padding=new Thickness(6,2,6,2);variableSearch.Margin=new Thickness(4,1,4,1);
            variableSearch.TextChanged+=(s,e)=>FilterVariables();bar.Children.Add(SearchBox(variableSearch,"Filter ELF variables"));
            variableStatus.Margin=new Thickness(6,4,6,4);variableStatus.Foreground=WpfUi.Muted;
            variableStatus.TextTrimming=TextTrimming.CharacterEllipsis;
            DockPanel.SetDock(variableStatus,Dock.Top);panel.Children.Add(variableStatus);
            VariableColumns(panel);
            variables.MouseDoubleClick+=async(s,e)=>await WatchVariable();
            variables.KeyDown+=async(s,e)=>{if(e.Key==Key.Enter)await WatchVariable();};
            variables.SelectionChanged+=(s,e)=>ResetVariable();
            var grid=new Grid();grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(2,GridUnitType.Star)});
            grid.RowDefinitions.Add(new RowDefinition());grid.Children.Add(variables);Grid.SetRow(variableValue,1);
            variableValue.BorderThickness=new Thickness(0,1,0,0);variableValue.BorderBrush=WpfUi.Line;
            grid.Children.Add(variableValue);panel.Children.Add(grid);return panel;
        }
        void FilterVariables()
        {
            if(symbols==null)return;
            string text=variableSearch.Text.Trim();
            var matches=text.Length==0?symbols.Variables:symbols.Variables.Where(v=>v.Name.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0).ToList();
            variables.ItemsSource=matches.Select(v=>new VariableRow{Variable=v}).ToList();
            variableStatus.Text=matches.Count+" ELF variables";
            ResetVariable();
        }
        void ResetVariable()
        {
            var selected=SelectedVariable;
            readVariable.IsEnabled=last.State==3&&selected!=null&&selected.Size<=65536;
            variableValue.Text=selected==null?"Select a variable. Double-click to watch it.":selected.Size>65536?"Exceeds 64 KiB preview limit.":
                last.State!=3?"Pause CPU0 to read values.":"Click Read to inspect "+selected.Name+".";
        }
        async Task WatchVariable()
        {
            var variable=SelectedVariable;if(variable==null)return;
            if(variable.Size>65536){Log("Watch limit is 64 KiB.");return;}
            if(symbols.Variables.Any(x=>x.Name==variable.Name&&x.Address!=variable.Address))
            {Log("Ambiguous ELF name. Use Read to inspect the selected address.");return;}
            await AddExpression(variable.Name,expressionRoots.Count,new TreeViewItem());dock.Show("Expressions");
        }
        async Task ReadVariable()
        {
            var variable=SelectedVariable;
            if(variable==null||last.State!=3||variable.Size>65536)return;
            await Run(async()=>{
                string value=await Task.Run(()=>{
                    var rows=ElfSymbols.Decode(variable,session.ReadMemory(variable.Address,variable.Size));
                    return String.Join(Environment.NewLine,rows.Select(row=>row.Field+" = "+row.Value));
                });
                if(SelectedVariable==variable)variableValue.Text=value;
            },false);
        }
        sealed class FunctionLink
        {
            public string Name;
            public SourceLocation Location;
            public override string ToString(){return Name+"()    ·    "+Location.Line;}
        }
        static Dictionary<string,List<FunctionLink>> IndexFunctions(ElfSymbols loaded,DebugSourceMap mapping)
        {
            var entries=new List<FunctionLink>();
            foreach(var function in loaded.Functions)
            {
                var location=mapping.At(function.Address);
                if(location!=null)entries.Add(new FunctionLink{Name=function.Name,Location=location});
            }
            return entries.GroupBy(x=>x.Location.File,StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g=>g.Key,g=>g.OrderBy(f=>f.Location.Line).ToList(),StringComparer.OrdinalIgnoreCase);
        }
        void UpdateOutline()
        {
            List<FunctionLink> functions;
            if(currentMapFile!=null&&functionsByFile!=null&&functionsByFile.TryGetValue(currentMapFile,out functions))
                outline.ItemsSource=functions;
            else outline.ItemsSource=new[]{"No mapped functions in this file."};
            fileStatus.Text=currentActualFile??"Drag view tabs to dock · Double-click to maximize";
        }
        void OpenFunction()
        {
            var link=outline.SelectedItem as FunctionLink;
            if(link!=null)Navigate(ActualFile(link.Location.File),link.Location.Line);
        }
    }
}
