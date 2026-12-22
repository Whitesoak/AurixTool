using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace AurixCanProgram
{
    internal interface ICanPort : IDisposable
    {
        void Open(uint type, uint device);
        void Send(byte[] data);
        byte[] Receive(int milliseconds);
    }

    internal sealed class CanImage
    {
        public readonly byte[] Data;
        public int Blocks { get { return (Data.Length + 1023) / 1024; } }
        public CanImage(byte[] data)
        {
            if (data == null || data.Length == 0) throw new InvalidDataException("BIN is empty.");
            // The target adds 0x4000 to each 24-bit protocol address. Its app starts at A000C000.
            if (data.Length > 0xB0000) throw new InvalidDataException("BIN exceeds the application slot ending at A00BC000.");
            Data = data;
        }
        public static CanImage Load(string file)
        {
            if (!File.Exists(file) || !String.Equals(Path.GetExtension(file), ".bin", StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException("Select an existing .bin file.", file);
            using (var stream = File.OpenRead(file))
            {
                if (stream.Length == 0 || stream.Length > 0xB0000) throw new InvalidDataException("BIN size is outside the application slot ending at A00BC000.");
                var bytes = new byte[(int)stream.Length];
                int offset = 0, count;
                while (offset < bytes.Length && (count = stream.Read(bytes, offset, bytes.Length - offset)) > 0) offset += count;
                if (offset != bytes.Length) throw new EndOfStreamException("BIN changed while reading.");
                return new CanImage(bytes);
            }
        }
    }

    internal sealed class CanBootProtocol
    {
        readonly ICanPort port;
        readonly Action<string> progress;
        public CanBootProtocol(ICanPort port, Action<string> progress) { this.port = port; this.progress = progress; }

        internal static ushort Crc(byte[] bytes, int offset, int length)
        {
            ushort crc = 0xFFFF;
            for (int i = offset; i < offset + length; i++)
            {
                byte reversed = Reverse8(bytes[i]);
                crc ^= reversed;
                for (int bit = 0; bit < 8; bit++) crc = (ushort)((crc >> 1) ^ ((crc & 1) != 0 ? 0xA001 : 0));
            }
            ushort result = 0;
            for (int i = 0; i < 16; i++) { result = (ushort)((result << 1) | (crc & 1)); crc >>= 1; }
            return result;
        }
        static byte Reverse8(byte value)
        {
            byte result = 0;
            for (int i = 0; i < 8; i++) { result = (byte)((result << 1) | (value & 1)); value >>= 1; }
            return result;
        }
        static byte[] Frame(params byte[] data) { return data; }
        static bool Match(byte[] data, byte command, byte kind, byte result)
        {
            return data != null && data.Length == 8 && data[0] == command && data[1] == 1 && data[2] == kind && data[3] == 0xFF && data[7] == result;
        }
        void Exchange(byte[] request, byte command, byte kind, int timeout)
        {
            for (int retry = 0; retry < 3; retry++)
            {
                port.Send(request);
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeout);
                while (DateTime.UtcNow < deadline)
                {
                    byte[] response = port.Receive(Math.Min(100, Math.Max(1, (int)(deadline - DateTime.UtcNow).TotalMilliseconds)));
                    if (Match(response, command, kind, 0xFA)) throw new IOException("MCU rejected CAN boot command 0x" + command.ToString("X2") + ".");
                    if (Match(response, command, kind, 0xF0)) return;
                }
                progress("Retry " + (retry + 1) + "/3 for 0x" + command.ToString("X2"));
            }
            throw new TimeoutException("No MCU response to 0x" + command.ToString("X2") + ". Check bootloader, bitrate, power, wiring and CAN termination.");
        }
        public void Flash(CanImage image)
        {
            string stage="Boot handshake";
            try
            {
                progress(stage);
                Exchange(Frame(0x10,1,0xFF,0xFF,0,0,0,0),0x10,0xFF,4000);
                stage="Erase application";progress(stage);
                Exchange(Frame(0x36,1,0xFF,0xFF,0,0,0,0),0x36,0xFF,30000);
                for (int block = 0; block < image.Blocks; block++)
                {
                    int offset = block * 1024;
                    int length = Math.Min(1024, image.Data.Length - offset);
                    bool last = block == image.Blocks - 1;
                    uint address = (uint)(0x8000 + offset);
                    stage="Block "+(block+1)+"/"+image.Blocks+" @ A"+(0x0000C000+offset).ToString("X7");
                    byte kind = last ? (byte)0xFE : (byte)0xFF;
                    Exchange(Frame(0xFD,1,kind,last ? (byte)(length >> 8) : (byte)0xFF,
                        last ? (byte)length : (byte)0, (byte)(address >> 16), (byte)(address >> 8), (byte)address),0xFD,kind,4000);
                    int sequence = 0;
                    for (int i = 0; i < length; i += 7)
                    {
                        var frame = new byte[8];
                        frame[0] = (byte)sequence++;
                        Array.Copy(image.Data,offset + i,frame,1,Math.Min(7,length - i));
                        port.Send(frame);
                        if ((sequence & 15) == 0) Thread.Sleep(1);
                    }
                    ushort crc = Crc(image.Data,offset,length);
                    Exchange(Frame(0xFE,1,0xFF,0xFF,0,0,(byte)(crc >> 8),(byte)crc),0xFE,0xFF,4000);
                    progress("PROGRESS " + (block + 1) + " " + image.Blocks);
                }
                stage="Finish";progress(stage);
                Exchange(Frame(0x37,1,0xFF,0xFF,0,0,0,0),0x37,0xFF,4000);
            }
            catch(Exception error) { throw new IOException(stage+": "+error.Message,error); }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeFrame
    {
        public uint Id, Timestamp;
        public byte TimeFlag, SendType, RemoteFlag, ExternFlag, DataLen;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] Data;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)] public byte[] Reserved;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeConfig
    {
        public uint AccCode, AccMask, Reserved;
        public byte Filter, Timing0, Timing1, Mode;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeErrorInfo
    {
        public uint Code;
        public byte Capture0,Capture1,Capture2,ArbitrationLost;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeCanStatus
    {
        public byte Interrupt,Mode,Status,ArbitrationCapture,ErrorCapture,WarningLimit,ReceiveErrors,TransmitErrors;
        public uint Reserved;
    }
    internal static class Vci
    {
        [DllImport("ControlCAN.dll", SetLastError = true)] internal static extern uint VCI_OpenDevice(uint type,uint device,uint reserved);
        [DllImport("ControlCAN.dll")] internal static extern uint VCI_CloseDevice(uint type,uint device);
        [DllImport("ControlCAN.dll")] internal static extern uint VCI_InitCAN(uint type,uint device,uint channel,ref NativeConfig config);
        [DllImport("ControlCAN.dll")] internal static extern uint VCI_StartCAN(uint type,uint device,uint channel);
        [DllImport("ControlCAN.dll")] internal static extern uint VCI_ResetCAN(uint type,uint device,uint channel);
        [DllImport("ControlCAN.dll")] internal static extern uint VCI_ReadErrInfo(uint type,uint device,uint channel,out NativeErrorInfo error);
        [DllImport("ControlCAN.dll")] internal static extern uint VCI_ReadCANStatus(uint type,uint device,uint channel,out NativeCanStatus status);
        [DllImport("ControlCAN.dll")] internal static extern uint VCI_Transmit(uint type,uint device,uint channel,ref NativeFrame frame,uint count);
        [DllImport("ControlCAN.dll")] internal static extern uint VCI_Receive(uint type,uint device,uint channel,IntPtr frames,uint count,int wait);
    }
    internal sealed class ZlgCanPort : ICanPort
    {
        uint type,device,channel; bool opened; IntPtr buffer;
        byte timing0,timing1;
        public Action<string> Trace;
        readonly Queue<byte[]> pending=new Queue<byte[]>();
        const uint RequestId = 0x0C602010, ResponseId = 0x0CE01020;
        public void Open(uint deviceType,uint deviceIndex) { Open(deviceType,deviceIndex,0,0,0x1C); }
        public void Open(uint deviceType,uint deviceIndex,uint canChannel,byte rateTiming0,byte rateTiming1)
        {
            type=deviceType; device=deviceIndex;channel=canChannel;timing0=rateTiming0;timing1=rateTiming1;
            if (VCI_Open() != 1)
            {
                int native=Marshal.GetLastWin32Error();
                throw new IOException("VCI_OpenDevice failed (type " + type + ", index " + device + ", Win32 " + native + "). Check ZLG driver, USB connection and device index. If Win32=183, close other CAN applications using this adapter.");
            }
            opened=true;
            try
            {
                var config=new NativeConfig{AccCode=0,AccMask=0xFFFFFFFF,Filter=1,Timing0=timing0,Timing1=timing1,Mode=0};
                if (Vci.VCI_InitCAN(type,device,channel,ref config)!=1) throw new IOException("VCI_InitCAN failed. Check CAN channel, bitrate and ZLG device type.");
                if (Vci.VCI_StartCAN(type,device,channel)!=1) throw new IOException("VCI_StartCAN failed. Check ZLG driver and CAN channel.");
                buffer=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeFrame))*128);
            }
            catch { Dispose(); throw; }
        }
        uint VCI_Open() { return Vci.VCI_OpenDevice(type,device,0); }
        public void Send(byte[] data)
        {
            if (!opened || data==null || data.Length!=8) throw new InvalidOperationException("CAN session is closed or frame is invalid.");
            var frame=new NativeFrame{Id=RequestId,ExternFlag=1,DataLen=8,SendType=0,Data=data,Reserved=new byte[3]};
            if (Vci.VCI_Transmit(type,device,channel,ref frame,1)!=1)
            {
                NativeErrorInfo error;NativeCanStatus status;
                bool err=Vci.VCI_ReadErrInfo(type,device,channel,out error)==1;
                bool state=Vci.VCI_ReadCANStatus(type,device,channel,out status)==1;
                string detail=(err?" ErrCode=0x"+error.Code.ToString("X8"):"")+
                    (state?" TEC="+status.TransmitErrors+" REC="+status.ReceiveErrors+" ECC=0x"+status.ErrorCapture.ToString("X2"):"");
                throw new IOException("VCI_Transmit failed."+detail+" Check MCU power, CAN_H/CAN_L, termination and bitrate.");
            }
            if(Trace!=null)Trace("TX 0x"+RequestId.ToString("X8")+"  "+BitConverter.ToString(data).Replace('-',' '));
        }
        public byte[] Receive(int milliseconds)
        {
            if (!opened) throw new IOException("CAN session is closed.");
            if (pending.Count>0) return pending.Dequeue();
            uint count=Vci.VCI_Receive(type,device,channel,buffer,128,Math.Max(1,milliseconds));
            if (count==0xFFFFFFFF) throw new IOException("VCI_Receive failed. USB-CAN may be disconnected.");
            if (count>128) throw new IOException("Invalid VCI_Receive count.");
            int size=Marshal.SizeOf(typeof(NativeFrame));
            for (int i=0;i<count;i++)
            {
                var frame=(NativeFrame)Marshal.PtrToStructure(IntPtr.Add(buffer,i*size),typeof(NativeFrame));
                if (frame.Id==ResponseId && frame.ExternFlag==1 && frame.RemoteFlag==0 && frame.DataLen==8)
                {pending.Enqueue(frame.Data);if(Trace!=null)Trace("RX 0x"+ResponseId.ToString("X8")+"  "+BitConverter.ToString(frame.Data).Replace('-',' '));}
            }
            return pending.Count>0?pending.Dequeue():null;
        }
        public void Dispose()
        {
            if (opened) { opened=false; try { Vci.VCI_ResetCAN(type,device,channel); } finally { Vci.VCI_CloseDevice(type,device); } }
            if (buffer!=IntPtr.Zero) { Marshal.FreeHGlobal(buffer); buffer=IntPtr.Zero; }
            pending.Clear();
        }
    }

    internal static class Program
    {
        static int Main()
        {
            ZlgCanPort port=null;
            while (true)
            {
                string line=Console.ReadLine();
                if (line==null) break;
                try
                {
                    if (line.StartsWith("OPEN ",StringComparison.Ordinal))
                    {
                        if(port!=null)port.Dispose();port=new ZlgCanPort();
                        string[] args=line.Split(' ');
                        port.Open(UInt32.Parse(args[1]),UInt32.Parse(args[2]),args.Length>3?UInt32.Parse(args[3]):0,
                            args.Length>4?Byte.Parse(args[4]):(byte)0,args.Length>5?Byte.Parse(args[5]):(byte)0x1C);
                        port.Trace=message=>Console.WriteLine(message);Console.WriteLine("OK OPEN");
                    }
                    else if(line.StartsWith("FLASH ",StringComparison.Ordinal))
                    {
                        if(port==null)throw new IOException("Connect USB-CAN first.");
                        var image=CanImage.Load(line.Substring(6));
                        new CanBootProtocol(port,message=>Console.WriteLine(message)).Flash(image);
                        Console.WriteLine("OK FLASH");
                    }
                    else if(line=="CLOSE") { if(port!=null){port.Dispose();port=null;}Console.WriteLine("OK CLOSE"); }
                    else if(line=="QUIT") break;
                    else throw new InvalidOperationException("Unknown helper command.");
                }
                catch(Exception error) { Console.WriteLine("ERR " + error.Message.Replace('\r',' ').Replace('\n',' ')); }
            }
            if(port!=null)port.Dispose();return 0;
        }
    }
}
