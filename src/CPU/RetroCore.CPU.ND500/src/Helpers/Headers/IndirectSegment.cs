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
    public class IndirectSegment : HelperBase
    {
        int SegmentNumber { get; set; }      // Segment number (0-31)
        public ushort MinIndex { get; set; }       // MIN index to domain name in name pool (octal +0)
        public ushort MaxIndex { get; set; }       // MAX index to domain name in name pool (octal +2)
        public uint LinkKey { get; set; }        // Should match LINKLOCK of linked domain (octal +4)
        public byte LogicalSegmentNumber { get; set; }  // SLOG - Logical segment number (octal +6)
        public byte Reserved { get; set; }       // Reserved (octal +10, not read)
        public string SegmentName { get; set; } = string.Empty;  // Resolved from name pool
        public bool IsUsed => MinIndex != 0 || MaxIndex != 0;

        internal void Init(byte[] header, int i, int offset, bool isSegment = false)
        {
            SegmentNumber = i;
            MinIndex = Load16(header, offset + 0);
            MaxIndex = Load16(header, offset + 2);
            LinkKey = Load32(header, offset + 4);
            LogicalSegmentNumber = Load8(header, offset + 8);
            Reserved = Load8(header, offset + 9);

            SegmentName = ResolveName(header, MinIndex, MaxIndex, isSegment);
        }

        internal string? DumpInfo(bool verbose)
        {
            StringBuilder sb = new StringBuilder();

            sb.AppendLine($"Segment      : {SegmentNumber}");
            sb.AppendLine($"MinIndex     : 0x{MinIndex:X4}");
            sb.AppendLine($"MaxIndex     : 0x{MaxIndex:X4}");
            sb.AppendLine($"LinkKey      : 0x{LinkKey:X8}");
            sb.AppendLine($"SLOG         : {LogicalSegmentNumber}");
            sb.AppendLine($"SegmentName  : {SegmentName}");
            sb.AppendLine($"IsUsed       : {IsUsed}"); ;

            return sb.ToString();
        }
    }
}
