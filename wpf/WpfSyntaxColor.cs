using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace AurixDesktop
{
    internal sealed class SourceColorSpan
    {
        public int Start,Length;
        public Brush Color;
        public SourceColorSpan(int start,int length,Brush color){Start=start;Length=length;Color=color;}
    }

    internal static class WpfSyntaxColor
    {
        public static readonly Brush Comment=WpfUi.Brush("#6A9955");
        public static readonly Brush String=WpfUi.Brush("#CE9178");
        public static readonly Brush Number=WpfUi.Brush("#B5CEA8");
        public static readonly Brush Keyword=WpfUi.Brush("#C586C0");
        public static readonly Brush Type=WpfUi.Brush("#4EC9B0");
        public static readonly Brush Function=WpfUi.Brush("#DCDCAA");
        public static readonly Brush Variable=WpfUi.Brush("#9CDCFE");
        public static readonly Brush Macro=WpfUi.Brush("#D7BA7D");
        public static readonly Brush Directive=WpfUi.Brush("#569CD6");

        static readonly HashSet<string> ControlWords=new HashSet<string>(StringComparer.Ordinal){
            "if","else","for","while","do","switch","case","default","break","continue","return","goto","sizeof","alignof","_Alignof","try","catch","throw","new","delete"};
        static readonly HashSet<string> TypeWords=new HashSet<string>(StringComparer.Ordinal){
            "void","char","short","int","long","float","double","signed","unsigned","bool","boolean","_Bool",
            "uint8","uint16","uint32","uint64","sint8","sint16","sint32","sint64","uint8_t","uint16_t","uint32_t","uint64_t",
            "int8_t","int16_t","int32_t","int64_t","size_t","Std_ReturnType"};
        static readonly HashSet<string> OtherWords=new HashSet<string>(StringComparer.Ordinal){
            "const","volatile","static","extern","inline","register","auto","restrict","typedef","struct","union","enum","class","public","private","protected","template","namespace","using","virtual","override","true","false","nullptr","NULL"};

        public static List<SourceColorSpan>[] Parse(string[] lines)
        {
            var result=new List<SourceColorSpan>[lines.Length];
            bool blockComment=false;
            for(int line=0;line<lines.Length;line++)result[line]=ParseLine(lines[line]??"",ref blockComment);
            return result;
        }

        static List<SourceColorSpan> ParseLine(string text,ref bool blockComment)
        {
            var spans=new List<SourceColorSpan>();
            int length=text.Length,index=0;
            bool expectType=false,expectMacro=false;
            int first=0;while(first<length&&Char.IsWhiteSpace(text[first]))first++;
            if(first<length&&text[first]=='#')
            {
                int end=first+1;while(end<length&&Char.IsWhiteSpace(text[end]))end++;
                int wordStart=end;while(end<length&&IsWord(text[end]))end++;
                Add(spans,first,end-first,Directive);
                string directive=text.Substring(wordStart,end-wordStart);
                expectMacro=directive=="define"||directive=="ifdef"||directive=="ifndef"||directive=="undef";
                index=end;
                if(directive=="include")
                {
                    while(index<length&&Char.IsWhiteSpace(text[index]))index++;
                    if(index<length&&text[index]=='<')
                    {
                        int close=text.IndexOf('>',index+1);if(close>=0)
                        {Add(spans,index,close+1-index,String);index=close+1;}
                    }
                }
            }
            while(index<length)
            {
                if(blockComment)
                {
                    int end=text.IndexOf("*/",index,StringComparison.Ordinal);
                    if(end<0){Add(spans,index,length-index,Comment);break;}
                    Add(spans,index,end+2-index,Comment);index=end+2;blockComment=false;continue;
                }
                if(index+1<length&&text[index]=='/'&&text[index+1]=='/')
                {Add(spans,index,length-index,Comment);break;}
                if(index+1<length&&text[index]=='/'&&text[index+1]=='*')
                {blockComment=true;continue;}
                if(text[index]=='"'||text[index]=='\'')
                {
                    char quote=text[index];int start=index++;
                    while(index<length)
                    {
                        if(text[index]=='\\'){index=Math.Min(length,index+2);continue;}
                        if(text[index++]==quote)break;
                    }
                    Add(spans,start,index-start,String);continue;
                }
                if(Char.IsDigit(text[index])||(text[index]=='.'&&index+1<length&&Char.IsDigit(text[index+1])))
                {
                    int start=index++;
                    while(index<length&&(IsWord(text[index])||text[index]=='.'))index++;
                    Add(spans,start,index-start,Number);continue;
                }
                if(IsIdentifierStart(text[index]))
                {
                    int start=index++;
                    while(index<length&&IsWord(text[index]))index++;
                    string word=text.Substring(start,index-start);
                    Brush color;
                    if(expectMacro){color=Macro;expectMacro=false;}
                    else if(TypeWords.Contains(word)||word.EndsWith("_t",StringComparison.Ordinal)||expectType){color=Type;expectType=false;}
                    else if(ControlWords.Contains(word)){color=Keyword;}
                    else if(OtherWords.Contains(word)){color=Directive;expectType=word=="struct"||word=="union"||word=="enum"||word=="class";}
                    else if(IsMacro(word)){color=Macro;}
                    else
                    {
                        int next=index;while(next<length&&Char.IsWhiteSpace(text[next]))next++;
                        color=next<length&&text[next]=='('?Function:Variable;
                    }
                    Add(spans,start,index-start,color);continue;
                }
                index++;
            }
            return spans;
        }
        static bool IsIdentifierStart(char value){return Char.IsLetter(value)||value=='_';}
        static bool IsWord(char value){return Char.IsLetterOrDigit(value)||value=='_';}
        static bool IsMacro(string value)
        {
            if(value.Length<2)return false;
            bool letter=false;
            foreach(char ch in value)
            {
                if(Char.IsLetter(ch)){letter=true;if(!Char.IsUpper(ch))return false;}
                else if(!Char.IsDigit(ch)&&ch!='_')return false;
            }
            return letter;
        }
        static void Add(List<SourceColorSpan> spans,int start,int length,Brush color)
        {if(length>0)spans.Add(new SourceColorSpan(start,length,color));}
    }
}
