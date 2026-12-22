using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AurixDesktop
{
    public static class Theme
    {
        public static readonly Color Ink = Color.FromArgb(220, 226, 234);
        public static readonly Color Muted = Color.FromArgb(145, 158, 178);
        public static readonly Color Blue = Color.FromArgb(86, 156, 214);
        public static readonly Color Pale = Color.FromArgb(36, 52, 69);
        public static readonly Color Ground = Color.FromArgb(24, 27, 32);
        public static readonly Color Line = Color.FromArgb(58, 65, 75);
        public static readonly Color Dark = Color.FromArgb(31, 35, 42);
        public static Font Font(float size, bool bold = false) { return new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point); }
        public static Label Label(string text, float size, bool bold, Color color)
        {
            return new Label { Text = text, Font = Font(size, bold), ForeColor = color, AutoSize = false, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };
        }
        public static GraphicsPath Round(RectangleF rect, float radius)
        {
            float d = radius * 2; var path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90); path.AddArc(rect.Right-d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right-d, rect.Bottom-d, d, d, 0, 90); path.AddArc(rect.X, rect.Bottom-d, d, d, 90, 90);
            path.CloseFigure(); return path;
        }
        public static ModernButton Button(string text, bool primary)
        {
            return new ModernButton { Text = text, Primary = primary, Font = Font(14), Cursor = Cursors.Hand, Height = 44 };
        }
        public static void Tabs(TabControl tabs)
        {
            tabs.DrawMode=TabDrawMode.OwnerDrawFixed;tabs.BackColor=Dark;tabs.ForeColor=Ink;
            tabs.DrawItem+=(s,e)=>{
                bool active=e.Index==tabs.SelectedIndex;Rectangle rect=tabs.GetTabRect(e.Index);
                if(e.Index==tabs.TabPages.Count-1&&rect.Right<tabs.Width)
                    using(var empty=new SolidBrush(Dark))e.Graphics.FillRectangle(empty,rect.Right,0,tabs.Width-rect.Right,rect.Bottom+1);
                using(var brush=new SolidBrush(active?Ground:Dark))e.Graphics.FillRectangle(brush,rect);
                TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,tabs.Font,rect,active?Ink:Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            };
        }
    }

    public sealed class ModernButton : Control, IButtonControl
    {
        bool hover;
        bool pressed;
        DialogResult result;
        public DialogResult DialogResult { get { return result; } set { result = value; } }
        public bool Primary { get; set; }
        public bool Danger { get; set; }
        public bool Navigation { get; set; }
        public bool Active { get; set; }
        public string IconKind { get; set; }
        public ModernButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            BackColor = Color.Transparent; TabStop = true; AccessibleRole = AccessibleRole.PushButton;
        }
        public void NotifyDefault(bool value) { Invalidate(); }
        public void PerformClick()
        {
            if (!Enabled || !Visible) return;
            OnClick(EventArgs.Empty);
            if (DialogResult != DialogResult.None && FindForm() != null) FindForm().DialogResult = DialogResult;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled) { Focus(); pressed = true; Capture = true; Invalidate(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool click = pressed && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location);
            pressed = false; Capture = false; Invalidate(); base.OnMouseUp(e); if (click) PerformClick();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) { pressed = true; e.Handled = true; Invalidate(); }
            else if (e.KeyCode == Keys.Enter) { PerformClick(); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && pressed) { pressed = false; e.Handled = true; Invalidate(); PerformClick(); }
            base.OnKeyUp(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { pressed = false; base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); pressed = false; Invalidate(); }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color background=Theme.Ground;
            for(Control parent=Parent;parent!=null;parent=parent.Parent)
                if(parent.BackColor.A==255){background=parent.BackColor;break;}
            e.Graphics.Clear(background);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill = Danger?Color.FromArgb(165,52,60):Primary ? Theme.Blue : Theme.Dark;
            Color text = Primary||Danger ? Color.White : Theme.Ink;
            Color border = Danger?Color.FromArgb(202,73,82):Primary ? Theme.Blue : Theme.Line;
            if (Navigation)
            {
                fill = Active ? Color.FromArgb(42, 63, 82) : Theme.Dark;
                if (hover || pressed) fill = Active ? Color.FromArgb(49, 73, 97) : Color.FromArgb(42, 48, 57);
                text = Active ? Color.White : Theme.Muted; border = fill;
            }
            else if ((hover || pressed) && Enabled) fill = Danger?Color.FromArgb(188,62,69):Primary ? Color.FromArgb(69, 135, 190) : Color.FromArgb(47, 54, 65);
            if (!Enabled) { fill = Theme.Dark; text = Theme.Muted; border = fill; }
            using (var path = Theme.Round(new RectangleF(1, 1, Width-3, Height-3), 10))
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(border)) { e.Graphics.FillPath(brush, path); e.Graphics.DrawPath(pen, path); }
            if(Navigation&&!String.IsNullOrEmpty(IconKind))DrawNavigationIcon(e.Graphics,text);
            else TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(6, 1, Width-12, Height-3), text,
                TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues)
                using (var path = Theme.Round(new RectangleF(3,3,Width-7,Height-7),8))
                using (var pen = new Pen(Primary ? Color.FromArgb(147,197,253) : Theme.Blue)) e.Graphics.DrawPath(pen,path);
        }
        void DrawNavigationIcon(Graphics graphics,Color color)
        {
            float x=Width/2f,y=Height/2f;graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(color,2.1f))
            {
                pen.StartCap=LineCap.Round;pen.EndCap=LineCap.Round;
                if(IconKind=="chip")
                {
                    graphics.DrawRectangle(pen,x-10,y-10,20,20);graphics.DrawRectangle(pen,x-5,y-5,10,10);
                    for(int p=-6;p<=6;p+=6){graphics.DrawLine(pen,x+p,y-14,x+p,y-10);graphics.DrawLine(pen,x+p,y+10,x+p,y+14);
                        graphics.DrawLine(pen,x-14,y+p,x-10,y+p);graphics.DrawLine(pen,x+10,y+p,x+14,y+p);}
                }
                else if(IconKind=="debug")
                {
                    graphics.DrawEllipse(pen,x-8,y-5,16,18);graphics.DrawEllipse(pen,x-4,y-11,8,7);
                    graphics.DrawLine(pen,x-8,y,x-14,y-5);graphics.DrawLine(pen,x+8,y,x+14,y-5);
                    graphics.DrawLine(pen,x-8,y+5,x-14,y+6);graphics.DrawLine(pen,x+8,y+5,x+14,y+6);
                    graphics.DrawLine(pen,x-4,y-11,x-8,y-15);graphics.DrawLine(pen,x+4,y-11,x+8,y-15);
                }
                else if(IconKind=="convert")
                {
                    graphics.DrawLine(pen,x-12,y-5,x+10,y-5);graphics.DrawLine(pen,x+10,y-5,x+5,y-10);graphics.DrawLine(pen,x+10,y-5,x+5,y);
                    graphics.DrawLine(pen,x+12,y+6,x-10,y+6);graphics.DrawLine(pen,x-10,y+6,x-5,y+1);graphics.DrawLine(pen,x-10,y+6,x-5,y+11);
                }
                else if(IconKind=="settings")
                {
                    graphics.DrawEllipse(pen,x-10,y-10,20,20);graphics.DrawEllipse(pen,x-3,y-3,6,6);
                    for(int k=0;k<8;k++){double a=Math.PI*k/4;graphics.DrawLine(pen,x+(float)Math.Cos(a)*11,y+(float)Math.Sin(a)*11,
                        x+(float)Math.Cos(a)*15,y+(float)Math.Sin(a)*15);}
                }
            }
        }
    }

    public sealed class RoundedToast : Control
    {
        public bool Success {get;set;}
        public RoundedToast(){Visible=false;Font=Theme.Font(15,true);SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint,true);}
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            Color fill=Success?Color.FromArgb(28,88,57):Color.FromArgb(117,41,48);
            Color border=Success?Color.FromArgb(87,187,120):Color.FromArgb(237,113,123);
            using(var shape=Theme.Round(new RectangleF(1,1,Width-3,Height-3),14))
            using(var brush=new SolidBrush(fill))using(var pen=new Pen(border,1.5f))
            {e.Graphics.FillPath(brush,shape);e.Graphics.DrawPath(pen,shape);}
            TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(22,8,Width-44,Height-16),Color.White,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
        }
    }

    public sealed class Card : Panel
    {
        public Card() { BackColor = Theme.Dark; Padding = new Padding(26); SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Theme.Line)) e.Graphics.DrawRectangle(pen, 0, 0, Width-1, Height-1);
        }
    }

    public sealed class ConfirmDialog : Form
    {
        public ConfirmDialog(string title, string message, string details)
        {
            SuspendLayout();
            Text = "确认操作"; Font = Theme.Font(14); BackColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = false; AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(720, 440);
            var heading = Theme.Label(title, 22, true, Theme.Ink); heading.SetBounds(32,24,656,62); Controls.Add(heading);
            var description = Theme.Label(message, 14, false, Theme.Muted); description.SetBounds(34,95,652,85); Controls.Add(description);
            var files = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Theme.Ground, ForeColor = Theme.Ink, Font = Theme.Font(13), Text = details, TabStop = false };
            files.SetBounds(34,195,652,126); Controls.Add(files);
            var cancel = Theme.Button("返回", false); cancel.SetBounds(318,350,150,60); cancel.DialogResult = DialogResult.Cancel; Controls.Add(cancel);
            var run = Theme.Button("确认并开始", true); run.SetBounds(486,350,200,60); run.DialogResult = DialogResult.OK; Controls.Add(run);
            AcceptButton = run; CancelButton = cancel;
            Shown+=(s,e)=>{files.SelectionLength=0;run.Focus();};
            AutoScaleDimensions = new SizeF(96,96); ResumeLayout(false); PerformAutoScale();
        }
    }
}
