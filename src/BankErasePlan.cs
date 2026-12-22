using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace AurixDesktop
{
    public static class BankErasePlan
    {
        public static FlashStep Create(Preferences settings,string logRoot,string stamp)
        {
            if(String.Equals(settings.EraseBank,"All",StringComparison.OrdinalIgnoreCase))
            {
                if(!File.Exists(settings.Flasher))throw new FileNotFoundException("AURIXFlasher.exe is missing.",settings.Flasher);
                Directory.CreateDirectory(logRoot);
                string allLog=Path.Combine(logRoot,"erase-all-"+stamp+".xml");
                return new FlashStep{Name="Erase All Flash",Log=allLog,RequireEraseStage=true,
                    Arguments=new List<string>{"-id",settings.DasPort.ToString(CultureInfo.InvariantCulture),"-erase","all","-prog","off","-ver","off","-ucb","off","-connect","6","-start","off","-log",allLog}};
            }
            bool data=String.Equals(settings.EraseBank,"DFlash0",StringComparison.OrdinalIgnoreCase);
            if(!data&&!String.Equals(settings.EraseBank,"PFlash0",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Select PFlash0, DFlash0 or All.");
            uint address=data?0xAF000000u:0xA0000000u;
            int length=data?0x20000:0x200000;
            int sectorSize=data?0x1000:0x4000;
            ValidateSectors(settings.Flasher,address,length,sectorSize,data);
            Directory.CreateDirectory(logRoot);
            string prefix=data?"erase-dflash0-":"erase-pflash0-";
            string hex=Path.Combine(logRoot,prefix+stamp+".hex");
            string xml=Path.Combine(logRoot,prefix+stamp+".xml");
            // -erase on operates on sectors covered by loaded HEX. No programming or verification follows.
            // FF bytes cover every sector in the selected bank, including empty ones.
            byte[] all=new byte[length];for(int i=0;i<all.Length;i++)all[i]=0xFF;
            File.WriteAllText(hex,MemoryDump.IntelHex(address,all),Encoding.ASCII);
            return new FlashStep{Name=data?"Erase DFlash0":"Erase PFlash0",Log=xml,DflashProfile=data,RequireEraseStage=true,
                Arguments=new List<string>{"-id",settings.DasPort.ToString(CultureInfo.InvariantCulture),"-hex",hex,"-erase","on","-prog","off","-ver","off","-ucb","off","-connect","6","-start","off","-log",xml}};
        }

        static void ValidateSectors(string executable,uint address,int length,int sectorSize,bool data)
        {
            if(!File.Exists(executable))throw new FileNotFoundException("AURIXFlasher.exe is missing.",executable);
            string config=Path.Combine(Path.GetDirectoryName(executable),"DeviceConfigs","TC36x_A_step.json");
            var json=new JavaScriptSerializer();
            var device=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(config,Encoding.UTF8));
            var memories=((IEnumerable)device["memory"]).Cast<Dictionary<string,object>>();
            var bank=memories.Single(m=>(string)m["memoryName"]==(data?"DataFlash":"ProgramFlash"));
            var sectors=((IEnumerable)bank["logicalSectors"]).Cast<Dictionary<string,object>>().ToArray();
            for(ulong at=address;at<(ulong)address+(uint)length;at+=(uint)sectorSize)
            {
                var sector=sectors.SingleOrDefault(s=>Convert.ToUInt32((string)s["sectorStartAddress"],16)==at);
                if(sector==null||(bool)sector["restricted"]||Convert.ToUInt32((string)sector["sectorEndAddress"],16)!=at+(uint)sectorSize-1)
                    throw new InvalidDataException("Bank sector map differs from TC36x. Erase aborted before connection at 0x"+at.ToString("X8"));
            }
        }
    }
}
