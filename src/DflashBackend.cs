using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace AurixDesktop
{
    // AURIXFlasher 3.0.16 initializes sector addresses only for names containing "ProgramFlash".
    // Its DataFlash JSON sector strings therefore retain zero numeric addresses and are silently skipped.
    // Use an isolated, DFlash-only profile that enters both initialization branches. All physical addresses,
    // sector geometry, FLAX firmware, binaries, UCB-off option and the original installation remain unchanged.
    public static class DflashBackend
    {
        public static string Prepare(string original,string work)
        {
            string source=Path.GetDirectoryName(Path.GetFullPath(original)),target=Path.Combine(work,"dflash-backend");
            var json=new JavaScriptSerializer();string config=Path.Combine(source,"DeviceConfigs","TC36x_A_step.json");
            var device=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(config,Encoding.UTF8));
            var memory=((IEnumerable)device["memory"]).Cast<Dictionary<string,object>>().ToList();
            var flash=memory.Single(m=>(string)m["memoryName"]=="DataFlash");
            if((string)flash["memoryStartAddress"]!="0xAF000000"||(string)flash["memoryEndAddress"]!="0xAF01FFFF")throw new InvalidDataException("DFlash 配置范围与 TC36x 不一致，未执行编程。");
            var sectors=((IEnumerable)flash["logicalSectors"]).Cast<Dictionary<string,object>>().ToList();
            if((string)sectors[0]["sectorStartAddress"]!="0xAF000000"||(string)sectors[0]["sectorEndAddress"]!="0xAF000FFF")throw new InvalidDataException("DFlash 首扇区不是预期的 4 KB，未执行编程。");
            // Keep the genuine physical-sector size (128 KB) and all logical-sector sizes (4 KB).
            flash["memoryName"]="ProgramFlashDataFlash";flash["memoryStartCachedAddress"]=flash["memoryStartAddress"];flash["memoryEndCachedAddress"]=flash["memoryEndAddress"];
            device["memory"]=memory.Where(m=>(bool)m["isSRAM"]||Object.ReferenceEquals(m,flash)).ToArray();
            Directory.CreateDirectory(target);foreach(string file in Directory.GetFiles(source))File.Copy(file,Path.Combine(target,Path.GetFileName(file)),true);
            foreach(string name in new[]{"DeviceConfigs","license","operationsBeforeFlash"}){string folder=Path.Combine(source,name);if(Directory.Exists(folder))CopyDirectory(folder,Path.Combine(target,name));}
            File.WriteAllText(Path.Combine(target,"DeviceConfigs","TC36x_A_step.json"),json.Serialize(device),Encoding.UTF8);
            File.WriteAllText(Path.Combine(target,"profile-note.txt"),"Isolated TC36x DFlash-only compatibility profile for AURIXFlasher 3.0.16.\r\nOriginal binary and FLAX unchanged; original vendor configuration unchanged.\r\nDataFlash participates in the ProgramFlash sector-initialization branch; genuine DFlash addresses and geometry retained.\r\nOnly used for generated, backed-up DFlash sector HEX, never for Boot/App images.\r\n",Encoding.UTF8);
            return Path.Combine(target,Path.GetFileName(original));
        }
        static void CopyDirectory(string source,string target){Directory.CreateDirectory(target);foreach(string file in Directory.GetFiles(source))File.Copy(file,Path.Combine(target,Path.GetFileName(file)),true);foreach(string folder in Directory.GetDirectories(source)){if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)==0)CopyDirectory(folder,Path.Combine(target,Path.GetFileName(folder)));}}
    }
}
