using System;
using System.Globalization;

namespace AurixDesktop
{
    // A deliberately small expression grammar: ELF symbol/member names, numbers, (), + - * /.
    public sealed class DebugExpression
    {
        readonly string text;
        readonly Func<string,string> resolve;
        int position;
        DebugExpression(string value,Func<string,string> lookup){text=value??"";resolve=lookup;}
        public static bool TryEvaluate(string text,Func<string,string> resolve,out string value)
        {
            value=null;
            try
            {
                var parser=new DebugExpression(text,resolve);
                double result=parser.Sum();parser.Space();
                if(parser.position!=parser.text.Length||Double.IsNaN(result)||Double.IsInfinity(result))return false;
                value=Math.Abs(result-Math.Round(result))<0.00000001?Math.Round(result).ToString("0",CultureInfo.InvariantCulture):result.ToString("G12",CultureInfo.InvariantCulture);
                return true;
            }
            catch(FormatException){return false;}
            catch(OverflowException){return false;}
            catch(DivideByZeroException){return false;}
        }
        void Space(){while(position<text.Length&&Char.IsWhiteSpace(text[position]))position++;}
        bool Take(char c){Space();if(position>=text.Length||text[position]!=c)return false;position++;return true;}
        double Sum()
        {
            double value=Product();
            while(true){if(Take('+'))value+=Product();else if(Take('-'))value-=Product();else return value;}
        }
        double Product()
        {
            double value=Atom();
            while(true){if(Take('*'))value*=Atom();else if(Take('/')){double divisor=Atom();if(divisor==0)throw new DivideByZeroException();value/=divisor;}else return value;}
        }
        double Atom()
        {
            Space();if(Take('+'))return Atom();if(Take('-'))return -Atom();
            if(Take('(')){double value=Sum();if(!Take(')'))throw new FormatException();return value;}
            if(position>=text.Length)throw new FormatException();
            int begin=position;
            if(Char.IsLetter(text[position])||text[position]=='_')
            {
                position++;while(position<text.Length&&(Char.IsLetterOrDigit(text[position])||text[position]=='_'||text[position]=='.'||text[position]=='['||text[position]==']'))position++;
                string value=resolve(text.Substring(begin,position-begin));
                if(value==null)throw new FormatException();
                return Number(value);
            }
            if(Char.IsDigit(text[position]))
            {
                position++;if(text[begin]=='0'&&position<text.Length&&(text[position]=='x'||text[position]=='X'))
                {position++;while(position<text.Length&&Uri.IsHexDigit(text[position]))position++;}
                else while(position<text.Length&&(Char.IsDigit(text[position])||text[position]=='.'))position++;
                return Number(text.Substring(begin,position-begin));
            }
            throw new FormatException();
        }
        static double Number(string value)
        {
            value=value.Trim();int enumName=value.IndexOf(" (");if(enumName>0)value=value.Substring(0,enumName);
            if(value.StartsWith("0x",StringComparison.OrdinalIgnoreCase))return UInt64.Parse(value.Substring(2),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
            double number;if(Double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out number))return number;
            throw new FormatException();
        }
    }
}
