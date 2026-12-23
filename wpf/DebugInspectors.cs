using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AurixDesktop
{
    internal sealed partial class WpfDebugWindow
    {
        readonly Dictionary<string,TextBox> inspectors=new Dictionary<string,TextBox>();
        readonly HashSet<string> inspected=new HashSet<string>();
        bool inspectionQueued;
        readonly List<Button> snapshotButtons=new List<Button>();
        UIElement Inspector(string key)
        {
            DockPanel bar;var panel=View(out bar);
            var output=OutputBox();inspectors.Add(key,output);
            var refresh=DebugIcons.Button("Refresh","Refresh "+key);
            refresh.Click+=(s,e)=>{inspected.Remove(key);QueueInspectors();};
            snapshotButtons.Add(refresh);bar.Children.Add(refresh);
            var label=WpfUi.Text(key=="Registers"?"CPU0   ·   Data and address registers":key=="SFR"?"CPU0   ·   System registers":"CPU0   ·   32 bytes at PC",12,false);
            label.Foreground=WpfUi.Muted;bar.Children.Add(label);
            panel.Children.Add(output);return panel;
        }
        void UpdateInspectors()
        {
            inspected.Clear();ResetVariable();
            foreach(var button in snapshotButtons)button.IsEnabled=last.State==3&&last.Pc.HasValue;
            debugInfo.Text="CPU0\n"+state.Text;
            if(last.State==3&&last.Pc.HasValue&&symbols!=null)debugInfo.Text+="\n"+symbols.FunctionAt(last.Pc.Value);
            foreach(var box in inspectors.Values)
                box.Text=last.State==3?"Reading snapshot…":"Connect and pause CPU0 to inspect this view.";
            if(last.State!=3&&expressionRoots.Count!=0)
            {
                foreach(var item in expressionRoots)ClearValue(item);
                RenderExpressions();
            }
            QueueInspectors();
        }
        static void ClearValue(ExpressionItem item)
        {
            item.Value=item.Children.Count>0?"{…}":"—";
            foreach(var child in item.Children)ClearValue(child);
        }
        void QueueInspectors()
        {
            if(inspectionQueued||working||closeRequested||last.State!=3||!last.Pc.HasValue||!session.Connected)return;
            inspectionQueued=true;
            Dispatcher.BeginInvoke(new Action(async()=>{
                inspectionQueued=false;
                if(working||closeRequested||last.State!=3||!session.Connected)return;
                var key=inspectors.Keys.FirstOrDefault(k=>inspectors[k].IsVisible&&!inspected.Contains(k));
                if(key==null)return;
                var output=inspectors[key];
                await Run(async()=>{
                    if(last.State!=3||!last.Pc.HasValue||!inspected.Add(key))return;
                    uint pc=last.Pc.Value;
                    try
                    {
                        if(key=="Disassembly")
                        {
                            byte[] bytes=await Task.Run(()=>session.ReadCode(pc));
                            // objdump only needs the snapshot. Release debug controls while it runs.
                            DecodeSnapshot(last,bytes,output);
                        }
                        else output.Text=await Task.Run(()=>RegisterSnapshot(key=="SFR"));
                    }
                    catch(Exception ex)
                    {
                        output.Text=ex.Message;
                        if(session.ConnectionLost||DebugSession.IsConnectionLoss(ex))throw;
                    }
                },false);
            }),DispatcherPriority.Background);
        }
        async void DecodeSnapshot(DebugSnapshot snapshot,byte[] bytes,TextBox output)
        {
            string tool=preferences.Objdump;
            try
            {
                string code=await Task.Run(()=>Disassembler.Decode(tool,snapshot.Pc.Value,bytes));
                if(last==snapshot&&!closeRequested)output.Text=code;
            }
            catch(Exception ex){if(last==snapshot&&!closeRequested)output.Text=ex.Message;}
        }
        string RegisterSnapshot(bool system)
        {
            // Only named core registers. MCD rejects mappings with read side effects.
            var names=system?new[]{"PSW","PCXI","ICR","BIV","BTV","ISP","FCX","LCX","SYSCON"}:
                new[]{"PC"}.Concat(Enumerable.Range(0,16).Select(i=>"D"+i)).Concat(Enumerable.Range(0,16).Select(i=>"A"+i)).ToArray();
            var text=new StringBuilder();
            text.AppendLine("Name      Value          Unsigned");
            foreach(string name in names)
            {
                try
                {
                    uint value=session.ReadRegister(name);
                    text.AppendFormat("{0,-10}0x{1:X8}     {1}\r\n",name,value);
                }
                catch(InvalidOperationException ex)
                {
                    if(session.ConnectionLost||DebugSession.IsConnectionLoss(ex))throw;
                    text.AppendLine(name.PadRight(10)+"Unavailable");
                }
            }
            return text.ToString();
        }
    }
}
