using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;


/*
 BPUN FILE FORMAT - http://www.ndwiki.org/wiki/BPUN_File_Format


    +-----------+-----------+-----------+-------+-----------+-----------+-----------+---------------+-----------+
    | Preamble  |   Start   |   Boot    |   !   |   Address |   Count   |   Data    |   Checksum    |   Action  |
    +-----------+-----------+-----------+-------+-----------+-----------+-----------+---------------+-----------+

    Preamble	    May contain any characters except "!" (41 octal, 0x21). Its original use was a bootstrap loader for stand-alone CPUs. This is no longer used. But various tools still generate the bootstrap loader, including the BPUN command in NRL.
    Start	        A field containing an ASCII encoded octal start address for the program. It is terminated by a carriage return (15 octal) and optionally a line feed (12 octal).
    Boot	        A field containing an ASCII encoded octal value giving the start address of the bootstrap loader (see Pre-amble) and terminated by the "!" character (i.e. the next field, below). No longer used, but still created by tools that generate the bootstrap loader.
    "!"	            Exclamation mark: Start-of-data signal. (hex 0x21, octal 41)
    Address	        Address where the binary load of the data will start. Two-byte word in big endian format.
    Count	        Number of 16-bit words in the following Data field. Two-byte word in big endian format.
    Data	        A field containing <Count> 16-bit words. Big endian format.
    Checksum	    Arithmetic sum of all the words in the Data field, modulo 216. Two-byte word in big endian format.
    Action	        Two-byte field. If the action field is zero, execution will start at the address specified in the Start field. If not zero, the CPU will remain in OPCOM mode. The P register will contain the value read from the Start field.

 * 
 */
namespace RetroCore.Machines.ND100.Utilities.FileLoader
{
    public class BPUN
    {
        internal enum LoadState
        {
            Preamble,
            Address,
            Count,
            Data,
            Checksum,
            Action,
            FloMonCount,
            FloMonLoad,
        }


        /// <summary>
        /// octal start address for the program
        /// </summary>
        public ushort Start { get; internal set; }

        /// <summary>
        /// octal value giving the start address of the bootstrap loader
        /// </summary>
        public ushort Boot { get; internal set; }

        /// <summary>
        /// Address where the binary load of the data will start. Two-byte word in big endian format on disk
        /// </summary>
        public ushort Address { get; internal set; }


        /// <summary>
        /// Stream containing &lt;Count&gt; 16-bit words. Big endian format.
        /// </summary>
        public MemoryStream Code;
        

        public ushort Checksum { get; internal set; }

        public ushort CalculatedChecksum { get; internal set; }

        /// <summary>
        /// Two-byte field. 
        /// If the action field is zero, execution will start at the address specified in the Start field. 
        /// If not zero, the CPU will remain in OPCOM mode. 
        /// The P register will contain the value read from the Start field.
        /// </summary>
        public int Action { get; internal set; }


        /// <summary>
        /// Address where the binary load of the data will start. Two-byte word in big endian format on disk
        /// </summary>
        public ushort Count { get; internal set; }

        /// <summary>
        /// Is this FloMon format (ie floppy-boot sector)
        /// </summary>
        public bool IsFloMon { get; set; } = false;

        // BPUN file format http://www.ndwiki.org/wiki/BPUN_File_Format

        public bool LoadBPUN(string fileName)
        {
            // Load file into decoded structure with metdatdata.
            // WORD arry should be ready to be read by caller (if successfull) to inserto into RAM or otherwise manipulate data
            if (!File.Exists(fileName))
            {
                Logger.Dbg($"LoadBPUN: File doesnt exist [{fileName}]", Logger.LogLevel.Error);
                return false;
            }


            using FileStream fs = new FileStream(fileName, FileMode.Open, FileAccess.Read);

            return LoadStream(fs);

        }

        public bool LoadBPUN(byte[] data)
        {

            if (data is null)
            {
                Logger.Dbg($"LoadBPUN: No data", Logger.LogLevel.Error);
                return false;
            }


            // Load file into decoded structure with metdatdata.
            // WORD arry should be ready to be read by caller (if successfull) to inserto into RAM or otherwise manipulate data
            MemoryStream ms = new MemoryStream(data);

            return LoadStream(ms);
        }


        public bool LoadBPUN(Stream ms)
        {
            return LoadStream(ms);
        }


        internal bool LoadStream(Stream bpunStream)
        {
            Code = null;

            LoadState loadState = LoadState.Preamble;

            string tmpString = String.Empty;
            bool foundStart = false;
            bool foundBoot = false;

            CalculatedChecksum = 0;
            Address = 0;
            Count = 0;
            Checksum = 0;
            Action = 0;

            ushort currentLocationCounter = 0;
            ushort loadAddress = 0;
            uint dataCounter = 0;
            ushort lastValue = 0;// value from last line


            bpunStream.Seek(0, SeekOrigin.Begin);
            int b = 0;
            // Read BPUN header
            while (b >= 0)
            {
                b = bpunStream.ReadByte();
                if (b < 0)
                {
                    if (loadState == LoadState.Action) return true;
                    return false;
                }

                switch (loadState)
                {
                    case LoadState.Preamble:
                        char c = (char)(b & 0x7F); // convert to 7 bit ascii

                        if (c == '!')
                        {
                            Logger.DbgC(c);
                            if (!String.IsNullOrEmpty(tmpString))
                            {
                                int tmp = Convert.ToInt32(tmpString, 8);
                                if (tmp < 0)
                                {
                                    Logger.Dbg($"LoadAddress value '{tmpString}' is not a number");
                                }
                                loadAddress = (ushort)tmp;
                            }
                            if (loadAddress == Start)
                            {
                                Boot = lastValue;
                            }
                            else
                            {
                                Boot = loadAddress;
                            }

                            loadState = LoadState.Address;
                            continue;
                        }
                        else if (c == '/')
                        {
                            Logger.DbgC(c);
                            int tmp = Convert.ToInt32(tmpString, 8);
                            if (tmp < 0)
                            {
                                Logger.Dbg($"LocationCounter value '{tmpString}' is not a number");
                            }
                            currentLocationCounter = (ushort)tmp;
                            lastValue = currentLocationCounter;

                            if (currentLocationCounter >= 0)
                                Start = currentLocationCounter;


                            // By default, set the loadAddress equal to the first place a memory address is entered
                            if (loadAddress <= 0)
                                loadAddress = currentLocationCounter;

                            tmpString = string.Empty;
                        }
                        // Look for Start and Boot address
                        else if (Char.IsNumber(c)) 
                        {
                            Logger.DbgC(c);
                            tmpString += c;

                            // Watch out for unexpected long strings -
                            if (tmpString.Length > 50)
                            {
                                Logger.DbgC("INVALID INPUT LEN!!");
                                return false;
                            }
                        }
                        else if (c == 0x0D) // Carriage-return
                        {
                            Logger.DbgC("\r\n");
                            if (tmpString.Length > 0)
                            {

                                int tmp = Convert.ToInt32(tmpString, 8);
                                if (tmp < 0)
                                {
                                    Logger.Dbg($"Data value '{tmpString}' is not a number");
                                }                                
                                lastValue = (ushort)tmp;

                                /*
                                if (!foundStart)
                                {
                                    Start = Numeric.ParseIntValue(tmpString);
                                    foundStart = true;
                                }
                                else if (!foundBoot)
                                {
                                    Boot = Numeric.ParseIntValue(tmpString);
                                    foundBoot = true;
                                }
                                */
                                tmpString = String.Empty;
                            }
                        }
                        else
                        {
                            //if (c!=0)
                            //    Debug.WriteLine($"BPUN: Unexpected char {(byte)c:X2}");
                        }

                        

                        break;

                    case LoadState.Address: // Read from disk Big Endian WORD
                        Address = (ushort)(b << 8);
                        b = bpunStream.ReadByte();
                        if (b < 0) return false;

                        Address |= (byte)b;

                        loadState = LoadState.Count;
                        break;
                    case LoadState.Count: // Read from disk Big Endian WORD

                        Count = (ushort)(b << 8);
                        b = bpunStream.ReadByte();
                        if (b < 0) return false;

                        Count |= (byte)b;

                        dataCounter = (uint)(Count * 2); // Count is in WORD, we read bytes

                        Code = new MemoryStream((int)dataCounter); // Allocate memorystream to store code 
                        loadState = LoadState.Data;
                        break;
                    case LoadState.Data: // Read number of COUNT WORDS (in bytes, that is 2x)
                        int data_word = 0;
                        if (dataCounter > 0)
                        {
                            Code.WriteByte((byte)b);
                            dataCounter--;

                            data_word = (b << 8) & 0xFF00;
                        }



                        if (dataCounter > 0)
                        {
                            b = bpunStream.ReadByte();
                            if (b < 0) return false;

                            Code.WriteByte((byte)b);
                            dataCounter--;
                            data_word |= (b & 0xFF);
                        }

                        if (dataCounter == 0)
                        {
                            loadState = LoadState.Checksum;
                        }

                        CalculatedChecksum = (ushort)(CalculatedChecksum + data_word);
                        break;
                    case LoadState.Checksum: // Read from disk Big Endian WORD
                        Checksum = (ushort)(b << 8);
                        b = bpunStream.ReadByte();
                        if (b < 0) return false;

                        Checksum |= (byte)b;

                        loadState = LoadState.Action;

                        if ((Address == 0) && (Count == 0) && (Checksum == 0))
                            loadState = LoadState.FloMonCount;

                        break;

                    case LoadState.Action: // Read from disk 2 bytes
                        Action = b << 8;
                        b = bpunStream.ReadByte();
                        if (b < 0) return false;

                        Action |= (byte)b;

                        return true;


                    case LoadState.FloMonCount:
                        IsFloMon = true;
                        Count = (ushort)b;

                        loadState = LoadState.FloMonLoad;
                        break;
                    case LoadState.FloMonLoad:
                        uint floWords = 0;                        
                        while (floWords < Count)
                        {
                            // Entering here the first 0x00 byte has already been read by the outside loop. Check it and contiue
                            if (b != 0) return false;

                            // Read HI bits
                            b = bpunStream.ReadByte();
                            Code.WriteByte((byte)b);

                            // Read 0x00 and ignore
                            b = bpunStream.ReadByte();
                            if (b != 0) return false;

                            // Read LO bits
                            b = bpunStream.ReadByte();
                            data_word = (b << 8) & 0xFF00;
                            Code.WriteByte((byte)b);

                            // Read 0x00 and ignore
                            b = bpunStream.ReadByte();
                            if (b != 0) return false;


                            floWords++;
                        }

                        //Address = 0; // maybe set start to be 2?

                        return true;                        
        
                }
            }

            Logger.Dbg($"Unexpected end of BPUN file when in state {loadState}", Logger.LogLevel.Error);
            // Should normally never get here
            return false;
        }
    }
}
