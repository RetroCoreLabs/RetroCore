//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The microSPARC-II instruction and data cache memories: their tag and data arrays, the
    /// diagnostic ASIs 0x0C to 0x0F, and the line flushes of ASIs 0x10 to 0x14.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// microSPARC-II User's Manual (Sun Microsystems, Rev 1.1, July 1994): chapter 6 (data cache,
    /// pages 125 to 131), chapter 7 (instruction cache, pages 133 to 138), the ASI descriptions
    /// of pages 204 to 206 and Table 55 (flush criteria, pages 205 and 206).
    /// <para><b>Geometry</b></para>
    ///  - Data cache: 8 KB, direct mapped, 512 lines of 16 bytes, virtually indexed (VA 12:4)
    ///    and virtually tagged (Figure 6.1: VA TAG 31:13, R 12, CONTEXT 11:4, ACC 3:1, V 0).
    ///  - Instruction cache: 16 KB, direct mapped, 512 lines of 32 bytes, index VA 13:5
    ///    (Figure 7.1: VA TAG 31:14, R 13:12, CONTEXT 11:4, ACC 3:1, V 0).
    /// <para><b>What this class is not (yet)</b></para>
    /// The lookup on a load, store or fetch with the caches on is not here: the manual does not
    /// say whether the context field takes part in a hit (the comparators on pages 126 and 134
    /// draw only the VA tag), and the store-miss rule differs between chapter 6 and the PCR SA
    /// bit. The SS5 machine keeps IE and DE from being set until that is settled. With both off
    /// "every access misses" (page 79), so the arrays are only reached through the ASIs.
    /// <para><b>Reset and power-on</b></para>
    /// "the data and instruction cache rams ... remain unchanged by the assertion of Reset"
    /// (page 173). ASSUMPTION: the arrays start all zero (every V bit clear) when the model is
    /// built; the manual does not give their power-on contents. The SS5 PROM clears every tag
    /// itself before it uses the caches.
    /// <para><b>The reserved R bits</b></para>
    /// Data tag bit 12 and instruction tag bits 13:12 are "reserved" (Figures 6.1 and 7.1; the
    /// microSPARC-IIep manual says the same), and no document says what they read as. The SS5
    /// PROM's tag tests write all ones and mask them off before comparing (0xFFFFEFFF for the data
    /// tags, 0xFFFFCFFF for the instruction tags), so the PROM passes either way. ASSUMPTION, Ronny's
    /// decision of 2026-11-02: they are stored and read back as written, like the other tag bits.
    /// </remarks>
    public sealed class MicroSparc2Caches
    {
        private readonly uint[] _dataTags = new uint[Lines];
        private readonly byte[] _data = new byte[DataBytes];
        private readonly uint[] _instructionTags = new uint[Lines];
        private readonly uint[] _instructionWords = new uint[InstructionBytes / 4];

        private const int Lines = 512;
        private const int DataBytes = 8 * 1024;
        private const int InstructionBytes = 16 * 1024;

        private const uint TagValid = 1u;
        private const int TagContextShift = 4;
        private const uint TagContextMask = 0xFFu;
        // The VA tag fields.
        private const uint DataTagVa = 0xFFFF_E000u;
        private const uint InstructionTagVa = 0xFFFF_C000u;

        /// <summary>
        /// The flush types of Table 55, by ASI bits 2:0.
        /// </summary>
        public enum LineFlushType
        {
            /// <summary>
            /// ASI 0x10: (S or CNTXT) and VA 31:12.
            /// </summary>
            Page = 0,

            /// <summary>
            /// ASI 0x11: (S or CNTXT) and VA 31:18 (printed "VA[13:18]", read as 31:18).
            /// </summary>
            Segment = 1,

            /// <summary>
            /// ASI 0x12: (S or CNTXT) and VA 31:24.
            /// </summary>
            Region = 2,

            /// <summary>
            /// ASI 0x13: U and CNTXT.
            /// </summary>
            Context = 3,

            /// <summary>
            /// ASI 0x14: U.
            /// </summary>
            User = 4,
        }

        /// <summary>
        /// ASI 0x0E word load: the data cache tag of the line VA 12:4 selects (page 128).
        /// </summary>
        /// <param name="virtualAddr">
        /// The load address; bits other than 12:4 are ignored.
        /// </param>
        /// <returns>
        /// The tag word of Figure 6.1, the reserved R bits as written (see the class remarks).
        /// </returns>
        public uint ReadDataTag(uint virtualAddr) => _dataTags[(virtualAddr >> 4) & (Lines - 1)];

        /// <summary>
        /// ASI 0x0E word store: writes the data cache tag of the line VA 12:4 selects.
        /// </summary>
        /// <param name="virtualAddr">
        /// The store address; bits other than 12:4 are ignored.
        /// </param>
        /// <param name="value">
        /// The tag word of Figure 6.1; V = 0 empties the line (page 130).
        /// </param>
        public void WriteDataTag(uint virtualAddr, uint value)
        {
            _dataTags[(virtualAddr >> 4) & (Lines - 1)] = value;
        }

        /// <summary>
        /// ASI 0x0C word load: the instruction cache tag of the line VA 13:5 selects (page 135).
        /// </summary>
        /// <param name="virtualAddr">
        /// The load address; bits other than 13:5 are ignored.
        /// </param>
        /// <returns>
        /// The tag word of Figure 7.1, the reserved R bits as written (see the class remarks).
        /// </returns>
        public uint ReadInstructionTag(uint virtualAddr) => _instructionTags[(virtualAddr >> 5) & (Lines - 1)];

        /// <summary>
        /// ASI 0x0C word store: writes the instruction cache tag of the line VA 13:5 selects.
        /// </summary>
        /// <param name="virtualAddr">
        /// The store address; bits other than 13:5 are ignored.
        /// </param>
        /// <param name="value">
        /// The tag word of Figure 7.1; V = 0 empties the line (page 137).
        /// </param>
        public void WriteInstructionTag(uint virtualAddr, uint value)
        {
            _instructionTags[(virtualAddr >> 5) & (Lines - 1)] = value;
        }

        /// <summary>
        /// ASI 0x0D word load: the instruction cache word VA 13:2 selects (page 134).
        /// </summary>
        /// <param name="virtualAddr">
        /// The load address; the other bits roll over.
        /// </param>
        /// <returns>
        /// The instruction word.
        /// </returns>
        public uint ReadInstructionWord(uint virtualAddr) => _instructionWords[(virtualAddr >> 2) & (InstructionBytes / 4 - 1)];

        /// <summary>
        /// ASI 0x0D word store: writes the instruction cache word VA 13:2 selects.
        /// </summary>
        /// <param name="virtualAddr">
        /// The store address; the other bits roll over.
        /// </param>
        /// <param name="value">
        /// The instruction word.
        /// </param>
        public void WriteInstructionWord(uint virtualAddr, uint value)
        {
            _instructionWords[(virtualAddr >> 2) & (InstructionBytes / 4 - 1)] = value;
        }

        /// <summary>
        /// ASI 0x0F word load: the data cache word at VA 12:0 (page 127; the array is big-endian).
        /// </summary>
        /// <param name="virtualAddr">
        /// The load address, word aligned; the other bits roll over.
        /// </param>
        /// <returns>
        /// The data word.
        /// </returns>
        public uint ReadDataWord(uint virtualAddr)
        {
            int i = (int)(virtualAddr & (DataBytes - 4));
            return (uint)((_data[i] << 24) | (_data[i + 1] << 16) | (_data[i + 2] << 8) | _data[i + 3]);
        }

        /// <summary>
        /// ASI 0x0F word store: writes the data cache word at VA 12:0.
        /// </summary>
        /// <param name="virtualAddr">
        /// The store address, word aligned; the other bits roll over.
        /// </param>
        /// <param name="value">
        /// The data word.
        /// </param>
        public void WriteDataWord(uint virtualAddr, uint value)
        {
            int i = (int)(virtualAddr & (DataBytes - 4));
            _data[i] = (byte)(value >> 24);
            _data[i + 1] = (byte)(value >> 16);
            _data[i + 2] = (byte)(value >> 8);
            _data[i + 3] = (byte)value;
        }

        /// <summary>
        /// A word store to ASI 0x10 to 0x14: checks one data cache line (VA 12:4) and one
        /// instruction cache line (VA 13:5) and clears the V bit of each that meets Table 55.
        /// </summary>
        /// <param name="type">
        /// The flush type, ASI bits 2:0.
        /// </param>
        /// <param name="virtualAddr">
        /// The store address.
        /// </param>
        /// <param name="contextRegister">
        /// The MMU context register, compared with the tag's CONTEXT field (CNTXT).
        /// </param>
        /// <exception cref="NotSupportedException">
        /// The outcome for a valid line depends on "S" or "U", which Table 55 defines only as
        /// "the supervisor bit"; a cache tag holds no such bit, and the manual does not say
        /// whether it comes from the tag's ACC field or from the processor's mode.
        /// </exception>
        public void FlushLine(LineFlushType type, uint virtualAddr, uint contextRegister)
        {
            int dataLine = (int)((virtualAddr >> 4) & (Lines - 1));
            int instructionLine = (int)((virtualAddr >> 5) & (Lines - 1));
            if (FlushMatches(type, _dataTags[dataLine], DataTagVa, virtualAddr, contextRegister))
            {
                _dataTags[dataLine] &= ~TagValid;
            }
            if (FlushMatches(type, _instructionTags[instructionLine], InstructionTagVa, virtualAddr, contextRegister))
            {
                _instructionTags[instructionLine] &= ~TagValid;
            }
        }

        /// <summary>
        /// Table 55 for one line. An invalid line has nothing to flush. The VA compare covers the
        /// bits the tag holds: the bits below the tag field are index bits, which already picked
        /// the line.
        /// </summary>
        private static bool FlushMatches(LineFlushType type, uint tag, uint tagVaMask, uint va, uint contextRegister)
        {
            if ((tag & TagValid) == 0)
            {
                return false;
            }
            bool contextMatch = ((tag >> TagContextShift) & TagContextMask) == (contextRegister & TagContextMask);
            switch (type)
            {
                case LineFlushType.Page:
                case LineFlushType.Segment:
                case LineFlushType.Region:
                {
                    uint compare = type == LineFlushType.Page ? 0xFFFF_F000u
                                 : type == LineFlushType.Segment ? 0xFFFC_0000u
                                 : 0xFF00_0000u;
                    compare &= tagVaMask;
                    if (((tag ^ va) & compare) != 0)
                    {
                        return false;
                    }
                    if (contextMatch)
                    {
                        return true;
                    }
                    throw UnknownSupervisorBit(type, va);
                }
                case LineFlushType.Context:
                    if (!contextMatch)
                    {
                        return false;
                    }
                    throw UnknownSupervisorBit(type, va);
                case LineFlushType.User:
                    throw UnknownSupervisorBit(type, va);
                default:
                    throw new NotSupportedException($"microSPARC-II cache line flush type {(int)type} is reserved (Table 55).");
            }
        }

        private static NotSupportedException UnknownSupervisorBit(LineFlushType type, uint va)
        {
            return new NotSupportedException(
                $"microSPARC-II cache line flush ({type}) at 0x{va:X8} meets a valid line whose outcome depends on Table 55's \"S\" / \"U\", " +
                "which the manual defines only as \"the supervisor bit\" (page 205); a cache tag holds no S bit.");
        }
    }
}
