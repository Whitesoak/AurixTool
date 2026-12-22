using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace AurixDesktop
{
    public sealed class FlashWriteDialog : Form
    {
        readonly TextBox address=new TextBox(),data=new TextBox();
        readonly Label summary=Theme.Label("",11,false,Theme.Muted);
        readonly ModernButton write=Theme.Button("确认并写入",true);
        public FlashWritePlan Request {get;private set;}
        public FlashWriteDialog(string start)
        {
            SuspendLayout();Text="写入 Flash";BackColor=Color.White;Font=Theme.Font(11);
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(760,560);MinimumSize=new Size(660,510);StartPosition=FormStartPosition.CenterParent;MaximizeBox=MinimizeBox=false;
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(24),ColumnCount=1,RowCount=6};
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<6;i++)grid.RowStyles.Add(new RowStyle(i==3?SizeType.Percent:SizeType.AutoSize,i==3?100:0));
            Controls.Add(grid);
            var heading=Theme.Label("写入 Flash",22,true,Theme.Ink);heading.AutoSize=true;heading.Margin=new Padding(0,0,0,10);grid.Controls.Add(heading,0,0);
            var note=Theme.Label("写入前备份并保留同扇区的其他内容，完成后回读校验。\n烧写会使用 MCU 的 RAM 和执行现场；校验完成后请点击“复位运行”启动应用。",11,false,Theme.Muted);
            note.AutoSize=true;note.Dock=DockStyle.Fill;note.Margin=new Padding(0,0,0,10);grid.Controls.Add(note,0,1);
            var row=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};
            var caption=Theme.Label("起始地址 HEX",11,false,Theme.Ink);caption.AutoSize=true;caption.Margin=new Padding(0,12,8,0);row.Controls.Add(caption);
            address.Name="FlashWriteAddress";address.Text=start;address.Width=145;address.Font=Theme.Font(12);address.Margin=new Padding(0,8,16,6);row.Controls.Add(address);
            var import=Theme.Button("导入 BIN",false);import.Width=130;import.Height=40;import.Margin=new Padding(0,3,0,6);row.Controls.Add(import);grid.Controls.Add(row,0,2);
            data.Name="FlashWriteData";data.Multiline=true;data.ScrollBars=ScrollBars.Vertical;data.Font=new Font("Consolas",11);data.Dock=DockStyle.Fill;data.MaxLength=FlashWritePlan.MaximumLength*4;data.Margin=new Padding(0,3,0,8);data.BackColor=Theme.Ground;grid.Controls.Add(data,0,3);
            summary.Name="FlashWriteSummary";summary.AutoSize=true;summary.Dock=DockStyle.Fill;summary.Margin=new Padding(0,3,0,10);grid.Controls.Add(summary,0,4);
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Margin=Padding.Empty};
            write.Name="ConfirmFlashWrite";write.Width=174;write.Height=48;write.Margin=new Padding(8,0,0,0);buttons.Controls.Add(write);
            var cancel=Theme.Button("返回",false);cancel.Width=130;cancel.Height=48;cancel.DialogResult=DialogResult.Cancel;buttons.Controls.Add(cancel);CancelButton=cancel;grid.Controls.Add(buttons,0,5);
            address.TextChanged+=(s,e)=>RefreshRequest();data.TextChanged+=(s,e)=>RefreshRequest();
            import.Click+=(s,e)=>{
                using(var picker=new OpenFileDialog{Title="选择原始 BIN 数据（写入当前起始地址）",Filter="二进制数据 (*.bin)|*.bin",CheckFileExists=true,RestoreDirectory=true})
                {
                    if(picker.ShowDialog(this)!=DialogResult.OK)return;
                    try
                    {
                        using(var input=File.OpenRead(picker.FileName))
                        {
                            if(input.Length<1||input.Length>FlashWritePlan.MaximumLength)throw new IOException("BIN 长度必须为 1～128 KB。");
                            byte[] bytes=new byte[(int)input.Length];int done=0;
                            while(done<bytes.Length){int count=input.Read(bytes,done,bytes.Length-done);if(count==0)throw new EndOfStreamException("BIN 文件读取不完整。");done+=count;}
                            data.Text=BitConverter.ToString(bytes).Replace('-',' ');
                        }
                    }
                    catch(Exception ex){data.Clear();summary.ForeColor=Color.Firebrick;summary.Text="导入失败："+ex.Message;}
                }
            };
            write.Click+=(s,e)=>{RefreshRequest();if(Request!=null)DialogResult=DialogResult.OK;};
            RefreshRequest();AutoScaleDimensions=new SizeF(96,96);ResumeLayout(false);PerformAutoScale();
        }
        void RefreshRequest()
        {
            Request=null;write.Enabled=false;
            try
            {
                string value=address.Text.Trim();if(value.StartsWith("0x",StringComparison.OrdinalIgnoreCase))value=value.Substring(2);
                uint start=UInt32.Parse(value,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture);
                Request=FlashWritePlan.Create(start,FlashWritePlan.ParseBytes(data.Text));summary.ForeColor=Theme.Ink;summary.Text=Request.Summary;write.Enabled=true;
            }
            catch(Exception ex)
            {if(!(ex is ArgumentException||ex is FormatException||ex is OverflowException))throw;summary.ForeColor=Theme.Muted;summary.Text=String.IsNullOrWhiteSpace(data.Text)?"输入 HEX 字节，例如：44 33 22 11；或导入 BIN。单次最多 128 KB。":ex.Message;}
        }
    }
}
