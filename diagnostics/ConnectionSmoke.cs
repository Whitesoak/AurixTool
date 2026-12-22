using System;
using System.IO;
using System.Web.Script.Serialization;
using AurixDesktop;

static class ConnectionSmoke
{
    static int Main(string[] args)
    {
        try
        {
            if(args.Length>0&&args[0]=="--scan")
            {
                McdMemoryReader.ConfiguredLibrary=args.Length>1?args[1]:"";
                using(var reader=new McdMemoryReader())
                    Console.WriteLine(new JavaScriptSerializer().Serialize(reader.ScanServices()));
                return 0;
            }
            var settings=new PreferenceStore(Paths.Settings).Load();
            McdMemoryReader.ConfiguredLibrary=settings.DasLibrary;
            McdMemoryReader.ConfiguredServerName=settings.DasServerName;
            McdMemoryReader.ConfiguredServerHardware=settings.DasServerHardware;
            int port=args.Length==0?settings.DasPort:Int32.Parse(args[0]);
            Console.WriteLine("Configured DAS index: "+port);
            using(var reader=new McdMemoryReader())
            {
                reader.Trace=Console.WriteLine;
                reader.Connect(port);
                uint state=reader.QueryState();
                Console.WriteLine(reader.Description);
                Console.WriteLine("CPU0 state="+state+" (1=running, 3=halted)");
                reader.Disconnect();
                return state==1||state==3?0:2;
            }
        }
        catch(Exception error){Console.WriteLine(error.GetType().FullName+": "+error.Message);return 1;}
    }
}
