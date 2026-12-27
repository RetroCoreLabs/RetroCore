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
    /// <summary>
    /// Linked segment reference (8 bytes each, 32 total)
    /// Octal 1124+ (repeated 32 times, alternating program/data)
    /// </summary>
    public class LinkedSegment : HelperBase
    {
        int SegmentNumber = 0;

        public ushort ProgramMinIndex { get; set; }  // MIN index for program segment name
        public ushort ProgramMaxIndex { get; set; }  // MAX index for program segment name
        public uint ProgramLinkKey { get; set; }   // Link key for program segment


        public ushort DataMinIndex { get; set; }     // MIN index for data segment name
        public ushort DataMaxIndex { get; set; }     // MAX index for data segment name
        public uint DataLinkKey { get; set; }      // Link key for data segment


        public string ProgramSegmentName { get; set; } = string.Empty;
        public string DataSegmentName { get; set; } = string.Empty;
        public bool IsUsed => ProgramMinIndex != 0 || ProgramMaxIndex != 0 || DataMinIndex != 0 || DataMaxIndex != 0;


        internal void Init(byte[] header, int i, int offset, bool isSegment = false)
        {
            SegmentNumber = i;
            ProgramMinIndex = Load16(header, offset + 0);
            ProgramMaxIndex = Load16(header, offset + 2);
            ProgramLinkKey = Load32(header, offset + 4);
            ProgramSegmentName = ResolveName(header, ProgramMinIndex, ProgramMaxIndex, isSegment);


            DataMinIndex = Load16(header, offset + 8);
            DataMaxIndex = Load16(header, offset + 10);
            DataLinkKey = Load32(header, offset + 12);

            DataSegmentName = ResolveName(header, DataMinIndex, DataMaxIndex, isSegment);
        }

        internal string? DumpInfo(bool verbose)
        {
            StringBuilder sb = new StringBuilder();

            sb.AppendLine($"Segment      : {SegmentNumber}");
            sb.AppendLine("-- PROGRAM Segment --");
            sb.AppendLine($"Min          : 0x{ProgramMinIndex:X4}");
            sb.AppendLine($"Max          : 0x{ProgramMaxIndex:X4}");
            sb.AppendLine($"LinkKey      : 0x{ProgramLinkKey:X8}");
            sb.AppendLine($"Name         : 0x{ProgramSegmentName:X8}");

            sb.AppendLine("-- DATA Segment --");
            sb.AppendLine($"Min          : 0x{DataMinIndex:X4}");
            sb.AppendLine($"Max          : 0x{DataMaxIndex:X4}");
            sb.AppendLine($"LinkKey      : 0x{DataLinkKey:X8}");
            sb.AppendLine($"Name         : 0x{DataSegmentName:X8}");

            return sb.ToString();
        }

    }
}
