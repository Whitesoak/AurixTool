using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace AurixDesktop
{
    internal sealed partial class WpfDebugWindow
    {
        readonly Stack<Tuple<string,int>> back=new Stack<Tuple<string,int>>(),forward=new Stack<Tuple<string,int>>();
        Button backButton,forwardButton,pcButton;
        bool navigating;
        readonly TextBlock fileStatus=WpfUi.Text("",12,false);
        void BuildToolbar(Grid root)
        {
            var top=new Grid{Margin=new Thickness(0,0,0,4)};
            top.RowDefinitions.Add(new RowDefinition{Height=new GridLength(26)});
            top.RowDefinitions.Add(new RowDefinition{Height=new GridLength(36)});
            top.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            root.Children.Add(top);
            var menuBar=new StackPanel{Orientation=Orientation.Horizontal};
            MenuButton(menuBar,"File",Tuple.Create("Import ELF…",(Action)(()=>importButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)))),
                Tuple.Create("Open Project…",(Action)ImportProject),Tuple.Create("Close Project",(Action)RemoveProject));
            MenuButton(menuBar,"View",Tuple.Create("Search                         Ctrl+F",(Action)(()=>OpenSearch(false))),
                Tuple.Create("Search in Projects   Ctrl+Shift+F",(Action)(()=>OpenSearch(true))),
                Tuple.Create("Reset Layout",(Action)(()=>dock.Restore(null))));
            MenuButton(menuBar,"Window",new[]{"Project","Debug","Registers","SFR","Variables","Breakpoints","Expressions","Disassembly","Outline","Console","Flash / RAM"}
                .Select(name=>Tuple.Create(name,(Action)(()=>dock.Show(name)))).ToArray());
            top.Children.Add(menuBar);

            var line=new DockPanel{Background=WpfUi.Side};Grid.SetRow(line,1);top.Children.Add(line);
            var bar=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,0,0)};
            line.Children.Add(bar);
            connectButton=Tool(bar,"Connect","Connect to CPU0",async()=>{
                if(session.Connected)await Run(async()=>{await Task.Run(()=>session.Disconnect());UpdateState(new DebugSnapshot());});
                else await Run(async()=>UpdateState(await Task.Run(()=>session.Connect(preferences.DasPort))));
            },"Connect");
            Separator(bar);
            startButton=Tool(bar,"Start","Start · Reset and run to Entry",Start,"Start");
            continueButton=Tool(bar,"Continue","Continue · F5",async()=>await Run(async()=>UpdateState(await Task.Run(()=>session.Continue()))));
            pauseButton=Tool(bar,"Pause","Pause CPU0 / cancel step",async()=>{
                if(stepping!=null){stepping.Cancel();return;}
                await Run(async()=>UpdateState(await Task.Run(()=>session.Pause())));
            });
            Separator(bar);
            intoButton=Tool(bar,"Step Into","Step Into · F11",()=>Step(ignore=>session.Step(true,map,stepping.Token,ignore)));
            overButton=Tool(bar,"Step Over","Step Over · F10",()=>Step(ignore=>session.StepOver(map,stepping.Token,ignore)));
            returnButton=Tool(bar,"Step Return","Step Return · Shift+F11",()=>Step(ignore=>session.StepReturn(stepping.Token)));
            instructionButton=Tool(bar,"Instruction","Step one instruction",()=>Step(ignore=>session.Step(false,map,stepping.Token)));
            bar.Children.Add(ignoreInterrupts);
            Separator(bar);
            backButton=DebugIcons.Button("Back","Back · Alt+Left");
            forwardButton=DebugIcons.Button("Forward","Forward · Alt+Right");
            pcButton=DebugIcons.Button("PC","Show current instruction in source");
            backButton.Click+=(s,e)=>History(back,forward);
            forwardButton.Click+=(s,e)=>History(forward,back);
            pcButton.Click+=(s,e)=>ShowPC();
            bar.Children.Add(backButton);bar.Children.Add(forwardButton);bar.Children.Add(pcButton);
            var find=DebugIcons.Button("Find","Search source · Ctrl+F");find.Click+=(s,e)=>OpenSearch(false);bar.Children.Add(find);
            state.Foreground=WpfUi.Muted;state.FontSize=12;state.TextTrimming=TextTrimming.CharacterEllipsis;
            state.TextAlignment=TextAlignment.Right;state.Margin=new Thickness(8,0,10,0);line.Children.Add(state);

            var pick=new DockPanel{Height=26,VerticalAlignment=VerticalAlignment.Center};
            Grid.SetRow(pick,0);top.Children.Add(pick);
            pick.HorizontalAlignment=HorizontalAlignment.Stretch;pick.Margin=new Thickness(165,0,0,0);
            pick.Children.Add(WpfUi.Text("ELF",11,true));
            importButton=DebugIcons.Button("Import","Import ELF","Import",14);
            importButton.Click+=async(s,e)=>{
                if(!importButton.IsEnabled)return;
                var dialog=new OpenFileDialog{Filter="ELF (*.elf)|*.elf",CheckFileExists=true};
                if(dialog.ShowDialog(this)==true)await LoadElf(dialog.FileName);
            };
            var entryBar=new StackPanel{Orientation=Orientation.Horizontal};
            entryBar.Children.Add(importButton);Separator(entryBar);
            entryBar.Children.Add(WpfUi.Text("Entry",11,true));
            entry.Text=String.IsNullOrWhiteSpace(preferences.DebugEntry)?"main":preferences.DebugEntry;
            entry.Width=120;entry.FontSize=12;entry.Padding=new Thickness(5,0,5,0);entry.Margin=new Thickness(6,1,2,1);
            entryBar.Children.Add(entry);
            var choose=DebugIcons.Button("More","Pick entry function",null,13);choose.Click+=(s,e)=>ChooseEntry();entryBar.Children.Add(choose);
            DockPanel.SetDock(entryBar,Dock.Right);pick.Children.Add(entryBar);
            elfPath.IsReadOnly=true;elfPath.FontSize=12;elfPath.Padding=new Thickness(6,0,6,0);
            elfPath.Margin=new Thickness(6,1,2,1);elfPath.Foreground=WpfUi.Muted;pick.Children.Add(elfPath);

            Grid.SetRow(loadPanel,2);top.Children.Add(loadPanel);BuildLoadPanel();
            var status=new DockPanel{Margin=new Thickness(6,0,6,0)};
            var reset=DebugIcons.Button("Restore","Restore default debug layout","Reset Layout",13);
            reset.Click+=(s,e)=>dock.Restore(null);DockPanel.SetDock(reset,Dock.Right);status.Children.Add(reset);
            fileStatus.Foreground=WpfUi.Muted;fileStatus.TextTrimming=TextTrimming.CharacterEllipsis;
            fileStatus.Text="Drag view tabs to dock · Double-click to maximize";status.Children.Add(fileStatus);
            Grid.SetRow(status,2);root.Children.Add(status);
            UpdateButtons();UpdateHistory();
        }
        static void Separator(Panel bar)
        {
            bar.Children.Add(new Border{Width=1,Height=18,Background=WpfUi.Brush("#444B51"),Margin=new Thickness(7,0,7,0)});
        }
        Button Tool(Panel bar,string icon,string hint,Func<Task> action,string label=null)
        {
            var button=DebugIcons.Button(icon,hint,label);
            button.Margin=new Thickness(1,0,1,0);
            button.Click+=async(s,e)=>{if(!button.IsEnabled)return;try{await action();}catch(Exception error){Report(error);}};
            bar.Children.Add(button);return button;
        }
        void DebugKeyDown(object sender,KeyEventArgs e)
        {
            Key key=e.Key==Key.System?e.SystemKey:e.Key;
            if(Keyboard.Modifiers==ModifierKeys.Alt&&(key==Key.Left||key==Key.Right))
            {
                if(key==Key.Left)History(back,forward);else History(forward,back);
                e.Handled=true;return;
            }
            if(key==Key.F9){e.Handled=true;BeginToggle();return;}
            Button action=key==Key.F5?continueButton:key==Key.F10?overButton:
                key==Key.F11?(Keyboard.Modifiers==ModifierKeys.Shift?returnButton:intoButton):null;
            if(action!=null&&action.IsEnabled){e.Handled=true;action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        }
        void UpdateButtons()
        {
            bool ready=!working&&!recoveringConnection&&!closeRequested;
            bool halted=session.Connected&&last.State==3;
            ignoreInterrupts.IsEnabled=ready;
            string label=session.Connected?"Disconnect":"Connect";
            if((string)connectButton.Tag!=label)
            {
                connectButton.Tag=label;connectButton.Content=DebugIcons.Caption(label,label,16);
                connectButton.ToolTip=label+" CPU0";System.Windows.Automation.AutomationProperties.SetName(connectButton,label);
            }
            connectButton.IsEnabled=ready;
            importButton.IsEnabled=ready&&!session.Connected;
            startButton.IsEnabled=ready&&symbols!=null;
            pauseButton.IsEnabled=!closeRequested&&((ready&&session.Connected&&!halted)||stepping!=null);
            continueButton.IsEnabled=instructionButton.IsEnabled=overButton.IsEnabled=returnButton.IsEnabled=ready&&halted;
            intoButton.IsEnabled=ready&&halted&&map!=null;
            pcButton.IsEnabled=halted&&last.Pc.HasValue&&map!=null;
        }
        void UpdateHistory(){backButton.IsEnabled=back.Count>0;forwardButton.IsEnabled=forward.Count>0;}
        void RememberPosition()
        {
            if(currentActualFile==null)return;
            back.Push(Tuple.Create(currentActualFile,Math.Max(1,source.CurrentLine)));
            forward.Clear();UpdateHistory();
        }
        void History(Stack<Tuple<string,int>> from,Stack<Tuple<string,int>> to)
        {
            while(from.Count>0)
            {
                var place=from.Pop();if(!File.Exists(place.Item1))continue;
                if(currentActualFile!=null)to.Push(Tuple.Create(currentActualFile,Math.Max(1,source.CurrentLine)));
                Navigate(place.Item1,place.Item2,0,0,false);break;
            }
            UpdateHistory();
        }
        void Navigate(string path,int line,int column=1,int length=0,bool remember=true)
        {
            if(path==null||!File.Exists(path)){Log("Source file unavailable. Check the project root.");return;}
            if(remember)RememberPosition();
            navigating=true;
            try{OpenFile(path);if(currentActualFile==path)source.GoTo(line,column,length);}
            finally{navigating=false;}
        }
        void ShowPC()
        {
            if(map==null||!last.Pc.HasValue)return;
            var location=map.At(last.Pc.Value);
            if(location==null){dock.Show("Disassembly");return;}
            Navigate(ActualFile(location.File),location.Line);
        }
    }
}
