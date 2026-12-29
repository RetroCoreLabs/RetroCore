//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using System.Text;

/*
  
 
 *** DOMAIN Header ***

| Feature                              |
| -------------------------------------|
| Identification (Shared with SEG)     |
| Privileges                           |
| (Execute processor)                  |
| Mother domain                        |
| 16 child domains                     |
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
| 64 segment defs - slave or linked segments |
| Name pool, fills the page            |
*/


namespace RetroCore.CPU.ND500.Helpers.Headers
{

    /// <summary>
    /// ND-500 DOMAIN File (.DOM) Structure Parser
    ///
    /// ⚠️ IMPORTANT: This class is ONLY for .DOM (Domain) files, NOT for .SEG (Segment) files!
    /// Domain and Segment files have different header structures - do not mix them up!
    ///
    /// DOM files are self-contained executable programs for the ND-500 coprocessor.
    /// They contain domain headers, debug information, link information, and one or more slave segments.
    ///
    /// File Structure:
    /// - Pages 0-1 (8KB): Domain Header (2 pages, octal 00000-10000)
    /// - Debug Info Area (variable size, default 2MB)
    /// - Link Info Area (variable size, default 2MB)
    /// - Slave Segment 1 (Program + Data)
    /// - Slave Segment 2...
    /// - Indirect Segment References (mother + 16 children + others)
    ///
    /// Reference: ND-860289-2-EN ND Linker Manual, pages 239-251 (DOMAIN format)
    /// Reference: E:\Dev\Ronny\NDInsight\Developer\Workflow\LINKING-GUIDE-500-DEEP-DIVE.md Section 3.2 &amp; 8.2
    /// Reference: domain_segment_layout.md (Appendix E - The New Domain Format)
    /// </summary>
    public class DOMHeader : HelperBase
    {

        /// <summary>
        /// Constructor that initialises the DOMHeader from a byte array
        /// </summary>
        /// <param name="header"></param>
        /// <exception cref="ArgumentException"></exception>
        public DOMHeader(byte[] header)
        {
            if (header == null || header.Length != HEADER_SIZE)
                throw new ArgumentException($"Invalid header data. Must be {HEADER_SIZE} bytes");


            // *** BYTES 0020 to 27  ***
            DomainPrivileges1 = (DomainPrivileges1)Load16(header, 0x10); // 0ct 20
            DomainPrivileges2 = Load16(header, 0x12); // 0ct 22
            DomainPrivileges3 = Load16(header, 0x14); // 0ct 24
            DomainPrivileges4 = Load16(header, 0x16); // 0ct 26


            // Skipping reserved 0030-0041

            // Executing processor (0042-0046)
            // TODO: WHat is excecuting processor?



            // **** BYTES 0046 to 304 *** Mother + 16 child domains *****
            MotherDomain.Init(header, 0, 0x26); // Octal 0046 = 0x26
            for (int i = 0; i < 16; i++)
            {
                ChildDomains[i] = new DomainReference();

                ChildDomains[i].Init(header, i + 1, 0x2E + (i * 8)); // Octal 0056 = 0x2E
            }



            // *** Bytes 306 to 00410 *** Initialize common part ***
            common.Init(header);


            // ** Bytes 000410 to 001110 *** 32 Indirect segmens a 10 bytes ***
            for (int i = 0; i < MAX_INDIRECT_SEGMENTS; i++)
            {
                IndirectSegments[i] = new IndirectSegment();
                IndirectSegments[i].Init(header, i, 0x410 + (i * 10)); // Start at octal 0410. SIze is 10 bytes
            }

            // Read 32 segment descriptors starting at octal 1124 (0x254)
            // Each segment is 56 bytes (28 program + 28 data), stored contiguously
            const int SEGTAB_START = 0x254;  // Octal 1124
            const int SEGMENT_SIZE = 56;      // 28 bytes program + 28 bytes data
            for (int i = 0; i < MAX_SEGMENTS; i++)
            {
                SegmentDescriptors[i] = new SegmentDescriptor();
                SegmentDescriptors[i].Init(header, i, SEGTAB_START + (i * SEGMENT_SIZE));
            }

            // Read the last bits
            LanguageAndMSAL = Load32(header, 0x248); // Octal 1110
            INDEX_FREE_TEXT_MIN = Load16(header, 0x24C); // Octal 1114
            INDEX_FREE_TEXT_MAX = Load16(header, 0x24E); // Octal 1116

        }

        #region Data fields
        // Octal 0020-0027: Domain privileges

        /// <summary>
        /// BIT 15 - Enable Escape (Background monitor executes MON71/MON72 after place)
        /// Bit 14 - Privileged instructions allowed (ND use only, cannot place domain)
        /// Bot 13-0 - Future use
        ///
        /// Octal 020
        /// </summary>
        public DomainPrivileges1 DomainPrivileges1 { get; set; }

        /// <summary>
        /// Future use
        /// Octal 22
        /// </summary>
        public ushort DomainPrivileges2 { get; set; }

        /// <summary>
        /// Future use
        /// Octal 24
        /// </summary>
        public ushort DomainPrivileges3 { get; set; }

        /// <summary>
        /// Future use
        /// Octal 26
        /// </summary>
        public ushort DomainPrivileges4 { get; set; }

        // Octal 030-41 RESERVED (10 bytes)


        /// <summary>
        /// Octal 0046-0055: Mother Domain Reference (8 bytes)
        ///
        /// </summary>
        public DomainReference MotherDomain { get; set; } = new DomainReference();

        /// <summary>
        /// Octal 0056-0245: Child Domain References (16 × 8 bytes)
        /// </summary>
        public DomainReference[] ChildDomains { get; set; } = new DomainReference[16];


        // NOTE: Documentation page 242 shows alignment at octal 0266, but correct offset is 0256
        //       Alignment padding: octal 0256-0303 (24 bytes decimal, shown as "30 bytes" in octal notation)
        // Octal 0304-0305: Alignment padding (2 bytes)


        public CommonPart common = new CommonPart();

        /// <summary>
        /// Octal 0410+: Indirect segments (32 segments × 10 bytes each)
        /// </summary>
        public IndirectSegment[] IndirectSegments { get; set; } = new IndirectSegment[MAX_INDIRECT_SEGMENTS];

        /// <summary>
        /// Octal 1110: LANGUAGE and MSAL (Main Start Address Language)
        /// Bits 7-0:   MSAL (MSA Language code) - values 0-9 defined
        /// Bits 15-8:  Not used (reserved)
        /// Bits 31-16: LANGUAGE (source language bitmask - each bit = different language)
        /// </summary>
        public uint LanguageAndMSAL { get; set; }

        /// <summary>
        /// Octal 1114: Minimum index for free text messages 
        /// </summary>
        public ushort INDEX_FREE_TEXT_MIN { get; set; }

        /// <summary>
        /// Octal 1116: Max index for free text messages 
        /// </summary>
        public ushort INDEX_FREE_TEXT_MAX { get; set; }


        /// <summary>
        /// Segment descriptors (32 segments, variable offsets per SEGTABDISP table)
        /// </summary>
        public SegmentDescriptor[] SegmentDescriptors { get; set; } = new SegmentDescriptor[MAX_SEGMENTS];


        /// <summary>
        /// Segments loaded ?? Set during load ?? TODO: !!
        /// </summary>
        public int SegmentCount { get; set; }

        #endregion Data fields

        #region Helper functions
        /// <summary>
        /// Get MSAL (MSA Language) code from LANGUAGE field (bits 7-0)
        /// Language codes from NRF MSA control group specification:
        /// 0 = ND-500 Assembler
        /// 1 = FORTRAN-500
        /// 2 = PLANC
        /// 3 = PASCAL
        /// 4 = COBOL
        /// 5 = BASIC
        /// 6 = C
        /// 7 = NPL (Nord Programming Language)
        /// 8 = MAC (Macro Assembler)
        /// </summary>
        public byte GetMSALCode() => (byte)(LanguageAndMSAL & 0xFF);

        /// <summary>
        /// Get human-readable language name from MSAL code
        /// </summary>
        public string GetLanguageName()
        {
            return GetMSALCode() switch
            {
                0 => "ND-500 Assembler",
                1 => "FORTRAN-500",
                2 => "PLANC",
                3 => "PASCAL",
                4 => "COBOL",
                5 => "BASIC",
                6 => "C",
                7 => "NPL",
                8 => "MAC",
                _ => $"Unknown ({GetMSALCode()})"
            };
        }

        /// <summary>
        /// Get LANGUAGE bitmask (bits 31-16)
        /// Each bit represents a different source language used
        /// </summary>
        public ushort GetLanguageMask() => (ushort)(LanguageAndMSAL >> 16 & 0xFFFF);

        /// <summary>
        /// Get reserved bits (bits 15-8)
        /// </summary>
        public byte GetReservedBits() => (byte)(LanguageAndMSAL >> 8 & 0xFF);
        internal string? DumpHeaderInfo(bool verbose = true)
        {


            StringBuilder sb = new StringBuilder();
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"DOM HEADER: ");
            sb.AppendLine("═══════════════════════════════════════════════════════");


            // *** BYTES 0020 to 27  ***
            sb.AppendLine($"DomainPrivileges1  :  0x{(ushort)(DomainPrivileges1):X4}  {DomainPrivileges1}");
            //			sb.AppendLine($"DomainPrivileges2  :  0x{DomainPrivileges2:X4}");
            //			sb.AppendLine($"DomainPrivileges3  :  0x{DomainPrivileges3:X4}");
            //			sb.AppendLine($"DomainPrivileges4  :  0x{DomainPrivileges4:X4}");


            // **** BYTES 0046 to 304 *** Mother + 16 child domains *****
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"Mother and child domains");
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine(MotherDomain.DumpInfo(verbose));

            for (int i = 0; i < 16; i++)
            {
                if (verbose || (ChildDomains[i].IsUsed))
                {
                    sb.AppendLine(ChildDomains[i].DumpInfo(verbose));
                    sb.AppendLine("----");
                }
            }


            // *** Bytes 306 to 00410 *** Initialize common part ***
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine(common.DumpHeaderInfo());

            // ** Bytes 000410 to 001110 *** 32 Indirect segmens a 10 bytes ***
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"Indirect segments");
            sb.AppendLine("═══════════════════════════════════════════════════════");


            for (int i = 0; i < MAX_INDIRECT_SEGMENTS; i++)
            {
                if (verbose || (IndirectSegments[i].IsUsed))
                {
                    sb.AppendLine(IndirectSegments[i].DumpInfo(verbose));
                    sb.AppendLine("----");
                }
            }

            // Read the last bits
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($" Source Language mask and MSA Language");
            sb.AppendLine("═══════════════════════════════════════════════════════");



            sb.AppendLine($"LANGUAGE           :  {GetLanguageName()}");
            sb.AppendLine($"LANGUAGE           :  0x{LanguageAndMSAL:X8}");
            sb.AppendLine($"MIN                :  0x{INDEX_FREE_TEXT_MIN:X4}");
            sb.AppendLine($"MAX                :  0x{INDEX_FREE_TEXT_MAX:X4}");

            // The following is repeated for 32 segmens.
            // The displacement of each segment descripor is listed in the table SEGTABDISP

            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"Segments");
            sb.AppendLine("═══════════════════════════════════════════════════════");

            for (int i = 0; i < MAX_SEGMENTS; i++)
            {
                if (verbose || (SegmentDescriptors[i].Type != SegmentType.Unused))
                {
                    sb.AppendLine(SegmentDescriptors[i].DumpInfo(verbose));
                    sb.AppendLine("----");
                }
            }

            return sb.ToString();
        }

        #endregion Helper functions
    }

    #region Domain Reference (Mother/Child Domains)

    /// <summary>
    /// Domain reference for mother and child domains (8 bytes each)
    /// Octal offset 0046+ (repeated 17 times: 1 mother + 16 children)
    /// </summary> 
    public class DomainReference : HelperBase
    {
        int DomainID { get; set; }         // Domain ID (1-16 for children, 0 for mother)
        public ushort MinIndex { get; set; }  // MIN index to domain name in name pool
        public ushort MaxIndex { get; set; }  // MAX index to domain name in name pool
        public uint LinkKey { get; set; }   // Should match LINKLOCK of referenced domain

        public string DomainName { get; set; } = string.Empty;  // Resolved from name pool
        public bool IsUsed => MinIndex != 0 || MaxIndex != 0;

        internal void Init(byte[] header, int dom, int offset)
        {
            DomainID = dom;
            MinIndex = Load16(header, offset + 0);
            MaxIndex = Load16(header, offset + 2);
            LinkKey = Load32(header, offset + 4);

            DomainName = ResolveName(header, MinIndex, MaxIndex);
        }

        public string DumpInfo(bool verbsose = true)
        {
            StringBuilder sb = new StringBuilder();

            sb.AppendLine($"Domain ID  : {DomainID}");
            sb.AppendLine($"MinIndex   : 0x{MinIndex:X4}");
            sb.AppendLine($"MaxIndex   : 0x{MaxIndex:X4}");
            sb.AppendLine($"LinkKey    : 0x{LinkKey:X8}");
            sb.AppendLine($"DomainName : {DomainName}");
            sb.AppendLine($"IsUsed     : {IsUsed}");



            return sb.ToString();
        }
    }

    #endregion  Domain Reference (Mother/Child Domains)



    #region DOM File

#if false
	public class DOMFile
	{
		public DomainHeader Header { get; set; } = new DomainHeader();
		public byte[] DebugInfo { get; set; }
		public byte[] LinkInfo { get; set; }
		public SlaveSegment[] Segments { get; set; } = new SlaveSegment[MAX_SEGMENTS];
		public string SourceFilePath { get; set; } = string.Empty;
		public byte[] NamePool { get; set; }  // Name pool data (starts at octal 4524, ends at octal 10000)

		public DOMFile()
		{
			for (int i = 0; i < MAX_SEGMENTS; i++)
				Segments[i] = new SlaveSegment { SegmentNumber = (byte)i };
		}

		public long CalculateTotalSize()
		{
			long size = HEADER_SIZE;
			size += Header.DebugAreaSize * PAGE_SIZE;
			size += Header.LinkAreaSize * PAGE_SIZE;
			for (int i = 0; i < MAX_SEGMENTS; i++)
				if (Header.SegmentDescriptors[i].IsPresent)
					size += Header.SegmentDescriptors[i].TotalSize;
			return size;
		}
	}
#endif

    #endregion DOM File

    #region Slave Segment


    public class SlaveSegment
    {
        public byte SegmentNumber { get; set; }
        public byte[] ProgramData { get; set; }
        public byte[] DataData { get; set; }
        public bool HasProgram => ProgramData != null && ProgramData.Length > 0;
        public bool HasData => DataData != null && DataData.Length > 0;
    }

    #endregion Slave Segment

    #region Utility
#if false
		public static string GetDOMSummary(DOMFile domFile)
		{
			StringBuilder sb = new StringBuilder();
			sb.AppendLine("═══════════════════════════════════════════════════════════");
			sb.AppendLine("  ND-500 DOM FILE SUMMARY");
			sb.AppendLine("═══════════════════════════════════════════════════════════");
			sb.AppendLine();
			sb.AppendLine($"File:          {Path.GetFileName(domFile.SourceFilePath)}");
			sb.AppendLine($"LinkLock:      0x{domFile.Header.LinkLock:X8} ({(domFile.Header.LinkLock == UNIVERSAL_LINKLOCK || domFile.Header.LinkLock == 0x0000FFFF ? "UNIVERSAL" : domFile.Header.LinkLock.ToString())})");
			sb.AppendLine($"Version:       {domFile.Header.GetVersionString()} (0x{domFile.Header.Version:X2}.0x{domFile.Header.Revision:X2})");
			sb.AppendLine($"Target CPU:    {domFile.Header.GetMachineName()}");
			sb.AppendLine($"Target OS:     {domFile.Header.GetOSTypeName()}");
			sb.AppendLine($"Language:      {domFile.Header.GetLanguageName()} (MSAL={domFile.Header.GetMSALCode()}, Mask=0x{domFile.Header.GetLanguageMask():X4})");
			sb.AppendLine($"Flags:         0x{(byte)domFile.Header.Flags:X2} ({domFile.Header.Flags})");
			sb.AppendLine($"Start Address: 0x{domFile.Header.StartAddress:X8}");
			sb.AppendLine($"THA:           0x{domFile.Header.THA:X8}");
			sb.AppendLine($"Segments:      {domFile.Header.SegmentCount}");
			sb.AppendLine();

			sb.AppendLine("Segment Layout:");
			for (int i = 0; i < MAX_SEGMENTS; i++)
			{
				var desc = domFile.Header.SegmentDescriptors[i];
				if (desc.IsPresent)
				{
					string typeStr = desc.Type.ToString().PadRight(18);
					sb.AppendLine($"  Seg {i,2}: {typeStr} P={desc.ProgramSize,5} pages  D={desc.DataSize,5} pages  ({desc.TotalSize / 1024,6} KB)");
				}
			}
			sb.AppendLine();

			sb.AppendLine("Trap Configuration:");
			sb.AppendLine($"  THA:  0x{domFile.Header.TrapInfo.THA:X8}  (Trap Handler Address)");
			sb.AppendLine($"  MTE:  0x{domFile.Header.TrapInfo.MTE:X8}  (Memory Trapping Enable)");
			sb.AppendLine($"  OTE:  0x{domFile.Header.TrapInfo.OTE:X8}  (Overflow Trapping Enable)");
			sb.AppendLine($"  CTE:  0x{domFile.Header.TrapInfo.CTE:X8}  (Condition Trapping Enable)");
			sb.AppendLine($"  TEMM: 0x{domFile.Header.TrapInfo.TEMM:X8}  (Trap Enable Mask Mode)");
			sb.AppendLine();

			sb.AppendLine("Linked Indirect Segments:");
			bool hasIndirect = false;
			for (int i = 0; i < MAX_INDIRECT_SEGMENTS; i++)
			{
				var indirect = domFile.Header.IndirectSegments[i];
				if (indirect.IsUsed)
				{
					sb.AppendLine($"  Slot {i,2}: LogSeg={indirect.LogicalSegmentNumber,2} LinkKey=0x{indirect.LinkKey:X4} Name='{indirect.DomainName}'");
					hasIndirect = true;
				}
			}
			if (!hasIndirect)
				sb.AppendLine("  (none)");
			sb.AppendLine();

			long debugKB = domFile.Header.DebugAreaSize * PAGE_SIZE / 1024;
			long linkKB = domFile.Header.LinkAreaSize * PAGE_SIZE / 1024;
			long totalKB = domFile.CalculateTotalSize() / 1024;

			sb.AppendLine($"Areas:");
			sb.AppendLine($"  Debug Info:   {domFile.Header.DebugAreaSize,5} pages  ({debugKB,6} KB)");
			sb.AppendLine($"  Link Info:    {domFile.Header.LinkAreaSize,5} pages  ({linkKB,6} KB)");
			sb.AppendLine($"  Total Size:   {totalKB,6} KB  ({totalKB / 1024,4} MB)");
			sb.AppendLine();

			return sb.ToString();
		}
#endif
    #endregion

}

/*
 * 
 * 	DomainHeader header = new DomainHeader();

			// Read the entire header into a byte array for easier octal offset access
			byte[] headerBytes = reader.ReadBytes(HEADER_SIZE);

			// Octal 0000-0003: LINKLOCK random number (32-bit)
			// Link keys in other domains should match this lock
			header.LinkLock = BitConverter.ToUInt32(headerBytes, 0);

			// Octal 0004-0017: Packed byte fields within 16-bit words
			// Read 16-bit words then extract individual bytes/fields
			ushort word_004_005 = BitConverter.ToUInt16(headerBytes, Convert.ToInt32("004", 8));  // Octal 004-005 = decimal 4-5
			ushort word_006_007 = BitConverter.ToUInt16(headerBytes, Convert.ToInt32("006", 8));  // Octal 006-007 = decimal 6-7
			ushort word_010_011 = BitConverter.ToUInt16(headerBytes, Convert.ToInt32("010", 8));  // Octal 010-011 = decimal 8-9

			// Extract packed bytes from 16-bit word
			// NOTE: BitConverter uses host endianness (little-endian on x86).
			// If DOM files are big-endian (native ND-500 format), byte swap may be needed.
			header.Version = (byte)(word_004_005 & 0xFF);              // Low byte of word at 004-005
			header.Revision = (byte)(word_004_005 >> 8 & 0xFF);       // High byte of word at 004-005
			header.Flags = (DomainFlags)word_006_007;                   // Full 16-bit FLAGS word at 006-007
			header.OSId = (byte)(word_010_011 & 0xFF);                  // Low byte of word at 010-011
			header.Reserved1 = (byte)(word_010_011 >> 8 & 0xFF);      // High byte of word at 010-011

			// Octal 0020: Domain Privileges (assume 32-bit)
			header.DomainPrivileges = BitConverter.ToUInt32(headerBytes, Convert.ToInt32("20", 8));

			// Octal 0046-0266: Mother and Child Domain References (17 × 8 bytes)
			int domainRefOffset = Convert.ToInt32("046", 8);  // 38 decimal

			// Read mother domain (first 8 bytes)
			if (domainRefOffset + 8 <= headerBytes.Length)
			{
				header.MotherDomain.MinIndex = BitConverter.ToUInt16(headerBytes, domainRefOffset);
				header.MotherDomain.MaxIndex = BitConverter.ToUInt16(headerBytes, domainRefOffset + 2);
				header.MotherDomain.LinkKey = BitConverter.ToUInt16(headerBytes, domainRefOffset + 4);
				header.MotherDomain.Reserved = BitConverter.ToUInt16(headerBytes, domainRefOffset + 6);
			}

			// Read 16 child domains
			for (int i = 0; i < 16; i++)
			{
				int offset = domainRefOffset + 8 + i * 8;
				if (offset + 8 <= headerBytes.Length)
				{
					header.ChildDomains[i].MinIndex = BitConverter.ToUInt16(headerBytes, offset);
					header.ChildDomains[i].MaxIndex = BitConverter.ToUInt16(headerBytes, offset + 2);
					header.ChildDomains[i].LinkKey = BitConverter.ToUInt16(headerBytes, offset + 4);
					header.ChildDomains[i].Reserved = BitConverter.ToUInt16(headerBytes, offset + 6);
				}
			}

			// Octal 0304-0307: FREIND field (free pointer in name pool)
			// Actual 16-bit value is at offset 0306-0307 (first 2 bytes are padding)
			int freindOffset = Convert.ToInt32("306", 8);  // 198 decimal
			header.FreeIndexInNamePool = BitConverter.ToUInt16(headerBytes, freindOffset);

			// Octal 0310-0313: Debug Info area LB - octal 0310 = 200 decimal
			int debugOffset = Convert.ToInt32("310", 8);
			header.DebugAreaOffset = BitConverter.ToUInt32(headerBytes, debugOffset);

			// Octal 0314-0317: Debug Info area SZ - octal 0314 = 204 decimal
			header.DebugAreaSize = BitConverter.ToUInt32(headerBytes, debugOffset + 4);

			// Octal 0320-0323: Link Info area LB - octal 0320 = 208 decimal
			int linkOffset = Convert.ToInt32("320", 8);
			header.LinkAreaOffset = BitConverter.ToUInt32(headerBytes, linkOffset);

			// Octal 0324-0327: Link Info area SZ - octal 0324 = 212 decimal
			header.LinkAreaSize = BitConverter.ToUInt32(headerBytes, linkOffset + 4);

			// Octal 0330: Start address - octal 0330 = 216 decimal
			int startOffset = Convert.ToInt32("330", 8);
			header.StartAddress = BitConverter.ToUInt32(headerBytes, startOffset);

			// Octal 0334: Restart address - octal 0334 = 220 decimal
			header.RestartAddress = BitConverter.ToUInt32(headerBytes, Convert.ToInt32("334", 8));

			// Octal 0340: THA - octal 0340 = 224 decimal
			header.THA = BitConverter.ToUInt32(headerBytes, Convert.ToInt32("340", 8));

			// Octal 0344-0403: Trap enabling (MTE2/1, OTE2/1, CTE2/1, TEMM2/1)
			// Note: These are 64-bit values split into Most/Least significant 32-bit words
			int trapOffset = Convert.ToInt32("344", 8);  // 228 decimal
			uint mte2 = BitConverter.ToUInt32(headerBytes, trapOffset);
			uint mte1 = BitConverter.ToUInt32(headerBytes, trapOffset + 4);
			uint ote2 = BitConverter.ToUInt32(headerBytes, trapOffset + 8);
			uint ote1 = BitConverter.ToUInt32(headerBytes, trapOffset + 12);
			uint cte2 = BitConverter.ToUInt32(headerBytes, trapOffset + 16);
			uint cte1 = BitConverter.ToUInt32(headerBytes, trapOffset + 20);
			uint temm2 = BitConverter.ToUInt32(headerBytes, trapOffset + 24);
			uint temm1 = BitConverter.ToUInt32(headerBytes, trapOffset + 28);

			// Store in TrapBlock (using least significant 32 bits for compatibility)
			header.TrapInfo.MTE = mte1;
			header.TrapInfo.OTE = ote1;
			header.TrapInfo.CTE = cte1;
			header.TrapInfo.TEMM = temm1;

			// Octal 0404: Process priority - octal 0404 = 260 decimal
			header.ProcessPriority = BitConverter.ToUInt32(headerBytes, Convert.ToInt32("404", 8));

			// Octal 0410+: Indirect segments (32 segments × 10 bytes each)
			int indirectOffset = Convert.ToInt32("410", 8);  // 264 decimal
			for (int i = 0; i < MAX_INDIRECT_SEGMENTS; i++)
			{
				int offset = indirectOffset + i * 10;
				if (offset + 10 <= headerBytes.Length)
				{
					header.IndirectSegments[i].MinIndex = BitConverter.ToUInt16(headerBytes, offset);     // +0
					header.IndirectSegments[i].MaxIndex = BitConverter.ToUInt16(headerBytes, offset + 2); // +2
					header.IndirectSegments[i].LinkKey = BitConverter.ToUInt16(headerBytes, offset + 4);  // +4
					header.IndirectSegments[i].LogicalSegmentNumber = BitConverter.ToUInt16(headerBytes, offset + 6); // +6
					header.IndirectSegments[i].Reserved = BitConverter.ToUInt16(headerBytes, offset + 8); // +8 (reserved)
				}
			}

			// Octal 1110: LANGUAGE and MSAL (Main Start Address Language) - octal 1110 = 584 decimal
			// NOTE: This field is stored in BIG-ENDIAN format (unlike most other fields)
			// Format: *LANGUAGE res. | *MSAL
			// Bits 31-24: LANGUAGE upper byte
			// Bits 23-16: LANGUAGE lower byte
			// Bits 15-8:  reserved
			// Bits 7-0:   MSAL language code (0=Asm, 1=Fortran, 2=Planc, 3=Pascal, 4=Cobol, 5=Basic, 6=C, 7=NPL, 8=MAC)
			int languageOffset = Convert.ToInt32("1110", 8);  // 584 decimal
			if (languageOffset + 4 <= headerBytes.Length)
			{
				// Read as big-endian (swap bytes)
				byte byte0 = headerBytes[languageOffset];
				byte byte1 = headerBytes[languageOffset + 1];
				byte byte2 = headerBytes[languageOffset + 2];
				byte byte3 = headerBytes[languageOffset + 3];
				header.LanguageAndMSAL = (uint)byte0 << 24 | (uint)byte1 << 16 | (uint)byte2 << 8 | byte3;
			}

			// Segment descriptors will be parsed later by ParseSegmentDescriptorsFromFile()
			// after we have access to the full file stream
			header.SegmentCount = 0;  // Will be set by ParseSegmentDescriptorsFromFile

			// Read name pool and resolve domain/segment names
			byte[] namePool = ReadNamePool(headerBytes);

			// Resolve mother domain name
			if (header.MotherDomain.IsUsed)
			{
				header.MotherDomain.DomainName = ResolveName(namePool, header.MotherDomain.MinIndex, header.MotherDomain.MaxIndex);
			}

			// Resolve child domain names
			for (int i = 0; i < 16; i++)
			{
				if (header.ChildDomains[i].IsUsed)
				{
					header.ChildDomains[i].DomainName = ResolveName(namePool, header.ChildDomains[i].MinIndex, header.ChildDomains[i].MaxIndex);
				}
			}

			// Resolve indirect segment domain names
			for (int i = 0; i < MAX_INDIRECT_SEGMENTS; i++)
			{
				if (header.IndirectSegments[i].IsUsed)
				{
					header.IndirectSegments[i].DomainName = ResolveName(namePool, header.IndirectSegments[i].MinIndex, header.IndirectSegments[i].MaxIndex);
				}
			}

			return header;
*/
