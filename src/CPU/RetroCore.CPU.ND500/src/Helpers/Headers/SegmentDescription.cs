//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.CPU.ND500.Helpers.Headers
{
    public class SegmentDescriptor : HelperBase
    {
        public byte SegmentNumber { get; set; }
        public SegmentType Type { get; set; } = SegmentType.Unused;

        // Program descriptor fields (28 bytes)
        public uint ProgramLB { get; set; }        // LB - Lower Bound of PROGRAM segment
        public uint ProgramSZ { get; set; }        // SZ - Size of PROGRAM segment
        public SegmentAttribute ProgramAttributes { get; set; }  // ATT - Attributes on segment
        public uint ProgramFLA { get; set; }         // FLA - Fixed Lower Address
        public uint ProgramFUA { get; set; }         // FUA - Fixed Upper Address
        public uint ProgramAFA { get; set; }         // AFA - Absolute Fix Address
        public ushort ProgramMINP { get; set; }      // MINP - Minimum pages
        public ushort ProgramMAXP { get; set; }      // MAXP - Maximum pages
        public string ProgramName { get; set; } = "";    // Name index in name pool (if ATT.Linked then MIN/MAX indexes to )

        // Data descriptor fields (28 bytes)
        public uint DataLB { get; set; }         // LB - Lower Bound of DATA segmens
        public uint DataSZ { get; set; }           // SZ - Size in pages
        public SegmentAttribute DataAttributes { get; set; }     // ATT - Attributes
        public uint DataFLA { get; set; }            // FLA - Fixed Lower Address
        public uint DataFUA { get; set; }            // FUA - Fixed Upper Address
        public uint DataAFA { get; set; }            // AFA - Absolute Fix Address
        public ushort DataMINP { get; set; }         // MINP - Minimum pages
        public ushort DataMAXP { get; set; }         // MAXP - Maximum pages
        public string DataName { get; set; } = "";    // Name index in name pool (if ATT.Linked then MIN/MAX indexes to name )

        public bool IsPresent => Type != SegmentType.Unused;

        /// <summary>
        /// Returns true if this segment's PROGRAM part is linked to an external SEG file
        /// </summary>
        public bool IsProgramLinked => ProgramAttributes.HasFlag(SegmentAttribute.LinkedSegment);

        /// <summary>
        /// Returns true if this segment's DATA part is linked to an external SEG file
        /// </summary>
        public bool IsDataLinked => DataAttributes.HasFlag(SegmentAttribute.LinkedSegment);

        /// <summary>
        /// Returns true if the PROGRAM segment slot is marked as used (not garbage data)
        /// Must check this before interpreting LB/SZ/ATT fields
        /// </summary>
        public bool IsProgramUsed => ProgramAttributes.HasFlag(SegmentAttribute.SegmentUsed);

        /// <summary>
        /// Returns true if the DATA segment slot is marked as used (not garbage data)
        /// Must check this before interpreting LB/SZ/ATT fields
        /// </summary>
        public bool IsDataUsed => DataAttributes.HasFlag(SegmentAttribute.SegmentUsed);

        /// <summary>
        /// Returns true if any part of this segment is linked to an external SEG file
        /// </summary>
        public bool IsLinkedSegment => IsProgramLinked || IsDataLinked;

        /// <summary>
        /// For linked PROGRAM segments, returns the LINKKEY (stored in ProgramSZ field)
        /// </summary>
        public uint ProgramLinkKey => IsProgramLinked ? ProgramSZ : 0;

        /// <summary>
        /// For linked DATA segments, returns the LINKKEY (stored in DataSZ field)
        /// </summary>
        public uint DataLinkKey => IsDataLinked ? DataSZ : 0;

        /// <summary>
        /// Returns true if this segment has actual program data to load.
        /// Checks: slot is used (not garbage), not linked to external SEG file, and has size > 0
        /// </summary>
        public bool HasProgram => IsProgramUsed && !IsProgramLinked && ProgramSZ > 0;

        /// <summary>
        /// Returns true if this segment has actual data to load.
        /// Checks: slot is used (not garbage), not linked to external SEG file, and has size > 0
        /// </summary>
        public bool HasData => IsDataUsed && !IsDataLinked && DataSZ > 0;

        /// <summary>
        /// Total size in bytes. For linked segments, returns 0 (data is in external SEG file)
        /// </summary>
        public long TotalSize => (HasProgram ? ProgramSZ : 0) + (HasData ? DataSZ : 0);

        /// <summary>
        /// Program segment will be loaded here when segment is loaded
        /// </summary>
        public byte[]? ProgramData { get; set; } = null;

        /// <summary>
        /// Data segment data will be loaded here when segment is loaded
        /// </summary>
        public byte[]? DataData { get; set; } = null;


        internal string? DumpInfo(bool verbose)
        {
            StringBuilder sb = new StringBuilder();

            sb.AppendLine($"Segment      : {SegmentNumber}");
            sb.AppendLine($"Type         : {Type}");

            sb.AppendLine("-- PROGRAM --");
            sb.AppendLine($"LB           : 0x{ProgramLB:X8} (Lower bound of PROGRAM segment");
            sb.AppendLine($"SZ           : 0x{ProgramSZ:X8} (Size of PROGRAM segment)");
            sb.AppendLine($"ATT          : 0x{((uint)ProgramAttributes):X8} {ProgramAttributes}");
            sb.AppendLine($"FLA          : 0x{ProgramFLA:X8} (Fixed lower address)");
            sb.AppendLine($"FUA          : 0x{ProgramFUA:X8} (Fixed upper address)");
            sb.AppendLine($"AFA          : 0x{ProgramAFA:X8} (Absolute fix address)");
            sb.AppendLine($"MINP         : 0x{ProgramMINP:X4} (MIN number of pages");
            sb.AppendLine($"MAXP         : 0x{ProgramMAXP:X4} (MAX number of pages");
            if (ProgramAttributes.HasFlag(SegmentAttribute.LinkedSegment))
            {
                sb.AppendLine($"ProgramName  : 0x{ProgramName:X4}");
            }

            sb.AppendLine("-- DATA --");
            sb.AppendLine($"LB           : 0x{DataLB:X8} (Lower bound of DATA segment\");");
            sb.AppendLine($"SZ           : 0x{DataSZ:X8} (Size of DATA segment)");
            sb.AppendLine($"ATT          : 0x{((uint)DataAttributes):X8} {DataAttributes}");
            sb.AppendLine($"FLA          : 0x{DataFLA:X8} (Fixed lower address)");
            sb.AppendLine($"FUA          : 0x{DataFUA:X8} (Fixed upper address)");
            sb.AppendLine($"AFA          : 0x{DataAFA:X8} (Absolute fix address)");
            sb.AppendLine($"MINP         : 0x{DataMINP:X4} (MIN number of pages");
            sb.AppendLine($"MAXP         : 0x{DataMAXP:X4} (MAX number of pages");


            if (DataAttributes.HasFlag(SegmentAttribute.LinkedSegment))
            {
                sb.AppendLine($"DataName     : 0x{DataName:X4}");
            }

            return sb.ToString();
        }


        /// <summary>
        /// Parse segment descriptor from header at specified offset.
        /// DOM: program and data are contiguous (28 + 28 bytes)
        /// SEG: program at 0x10, data at 0x38 (with padding between)
        /// Reference: ND-860289-2-EN ND Linker User Guide and Reference Manual, page 257
        /// </summary>
        /// <param name="header">The 4096-byte header data</param>
        /// <param name="segNo">Segment number (0-31)</param>
        /// <param name="progOffset">Byte offset where program part starts</param>
        /// <param name="dataOffset">Byte offset where data part starts (defaults to progOffset + 28 for contiguous DOM segments)</param>
        internal void Init(byte[] header, int segNo, int progOffset, int dataOffset = -1)
        {
            SegmentNumber = (byte)segNo;

            // Default to contiguous layout (DOM files)
            if (dataOffset < 0)
                dataOffset = progOffset + 28;

            ProgramLB = Load32(header, progOffset + 0);
            ProgramSZ = Load32(header, progOffset + 4);
            ProgramAttributes = (SegmentAttribute)Load32(header, progOffset + 8);
            ProgramFLA = Load32(header, progOffset + 12);
            ProgramFUA = Load32(header, progOffset + 16);
            ProgramAFA = Load32(header, progOffset + 20);
            ProgramMINP = Load16(header, progOffset + 24);
            ProgramMAXP = Load16(header, progOffset + 26);

            if (ProgramAttributes.HasFlag(SegmentAttribute.LinkedSegment))
            {
                // Linked segment - resolve name from MIN/MAX indexes
                // Name pool is in the header from 4524-10000 (octal)
                ProgramName = ResolveName(header, ProgramMINP, ProgramMAXP);
            }

            DataLB = Load32(header, dataOffset + 0);
            DataSZ = Load32(header, dataOffset + 4);
            DataAttributes = (SegmentAttribute)Load32(header, dataOffset + 8);
            DataFLA = Load32(header, dataOffset + 12);
            DataFUA = Load32(header, dataOffset + 16);
            DataAFA = Load32(header, dataOffset + 20);
            DataMINP = Load16(header, dataOffset + 24);
            DataMAXP = Load16(header, dataOffset + 26);


            if (DataAttributes.HasFlag(SegmentAttribute.LinkedSegment))
            {
                // Linked segment - resolve name from MIN/MAX indexes
                // Name apool is in the header from 4525-10000 (octal)
                DataName = ResolveName(header, DataMINP, DataMAXP);
            }

            // Determine segment type based on what parts exist
            //
            // LinkedSegment (bit 14): When set, LB/SZ contain name pool index and LINKKEY,
            // NOT file offsets/sizes. The segment references an external SEG file.
            // LinkedSegment flag alone indicates the slot is valid (SegmentUsed may NOT be set).
            //
            // SegmentUsed (bit 13): For NON-linked segments, indicates the slot contains valid data.
            // If not set AND not linked, the slot may contain garbage.
            //
            // Reference: ND Linker Manual page 257
            bool progIsLinked = ProgramAttributes.HasFlag(SegmentAttribute.LinkedSegment);
            bool dataIsLinked = DataAttributes.HasFlag(SegmentAttribute.LinkedSegment);

            bool progIsUsed = ProgramAttributes.HasFlag(SegmentAttribute.SegmentUsed);
            bool dataIsUsed = DataAttributes.HasFlag(SegmentAttribute.SegmentUsed);

            // hasProgram/hasData: True only if segment has actual data to load from DOM file
            // - Linked segments: data comes from external SEG file (not DOM), so false
            // - Non-linked: must have SegmentUsed set (not garbage) AND have size > 0
            bool hasProgram = !progIsLinked && progIsUsed && ProgramSZ > 0;
            bool hasData = !dataIsLinked && dataIsUsed && DataSZ > 0;

            if (hasProgram && hasData)
                Type = SegmentType.ProgramAndData;
            else if (hasProgram)
                Type = SegmentType.ProgramOnly;
            else if (hasData)
                Type = SegmentType.DataOnly;
            // else Type remains Unused (default) for linked-only, empty, or garbage segments

        }
    }
}
