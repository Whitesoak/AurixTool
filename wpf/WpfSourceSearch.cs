using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AurixDesktop
{
    internal sealed class SourceSearchHit
    {
        public string File;
        public int Line,Column,Length;
        public string Preview;
    }
    internal sealed class SourceSearchResult
    {
        public readonly List<SourceSearchHit> Hits=new List<SourceSearchHit>();
        public int Files,Skipped;
        public bool Truncated;
    }
    internal static class SourceSearch
    {
        const int MaxHits=2000;
        static readonly HashSet<string> Extensions=new HashSet<string>(new[]{".c",".h",".cpp",".hpp",".cc",".cxx",".s",".asm",".inc"},StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> SkipFolders=new HashSet<string>(new[]{".git",".svn",".vs",".vscode","node_modules","obj","bin"},StringComparer.OrdinalIgnoreCase);

        public static SourceSearchResult Find(string query,bool matchCase,bool regex,bool global,string currentFile,IEnumerable<string> roots,CancellationToken token)
        {
            var result=new SourceSearchResult();
            if(String.IsNullOrEmpty(query))return result;
            Regex pattern=regex?new Regex(query,RegexOptions.CultureInvariant|(matchCase?RegexOptions.None:RegexOptions.IgnoreCase),TimeSpan.FromMilliseconds(200)):null;
            var paths=global?ProjectFiles(roots,token):new[]{currentFile};
            foreach(string file in paths)
            {
                token.ThrowIfCancellationRequested();
                if(String.IsNullOrWhiteSpace(file)||!File.Exists(file))continue;
                try
                {
                    if(new FileInfo(file).Length>4*1024*1024){result.Skipped++;continue;}
                    result.Files++;
                    int number=0;
                    foreach(string line in File.ReadLines(file))
                    {
                        token.ThrowIfCancellationRequested();number++;
                        if(pattern!=null)
                        {
                            foreach(Match match in pattern.Matches(line))
                            {
                                if(!match.Success||match.Length==0)continue;
                                Add(result,file,number,match.Index,match.Length,line);
                                if(result.Hits.Count>=MaxHits){result.Truncated=true;return result;}
                            }
                        }
                        else
                        {
                            int start=0,index;
                            while((index=line.IndexOf(query,start,matchCase?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase))>=0)
                            {
                                Add(result,file,number,index,query.Length,line);
                                if(result.Hits.Count>=MaxHits){result.Truncated=true;return result;}
                                start=index+Math.Max(1,query.Length);
                            }
                        }
                    }
                }
                catch(IOException){result.Skipped++;}
                catch(UnauthorizedAccessException){result.Skipped++;}
            }
            return result;
        }
        static void Add(SourceSearchResult result,string file,int line,int index,int length,string text)
        {
            int start=Math.Max(0,index-35),count=Math.Min(170,text.Length-start);
            string preview=(start>0?"…":"")+text.Substring(start,count).Trim()+(start+count<text.Length?"…":"");
            result.Hits.Add(new SourceSearchHit{File=file,Line=line,Column=index+1,Length=length,Preview=preview});
        }
        static IEnumerable<string> ProjectFiles(IEnumerable<string> roots,CancellationToken token)
        {
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stack=new Stack<string>((roots??Enumerable.Empty<string>()).Where(Directory.Exists));
            while(stack.Count>0)
            {
                token.ThrowIfCancellationRequested();string directory=stack.Pop();
                string[] files,folders;
                try{files=Directory.GetFiles(directory);folders=Directory.GetDirectories(directory);}
                catch(IOException){continue;}
                catch(UnauthorizedAccessException){continue;}
                foreach(string file in files)
                    if(Extensions.Contains(Path.GetExtension(file))&&seen.Add(file))yield return file;
                foreach(string folder in folders)
                {
                    token.ThrowIfCancellationRequested();
                    if(SkipFolders.Contains(Path.GetFileName(folder)))continue;
                    try{if((new DirectoryInfo(folder).Attributes&FileAttributes.ReparsePoint)==0)stack.Push(folder);}
                    catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
        }
    }

    internal sealed class WpfSourceSearch : Window
    {
        readonly Func<string> currentFile;
        readonly Func<List<string>> projectRoots;
        readonly Action<SourceSearchHit> navigate;
        readonly TextBox query=WpfUi.Input();
        readonly CheckBox global=new CheckBox{Content="Global",Foreground=WpfUi.Ink};
        readonly CheckBox matchCase=new CheckBox{Content="Match case",Foreground=WpfUi.Ink};
        readonly CheckBox regex=new CheckBox{Content="Regex",Foreground=WpfUi.Ink};
        readonly TextBlock status=WpfUi.Text("Type to search",11,false);
        readonly ListBox results=new ListBox{Background=WpfUi.Editor,Foreground=WpfUi.Ink,BorderBrush=WpfUi.Line};
        readonly DispatcherTimer debounce=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
        CancellationTokenSource active;
        int generation;
        public event Action<string,bool,bool> SearchChanged;

        public WpfSourceSearch(Window owner,Func<string> file,Func<List<string>> roots,Action<SourceSearchHit> open)
        {
            Owner=owner;currentFile=file;projectRoots=roots;navigate=open;
            Title="Search · Aurix Workbench";Width=650;Height=480;MinWidth=440;MinHeight=340;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=WpfUi.Window;Foreground=WpfUi.Ink;
            FontFamily=new FontFamily("Segoe UI");WpfUi.DarkTitlebar(this);
            var panel=new DockPanel{Margin=new Thickness(14)};Content=panel;
            var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
            var header=new Grid();header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(78)});
            query.ToolTip="Search source text";header.Children.Add(query);
            var find=WpfUi.Button("Find",true);find.Margin=new Thickness(8,0,0,0);find.Click+=(s,e)=>SearchNow();
            Grid.SetColumn(find,1);header.Children.Add(find);top.Children.Add(header);
            var options=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,10,0,7)};
            foreach(var box in new[]{global,matchCase,regex}){box.Margin=new Thickness(0,0,18,0);options.Children.Add(box);box.Checked+=(s,e)=>Schedule();box.Unchecked+=(s,e)=>Schedule();}
            top.Children.Add(options);
            var hint=WpfUi.Text("Literal: / * \" “ match directly. Regex: \\* for *, \\. for ., \\? for ?; / and quotes directly; \\s = whitespace, .* = any text.",11,false);
            hint.Foreground=WpfUi.Muted;hint.TextWrapping=TextWrapping.Wrap;top.Children.Add(hint);
            status.Foreground=WpfUi.Blue;status.Margin=new Thickness(0,9,0,7);top.Children.Add(status);
            query.TextChanged+=(s,e)=>Schedule();query.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;SearchNow();}};
            results.Resources[SystemColors.HighlightBrushKey]=WpfUi.Brush("#174d7a");
            results.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=WpfUi.Brush("#174d7a");
            results.Resources[SystemColors.HighlightTextBrushKey]=WpfUi.Ink;
            results.MouseDoubleClick+=(s,e)=>{var item=results.SelectedItem as ListBoxItem;var hit=item==null?null:item.Tag as SourceSearchHit;
                if(hit!=null){Hide();navigate(hit);}};
            panel.Children.Add(results);
            debounce.Tick+=(s,e)=>SearchNow();
            Loaded+=(s,e)=>query.Focus();
            PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
            Closed+=(s,e)=>{debounce.Stop();if(active!=null)active.Cancel();};
        }
        public void ShowScope(bool all,string selectedText=null)
        {
            global.IsChecked=all;
            if(!String.IsNullOrEmpty(selectedText))
            {
                regex.IsChecked=false;
                query.Text=selectedText;
            }
            if(!IsVisible)Show();else Activate();
            query.Focus();query.SelectAll();SearchNow();
        }
        void Schedule(){debounce.Stop();debounce.Start();}
        async void SearchNow()
        {
            debounce.Stop();if(active!=null)active.Cancel();active=new CancellationTokenSource();
            int request=++generation;string text=query.Text;bool all=global.IsChecked==true,caseSensitive=matchCase.IsChecked==true,useRegex=regex.IsChecked==true;
            if(SearchChanged!=null)SearchChanged(text,caseSensitive,useRegex);
            string file=currentFile();var roots=projectRoots();results.Items.Clear();
            if(String.IsNullOrEmpty(text)){status.Text="Type to search";return;}
            if(all&&roots.Count==0){status.Text="No project open. File → Open Project";return;}
            if(!all&&String.IsNullOrEmpty(file)){status.Text="Open a source file, or select Global";return;}
            status.Text="Searching…";
            try
            {
                CancellationToken token=active.Token;
                var found=await Task.Run(()=>SourceSearch.Find(text,caseSensitive,useRegex,all,file,roots,token),token);
                if(request!=generation||token.IsCancellationRequested||!IsVisible)return;
                Regex previewPattern=null;
                try{previewPattern=new Regex(useRegex?text:Regex.Escape(text),RegexOptions.CultureInvariant|(caseSensitive?RegexOptions.None:RegexOptions.IgnoreCase),TimeSpan.FromMilliseconds(200));}
                catch(ArgumentException){}
                foreach(var hit in found.Hits)
                {
                    var row=new StackPanel{Margin=new Thickness(4,3,4,3)};
                    string position=all?hit.File+":"+hit.Line+":"+hit.Column:hit.Line+":"+hit.Column;
                    var location=WpfUi.Text(position,11,false);location.Foreground=WpfUi.Blue;location.ToolTip=hit.File;
                    location.TextTrimming=TextTrimming.CharacterEllipsis;row.Children.Add(location);
                    var preview=WpfUi.Text("",12,false);preview.FontFamily=new FontFamily("Consolas");preview.TextTrimming=TextTrimming.CharacterEllipsis;
                    int offset=-1,length=0;
                    try{if(previewPattern!=null){var match=previewPattern.Match(hit.Preview);if(match.Success){offset=match.Index;length=match.Length;}}}
                    catch(RegexMatchTimeoutException){}
                    if(offset>=0&&length>0){preview.Inlines.Add(new Run(hit.Preview.Substring(0,offset)));
                        preview.Inlines.Add(new Run(hit.Preview.Substring(offset,length)){Background=WpfUi.Brush("#745B401C"),Foreground=WpfUi.Brush("#F5D491")});
                        preview.Inlines.Add(new Run(hit.Preview.Substring(offset+length)));}
                    else preview.Text=hit.Preview;
                    preview.ToolTip=hit.Preview;row.Children.Add(preview);
                    results.Items.Add(new ListBoxItem{Content=row,Tag=hit,ToolTip=hit.File+":"+hit.Line+":"+hit.Column});
                }
                status.Text=found.Hits.Count+" matches · "+found.Files+" file(s)"+(found.Truncated?" · first 2000 shown":"")+(found.Skipped>0?" · "+found.Skipped+" skipped":"");
            }
            catch(OperationCanceledException){}
            catch(Exception error){if(request==generation)status.Text="Search failed · "+error.Message;}
        }
    }
}
