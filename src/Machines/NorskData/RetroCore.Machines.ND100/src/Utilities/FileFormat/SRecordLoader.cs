using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace RetroCore.Machines.ND100.Utilities.FileFormat
{
    /*
  
    SREC File Format
    https://en.wikipedia.org/wiki/SREC_(file_format)

    S	Type	Byte Count	Address	Data	Checksum
    An SREC format file consists of a series of ASCII text records. The records have the following structure from left to right:

    * Record start - each record begins with an uppercase letter "S" character (ASCII 0x53) which stands for "Start-of-Record".[2]
    * Record type - single numeric digit "0" to "9" character (ASCII 0x30 to 0x39), defining the type of record. See table below.
    * Byte count - two hex digits ("00" to "FF"), indicating the number of bytes (hex digit pairs) that follow in the rest of the record (address + data + checksum). This field has a minimum value of 3 (2 for 16-bit address field plus 1 checksum byte), and a maximum value of 255 (0xFF). "00" / "01" / "02" are illegal values.
    * Address - four / six / eight hex digits as determined by the record type. The address bytes are arranged in big-endian format.
    * Data - a sequence of 2n hex digits, for n bytes of the data. For S1/S2/S3 records, a maximum of 32 bytes per record is typical since it will fit on an 80 character wide terminal screen, though 16 bytes would be easier to visually decode each byte at a specific address.
    * Checksum - two hex digits, the least significant byte of ones' complement of the sum of the values represented by the two hex digit pairs for the Byte Count, Address and Data fields. In the C programming language, the sum is converted into the checksum by: 0xFF - (sum & 0xFF)
*/

    public enum SRecordType
    {
        /// <summary>
        /// This record contains vendor specific ASCII text comment represented as a series of hex digit pairs. 
        /// It is common to see the data for this record in the format of a null-terminated string. 
        /// The text data can be anything including a mixture of the following information: file/module name, version/revision number, date/time, product name, vendor name, memory designator on PCB, copyright notice, sign on.
        /// It is common to see: 48, 44, 52 which is the ASCII representation of the letters "H", "D", "R".
        /// </summary>
        S0_Header,

        /// <summary>
        /// This record contains data that starts at a 16-bit address.
        /// </summary>
        S1_Data,

        /// <summary>
        /// This record contains data that starts at a 24-bit address
        /// </summary>
        S2_Data,

        /// <summary>
        /// This record contains data that starts at a 32-bit address
        /// </summary>
        S3_Data,
        /// <summary>
        /// S4- This record is reserved.
        /// </summary>
        S4_Reserved,

        /// <summary>
        /// This optional record contains a 16-bit count of S1/S2/S3 records.
        /// This record is used if the record count is less than or equal to 65,535 (0xFFFF), otherwise S6 record would be used.
        /// </summary>
        S5_Count,

        /// <summary>
        /// This optional record contains a 24-bit count of S1/S2/S3 records. 
        /// This record is used if the record count is less than or equal to 16,777,215 (0xFFFFFF). 
        /// If less than 65,536 (0x10000), then S5 record would be used. 
        /// 
        /// NOTE: This newer record is the most recent change (it may not be official).[4]
        /// </summary>
        S6_Count,

        /// <summary>
        /// This record contains the starting execution location at a 32-bit address.
        /// This is used to terminate a series of S3 records. 
        /// 
        /// If a SREC file is only used to program a memory device and the execution location is ignored, then an address of zero could be used.
        /// </summary>
        S7_StartAddress,

        /// <summary>
        /// This record contains the starting execution location at a 24-bit address.
        /// This is used to terminate a series of S2 records. 
        /// 
        /// If a SREC file is only used to program a memory device and the execution location is ignored, then an address of zero could be used.
        /// </summary>
        S8_StartAddress,

        /// <summary>
        /// This record contains the starting execution location at a 16-bit address.
        /// This is used to terminate a series of S1 records.
        /// 
        /// If a SREC file is only used to program a memory device and the execution location is ignored, then an address of zero could be used.
        /// </summary>
        S9_StartAddress,
    }

    public class SRecord
    {

        /// <summary>
        /// The Motorola s-rec type of this record
        /// </summary>
        public SRecordType Type;

        /// <summary>
        /// The length of data in this record
        /// </summary>
        public ushort Len;

        /// <summary>
        /// Address of this data, it can be 16, 24 or 32 bits
        /// </summary>
        public uint Address { get; set; }

        /// <summary>
        /// The Data for this record
        /// </summary>
        public byte[] Data { get; set; }


        /// <summary>
        /// The checksum for this record
        /// </summary>
        public byte checksum_value { get; set; }


        /// <summary>
        /// Is the checksum OK?
        /// </summary>
        public bool checksum_ok { get; set; }
    }

    public class SRecordLoader
    {
        /// <summary>
        /// Address field len - in bytes        
        /// S0-S9
        /// </summary>
        int[] AddressFieldLen = { 4, 4, 6, 8, 8, 4, 6, 8, 6, 4};



        public List<SRecord> LoadSRecords(string filePath)
        {
            var sRecords = new List<SRecord>();

            foreach (var line in File.ReadLines(filePath))
            {
                if (line.StartsWith("S"))
                {
                    var sRecord = ParseSRecord(line);
                    if (sRecord != null)
                    {
                        sRecords.Add(sRecord);
                    }
                }
            }

            return sRecords;
        }

        private SRecord ParseSRecord(string line)
        {
            int addressLength = 0;
            int rectype = -1;
            byte calculatedChecksum = 0;

            // SnXX
            string srectype = line.Substring(1, 1);
            int count = Convert.ToInt32(line.Substring(2, 2), 16); // Number of bytes (hex pairs) following the record start + type (ie following "Sn", 2 bytes, 4 hex characters) (= address + data + checksum

            if (!int.TryParse(srectype, out rectype)) return null; // invalid record type?
            addressLength = AddressFieldLen[rectype];


            uint address = Convert.ToUInt32(line.Substring(4, addressLength), 16);

            int dataStartIndex = 2 + 2 + addressLength;  // Number of ASCII characters to skip before data starts (Sn + count + address)
            int dataLength = (count * 2) - addressLength - 2; // Total ASCII char length = (count*2) minus address, checksum, and length bytes


            // read checksum from line
            byte chk = Convert.ToByte(line.Substring(dataStartIndex + (dataLength), 2), 16);



            /// Start calculating checksum
            /// --------------------------
            // Start with the length of the address field
            calculatedChecksum = (byte)(count);

            // Add "Start Address"
            for (int i=0; i< addressLength/2; i++)
            {                

                calculatedChecksum += (byte)(address >> (i*8));

            }

            byte[] data = new byte[dataLength / 2];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = Convert.ToByte(line.Substring(dataStartIndex + (i * 2), 2), 16);

                // Add all bytes to the checksum
                calculatedChecksum += data[i];
            }


            // One's complement on the checksum
            calculatedChecksum = (byte)~calculatedChecksum; 

            bool checksum_ok = (calculatedChecksum == chk);

            



            return new SRecord
            {
                Type = (SRecordType)rectype,
                Address = address,
                Data = data,
                Len = (ushort)(dataLength/2),
                checksum_value = chk,
                checksum_ok = checksum_ok
            };
        }

    }
}