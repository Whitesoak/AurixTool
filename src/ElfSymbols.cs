using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AurixDesktop
{
    public sealed class ElfFunction {public string Name;public uint Address,Size;}
    public sealed class ElfVariable
    {
        public string Name; public uint Address; public int Size; internal DebugType Type;
        public string TypeName {get{return Type==null?"类型未知（原始字节）":Type.DisplayName;}}
        public override string ToString(){return Name+"   0x"+Address.ToString("X8")+"   "+Size+" B   "+TypeName;}
    }
    public sealed class DebugType
    {
        internal uint Tag,Encoding; internal int ByteSize,BitSize,BitOffset; internal long Count=-1,Value;
        internal string Name; internal DebugType Target; internal List<DebugType> Children=new List<DebugType>();
        internal uint Reference; internal long Offset; internal int MemberOffset; internal byte[] Location;
        public int Size {get{return GetSize(0);}}
        int GetSize(int depth){if(depth>24)return 0;if(ByteSize>0)return ByteSize;if(Target==null)return 0;int size=Target.GetSize(depth+1);if(Tag==1)return Count>=0&&Count<=Int32.MaxValue/Math.Max(1,size)?(int)Count*size:0;return size;}
        public string DisplayName {get{return TypeName(0);}}
        string TypeName(int depth){if(depth>12)return "?";if(!String.IsNullOrEmpty(Name))return Name;if(Tag==15)return (Target==null?"void":Target.TypeName(depth+1))+" *";if(Tag==1)return (Target==null?"?":Target.TypeName(depth+1))+"["+Count+"]";if(Target!=null)return Target.TypeName(depth+1);return Tag==19?"struct":Tag==23?"union":"?";}
    }
    public sealed class DecodedValue
    {
        public string Field,Type,Value,Address;
    }
    public sealed class ElfSymbols
    {
        sealed class Section {public uint Name,Type,Offset,Size,Link,Entry;}
        sealed class Attribute {public uint Name,Form;}
        sealed class Abbreviation {public uint Tag;public bool Children;public List<Attribute> Attributes=new List<Attribute>();}
        readonly Dictionary<uint,DebugType> types=new Dictionary<uint,DebugType>();
        public List<ElfVariable> Variables {get;private set;}
        public List<ElfFunction> Functions {get;private set;}
        public string Warning {get;private set;}
        public string FileName {get;private set;}
        public bool HasDebugTypes {get{return types.Count>0;}}
        static void Bound(byte[] b,long offset,long size){if(offset<0||size<0||offset>b.Length-size)throw new InvalidDataException("ELF 数据越界或文件不完整。");}
        static uint U32(byte[] b,long p){Bound(b,p,4);return BitConverter.ToUInt32(b,(int)p);}
        static ushort U16(byte[] b,long p){Bound(b,p,2);return BitConverter.ToUInt16(b,(int)p);}
        static string Z(byte[] b,ref int p,int end){int begin=p;while(p<end&&b[p]!=0)p++;if(p>=end)throw new InvalidDataException("ELF 字符串未结束。");string v=Encoding.UTF8.GetString(b,begin,p-begin);p++;return v;}
        static string Z(byte[] b,uint offset){int p=checked((int)offset);Bound(b,p,1);return Z(b,ref p,b.Length);}
        public static ElfSymbols Load(string path)
        {
            return Load(path,null);
        }
        internal static ElfSymbols Load(string path,Action<int> progress)
        {
            FlashPlan.ValidateElf(path);var result=new ElfSymbols{FileName=path,Variables=new List<ElfVariable>(),Functions=new List<ElfFunction>()};
            byte[] b=File.ReadAllBytes(path);Bound(b,0,52);uint sh=U32(b,32);int count=U16(b,48),entry=U16(b,46),names=U16(b,50);
            if(entry<40||count==0||names>=count)throw new InvalidDataException("ELF 缺少节表或节表格式不支持。");Bound(b,sh,(long)entry*count);
            var sections=new List<Section>();for(int i=0;i<count;i++){long p=sh+(long)i*entry;var s=new Section{Name=U32(b,p),Type=U32(b,p+4),Offset=U32(b,p+16),Size=U32(b,p+20),Link=U32(b,p+24),Entry=U32(b,p+36)};if(s.Type!=8)Bound(b,s.Offset,s.Size);sections.Add(s);}
            byte[] sectionNames=Slice(b,sections[names]);var named=new Dictionary<string,Section>();foreach(var s in sections)named[Z(sectionNames,s.Name)]=s;
            foreach(var s in sections.Where(s=>s.Type==2))
            {
                if(s.Entry<16||s.Link>=count)throw new InvalidDataException("ELF 符号表格式无效。");byte[] strings=Slice(b,sections[(int)s.Link]);
                for(long p=s.Offset;p+16<=(long)s.Offset+s.Size;p+=s.Entry)
                {
                    uint address=U32(b,p+4),size=U32(b,p+8);ushort index=U16(b,p+14);
                    if((b[p+12]&15)==2&&index!=0&&address!=0&&size>0)result.Functions.Add(new ElfFunction{Name=Z(strings,U32(b,p)),Address=address,Size=size});
                    if((b[p+12]&15)!=1||index==0||address==0||size==0||size>8*1024*1024)continue;
                    string name=Z(strings,U32(b,p));if(name.Length>0)result.Variables.Add(new ElfVariable{Name=name,Address=address,Size=(int)size});
                }
            }
            if(named.ContainsKey(".debug_info")&&named.ContainsKey(".debug_abbrev"))
            {
                try{result.ReadDebug(Slice(b,named[".debug_info"]),Slice(b,named[".debug_abbrev"]),named.ContainsKey(".debug_str")?Slice(b,named[".debug_str"]):new byte[0],progress);}
                catch(Exception ex){if(!(ex is InvalidDataException||ex is OverflowException||ex is ArgumentException))throw;result.Warning="DWARF 部分未解析："+ex.Message+"；仍可按符号地址读取原始字节。";result.types.Clear();foreach(var v in result.Variables)v.Type=null;}
            }
            else result.Warning="ELF 无 DWARF 类型信息，按符号地址读取原始字节。";
            result.Variables=result.Variables.GroupBy(v=>v.Name+"@"+v.Address).Select(g=>g.OrderByDescending(v=>v.Type!=null).First()).OrderBy(v=>v.Name,StringComparer.OrdinalIgnoreCase).ToList();
            return result;
        }
        static byte[] Slice(byte[] b,Section s){Bound(b,s.Offset,s.Size);byte[] r=new byte[s.Size];Buffer.BlockCopy(b,(int)s.Offset,r,0,r.Length);return r;}
        static ulong Uleb(byte[] b,ref int p,int end){ulong n=0;int shift=0;for(int i=0;i<10;i++){if(p>=end)throw new InvalidDataException("DWARF LEB 越界。");byte v=b[p++];if(i==9&&(v&0x7e)!=0)throw new InvalidDataException("DWARF LEB 溢出。");n|=(ulong)(v&127)<<shift;if((v&128)==0)return n;shift+=7;}throw new InvalidDataException("DWARF LEB 过长。");}
        static long Sleb(byte[] b,ref int p,int end){long n=0;int shift=0;byte v;do{if(p>=end||shift>=64)throw new InvalidDataException("DWARF SLEB 无效。");v=b[p++];n|=(long)(v&127)<<shift;shift+=7;}while((v&128)!=0);if(shift<64&&(v&64)!=0)n|=(-1L)<<shift;return n;}
        static ulong Fixed(byte[] b,ref int p,int n,int end){if(n<0||p>end-n)throw new InvalidDataException("DWARF 字段越界。");ulong v=0;for(int i=0;i<n;i++)v|=(ulong)b[p++]<<(i*8);return v;}
        static object Form(byte[] b,ref int p,int end,uint form,uint unit,int version,byte[] strings)
        {
            switch(form)
            {
                case 1:return (long)Fixed(b,ref p,4,end);
                case 5:return (long)Fixed(b,ref p,2,end);case 6:case 0x17:return (long)Fixed(b,ref p,4,end);case 7:return unchecked((long)Fixed(b,ref p,8,end));
                case 8:return Z(b,ref p,end);case 0xb:case 0xc:return (long)Fixed(b,ref p,1,end);case 0xd:return Sleb(b,ref p,end);case 0xe:return Z(strings,(uint)Fixed(b,ref p,4,end));case 0xf:return checked((long)Uleb(b,ref p,end));
                case 0x10:return (long)Fixed(b,ref p,4,end);case 0x11:return (long)unit+(long)Fixed(b,ref p,1,end);case 0x12:return (long)unit+(long)Fixed(b,ref p,2,end);case 0x13:return (long)unit+(long)Fixed(b,ref p,4,end);case 0x14:return checked((long)unit+(long)Fixed(b,ref p,8,end));case 0x15:return checked((long)unit+(long)Uleb(b,ref p,end));
                case 0x16:return Form(b,ref p,end,(uint)Uleb(b,ref p,end),unit,version,strings);case 0x19:return 1L;
                case 3:case 4:case 9:case 0xa:case 0x18:
                    int length=checked((int)(form==3?Fixed(b,ref p,2,end):form==4?Fixed(b,ref p,4,end):form==0xa?Fixed(b,ref p,1,end):Uleb(b,ref p,end)));
                    if(p>end-length)throw new InvalidDataException("DWARF 表达式越界。");byte[] data=new byte[length];Buffer.BlockCopy(b,p,data,0,length);p+=length;return data;
                default:throw new InvalidDataException("不支持 DWARF form 0x"+form.ToString("X"));
            }
        }
        static bool Wanted(uint tag){return new uint[]{1,4,13,15,19,22,23,33,36,38,40,52,53,55}.Contains(tag);}
        void ReadDebug(byte[] info,byte[] abbrev,byte[] strings,Action<int> progress)
        {
            var tables=new Dictionary<uint,Dictionary<uint,Abbreviation>>();var debugVariables=new List<DebugType>();int p=0;
            int nextReport=0;
            while(p<info.Length)
            {
                if(progress!=null&&p>=nextReport){progress((int)(100L*p/info.Length));nextReport=p+Math.Max(1,info.Length/100);}
                uint unit=(uint)p,length=(uint)Fixed(info,ref p,4,info.Length);if(length==0)continue;if(length==uint.MaxValue)throw new InvalidDataException("暂不支持 DWARF64。");int end=checked(p+(int)length);Bound(info,p,length);
                int version=(int)Fixed(info,ref p,2,end);uint tableOffset=(uint)Fixed(info,ref p,4,end);int addressSize=(int)Fixed(info,ref p,1,end);
                if(version<2||version>4||addressSize!=4)throw new InvalidDataException("需要 32 位 DWARF 2/3/4 调试信息。");
                Dictionary<uint,Abbreviation> table;if(!tables.TryGetValue(tableOffset,out table))
                {
                    int a=checked((int)tableOffset);table=new Dictionary<uint,Abbreviation>();while(a<abbrev.Length){uint code=(uint)Uleb(abbrev,ref a,abbrev.Length);if(code==0)break;var item=new Abbreviation{Tag=(uint)Uleb(abbrev,ref a,abbrev.Length)};item.Children=Fixed(abbrev,ref a,1,abbrev.Length)!=0;while(true){uint name=(uint)Uleb(abbrev,ref a,abbrev.Length),form=(uint)Uleb(abbrev,ref a,abbrev.Length);if(name==0&&form==0)break;item.Attributes.Add(new Attribute{Name=name,Form=form});}table.Add(code,item);}tables.Add(tableOffset,table);
                }
                var stack=new Stack<DebugType>();
                while(p<end)
                {
                    uint offset=(uint)p,code=(uint)Uleb(info,ref p,end);if(code==0){if(stack.Count>0)stack.Pop();continue;}
                    Abbreviation spec;if(!table.TryGetValue(code,out spec))throw new InvalidDataException("DWARF 缩写缺失。");DebugType node=Wanted(spec.Tag)?new DebugType{Tag=spec.Tag,Offset=offset}:null;
                    foreach(var a in spec.Attributes)
                    {
                        object value=Form(info,ref p,end,a.Form,unit,version,strings);if(node==null)continue;
                        long n=value is long?(long)value:0;
                        switch(a.Name){case 3:node.Name=value as string;break;case 0xb:node.ByteSize=checked((int)n);break;case 0xc:node.BitOffset=(int)n;break;case 0xd:node.BitSize=(int)n;break;case 0x49:node.Reference=(uint)n;break;case 0x3e:node.Encoding=(uint)n;break;case 0x1c:node.Value=n;break;case 0x37:node.Count=n;break;case 0x2f:node.Count=n+1;break;
                            case 2:node.Location=value as byte[];break;
                            case 0x38:if(value is long)node.MemberOffset=checked((int)n);else{byte[] expr=value as byte[];if(expr!=null&&expr.Length>0&&expr[0]==0x23){int q=1;node.MemberOffset=checked((int)Uleb(expr,ref q,expr.Length));}else node.MemberOffset=-1;}break;}
                    }
                    if(node!=null){types.Add(offset,node);if(stack.Count>0&&stack.Peek()!=null)stack.Peek().Children.Add(node);if(node.Tag==52)debugVariables.Add(node);}
                    if(spec.Children)stack.Push(node);
                }
            }
            foreach(var t in types.Values){DebugType target;if(t.Reference!=0&&types.TryGetValue(t.Reference,out target))t.Target=target;if(t.Tag==1){var bounds=t.Children.Where(c=>c.Tag==33).ToList();if(bounds.Count==1)t.Count=bounds[0].Count;}}
            var byAddress=Variables.GroupBy(v=>v.Address).ToDictionary(g=>g.Key,g=>g.ToList());
            foreach(var t in debugVariables)
            {
                if(t.Location==null||t.Location.Length!=5||t.Location[0]!=3||t.Target==null)continue;uint address=BitConverter.ToUInt32(t.Location,1);int size=t.Target.Size;if(address==0||size<=0||size>8*1024*1024)continue;
                List<ElfVariable> existing;if(byAddress.TryGetValue(address,out existing)){foreach(var v in existing)if(v.Size==size)v.Type=t.Target;}
                if(!String.IsNullOrEmpty(t.Name)&&(!byAddress.ContainsKey(address)||!byAddress[address].Any(v=>v.Name==t.Name)))Variables.Add(new ElfVariable{Name=t.Name,Address=address,Size=size,Type=t.Target});
            }
        }
        public DebugType FindType(string name){return types.Values.FirstOrDefault(t=>t.Name==name&&t.Size>0&&t.Tag!=52);}
        public List<string> SearchExpressions(string query,int maxResults)
        {
            var matches=new List<string>();
            if(String.IsNullOrWhiteSpace(query)||maxResults<1)return matches;
            query=query.Trim();
            bool fullPath=query.IndexOf('.')>=0||query.IndexOf('[')>=0;
            var candidates=fullPath?Variables.Where(v=>query.StartsWith(v.Name+".",StringComparison.OrdinalIgnoreCase)||
                query.StartsWith(v.Name+"[",StringComparison.OrdinalIgnoreCase)||query.Equals(v.Name,StringComparison.OrdinalIgnoreCase)):
                Variables.AsEnumerable();
            foreach(var variable in candidates)
            {
                if(variable.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)matches.Add(variable.Name);
                if(matches.Count>=maxResults)break;
                if(variable.Type==null||variable.Size<1||variable.Size>65536)continue;
                foreach(var row in Decode(variable,new byte[variable.Size],16384))
                {
                    if(row.Field.Equals(variable.Name,StringComparison.OrdinalIgnoreCase))continue;
                    if(row.Field.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
                    matches.Add(row.Field);
                    if(matches.Count>=maxResults)break;
                }
                if(matches.Count>=maxResults)break;
            }
            return matches;
        }
        static uint CodeAddress(uint address){return address>=0xA0000000&&address<0xA0500000?address-0x20000000:address;}
        public string FunctionAt(uint address)
        {
            uint normalized=CodeAddress(address);var function=Functions.Where(f=>normalized>=CodeAddress(f.Address)&&(ulong)normalized<(ulong)CodeAddress(f.Address)+f.Size).OrderBy(f=>f.Size).FirstOrDefault();
            return function==null?"ELF 中未找到覆盖此地址的函数":function.Name+" + 0x"+(normalized-CodeAddress(function.Address)).ToString("X");
        }
        public static List<DecodedValue> Decode(ElfVariable variable,byte[] data)
        {
            return Decode(variable,data,512);
        }
        public static List<DecodedValue> Decode(ElfVariable variable,byte[] data,int maxRows)
        {
            if(data.Length!=variable.Size)throw new ArgumentException("变量读取长度与 ELF 不一致。");
            if(maxRows<1)throw new ArgumentOutOfRangeException("maxRows");
            var rows=new List<DecodedValue>();DecodeType(variable.Type,variable.Name,variable.Address,data,0,0,rows,maxRows);return rows;
        }
        static void DecodeType(DebugType type,string name,uint address,byte[] bytes,int at,int depth,List<DecodedValue> rows,int maxRows)
        {
            if(rows.Count>=maxRows)return;if(depth>12){rows.Add(new DecodedValue{Field=name,Value="嵌套超过预览上限"});return;}
            if(type==null){rows.Add(new DecodedValue{Field=name,Address="0x"+address.ToString("X8"),Type="raw",Value=BitConverter.ToString(bytes.Take(128).ToArray()).Replace('-',' ')+(bytes.Length>128?" …":"")});return;}
            var actual=type;int unwrap=0;while(actual.Target!=null&&(actual.Tag==22||actual.Tag==38||actual.Tag==53||actual.Tag==55)&&unwrap++<24)actual=actual.Target;
            int size=actual.Size;if(at<0||size<0||at>bytes.Length-size){rows.Add(new DecodedValue{Field=name,Value="类型边界无效"});return;}
            if(actual.Tag==19||actual.Tag==23)
            {
                foreach(var member in actual.Children.Where(c=>c.Tag==13))
                {
                    string field=name+"."+(member.Name??"<匿名>");if(member.MemberOffset<0){rows.Add(new DecodedValue{Field=field,Value="不支持成员位置表达式"});continue;}
                    int offset=checked(at+member.MemberOffset);uint memberAddress=checked(address+(uint)member.MemberOffset);
                    if(member.BitSize>0&&member.Target!=null&&member.Target.Size<=8&&offset<=bytes.Length-member.Target.Size)
                    {
                        int shift=member.Target.Size*8-member.BitOffset-member.BitSize;string value="不支持位域布局";
                        if(shift>=0&&member.BitSize<64){ulong raw=Unsigned(bytes,offset,member.Target.Size);value=((raw>>shift)&((1UL<<member.BitSize)-1)).ToString(CultureInfo.InvariantCulture);}
                        rows.Add(new DecodedValue{Field=field,Type=member.Target.DisplayName+":"+member.BitSize,Address="0x"+memberAddress.ToString("X8"),Value=value});
                    }
                    else DecodeType(member.Target,field,memberAddress,bytes,offset,depth+1,rows,maxRows);
                }
                return;
            }
            if(actual.Tag==1&&actual.Target!=null&&actual.Target.Size>0&&actual.Count>=0)
            {
                for(int i=0;i<Math.Min(actual.Count,128)&&rows.Count<maxRows;i++)DecodeType(actual.Target,name+"["+i+"]",checked(address+(uint)(i*actual.Target.Size)),bytes,checked(at+i*actual.Target.Size),depth+1,rows,maxRows);
                if(actual.Count>128&&rows.Count<maxRows)rows.Add(new DecodedValue{Field=name,Value="数组仅预览前 128 项，完整内容可导出"});return;
            }
            string text;ulong rawValue=size<=8?Unsigned(bytes,at,size):0;
            if(actual.Tag==15)text="0x"+rawValue.ToString("X8");
            else if(actual.Tag==4){var e=actual.Children.FirstOrDefault(c=>c.Tag==40&&unchecked((ulong)c.Value)==rawValue);text=rawValue+ (e==null?"":" ("+e.Name+")");}
            else if(actual.Encoding==4&&size==4)text=BitConverter.ToSingle(bytes,at).ToString("R",CultureInfo.InvariantCulture);
            else if(actual.Encoding==4&&size==8)text=BitConverter.ToDouble(bytes,at).ToString("R",CultureInfo.InvariantCulture);
            else if((actual.Encoding==5||actual.Encoding==6)&&size>0&&size<=8){long signed=unchecked((long)(rawValue<<(64-size*8)))>>(64-size*8);text=signed.ToString(CultureInfo.InvariantCulture);}
            else if((actual.Encoding==2||actual.Encoding==7||actual.Encoding==8)&&size<=8)text=rawValue.ToString(CultureInfo.InvariantCulture);
            else text=BitConverter.ToString(bytes,at,Math.Min(size,64)).Replace('-',' ')+(size>64?" …":"");
            rows.Add(new DecodedValue{Field=name,Address="0x"+address.ToString("X8"),Type=type.DisplayName,Value=text});
        }
        static ulong Unsigned(byte[] bytes,int offset,int size){ulong value=0;for(int i=0;i<size;i++)value|=(ulong)bytes[offset+i]<<(8*i);return value;}
    }
}
