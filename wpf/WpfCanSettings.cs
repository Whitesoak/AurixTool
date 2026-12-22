using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AurixDesktop
{
    internal sealed class CanOption
    {
        public readonly string Name;
        public readonly int Value;
        public CanOption(string name,int value){Name=name;Value=value;}
        public override string ToString(){return Name;}
    }

    internal static class CanSettingsData
    {
        public static readonly CanOption[] Types={
            new CanOption("VCI_PCI5121",1),new CanOption("VCI_PCI9810",2),
            new CanOption("VCI_USBCAN1(I+)",3),new CanOption("VCI_USBCAN2(II+)",4),
            new CanOption("VCI_USBCAN2A",4),new CanOption("VCI_PCI9820",5),
            new CanOption("VCI_PCI5110",7),new CanOption("VCI_CANLITE",8),
            new CanOption("VCI_ISA9620",9),new CanOption("VCI_ISA5420",10),
            new CanOption("VCI_PC104CAN",11),new CanOption("VCI_DNP9810",13),
            new CanOption("VCI_PCI9840",14),new CanOption("VCI_PC104CAN2",15),
            new CanOption("VCI_PCI9820I",16),new CanOption("VCI_PEC9920",18),
            new CanOption("VCI_PCIE9221",24)};
        public static readonly CanOption[] Rates={
            new CanOption("5 kbps",5),new CanOption("10 kbps",10),new CanOption("20 kbps",20),
            new CanOption("40 kbps",40),new CanOption("50 kbps",50),new CanOption("80 kbps",80),
            new CanOption("100 kbps",100),new CanOption("125 kbps",125),new CanOption("200 kbps",200),
            new CanOption("250 kbps",250),new CanOption("400 kbps",400),new CanOption("500 kbps",500),
            new CanOption("666 kbps",666),new CanOption("800 kbps",800),new CanOption("1000 kbps",1000)};
        static readonly byte[] Timing0={0xBF,0x31,0x18,0x87,0x09,0x83,0x04,0x03,0x81,0x01,0x80,0x00,0x80,0x00,0x00};
        static readonly byte[] Timing1={0xFF,0x1C,0x1C,0xFF,0x1C,0xFF,0x1C,0x1C,0xFA,0x1C,0xFA,0x1C,0xB6,0x16,0x14};
        public static void Timing(int bitrate,out byte first,out byte second)
        {
            int index=Array.FindIndex(Rates,x=>x.Value==bitrate);
            if(index<0)throw new ArgumentOutOfRangeException("bitrate","Unsupported CAN bitrate.");
            first=Timing0[index];second=Timing1[index];
        }
        public static string TypeName(uint type){var option=Types.FirstOrDefault(x=>x.Value==type);return option==null?"VCI type "+type:option.Name;}
    }

    internal sealed class CanChoice : Button
    {
        readonly ContextMenu menu=new ContextMenu();
        public int Value {get;private set;}
        public string SelectedName {get;private set;}
        public CanChoice(IEnumerable<CanOption> options,int selected,int width,string selectedName=null)
        {
            Template=WpfUi.Button("").Template;
            Width=width;Height=36;HorizontalContentAlignment=HorizontalAlignment.Left;
            Background=WpfUi.Editor;Foreground=WpfUi.Ink;BorderBrush=WpfUi.Line;
            BorderThickness=new Thickness(1);Padding=new Thickness(10,5,8,5);
            FontFamily=new FontFamily("Segoe UI");FontSize=13;Cursor=System.Windows.Input.Cursors.Hand;
            menu.Background=WpfUi.Side;menu.Foreground=WpfUi.Ink;menu.BorderBrush=WpfUi.Line;
            menu.MaxHeight=330;
            foreach(var option in options)
            {
                var item=new MenuItem{Header=option.Name,Tag=option,Foreground=WpfUi.Ink,Background=WpfUi.Side,
                    FontSize=13,Padding=new Thickness(11,5,15,5),MinWidth=width};
                item.Click+=(s,e)=>Choose((CanOption)((MenuItem)s).Tag);
                menu.Items.Add(item);
            }
            ContextMenu=menu;Click+=(s,e)=>{menu.PlacementTarget=this;menu.IsOpen=true;};
            var initial=options.FirstOrDefault(x=>x.Value==selected&&x.Name==selectedName)??options.FirstOrDefault(x=>x.Value==selected)??options.First();Choose(initial);
        }
        void Choose(CanOption option){Value=option.Value;SelectedName=option.Name;Content=option.Name+"   ▾";}
    }

    internal sealed class WpfCanSettings : Window
    {
        public WpfCanSettings(Preferences preferences,Action save)
        {
            Title="USB-CAN Settings";Width=440;Height=375;MinWidth=440;MinHeight=375;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;ResizeMode=ResizeMode.NoResize;
            Background=WpfUi.Window;Foreground=WpfUi.Ink;FontFamily=new FontFamily("Segoe UI");WpfUi.DarkTitlebar(this);
            var panel=new StackPanel{Margin=new Thickness(22)};Content=panel;
            var heading=WpfUi.Text("USB-CAN Settings",20,true);heading.Margin=new Thickness(0,0,0,14);panel.Children.Add(heading);
            var type=new CanChoice(CanSettingsData.Types,(int)preferences.CanDeviceType,315,preferences.CanDeviceLabel);
            var rate=new CanChoice(CanSettingsData.Rates,preferences.CanBitrate==0?500:preferences.CanBitrate,155);
            var indexes=Enumerable.Range(0,8).Select(x=>new CanOption(x.ToString(),x)).ToArray();
            var channels=Enumerable.Range(0,4).Select(x=>new CanOption("CAN"+x,x)).ToArray();
            var index=new CanChoice(indexes,(int)preferences.CanDeviceIndex,155);
            var channel=new CanChoice(channels,(int)preferences.CanChannel,155);
            panel.Children.Add(Label("Device type"));panel.Children.Add(type);
            var grid=new Grid{Margin=new Thickness(0,10,0,0)};
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            var left=new StackPanel();left.Children.Add(Label("Device index"));left.Children.Add(index);grid.Children.Add(left);
            var right=new StackPanel();right.Children.Add(Label("Channel"));right.Children.Add(channel);Grid.SetColumn(right,1);grid.Children.Add(right);panel.Children.Add(grid);
            panel.Children.Add(Label("Bitrate"));panel.Children.Add(rate);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};
            var cancel=WpfUi.Button("Cancel");cancel.Click+=(s,e)=>Close();actions.Children.Add(cancel);
            var apply=WpfUi.Button("Save",true);apply.Click+=(s,e)=>{
                preferences.CanDeviceType=(uint)type.Value;preferences.CanDeviceLabel=type.SelectedName;preferences.CanDeviceIndex=(uint)index.Value;
                preferences.CanChannel=(uint)channel.Value;preferences.CanBitrate=rate.Value;
                save();DialogResult=true;Close();};actions.Children.Add(apply);panel.Children.Add(actions);
        }
        static TextBlock Label(string title){var text=WpfUi.Text(title,12,true);text.Foreground=WpfUi.Muted;text.Margin=new Thickness(0,8,0,5);return text;}
    }
}
