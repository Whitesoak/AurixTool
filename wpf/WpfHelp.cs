using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AurixDesktop
{
    internal sealed class WpfHelp : Window
    {
        readonly StackPanel article=new StackPanel{Margin=new Thickness(22,14,22,24)};
        readonly Button english=WpfUi.Button("English"),chinese=WpfUi.Button("中文");
        readonly string document;

        public WpfHelp()
        {
            Title="Aurix Workbench Help";Width=700;Height=520;MinWidth=520;MinHeight=380;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            WpfUi.DarkTitlebar(this);Background=WpfUi.Window;Foreground=WpfUi.Ink;
            FontFamily=new FontFamily("Segoe UI");
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WORKBENCH.md");
            document=File.Exists(path)?File.ReadAllText(path):"# Aurix Workbench\n\nHelp file missing: "+path;
            var layout=new Grid();layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(56)});
            layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});Content=layout;
            var bar=new StackPanel{Orientation=Orientation.Horizontal,Background=WpfUi.Side,Margin=new Thickness(0),VerticalAlignment=VerticalAlignment.Stretch};
            english.Name="EnglishHelp";chinese.Name="ChineseHelp";
            english.Margin=new Thickness(18,11,6,11);chinese.Margin=new Thickness(0,11,0,11);
            english.Click+=(s,e)=>ShowLanguage("en");chinese.Click+=(s,e)=>ShowLanguage("zh");
            bar.Children.Add(english);bar.Children.Add(chinese);layout.Children.Add(bar);
            var scroll=new ScrollViewer{Content=article,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Background=WpfUi.Window};
            Grid.SetRow(scroll,1);layout.Children.Add(scroll);
            ShowLanguage(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="zh"?"zh":"en");
        }

        void ShowLanguage(string language)
        {
            english.Background=language=="en"?WpfUi.Brush("#1769aa"):WpfUi.Brush("#2b2d30");
            chinese.Background=language=="zh"?WpfUi.Brush("#1769aa"):WpfUi.Brush("#2b2d30");
            string marker="<!-- lang:"+language+" -->";
            int start=document.IndexOf(marker,StringComparison.Ordinal);
            string content=start<0?document:document.Substring(start+marker.Length);
            int next=content.IndexOf("<!-- lang:",StringComparison.Ordinal);
            if(next>=0)content=content.Substring(0,next);
            article.Children.Clear();
            foreach(string raw in content.Replace("\r\n","\n").Split('\n'))
            {
                string line=raw.Trim();if(line.Length==0||line.StartsWith("<!--"))continue;
                bool title=line.StartsWith("# "),heading=line.StartsWith("## "),bullet=line.StartsWith("- ");
                string text=title?line.Substring(2):heading?line.Substring(3):bullet?"•  "+line.Substring(2):line;
                text=text.Replace("**","").Replace("`","");
                var paragraph=WpfUi.Text(text,title?23:heading?17:14,title||heading);
                paragraph.TextWrapping=TextWrapping.Wrap;paragraph.VerticalAlignment=VerticalAlignment.Top;
                paragraph.Margin=new Thickness(bullet?12:0,title?5:heading?18:bullet?3:8,0,title?13:heading?7:bullet?3:5);
                if(bullet)paragraph.Foreground=WpfUi.Ink;
                article.Children.Add(paragraph);
            }
        }
    }
}
