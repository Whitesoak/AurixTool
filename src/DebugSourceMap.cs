using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AurixDesktop
{
    public sealed class SourceLocation
    {
        public string File;
        public int Line;
        public uint Address;
        internal uint End;
        internal bool Statement;
        public override string ToString(){return File+":"+Line+" · 0x"+Address.ToString("X8");}
    }
    public sealed class DebugSourceMap
    {
        public List<SourceLocation> Lines {get;private set;}
        public string ElfPath {get;private set;}
        SourceLocation[] ordered;
        Dictionary<string,Dictionary<int,SourceLocation>> executable;
        public static uint Canonical(uint address)
        {
            return address>=0xA0000000&&address<0xA0500000?address-0x20000000:address;
        }
        public static DebugSourceMap Load(string elf,string configuredTool)
        {
            return Load(elf,configuredTool,null);
        }
        internal static DebugSourceMap Load(string elf,string configuredTool,Action<int> progress)
        {
            // GNU objdump decodes TASKING/GCC DWARF line programs, including file changes and end_sequence.
            var info=new ProcessStartInfo(Disassembler.Find(configuredTool),"--wide --dwarf=decodedline "+FlashPlan.Quote(elf))
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var process=Process.Start(info))
            {
                Task<string> output=process.StandardOutput.ReadToEndAsync(),error=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(30000)){process.Kill();process.WaitForExit();throw new TimeoutException("ELF 源码行解析超时。");}
                string text=output.GetAwaiter().GetResult(),errors=error.GetAwaiter().GetResult();
                if(process.ExitCode!=0||!String.IsNullOrWhiteSpace(errors))throw new InvalidDataException("ELF 源码行解析失败："+errors.Trim());
                return Parse(text,elf,progress);
            }
        }
        internal static DebugSourceMap Parse(string text,string elf,Action<int> progress=null)
        {
            var result=new DebugSourceMap{ElfPath=Path.GetFullPath(elf),Lines=new List<SourceLocation>()};
            string unit="",currentFile="";var sequence=new List<SourceLocation>();
            var pattern=new Regex(@"^\s*(.+?)\s+(\d+|-)\s+(0x[0-9a-fA-F]+)(?:\s+(.*))?$");
            int nextReport=0;
            var rowsText=text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            for(int i=0;i<rowsText.Length;i++)
            {
                if(progress!=null&&i>=nextReport){progress((int)(90L*i/rowsText.Length));nextReport=i+Math.Max(1,rowsText.Length/90);}
                string raw=rowsText[i];
                string line=raw.Trim();
                if(line.StartsWith("CU: ",StringComparison.Ordinal))
                {
                    Finish(sequence,null,result.Lines);unit=NormalizeFile(line.Substring(4).TrimEnd(':'));currentFile=unit;continue;
                }
                // objdump prints a full path header when switching to an inlined function's file.
                // Rows can contain only a basename; do not attribute those rows to the CU's main file.
                if(line.EndsWith(":"+"[++]",StringComparison.Ordinal)||line.EndsWith(":",StringComparison.Ordinal))
                {currentFile=NormalizeFile(line.EndsWith("[++]",StringComparison.Ordinal)?line.Substring(0,line.Length-5):line.Substring(0,line.Length-1));continue;}
                Match match=pattern.Match(raw);if(!match.Success)continue;
                uint address=UInt32.Parse(match.Groups[3].Value.Substring(2),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
                if(match.Groups[2].Value=="-"){Finish(sequence,Canonical(address),result.Lines);continue;}
                int number;if(!Int32.TryParse(match.Groups[2].Value,out number)||number<=0)continue;
                string file=NormalizeFile(match.Groups[1].Value.Trim());
                if(!String.IsNullOrEmpty(currentFile)&&String.Equals(Path.GetFileName(currentFile),Path.GetFileName(file),StringComparison.OrdinalIgnoreCase))file=currentFile;
                else if(!file.Contains("\\")&&unit.Contains("\\"))file=Path.Combine(Path.GetDirectoryName(unit),file);
                sequence.Add(new SourceLocation{File=file,Line=number,Address=address,Statement=Regex.IsMatch(match.Groups[4].Value,@"\bx\b")});
            }
            Finish(sequence,null,result.Lines);
            if(progress!=null)progress(90);
            result.ordered=result.Lines.OrderBy(l=>Canonical(l.Address)).ToArray();
            result.executable=result.Lines.GroupBy(l=>l.File,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.GroupBy(l=>l.Line).ToDictionary(rows=>rows.Key,rows=>rows.OrderByDescending(l=>l.Statement).ThenBy(l=>l.Address).First()),StringComparer.OrdinalIgnoreCase);
            return result;
        }
        static string NormalizeFile(string file)
        {
            file=file.Replace('/','\\');
            while(file.StartsWith(".\\",StringComparison.Ordinal))file=file.Substring(2);
            bool unc=file.StartsWith("\\\\",StringComparison.Ordinal);file=Regex.Replace(file,@"\\+",@"\");
            return unc?"\\"+file:file;
        }
        static void Finish(List<SourceLocation> sequence,uint? end,List<SourceLocation> output)
        {
            for(int i=0;i<sequence.Count;i++)
            {
                uint start=Canonical(sequence[i].Address);int next=i+1;
                while(next<sequence.Count&&Canonical(sequence[next].Address)==start)next++;
                uint upper=next<sequence.Count?Canonical(sequence[next].Address):end??(start<=UInt32.MaxValue-2?start+2:start);
                sequence[i].End=upper;
                if(upper>start)output.Add(sequence[i]);
            }
            sequence.Clear();
        }
        public SourceLocation At(uint address)
        {
            uint pc=Canonical(address);int lo=0,hi=ordered.Length;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(Canonical(ordered[mid].Address)<=pc)lo=mid+1;else hi=mid;}
            if(lo==0)return null;
            var candidate=ordered[lo-1];return pc<candidate.End?candidate:null;
        }
        internal IEnumerable<string> Files {get{return executable.Keys;}}
        internal bool IsExecutable(string file,int line)
        {
            Dictionary<int,SourceLocation> rows;
            return file!=null&&executable.TryGetValue(file,out rows)&&rows.ContainsKey(line);
        }
        public SourceLocation BreakpointAt(string file,int line)
        {
            Dictionary<int,SourceLocation> rows;SourceLocation result;
            if(!executable.TryGetValue(file,out rows)||!rows.TryGetValue(line,out result))throw new InvalidOperationException("第 "+line+" 行没有可执行指令（可能是空行、注释或被优化掉）。请选择带地址的行。");
            return result;
        }
        public string ResolveFile(string file,string root)
        {
            var candidates=new List<string>();
            if(Path.IsPathRooted(file))candidates.Add(file);
            string elfDirectory=Path.GetDirectoryName(ElfPath);
            for(int i=0;i<3&&elfDirectory!=null;i++,elfDirectory=Path.GetDirectoryName(elfDirectory))candidates.Add(Path.Combine(elfDirectory,file.TrimStart('\\')));
            if(!String.IsNullOrWhiteSpace(root))
            {
                string relative=file;
                while(relative.StartsWith("..\\",StringComparison.Ordinal)||relative.StartsWith(".\\",StringComparison.Ordinal))relative=relative.Substring(relative.IndexOf('\\')+1);
                if(!Path.IsPathRooted(relative))candidates.Add(Path.Combine(root,relative));
                string[] parts=relative.Split('\\');
                for(int i=1;i<parts.Length;i++)candidates.Add(Path.Combine(root,String.Join("\\",parts.Skip(i))));
            }
            foreach(string candidate in candidates)
            {
                try{string full=Path.GetFullPath(candidate);if(System.IO.File.Exists(full))return full;}
                catch(ArgumentException){}catch(NotSupportedException){}
            }
            return null;
        }
    }
}
