using System;
using System.Collections.Generic;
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
        public static Brush Brush(string hex){return (Brush)new BrushConverter().ConvertFromString(hex);}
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

    internal sealed class WpfTabs : Grid
    {
        public event Action<string> SelectedChanged;
        public event Action<string> PageClosed;
        readonly StackPanel headers=new StackPanel{Orientation=Orientation.Horizontal};
        readonly Grid body=new Grid();
        readonly Dictionary<string,Tuple<Button,UIElement>> pages=new Dictionary<string,Tuple<Button,UIElement>>(StringComparer.OrdinalIgnoreCase);
        string selected;
        public string Selected {get{return selected;}}
        public WpfTabs()
        {
            RowDefinitions.Add(new RowDefinition{Height=new GridLength(36)});RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            var strip=new Border{Background=WpfUi.Side,BorderBrush=WpfUi.Line,BorderThickness=new Thickness(0,0,0,1),Child=headers};
            Children.Add(strip);SetRow(body,1);Children.Add(body);
        }
        public void Add(string key,UIElement content,bool closeable=false,string header=null)
        {
            if(pages.ContainsKey(key)){Select(key);return;}
            var button=WpfUi.Button((header??key)+(closeable?"  ×":""));button.MinHeight=34;button.Margin=new Thickness(0,0,1,0);
            button.Padding=new Thickness(15,6,15,6);button.Background=WpfUi.Side;button.BorderThickness=new Thickness(0);
            button.Click+=(s,e)=>{if(closeable&&System.Windows.Input.Mouse.GetPosition(button).X>button.ActualWidth-21){Remove(key);return;}Select(key);};
            headers.Children.Add(button);pages.Add(key,Tuple.Create(button,content));body.Children.Add(content);content.Visibility=Visibility.Collapsed;
            if(selected==null)Select(key);
        }
        public void Select(string key)
        {
            Tuple<Button,UIElement> page;if(!pages.TryGetValue(key,out page))return;
            selected=key;
            foreach(var item in pages){item.Value.Item2.Visibility=item.Key==key?Visibility.Visible:Visibility.Collapsed;
                item.Value.Item1.Background=item.Key==key?WpfUi.Editor:WpfUi.Side;
                item.Value.Item1.Foreground=item.Key==key?WpfUi.Ink:WpfUi.Muted;}
            if(SelectedChanged!=null)SelectedChanged(key);
        }
        public void Remove(string key)
        {
            Tuple<Button,UIElement> page;if(!pages.TryGetValue(key,out page))return;
            headers.Children.Remove(page.Item1);body.Children.Remove(page.Item2);pages.Remove(key);
            if(PageClosed!=null)PageClosed(key);
            if(selected==key){selected=null;foreach(var item in pages){Select(item.Key);break;}}
        }
    }
}
