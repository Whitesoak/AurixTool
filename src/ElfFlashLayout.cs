using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AurixDesktop
{
    public sealed class ElfFlashRange
    {
        public string Bank;
        public uint Start,Length;
        public string Description { get { return "0x"+Start.ToString("X8")+"–0x"+((ulong)Start+Length-1).ToString("X8")+" · "+Length+" B"; } }
    }

    public static class ElfFlashLayout
    {
        static uint U32(byte[] bytes,long offset)
        {
            if(offset<0||offset>bytes.Length-4)throw new InvalidDataException("ELF address table is incomplete.");
            return BitConverter.ToUInt32(bytes,(int)offset);
        }
        static ushort U16(byte[] bytes,long offset)
        {
            if(offset<0||offset>bytes.Length-2)throw new InvalidDataException("ELF address table is incomplete.");
            return BitConverter.ToUInt16(bytes,(int)offset);
        }
        static uint Physical(uint address)
        {
            // TriCore cached PFlash (0x8...) and uncached PFlash (0xA...) aliases.
            if(address>=0x80000000&&address<0x81000000)return address+0x20000000;
            return address;
        }
        static void Add(List<ElfFlashRange> result,uint address,uint size)
        {
            if(size==0)return;
            ulong first=Physical(address),last=first+size;
            foreach(var bank in new[]{new{ Name="PFlash0",Start=0xA0000000UL,End=0xA0200000UL },
                                       new{ Name="DFlash0",Start=0xAF000000UL,End=0xAF020000UL }})
            {
                ulong from=Math.Max(first,bank.Start),to=Math.Min(last,bank.End);
                if(from<to)result.Add(new ElfFlashRange{Bank=bank.Name,Start=(uint)from,Length=(uint)(to-from)});
            }
        }
        public static List<ElfFlashRange> Read(string path)
        {
            FlashPlan.ValidateElf(path);
            byte[] bytes=File.ReadAllBytes(path);
            uint table=U32(bytes,28);int entry=U16(bytes,42),count=U16(bytes,44);
            if(count>0&&entry<32)throw new InvalidDataException("ELF program header size is invalid.");
            if((long)table+(long)entry*count>bytes.Length)throw new InvalidDataException("ELF program headers are incomplete.");
            var result=new List<ElfFlashRange>();
            for(int i=0;i<count;i++)
            {
                long at=(long)table+(long)i*entry;
                if(U32(bytes,at)!=1)continue;
                uint offset=U32(bytes,at+4),virtualAddress=U32(bytes,at+8),physicalAddress=U32(bytes,at+12),size=U32(bytes,at+16);
                if((ulong)offset+size>(ulong)bytes.Length)throw new InvalidDataException("ELF load segment exceeds file length.");
                uint address=physicalAddress==0?virtualAddress:physicalAddress;
                Add(result,address,size);
            }
            return result.OrderBy(x=>x.Bank).ThenBy(x=>x.Start).ToList();
        }
    }
}
