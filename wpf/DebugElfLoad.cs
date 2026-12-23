using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AurixDesktop
{
    internal sealed partial class WpfDebugWindow
    {
        readonly Grid loadPanel=new Grid{Visibility=Visibility.Collapsed,Height=31,Margin=new Thickness(10,0,10,0)};
        readonly TextBlock stage=WpfUi.Text("",12,false);
        readonly ProgressBar loadProgress=new ProgressBar{Height=7,Maximum=100,Background=WpfUi.Line,Foreground=WpfUi.Blue,BorderThickness=new Thickness(0)};
        readonly TextBlock percent=WpfUi.Text("",12,true);
        Dictionary<string,string> sourcePaths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string,List<FunctionLink>> functionsByFile;
        int loadVersion;
        bool loading;
        void BuildLoadPanel()
        {
            loadPanel.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(275)});
            loadPanel.ColumnDefinitions.Add(new ColumnDefinition());
            loadPanel.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(54)});
            stage.TextTrimming=TextTrimming.CharacterEllipsis;
            loadPanel.Children.Add(stage);Grid.SetColumn(loadProgress,1);loadPanel.Children.Add(loadProgress);
            percent.TextAlignment=TextAlignment.Right;Grid.SetColumn(percent,2);loadPanel.Children.Add(percent);
        }
        void ProgressAt(string label,int value)
        {
            stage.Text=label;loadProgress.IsIndeterminate=value<0;
            if(value>=0)loadProgress.Value=value;
            percent.Text=value<0?"…":value+"%";
        }
        // The values are stage weights. Within each stage use bytes, line rows and source files processed.
        async Task LoadElf(string path)
        {
            if(session.Connected){Report(new InvalidOperationException("Disconnect Debug before changing ELF."));return;}
            await Run(async()=>{
                int version=++loadVersion;
                string root=preferences.DebugSourceRoot,tool=preferences.Objdump;
                loading=true;loadPanel.Visibility=Visibility.Visible;
                ProgressAt("Reading ELF · "+Path.GetFileName(path),0);
                state.Text="Loading ELF";state.Foreground=WpfUi.Blue;
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                int prior=0;
                Action<string,int> report=(label,value)=>{
                    if(value==prior)return;
                    prior=value;
                    Dispatcher.BeginInvoke(new Action(()=>{
                        if(loading&&loadVersion==version&&!closeRequested)ProgressAt(label,value);
                    }),DispatcherPriority.Normal);
                };
                try
                {
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    var loaded=await Task.Run(()=>ElfSymbols.Load(path,p=>report("Decoding DWARF types",4+p*36/100)));
                    if(closeRequested)return;
                    ProgressAt("Reading DWARF line table · objdump",-1);
                    var mapping=await Task.Run(()=>DebugSourceMap.Load(path,tool,p=>report("Indexing source lines",44+p*34/100)));
                    if(closeRequested)return;
                    ProgressAt("Mapping flash sections",78);
                    var locations=await Task.Run(()=>ElfFlashLayout.Read(path));
                    var paths=await Task.Run(()=>ResolveSources(mapping,root,p=>report("Locating source files",80+p*14/100)));
                    if(closeRequested)return;
                    ProgressAt("Indexing functions and variables",95);
                    var outlineIndex=await Task.Run(()=>IndexFunctions(loaded,mapping));
                    if(closeRequested)return;
                    ProgressAt("Opening project",98);
                    documents.Select("Welcome");
                    foreach(string opened in openFiles.Keys.ToArray())documents.Remove(opened);
                    back.Clear();forward.Clear();UpdateHistory();
                    if(!String.Equals(preferences.DebugElf,path,StringComparison.OrdinalIgnoreCase)&&session.Breakpoints.Count>0)
                    {
                        session.Breakpoints.Clear();UpdateBreakpoints();Log("Cleared breakpoints from previous ELF.");
                    }
                    symbols=loaded;map=mapping;functionsByFile=outlineIndex;
                    ApplyPaths(paths);
                    preferences.DebugElf=path;closedProjects.Clear();save();
                    elfPath.Text=path;elfPath.ToolTip=path;elfPath.CaretIndex=path.Length;elfPath.ScrollToEnd();
                    expressionSearchVersion++;expressionRoots.Clear();expressions.Items.Clear();expressionSearch.Clear();
                    expressionMatches.Items.Clear();expressionMatches.Visibility=Visibility.Collapsed;
                    flashRanges.Clear();flashRanges.AddRange(locations);ShowElfLocations();
                    variableSearch.Clear();FilterVariables();UpdateOutline();BuildProjects();
                    Log("ELF loaded · "+symbols.Functions.Count+" functions · "+symbols.Variables.Count+" variables · "+map.Lines.Count+" source locations");
                    if(!String.IsNullOrEmpty(symbols.Warning))Log(symbols.Warning);
                    try
                    {
                        string actual;uint pc=DebugSession.ResolveEntry(symbols,entry.Text,out actual);
                        var location=map.At(pc);string file=location==null?null:ActualFile(location.File);
                        if(file!=null)Navigate(file,location.Line);
                        else Log("No mapped source for "+actual+". Open the project folder or select a source file.");
                    }
                    catch(InvalidOperationException error){Log(error.Message);}
                    state.Text="Disconnected";state.Foreground=WpfUi.Muted;
                    ProgressAt("ELF ready · "+elapsed.Elapsed.TotalSeconds.ToString("0.0")+" s",100);
                    Log(stage.Text);
                    HideProgressLater(version);
                }
                catch{loadPanel.Visibility=Visibility.Collapsed;throw;}
                finally{loading=false;loadProgress.IsIndeterminate=false;}
            });
        }
        async void HideProgressLater(int version)
        {
            await Task.Delay(900);
            if(version==loadVersion&&!closeRequested)loadPanel.Visibility=Visibility.Collapsed;
        }
        static Dictionary<string,string> ResolveSources(DebugSourceMap mapping,string root,Action<int> progress)
        {
            var paths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var files=mapping.Files.ToArray();
            for(int i=0;i<files.Length;i++)
            {
                string actual=mapping.ResolveFile(files[i],root);
                if(actual!=null)paths[files[i]]=actual;
                if(progress!=null)progress((i+1)*100/files.Length);
            }
            return paths;
        }
        void ApplyPaths(Dictionary<string,string> paths)
        {
            sourcePaths=paths;actualToMap.Clear();
            foreach(var pair in paths)if(!actualToMap.ContainsKey(pair.Value))actualToMap.Add(pair.Value,pair.Key);
            foreach(var pair in openFiles)BindSource(pair.Key,pair.Value);
            if(currentActualFile!=null){mapKeys.TryGetValue(currentActualFile,out currentMapFile);source.Refresh();UpdateOutline();}
        }
        string ActualFile(string mapped)
        {
            string actual;return sourcePaths.TryGetValue(mapped,out actual)?actual:null;
        }
        async void RebuildSourceLookup()
        {
            var mapping=map;string root=preferences.DebugSourceRoot;if(mapping==null)return;
            try
            {
                var paths=await Task.Run(()=>ResolveSources(mapping,root,null));
                if(mapping==map&&root==preferences.DebugSourceRoot&&!closeRequested)ApplyPaths(paths);
            }
            catch(Exception ex){Log("Source index: "+ex.Message);}
        }
    }
}
