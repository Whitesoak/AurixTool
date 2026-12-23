using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AurixDesktop
{
    internal static class DebugIcons
    {
        const string Blue="#76BDFF", Green="#70D99A", Orange="#FFC267", Purple="#CCA1FF", Red="#FD8484", Ink="#C3CCD8";
        static void Draw(Canvas c,string path,string color,bool fill=false)
        {
            var brush=WpfUi.Brush(color);
            c.Children.Add(new Path{Data=Geometry.Parse(path),Stroke=brush,StrokeThickness=fill?1:1.65,
                StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                Fill=fill?brush:null});
        }
        public static UIElement Icon(string name,double size=17)
        {
            var c=new Canvas{Width=20,Height=20};
            switch(name)
            {
                case "Start": Draw(c,"M4 3 L15 10 4 17 Z",Green,true);Draw(c,"M17 4 V16",Green);break;
                case "Continue": Draw(c,"M3 4 V16 M6 4 V16",Green);Draw(c,"M10 4 L18 10 10 16 Z",Green,true);break;
                case "Pause": Draw(c,"M5 4 H8 V16 H5 Z M12 4 H15 V16 H12 Z",Orange,true);break;
                case "Disconnect": Draw(c,"M4 4 H16 V16 H4 Z",Red,true);break;
                case "Connect": Draw(c,"M7 2 V6 M13 2 V6 M4 6 H16 V8 Q16 14 10 14 Q4 14 4 8 Z M10 14 V18",Green);break;
                case "Step Into": Draw(c,"M10 2 V13 M5 8 L10 13 15 8",Blue);Draw(c,"M6 17 H14",Orange);break;
                case "Step Over": Draw(c,"M2 12 C2 2 17 2 17 12 M13 9 L17 13 19 8",Blue);Draw(c,"M7 15 H12",Orange);break;
                case "Step Return": Draw(c,"M5 16 V8 Q5 5 9 5 H17 M13 1 L17 5 13 9",Blue);Draw(c,"M10 16 H16",Orange);break;
                case "Instruction": Draw(c,"M2 4 H12 M2 10 H7 M2 16 H12",Ink);Draw(c,"M11 7 L17 10 11 13 Z",Green,true);break;
                case "Back": Draw(c,"M17 10 H3 L9 4 M3 10 L9 16",Orange);break;
                case "Forward": Draw(c,"M3 10 H17 L11 4 M17 10 L11 16",Orange);break;
                case "PC": Draw(c,"M2 10 H6 M14 10 H18 M10 2 V6 M10 14 V18 M10 4 A6 6 0 1 0 10.1 4 Z",Blue);break;
                case "Import": case "Project": Draw(c,"M2 6 V4 H8 L10 6 H18 V16 H2 Z M2 8 H18",Orange);break;
                case "Registers": Draw(c,"M4 4 H16 V16 H4 Z M7 1 V4 M13 1 V4 M7 16 V19 M13 16 V19 M1 7 H4 M1 13 H4 M16 7 H19 M16 13 H19",Blue);Draw(c,"M8 8 H12 V12 H8 Z",Blue,true);break;
                case "Variables": Draw(c,"M4 3 H16 V8 H4 Z M4 12 H16 V17 H4 Z",Purple);Draw(c,"M7 5.5 H8 M7 14.5 H8",Ink);break;
                case "SFR": Draw(c,"M2 5 H18 M2 10 H18 M2 15 H18 M6 3 V7 M13 8 V12 M8 13 V17",Orange);break;
                case "Breakpoints": Draw(c,"M10 3 A7 7 0 1 0 10.01 3 Z",Red,true);Draw(c,"M6 10 H14","#522934");break;
                case "Expressions": Draw(c,"M6 3 Q0 10 6 17 M14 3 Q20 10 14 17 M7 7 L13 13 M7 13 L13 7",Blue);break;
                case "Console": Draw(c,"M2 3 H18 V15 H2 Z M7 18 H13",Blue);Draw(c,"M5 6 L8 9 5 12 M10 12 H14",Green);break;
                case "Flash / RAM": Draw(c,"M1 5 H19 V15 H1 Z M5 9 V11 M10 9 V11 M15 9 V11 M5 15 V17 M10 15 V17 M15 15 V17",Green);break;
                case "Disassembly": Draw(c,"M2 5 L6 9 2 13 M10 4 H18 M10 9 H17 M10 14 H15",Green);break;
                case "Outline": Draw(c,"M4 3 V15 H8 M4 8 H8 M10 3 H16 M11 8 H18 M11 15 H18",Purple);break;
                case "Debug": Draw(c,"M6 6 H14 V12 Q14 17 10 17 Q6 17 6 12 Z M8 6 V3 H12 V6 M2 7 L6 9 M14 9 L18 7 M2 14 L6 12 M14 12 L18 14 M10 10 V16",Green);break;
                case "Refresh": Draw(c,"M16 7 A7 7 0 1 0 16 14 M16 2 V7 H11",Blue);break;
                case "Add": Draw(c,"M10 3 V17 M3 10 H17",Green);break;
                case "Remove": Draw(c,"M5 5 L15 15 M15 5 L5 15",Red);break;
                case "Clear": Draw(c,"M3 5 H17 M7 5 V2 H13 V5 M5 5 L6 17 H14 L15 5 M9 8 V14 M11 8 V14",Ink);break;
                case "Expand": Draw(c,"M3 8 V3 H8 M12 3 H17 V8 M3 12 V17 H8 M12 17 H17 V12",Ink);break;
                case "Restore": Draw(c,"M3 7 H13 V17 H3 Z M7 7 V3 H17 V13 H13",Ink);break;
                case "More": Draw(c,"M4 7 L10 13 16 7",Ink);break;
                case "Find": Draw(c,"M8 2 A6 6 0 1 0 8.01 2 Z M13 13 L18 18",Ink);break;
                default: Draw(c,"M4 2 H12 L16 6 V18 H4 Z M12 2 V6 H16 M7 10 H13 M7 14 H11",Blue);break;
            }
            return new Viewbox{Width=size,Height=size,Child=c};
        }
        public static StackPanel Caption(string icon,string label,double size=15)
        {
            var panel=new StackPanel{Orientation=Orientation.Horizontal};
            panel.Children.Add(Icon(icon,size));
            if(!String.IsNullOrEmpty(label))panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(5,0,0,0),VerticalAlignment=VerticalAlignment.Center});
            return panel;
        }
        public static Button Button(string icon,string hint,string label=null,double size=17)
        {
            var button=WpfUi.Button("");
            button.Content=Caption(icon,label,size);button.ToolTip=hint;
            System.Windows.Automation.AutomationProperties.SetName(button,hint);
            ToolTipService.SetShowOnDisabled(button,true);
            button.MinWidth=26;button.MinHeight=26;button.Padding=new Thickness(5,2,5,2);
            button.FontSize=12;button.Margin=new Thickness(0);button.Background=Brushes.Transparent;button.BorderThickness=new Thickness(0);
            button.IsEnabledChanged+=(s,e)=>button.Opacity=button.IsEnabled?1:0.4;
            button.MouseEnter+=(s,e)=>button.Background=WpfUi.Brush("#394654");
            button.MouseLeave+=(s,e)=>button.Background=Brushes.Transparent;
            return button;
        }
    }
}
