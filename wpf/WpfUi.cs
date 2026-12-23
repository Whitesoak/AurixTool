using System;
using System.Windows.Media.Animation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace AurixDesktop
{
    internal static class WpfUi
    {
        [DllImport("dwmapi.dll",PreserveSig=true)]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        public static void DarkTitlebar(Window window)
        {
            window.SourceInitialized+=(s,e)=>{int enabled=1;IntPtr handle=new WindowInteropHelper(window).Handle;
                try{if(DwmSetWindowAttribute(handle,20,ref enabled,4)!=0)DwmSetWindowAttribute(handle,19,ref enabled,4);}
                catch(DllNotFoundException){}catch(EntryPointNotFoundException){}};
        }
        public static readonly Brush Window=Brush("#181818"),Side=Brush("#202020"),Editor=Brush("#1f1f1f"),Line=Brush("#323438");
        public static readonly Brush Ink=Brush("#d7dce4"),Muted=Brush("#8d969f"),Blue=Brush("#4d9fe6"),Red=Brush("#ef7777");
        public static Brush Brush(string hex)
        {
            var brush=(Brush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();return brush;
        }
        public static void Reveal(UIElement element)
        {
            if(!element.IsVisible||!SystemParameters.ClientAreaAnimation)return;
            element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0.78,1,TimeSpan.FromMilliseconds(115)){FillBehavior=FillBehavior.Stop});
        }
        public static TextBlock Text(string value,int size,bool bold)
        {
            return new TextBlock{Text=value,Foreground=Ink,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
        }
        public static Button Button(string label,bool primary=false)
        {
            var button=new Button{Content=label,Foreground=primary?Brushes.White:Ink,Background=primary?Brush("#1769aa"):Brush("#2b2d30"),
                BorderBrush=primary?Brush("#1769aa"):Line,BorderThickness=new Thickness(1),Padding=new Thickness(15,7,15,7),
                FontSize=13,FontWeight=FontWeights.SemiBold,Cursor=System.Windows.Input.Cursors.Hand,Margin=new Thickness(0,0,7,0),MinHeight=32};
            var border=new FrameworkElementFactory(typeof(Border));border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(System.Windows.Controls.Button.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(System.Windows.Controls.Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(System.Windows.Controls.Button.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty,new CornerRadius(6));
            var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty,VerticalAlignment.Center);content.SetValue(ContentPresenter.MarginProperty,new TemplateBindingExtension(System.Windows.Controls.Button.PaddingProperty));
            border.AppendChild(content);button.Template=new ControlTemplate(typeof(System.Windows.Controls.Button)){VisualTree=border};return button;
        }
        public static TextBox Input(string value="")
        {
            return new TextBox{Text=value,Background=Editor,Foreground=Ink,BorderBrush=Line,BorderThickness=new Thickness(1),
                Padding=new Thickness(9,6,9,6),FontFamily=new FontFamily("Segoe UI"),FontSize=13,VerticalContentAlignment=VerticalAlignment.Center};
        }
        public static Border Card(UIElement content,int radius=7)
        {
            return new Border{Child=content,Background=Side,CornerRadius=new CornerRadius(radius),BorderBrush=Line,BorderThickness=new Thickness(1),ClipToBounds=true};
        }
    }
}
