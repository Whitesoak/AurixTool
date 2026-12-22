using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AurixDesktop
{
    // Read-only source surface with one continuous text canvas and a separate debug gutter.
    internal sealed class SourceCodeView : UserControl
    {
        [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wparam,IntPtr lparam);
        readonly RichTextBox editor=new RichTextBox();
        readonly Gutter gutter;
        string[] lines=new string[0];
        public event Action<int> BreakpointRequested;
        public Func<int,bool> HasBreakpoint;
        public Func<int,bool> IsExecutable;
        public int CurrentPcLine;
        public int LineCount {get{return lines.Length;}}
        public int CurrentLine {get{return editor.GetLineFromCharIndex(editor.SelectionStart)+1;}}
        public int ScrollLine {get{return editor.GetLineFromCharIndex(editor.GetCharIndexFromPosition(new Point(2,2)))+1;}}
        public SourceCodeView()
        {
            BackColor=Theme.Ground;DoubleBuffered=true;
            gutter=new Gutter(this){Dock=DockStyle.Left,Width=64,BackColor=Theme.Ground};Controls.Add(gutter);
            editor.Dock=DockStyle.Fill;editor.ReadOnly=true;editor.Multiline=true;editor.WordWrap=false;
            editor.ScrollBars=RichTextBoxScrollBars.Vertical;editor.BorderStyle=BorderStyle.None;
            editor.DetectUrls=false;editor.HideSelection=false;editor.ShortcutsEnabled=true;
            editor.BackColor=Theme.Ground;editor.ForeColor=Theme.Ink;editor.Font=new Font("Consolas",10.5f);
            editor.Margin=Padding.Empty;editor.AcceptsTab=false;Controls.Add(editor);editor.BringToFront();
            editor.VScroll+=(s,e)=>gutter.Invalidate();editor.Resize+=(s,e)=>gutter.Invalidate();
            editor.SelectionChanged+=(s,e)=>gutter.Invalidate();
            editor.MouseWheel+=(s,e)=>BeginInvoke((Action)(()=>gutter.Invalidate()));
            gutter.MouseDown+=(s,e)=>{if(e.Button!=MouseButtons.Left)return;int line=LineAt(e.Y);if(line>=1&&line<=LineCount&&BreakpointRequested!=null)BreakpointRequested(line);};
        }
        public void SetLines(string[] value)
        {
            lines=value??new string[0];editor.Text=String.Join("\n",lines);editor.Select(0,0);gutter.Invalidate();
        }
        public void SelectLine(int line)
        {
            if(line<1||line>LineCount)return;
            int index=editor.GetFirstCharIndexFromLine(line-1);
            if(index<0)return;
            editor.Select(index,0);editor.ScrollToCaret();gutter.Invalidate();
        }
        public void ScrollToLine(int line)
        {
            if(line<1||line>LineCount)return;
            int delta=line-ScrollLine;
            SendMessage(editor.Handle,0x00B6,IntPtr.Zero,new IntPtr(delta));gutter.Invalidate();
        }
        public void RefreshGutter(){gutter.Invalidate();}
        int LineAt(int y)
        {
            int index=editor.GetCharIndexFromPosition(new Point(2,Math.Max(0,y)));
            return editor.GetLineFromCharIndex(index)+1;
        }
        sealed class Gutter : Control
        {
            readonly SourceCodeView owner;
            public Gutter(SourceCodeView view)
            {
                owner=view;SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint,true);
                Cursor=Cursors.Hand;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Theme.Ground);
                int first=owner.LineAt(0),last=Math.Min(owner.LineCount,owner.LineAt(owner.editor.ClientSize.Height)+2);
                for(int line=Math.Max(1,first);line<=last;line++)
                {
                    int index=owner.editor.GetFirstCharIndexFromLine(line-1);if(index<0)continue;
                    int y=owner.editor.GetPositionFromCharIndex(index).Y;
                    int height=Math.Max(18,owner.editor.Font.Height+3);
                    if(owner.CurrentPcLine==line)
                    {
                        using(var brush=new SolidBrush(Color.FromArgb(42,65,83)))e.Graphics.FillRectangle(brush,0,y,Width,height);
                    }
                    if(owner.HasBreakpoint!=null&&owner.HasBreakpoint(line))
                    {
                        using(var brush=new SolidBrush(Color.FromArgb(231,83,83)))e.Graphics.FillEllipse(brush,5,y+Math.Max(2,(height-12)/2),12,12);
                    }
                    else if(owner.IsExecutable!=null&&owner.IsExecutable(line))
                    {
                        using(var brush=new SolidBrush(Color.FromArgb(74,88,105)))e.Graphics.FillEllipse(brush,10,y+Math.Max(4,(height-5)/2),5,5);
                    }
                    TextRenderer.DrawText(e.Graphics,line.ToString(),owner.editor.Font,new Rectangle(21,y,36,height),Theme.Muted,
                        TextFormatFlags.Right|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                }
            }
        }
    }
}
