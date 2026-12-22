using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace AurixDesktop
{
    internal sealed class WpfFlashWriteDialog : Window
    {
        readonly TextBox address=WpfUi.Input(),data=WpfUi.Input();
        readonly TextBlock summary=WpfUi.Text("",12,false);
        readonly Button write=WpfUi.Button("Write Flash",true);
        public FlashWritePlan Request {get;private set;}
        public WpfFlashWriteDialog(string initial)
        {
            Title="Write Flash";Width=700;Height=530;MinWidth=550;MinHeight=430;WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Background=WpfUi.Window;Foreground=WpfUi.Ink;WpfUi.DarkTitlebar(this);
            var grid=new Grid{Margin=new Thickness(18)};
            grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Content=grid;
            var note=WpfUi.Text("Backup → preserve sector bytes → verify mapping → program → read back. CPU remains halted.",12,false);
            note.Foreground=WpfUi.Muted;note.TextWrapping=TextWrapping.Wrap;note.Margin=new Thickness(0,0,0,12);grid.Children.Add(note);
            var top=new StackPanel{Orientation=Orientation.Horizontal};Grid.SetRow(top,1);grid.Children.Add(top);
            top.Children.Add(WpfUi.Text("Address",12,true));address.Text=initial;address.Width=150;address.Margin=new Thickness(8,0,8,8);top.Children.Add(address);
            var import=WpfUi.Button("Import BIN");import.Click+=(s,e)=>{
                var picker=new OpenFileDialog{Filter="BIN (*.bin)|*.bin",CheckFileExists=true};if(picker.ShowDialog()!=true)return;
                try{var file=new FileInfo(picker.FileName);if(file.Length<1||file.Length>FlashWritePlan.MaximumLength)throw new IOException("BIN must be 1–128 KB.");
                    data.Text=BitConverter.ToString(File.ReadAllBytes(file.FullName)).Replace('-',' ');}
                catch(Exception error){summary.Text=error.Message;summary.Foreground=WpfUi.Red;}
            };top.Children.Add(import);
            data.AcceptsReturn=true;data.TextWrapping=TextWrapping.Wrap;data.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            data.FontFamily=new FontFamily("Consolas");data.FontSize=12;data.MaxLength=FlashWritePlan.MaximumLength*3;
            data.Margin=new Thickness(0,3,0,8);Grid.SetRow(data,2);grid.Children.Add(data);
            summary.Foreground=WpfUi.Muted;summary.TextWrapping=TextWrapping.Wrap;summary.Margin=new Thickness(0,4,0,12);
            Grid.SetRow(summary,3);grid.Children.Add(summary);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            var cancel=WpfUi.Button("Cancel");cancel.Click+=(s,e)=>{DialogResult=false;};buttons.Children.Add(cancel);
            write.Click+=(s,e)=>{Refresh();if(Request!=null)DialogResult=true;};buttons.Children.Add(write);
            Grid.SetRow(buttons,4);grid.Children.Add(buttons);
            address.TextChanged+=(s,e)=>Refresh();data.TextChanged+=(s,e)=>Refresh();Refresh();
        }
        void Refresh()
        {
            Request=null;write.IsEnabled=false;
            try
            {
                string value=address.Text.Trim();if(value.StartsWith("0x",StringComparison.OrdinalIgnoreCase))value=value.Substring(2);
                uint start=UInt32.Parse(value,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture);
                Request=FlashWritePlan.Create(start,FlashWritePlan.ParseBytes(data.Text));
                summary.Text=Request.Summary;summary.Foreground=WpfUi.Ink;write.IsEnabled=true;
            }
            catch(Exception error)
            {
                if(!(error is ArgumentException||error is FormatException||error is OverflowException))throw;
                summary.Text=String.IsNullOrWhiteSpace(data.Text)?"Enter HEX bytes or import a BIN (max 128 KB).":error.Message;summary.Foreground=WpfUi.Muted;
            }
        }
    }
}
