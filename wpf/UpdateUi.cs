using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace AurixDesktop
{
    internal sealed partial class WpfWorkbench
    {
        readonly Button updateBadge=WpfUi.Button("NEW");
        GitHubUpdate available;

        void AddVersion(Grid side)
        {
            side.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var footer=new StackPanel{Margin=new Thickness(4,0,4,10)};
            Grid.SetRow(footer,2);
            updateBadge.Foreground=WpfUi.Red;
            updateBadge.Background=WpfUi.Brush("#392326");
            updateBadge.BorderBrush=WpfUi.Brush("#643339");
            updateBadge.Margin=new Thickness(0,0,0,5);
            updateBadge.MinHeight=22;
            updateBadge.FontSize=11;
            updateBadge.Padding=new Thickness(8,2,8,2);
            updateBadge.HorizontalAlignment=HorizontalAlignment.Center;
            updateBadge.Visibility=Visibility.Collapsed;
            updateBadge.Click+=(s,e)=>ConfirmUpdate();
            footer.Children.Add(updateBadge);
            var version=WpfUi.Text("v"+Paths.ReleaseVersion,11,false);
            var url=GitHubUpdate.Home+"/releases/tag/v"+Paths.ReleaseVersion;
            var link=new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(version.Text)){
                Foreground=WpfUi.Blue,ToolTip=url};
            link.Click+=(s,e)=>{
                try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
                catch(Exception error){Log(error.Message);Toast("Cannot open "+url,false);}
            };
            version.Inlines.Clear();
            version.Inlines.Add(link);
            version.HorizontalAlignment=HorizontalAlignment.Center;
            footer.Children.Add(version);
            side.Children.Add(footer);
        }

        async void CheckUpdates(object sender,EventArgs args)
        {
            ContentRendered-=CheckUpdates;
            try
            {
                var release=await Task.Run(()=>GitHubUpdate.Latest());
                if(release==null||!IsVisible)return;
                available=release;
                updateBadge.ToolTip="Update to "+release.tag_name;
                updateBadge.Visibility=Visibility.Visible;
            }
            catch(Exception ex){Trace.WriteLine(ex.Message);}
        }

        void ConfirmUpdate()
        {
            if(available==null)return;
            if(busy){Toast("Please wait for the current operation",false);return;}
            var dialog=new Window{Owner=this,Title="Software update",Width=390,SizeToContent=SizeToContent.Height,
                ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Background=WpfUi.Window,Foreground=WpfUi.Ink,FontFamily=FontFamily,ShowInTaskbar=false};
            WpfUi.DarkTitlebar(dialog);
            var body=new StackPanel{Margin=new Thickness(22)};
            dialog.Content=body;
            body.Children.Add(WpfUi.Text("Close and update?",19,true));
            var versions=WpfUi.Text("v"+Paths.ReleaseVersion+"    →    "+available.tag_name,14,true);
            versions.Margin=new Thickness(13,10,13,10);
            versions.Foreground=WpfUi.Blue;
            var card=WpfUi.Card(versions);
            card.Margin=new Thickness(0,16,0,12);
            body.Children.Add(card);
            var note=WpfUi.Text("Aurix Workbench will disconnect, close, download the update from GitHub and restart. Your settings will be kept.",13,false);
            note.TextWrapping=TextWrapping.Wrap;
            body.Children.Add(note);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,22,0,0)};
            var cancel=WpfUi.Button("Cancel");
            cancel.IsCancel=true;
            var confirm=WpfUi.Button("Close and update",true);
            confirm.Margin=new Thickness(0);
            confirm.Click+=(s,e)=>dialog.DialogResult=true;
            actions.Children.Add(cancel);
            actions.Children.Add(confirm);
            body.Children.Add(actions);
            if(dialog.ShowDialog()!=true||busy)return;
            try
            {
                GitHubUpdate.StartHelper(available);
                Close();
            }
            catch(Exception ex){Log(ex.Message);Toast("Cannot start update. Check folder permissions.",false);}
        }
    }
}
