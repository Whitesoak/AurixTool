using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AurixDesktop
{
    public sealed class ConvertView : UserControl
    {
        readonly Preferences preferences;
        readonly Action save;
        readonly Action<string> log;
        readonly Action<bool> busyChanged;
        readonly TextBox input=new TextBox(),output=new TextBox();
        readonly ModernButton run=Theme.Button("Convert",true);
        readonly Label result=Theme.Label("Ready",11,false,Theme.Muted);
        bool busy;
        public ConvertView(Preferences value,Action persist,Action<string> append,Action<bool> onBusy)
        {
            preferences=value;save=persist;log=append;busyChanged=onBusy;
            Dock=DockStyle.Fill;BackColor=Theme.Dark;Padding=new Padding(16);
            var grid=new TableLayoutPanel{Dock=DockStyle.Top,Height=184,ColumnCount=3,RowCount=4,BackColor=Theme.Dark};
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,86));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,104));
            for(int i=0;i<4;i++)grid.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
            input.Text=value.ConvertElf??"";output.Text=value.ConvertOutput??"";
            Configure(input);Configure(output);
            input.TextChanged+=(s,e)=>{preferences.ConvertElf=input.Text.Trim().Trim('"');save();};
            output.TextChanged+=(s,e)=>{preferences.ConvertOutput=output.Text.Trim().Trim('"');save();};
            grid.Controls.Add(Theme.Label("ELF",11,false,Theme.Ink),0,0);grid.Controls.Add(input,1,0);
            grid.Controls.Add(Theme.Label("Output",11,false,Theme.Ink),0,1);grid.Controls.Add(output,1,1);
            var pick=Theme.Button("…",false);pick.Dock=DockStyle.Fill;pick.Click+=(s,e)=>{
                using(var dialog=new OpenFileDialog{Filter="ELF (*.elf)|*.elf",CheckFileExists=true,RestoreDirectory=true})
                    if(dialog.ShowDialog(this)==DialogResult.OK){input.Text=dialog.FileName;if(String.IsNullOrWhiteSpace(output.Text))output.Text=Path.GetDirectoryName(dialog.FileName);}
            };grid.Controls.Add(pick,2,0);
            var choose=Theme.Button("…",false);choose.Dock=DockStyle.Fill;choose.Click+=(s,e)=>{
                using(var dialog=new FolderBrowserDialog{Description="Output directory"})
                    if(dialog.ShowDialog(this)==DialogResult.OK)output.Text=dialog.SelectedPath;
            };grid.Controls.Add(choose,2,1);
            run.Dock=DockStyle.Left;run.Width=132;run.Click+=async(s,e)=>await ConvertAsync();grid.Controls.Add(run,1,2);
            result.Dock=DockStyle.Fill;result.AutoSize=false;grid.Controls.Add(result,1,3);Controls.Add(grid);
        }
        static void Configure(TextBox box){box.Dock=DockStyle.Fill;box.Margin=new Padding(0,7,8,7);box.Font=Theme.Font(11);box.BackColor=Theme.Ground;box.ForeColor=Theme.Ink;box.BorderStyle=BorderStyle.FixedSingle;}
        public async Task ConvertAsync()
        {
            if(busy)return;
            string elf=input.Text.Trim().Trim('"'),folder=output.Text.Trim().Trim('"');
            try
            {
                FlashPlan.ValidateElf(elf);
                if(String.IsNullOrWhiteSpace(folder))folder=Path.GetDirectoryName(Path.GetFullPath(elf));
                Directory.CreateDirectory(folder);
                string tool=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tools","AurixElf2Bin","AurixElf2Bin.exe");
                if(!File.Exists(tool))throw new FileNotFoundException("ELF converter is missing.",tool);
                string expected=Path.Combine(folder,Path.GetFileNameWithoutExtension(elf)+".bin");
                if(File.Exists(expected)&&MessageBox.Show(this,"Replace "+Path.GetFileName(expected)+"?","Convert",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                busy=true;run.Enabled=false;busyChanged(true);result.Text="Converting…";result.ForeColor=Theme.Blue;
                int code=await Task.Run(()=>{
                    var info=new ProcessStartInfo(tool,"--convert "+FlashPlan.Quote(elf)+" --output "+FlashPlan.Quote(folder));
                    info.WorkingDirectory=Path.GetDirectoryName(tool);info.UseShellExecute=false;info.CreateNoWindow=true;
                    info.RedirectStandardOutput=true;info.RedirectStandardError=true;
                    using(var process=new Process{StartInfo=info})
                    {
                        process.OutputDataReceived+=(s,e)=>{if(e.Data!=null)log("[Convert] "+e.Data);};
                        process.ErrorDataReceived+=(s,e)=>{if(e.Data!=null)log("[Convert] "+e.Data);};
                        process.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();process.WaitForExit();return process.ExitCode;
                    }
                });
                if(code!=0)throw new IOException("Converter exited with code "+code+". Check Console and converter log.");
                if(!File.Exists(expected))throw new IOException("Converter exited successfully but BIN is missing: "+expected);
                result.Text="Done · "+expected;log("[Convert] "+expected);
            }
            catch(Exception error){result.Text="Failed · "+error.Message;result.ForeColor=Color.FromArgb(244,104,104);log("[Convert] "+result.Text);}
            finally{busy=false;run.Enabled=true;busyChanged(false);}
        }
    }
}
