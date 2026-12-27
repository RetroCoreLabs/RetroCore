using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using static RetroCore.Machines.ND100.Utilities.FileLoader.BPUN;

namespace RetroCore.Machines.ND100.Utilities.FileLoader
{
    public class PROG
    {
        // PROG file format: http://www.ndwiki.org/wiki/PROG_File_Format

        public uint StartAddress { get; internal set; }

        public uint RestartAddress { get; internal set; }

        public uint FirstAddressBank1 { get; internal set; }
        public uint LastAddressBank1 { get; internal set; }

        public uint FirstAddressBank2 { get; internal set; }
        public uint LastAddressBank2 { get; internal set; }

        public long FileSize { get; internal set; }
        /// <summary>
        /// Number of memory banks used
        /// </summary>
        public int Banks { get; set; }

        public Stream Code;

        public bool LoadPROG(string fileName)
        {
            // Load file into decoded structure with metdatdata.
            // WORD arry should be ready to be read by caller (if successfull) to inserto into RAM or otherwise manipulate data
            if (!File.Exists(fileName))
            {
                Logger.Dbg($"LoadPROG: File doesnt exist [{fileName}]", Logger.LogLevel.Error);
                return false;
            }


            FileStream fs = new FileStream(fileName, FileMode.Open, FileAccess.Read);

            return LoadStream(fs);
        }

        public bool LoadPROG(byte[] data)
        {

            if (data is null)
            {
                Logger.Dbg($"LoadPROG: No data", Logger.LogLevel.Error);
                return false;
            }


            // Load file into decoded structure with metdatdata.
            // WORD arry should be ready to be read by caller (if successfull) to inserto into RAM or otherwise manipulate data
            MemoryStream ms = new MemoryStream(data);

            return LoadStream(ms);
        }
        public bool LoadPROG(Stream stream)
        {
            if (stream is null)
            {
                Logger.Dbg($"LoadPROG: No data", Logger.LogLevel.Error);
                return false;
            }

            return LoadStream(stream);
        }


        public int ReadWord(Stream s)
        {
            int w = 0;
            int b = 0;


            b = s.ReadByte();
            if (b < 0) return -1;
            w = b << 8;


            b = s.ReadByte();
            if (b < 0) return -1;
            w |= (byte)b;

            return w;
        }

        internal bool LoadStream(Stream progStream)
        {


            Code = progStream;

            byte lo, hi;


            // Read Header 256*16 bit = 512 bytes
            progStream.Seek(0, SeekOrigin.Begin);

            FileSize = progStream.Length;

            if (FileSize <513)
            {
                Logger.Dbg($"Filesize to small, minimum 512 bytes. Length = {FileSize}");
                return false;
            }

            int tmp = ReadWord(progStream);
            if (tmp< 0) return false;
            StartAddress = (uint)tmp;

            tmp = ReadWord(progStream);
            if (tmp < 0) return false;

            RestartAddress = (uint)tmp;

            tmp = ReadWord(progStream);
            if (tmp < 0) return false;

            FirstAddressBank1 = (uint)tmp;

            tmp = ReadWord(progStream);
            if (tmp < 0) return false;
            LastAddressBank1 = (uint)tmp;

            tmp = ReadWord(progStream);
            if (tmp < 0) return false;
            FirstAddressBank2 = (uint)tmp;

            tmp = ReadWord(progStream);
            if (tmp < 0) return false;
            LastAddressBank2 = (uint)tmp;



            if ((FirstAddressBank2 == 0xFFFF) && (LastAddressBank2 == 0x00))
            {
                Banks = 1;
            }
            else
            {
                Banks = 2;

            }

            // Logged by caller.
            //Logger.Dbg($"StartAddress   : {Numeric.Num2Str(StartAddress)}");
            //Logger.Dbg($"RestartAddress : {Numeric.Num2Str(RestartAddress)}");
            //Logger.Dbg("");
            //Logger.Dbg($"Program (LOW)  : {Numeric.Num2Str(FirstAddressBank1)}");
            //Logger.Dbg($"Program (HIGH) : {Numeric.Num2Str(LastAddressBank1)}");
            //Logger.Dbg("");
            //Logger.Dbg($"Data (LOW)     : {Numeric.Num2Str(FirstAddressBank2)}");
            //Logger.Dbg($"Data (HIGH)    : {Numeric.Num2Str(LastAddressBank2)}");
            //Logger.Dbg("");
            //Logger.Dbg($"Banks          : {Banks}");
            //Logger.Dbg("");

            // Read program
            progStream.Seek(512, SeekOrigin.Begin);

            return true;

        }
    }
}