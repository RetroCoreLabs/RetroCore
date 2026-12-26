//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Common;

// This file contains header classes for the different floppy formats
//
// Reference doc:
//   https://archive.worldofdragon.org/index.php?title=Tape%5CDisk_Preservation

namespace RetroCore.Chips.WesternDigital.Floppy.FD179X.FloppyFormats
{
    /// <summary>
    /// The VDK file format was introduced for the PC-Dragon emulator (v2.05) as an evolution of original work by Stewart Orchard.
    /// Similar to the JVC/DSK format, this format contains a header followed by a raw dump of sector data.
    /// Data is in track, then side, then sector number order.
    /// </summary>
    internal class DragonVDK
    {
        /*
		 Complete header information from the source code:
		  
				Byte Offset Description
				0, 1    'd', 'k'
				2, 3    Header size(little - endian)
				4   Version of VDK format
				5   Backwards compatibility version
				6   Identity of file source
				7   Version of file source
				8   Number of tracks
				9   Number of sides
				10  Flags
				11  Compression flags and name length
		*/

        const ushort VDKMagic = 'd' | 'k' << 8;

        internal ushort Magic; // 0, 1    'd', 'k'

        internal ushort Header_size; // 2, 3   (little - endian)
        internal byte Version; // 4 of VDK format
        internal byte Backwards_compatibility_version;

        /// <summary>
        /// P = PC Dragon, X - XRoar
        /// </summary>
        internal byte Identity_of_file_source;
        internal byte Version_of_file_source;
        internal byte Number_of_tracks;
        internal byte Number_of_sides;
        internal byte Flags;

        /// <summary>
        /// Compression Flags - 3 bits,
        /// </summary>
        internal byte Compression_flags;

        /// <summary>
        ///  Name Length 5 bits
        /// </summary>
        internal byte Name_length;
        internal string Name = string.Empty;


        public bool WriteProtected { get { return (Flags & 0x01) != 0; } }

        internal bool Initialize(Stream fs)
        {


            try
            {

                Magic = (ushort)(fs.ReadByte() | fs.ReadByte() << 8);
                if (Magic != VDKMagic)
                {
                    Logger.Log($"Wrong VDK magic", Logger.LogLevel.Warning);
                    return false;
                }

                Header_size = (ushort)(fs.ReadByte() | fs.ReadByte() << 8);
                Version = (byte)fs.ReadByte();
                Backwards_compatibility_version = (byte)fs.ReadByte();

                if (Backwards_compatibility_version > 0x10)
                {
                    Logger.Log($"VDK backwards compability version {Backwards_compatibility_version} not supported", Logger.LogLevel.Warning);
                    return false;
                }

                Identity_of_file_source = (byte)fs.ReadByte();
                Version_of_file_source = (byte)fs.ReadByte();
                Number_of_tracks = (byte)fs.ReadByte();
                Number_of_sides = (byte)fs.ReadByte();
                Flags = (byte)fs.ReadByte();
                Compression_flags = (byte)fs.ReadByte();

                Name_length = (byte)(Compression_flags >> 3);
                Compression_flags = (byte)(Compression_flags & 0x07);

                if (Compression_flags != 0)
                {
                    Logger.Log($"Compressed VDK not supported", Logger.LogLevel.Warning);
                    return false;
                }


                if (Name_length > 0)
                {
                    //fs.Seek(Header_size-12, SeekOrigin.Begin);
                    int cnt = Name_length;
                    Name = "";
                    while (cnt >= 0)
                    {
                        Name += (char)fs.ReadByte();
                        cnt--;
                    }
                }

                return true;
            }
            catch (Exception)
            {

            }
            return false;
        }



    }
}
