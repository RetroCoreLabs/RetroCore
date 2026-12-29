//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;


/*
  
 
 *** SEGMENT Header ***

| Feature                              |
|--------------------------------------|
| Identification (Shared with DOM)     |
| Prog & data segment defs             |
| Prog & data logical segment no       |
| No of N100 segments                  |
| 10 shared N100 segment defs          |
| reserved, alignment area             |
| Free byte pointer in name pool       |
| Debug info boundaries                |
| Link info boundaries                 |
| Start address (Restart address)      |
| Trap block - THA, MTE, OTE, CTE, TEMM|
| (Process priority)                   |
| 32 indirect segment defs             |
| Source code language mask            |
| Id message                           |
| 64 linked segments                   |
| Name pool                            |

*/

namespace RetroCore.CPU.ND500.Helpers.Headers
{
    /// <summary>
    /// ND-500 SEGMENT File (.SEG) Structure Parser
    ///
    /// ⚠️ IMPORTANT: This class is ONLY for .SEG (Segment) files, NOT for .DOM (Domain) files!
    /// Segment and Domain files have COMPLETELY DIFFERENT header structures!
    ///
    /// SEG files are free segment files that can be linked to domain files.
    /// They contain segment headers, debug information, link information, and program/data sections.
    ///
    /// File Structure:
    /// - Pages 0-1 (4KB): Segment Header (2 pages, octal 00000-10000)
    /// - Debug Info Area (variable size, default 4MB)
    /// - Link Info Area (variable size, default 4MB)
    /// - Program Section (variable size, default 4MB)
    /// - Data Section (variable size)
    ///
    /// Reference: ND-860289-2-EN ND Linker Manual, pages 239-251 (SEGMENT format)
    /// Reference: E:\Dev\Ronny\NDInsight\Developer\Workflow\LINKING-GUIDE-500-DEEP-DIVE.md Section 3.2 &amp; 8.2
    /// Reference: domain_segment_layout.md (Appendix E - The New Domain Format)
    /// </summary>

    public class SEGHeader : HelperBase
    {

        public SEGHeader(byte[] header)
        {

            // Initalize data structures
            for (int i = 0; i < MAX_N100_SEGMENTS; i++)
                ND100Segments[i] = new ND100RTSegment();

            for (int i = 0; i < MAX_LINKED_SEGMENTS; i++)
            {
                IndirectSegments[i] = new IndirectSegment();
                LinkedSegments[i] = new LinkedSegment();
            }

            // Read from SEG header byte array

            // SEG file has one segment descriptor
            // Program part at 0x14, Data part at 0x30
            Segment.Init(header, 0, progOffset: 0x14, dataOffset: 0x30);

            ProgramLogicalSegmentNumber = Load8(header, 0x70); // 0110
            DataLogicalSegmentNumber = Load8(header, 0x71);    // 0111
            ND100SegmentCount = Load16(header, 0x72);         // 0112


            // 12 bytes reperated 10 times for matched ND-100 RT segments starting at 114
            for (int i = 0; i < MAX_N100_SEGMENTS; i++)
            {
                int offset = 0x74 + (i * 12); // 0114 +
                ND100Segments[i].Init(header, i, offset);
            }

            // Common starting at 0306
            common.Init(header);


            // The following 10 bytes ar repeated for 32 indirect segments starting at 0410
            for (int i = 0; i < MAX_LINKED_SEGMENTS; i++)
            {
                int offset = 0x108 + (i * 10); // 00410 +
                IndirectSegments[i].Init(header, i, offset, true);
            }

            LanguageAndMSAL = Load32(header, 0x1C8); // 1110
            IDX_MIN = Load16(header, 0x1CC);         // 1114
            IDX_MAX = Load16(header, 0x1CE);         // 1116
                                                     //1120 reserved 4 bytes

            // The following four words are repeated for 32 linked segments
            for (int i = 0; i < MAX_LINKED_SEGMENTS; i++)
            {
                int offset = 0x1D4 + (i * 10); // 1124 +
                LinkedSegments[i].Init(header, i, offset, true);
            }


        }

        // Octal 0020-0053: PROGRAMSegment Definition (48 bytes)
        // Octal 0054-0107: DATA Segment Definition (48 bytes)
        public SegmentDescriptor Segment { get; set; } = new SegmentDescriptor();



        // Octal 0110-0113: Logical segment numbers and ND-100 segment count
        public byte ProgramLogicalSegmentNumber { get; set; }  // PR
        public byte DataLogicalSegmentNumber { get; set; }     // DA
        public ushort ND100SegmentCount { get; set; }          // NOOFN100

        // Octal 0114+: ND-100 RT Segments (10 × 12 bytes = 120 bytes)
        public ND100RTSegment[] ND100Segments { get; set; } = new ND100RTSegment[MAX_N100_SEGMENTS];

        // Octal 0306-0410:  Common part shared with SEG and DOM 
        public CommonPart common = new CommonPart();


        // Octal 0410-1110: Indirect segments (32 segments × 10 bytes each = 320 bytes)
        public IndirectSegment[] IndirectSegments { get; set; } = new IndirectSegment[MAX_LINKED_SEGMENTS];

        // Octal 1110-1113: LANGUAGE and MSAL (Main Start Address Language)
        public uint LanguageAndMSAL { get; set; }

        // Octal 1114-1117:Indexes to free text in name pool
        public ushort IDX_MIN { get; set; }
        public ushort IDX_MAX { get; set; }

        public string IDMessage { get; set; } = string.Empty; // Set name from min and max ??

        // Octal 1124-2124: Linked segments (32 × 8 bytes = 256 bytes)
        public LinkedSegment[] LinkedSegments { get; set; } = new LinkedSegment[MAX_LINKED_SEGMENTS];


        public string DumpHeaderInfo(bool verbose = true)
        {
            StringBuilder sb = new StringBuilder();
            // Dump header information
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"SEG HEADER: ");
            sb.AppendLine("═══════════════════════════════════════════════════════");


            sb.AppendLine(Segment.DumpInfo(verbose));

            // Octal 0110-0113: Logical segment numbers and ND-100 segment count

            sb.AppendLine($"PR  :  0x{ProgramLogicalSegmentNumber:X2} (Logical segment no for PROGRAM)");
            sb.AppendLine($"PR  :  0x{DataLogicalSegmentNumber:X2} (Logical segment no for DATA");
            sb.AppendLine($"PR  :  0x{ND100SegmentCount:X4} (N) (No. of matched ND-100 RT segments)");

            // 10 * ND-100 RT Segments
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"ND-100 RT Segments");
            sb.AppendLine("═══════════════════════════════════════════════════════");
            for (int i = 0; i < MAX_N100_SEGMENTS; i++)
            {
                if ((verbose) || (ND100Segments[i].IsUsed))
                {
                    sb.AppendLine(ND100Segments[i].DumpInfo());
                }
            }

            // *** Bytes 306 to 00410 *** Initialize common part ***
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine(common.DumpHeaderInfo());


            // *** The following 10 bytes ar repeated for 32 indirect segments starting at 0410***
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"Indirect segments");
            sb.AppendLine("═══════════════════════════════════════════════════════");


            for (int i = 0; i < MAX_LINKED_SEGMENTS; i++)
            {
                if (verbose || (IndirectSegments[i].IsUsed))
                {
                    sb.AppendLine(IndirectSegments[i].DumpInfo(verbose));
                }
            }

            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($" Source Language mask and MSA Language");
            sb.AppendLine("═══════════════════════════════════════════════════════");



            //sb.AppendLine($"LANGUAGE           :  {GetLanguageName()}");
            sb.AppendLine($"LANGUAGE           :  0x{LanguageAndMSAL:X8}");
            sb.AppendLine($"MIN                :  0x{IDX_MIN:X4}");
            sb.AppendLine($"MAX                :  0x{IDX_MAX:X4}");


            //1120 reserved 4 bytes

            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($" Linked Segments");
            sb.AppendLine("═══════════════════════════════════════════════════════");


            // The following four words are repeated for 32 linked segments
            for (int i = 0; i < MAX_LINKED_SEGMENTS; i++)
            {
                if (verbose || (LinkedSegments[i].IsUsed))
                {
                    sb.AppendLine(LinkedSegments[i].DumpInfo(verbose));
                }
            }
            return sb.ToString();
        }

    }
}
