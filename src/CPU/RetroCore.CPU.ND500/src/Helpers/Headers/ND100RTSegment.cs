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
    /// ND-100 RT Segment mapping (12 bytes each, 10 total)
    /// Octal 0114+ (repeated 10 times)
    /// </summary>
    public class ND100RTSegment : HelperBase
    {
        int SegmentID = 0;
        public byte[] N100SW { get; set; } = new byte[6];  // N100SW - 6 bytes (ND-100 Segment name)
        public ushort N100SNO { get; set; }               // N100SNO - 2 bytes
        public ushort N500LOGPA { get; set; }           // N500LOGPA - 2 bytes (upper 16 bits)
        public ushort N100SIZE { get; set; }            // N100SIZE - 2 bytes (lower 16 bits)

        public bool IsUsed => N100SNO != 0;


        internal void Init(byte[] header, int i, int offset)
        {
            SegmentID = i;
            Array.Copy(header, offset, N100SW, 0, 6);

            N100SNO = Load16(header, offset + 6);
            N500LOGPA = Load16(header, offset + 8);
            N100SIZE = Load16(header, offset + 10);
        }

        public string GetSegmentName() => Encoding.ASCII.GetString(N100SW).TrimEnd('\0');
        internal string? DumpInfo()
        {
            StringBuilder sb = new StringBuilder();

            sb.AppendLine($"Name         : {GetSegmentName()} (ND-100 segment name)");
            sb.AppendLine($"N100SNO      : 0x{N100SNO:X2} (ND-100 segment number)");
            sb.AppendLine($"N500LOGPA    : 0x{N500LOGPA:X2} (MAP address in ND-500(0) logical memory (pages))");
            sb.AppendLine($"N100SIZE     : 0x{N100SIZE:X2} (ND-100 segmen size (pages))");

            return sb.ToString();
        }
    }
}
