//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /*
        SuperSPARC (TI TMS390Z50, "Viking") on-chip instruction and data caches: the tag and data
        arrays, their diagnostic alternate spaces and the flash clears.

        Source: "The Viking Microprocessor (T.I. TMS390Z50) User Documentation", Sun part
        800-4510-02, Revision 2.00 of November 1, 1990. Page numbers are the manual's own (PDF
        page = manual page + 18).

        Instruction cache (4.7, page 68): 20 KB, 5-way set associative, 64 sets, 64-byte lines in
        two 32-byte half-lines, physically addressed.
          - Ptag per line (page 73): Vbits 57:56 (bit 56 the low half-line, A[4] = 0; bit 57 the
            high one), Paddr 23:0 = PA[35:12]. Everything else reads 0.
          - Stag per set (page 73): MRU 12:8 (line 0 to 4), LCK 4:0 (bit 0 fixed 0, writes ignored).
          - ASI 0x0C tags (4.7.6.2, page 72): T in address bits 31:30 (1 = Stag, 2 = Ptag), Line
            28:26 (0 to 4), Set 11:6. ASI 0x0D data (4.7.6.3, pages 73-74): Line 28:26, Set 11:6,
            DblWrd 5:3.
        Data cache (4.8, page 74): 16 KB, 4-way set associative, 128 sets, 32-byte lines.
          - Ptag per line (page 78): Valid 56, Dirty 48, Shared 40, Paddr 23:0 = PA[35:12].
          - Stag per set (page 79): MRU 11:8 (line 0 to 3), LCK 3:0 (bit 0 fixed 0).
          - ASI 0x0E tags (4.8.6.2, page 78): T 31:30, Line 27:26, Set 11:5. ASI 0x0F data
            (4.8.6.3, page 79): Line 27:26, Set 11:5, DblWrd 4:3.
        Flash clears, ASI 0x36 instruction and 0x37 data (4.7.6.1 page 72, 4.8.6.1 pages 77-78):
        address bit 31 = 0 clears every valid bit and every MRU bit, = 1 clears every lock bit.
        Flash clear does not touch the data arrays (pages 73 and 79).

        The tag and data diagnostic spaces take doublewords only (Table 4-19, page 134). A
        doubleword reaches this class as its two 32-bit halves, the high half (bits 63:32) at the
        doubleword address and the low half at address + 4, as an LDDA / STDA moves them.

        Reset (pages 53-54, 72, 78): a hardware or watchdog reset leaves every tag and every data
        word as it was; at power-on they are undefined. This model keeps, for every field, whether
        software has set it since power-on, and stops the run when software reads a field that is
        still undefined: there is no true value to give, and inventing one would hide the fault.

        The cached data path (SuperSparcCachePath) works on these same arrays through the
        internal line operations at the end of this class: the lookup by physical tag, the half-
        line valid bits, the data cache Dirty and Shared bits, the replacement choice of 4.7.2 and
        4.8.3 and the MRU update. Parity is not built.

        ASSUMPTION: a Stag access (T = 1) uses the Line field only for its 5-7 (instruction) check;
        the Stag belongs to the set (pages 72 and 78: "the set tag, Stag, is associated with each
        set"), so every line number reaches the same Stag. The manual does not say this outright.
    */

    /// <summary>
    /// SuperSPARC (TMS390Z50) instruction and data caches: tag and data arrays, the diagnostic
    /// alternate spaces 0x0C to 0x0F and the flash clears of ASIs 0x36 and 0x37.
    /// </summary>
    /// <remarks>
    /// Viking User Documentation (Sun 800-4510-02, rev 2.00), sections 4.7 and 4.8. See the file
    /// comment for the layouts, what is built and what is not.
    /// </remarks>
    public sealed class SuperSparcCaches
    {
        // Undefined-since-power-on tracking, one bit per field of a tag.
        private const byte KnownValid = 1;          // Ptag valid bit(s)
        private const byte KnownAddress = 2;        // Ptag Paddr
        private const byte KnownDirtyShared = 4;    // D-cache Ptag Dirty and Shared
        private const byte KnownMru = 1;            // Stag MRU
        private const byte KnownLock = 2;           // Stag LCK

        // Ptag high half (bits 63:32) fields, as bits of that half.
        private const uint ITagVbitsHigh = 3u << 24;          // bits 57:56
        private const uint DTagValidHigh = 1u << 24;          // bit 56
        private const uint DTagDirtyHigh = 1u << 16;          // bit 48
        private const uint DTagSharedHigh = 1u << 8;          // bit 40
        private const uint TagPaddrMask = 0x00FF_FFFFu;       // bits 23:0

        // Stag fields (low half; the high half is reserved and reads 0).
        private const uint IStagMruMask = 0x1Fu << 8;         // bits 12:8
        private const uint IStagLockMask = 0x1Eu;             // bits 4:1, bit 0 fixed 0
        private const uint DStagMruMask = 0xFu << 8;          // bits 11:8
        private const uint DStagLockMask = 0xEu;              // bits 3:1, bit 0 fixed 0

        // Geometry (pages 68 and 74).
        internal const int ISets = 64;
        internal const int ILines = 5;
        internal const int IWordsPerLine = 16;                // 64 bytes
        internal const int IWordsPerHalf = 8;                 // 32 bytes
        internal const int DSets = 128;
        internal const int DLines = 4;
        internal const int DWordsPerLine = 8;                 // 32 bytes

        // Tag types in address bits 31:30.
        private const uint TypeStag = 1;
        private const uint TypePtag = 2;

        private readonly uint[] _iPtagHigh = new uint[ISets * ILines];
        private readonly uint[] _iPtagLow = new uint[ISets * ILines];
        private readonly byte[] _iPtagKnown = new byte[ISets * ILines];
        private readonly uint[] _iStag = new uint[ISets];
        private readonly byte[] _iStagKnown = new byte[ISets];
        private readonly uint[] _iData = new uint[ISets * ILines * IWordsPerLine];
        private readonly bool[] _iDataKnown = new bool[ISets * ILines * IWordsPerLine];

        private readonly uint[] _dPtagHigh = new uint[DSets * DLines];
        private readonly uint[] _dPtagLow = new uint[DSets * DLines];
        private readonly byte[] _dPtagKnown = new byte[DSets * DLines];
        private readonly uint[] _dStag = new uint[DSets];
        private readonly byte[] _dStagKnown = new byte[DSets];
        private readonly uint[] _dData = GC.AllocateArray<uint>(DSets * DLines * DWordsPerLine, pinned: true);
        private readonly bool[] _dDataKnown = new bool[DSets * DLines * DWordsPerLine];

        // The lines the last fetches, loads and stores hit, by virtual address, so that a repeated
        // access needs no translation and no tag look-up (SuperSparcCachePath). One for each 32-byte
        // block of a page: those address bits (11:5) are the same in the virtual and the physical
        // address and choose the set. A key is the block's virtual address with the ASI in its low
        // 5 bits. What is remembered of a set ends with every change to the set's tags; for a fetch
        // or a load also when another line of the set is used, because then the next use changes the
        // history bits. The words are read from the data arrays, so stores need not end anything.
        // The arrays of loads and stores are pinned: the CPU's generated code finds them by their address.
        private const uint NoKey = 31;                        // no access has ASI 31
        private const uint BlockMask = ~31u;
        private const int BlocksPerPage = 128;

        /// <summary>
        /// The CPU's window on the blocks it fetches from. It is open only on lines used last of
        /// their set, and closes with the first change to a set's tags or to the translations.
        /// </summary>
        /// <remarks>
        /// It only ever holds blocks that are remembered here too, in the same place (bits 11:5 of the
        /// address), so what is forgotten here for one place needs to close only that place.
        /// </remarks>
        internal InstructionWindow FetchWindow = new InstructionWindow(manyBlocks: true);

        /// <summary>
        /// The CPU's own way to the lines remembered for loads and stores. It works on the arrays
        /// below, so a line that is forgotten there is gone here too.
        /// </summary>
        internal readonly DataWindow DataWindow;

        private readonly uint[] _fetchKey = new uint[BlocksPerPage];
        private readonly int[] _fetchLine = new int[BlocksPerPage];
        private readonly uint[] _loadKey = GC.AllocateArray<uint>(BlocksPerPage, pinned: true);
        private readonly int[] _loadLine = GC.AllocateArray<int>(BlocksPerPage, pinned: true);
        private readonly uint[] _storeKey = GC.AllocateArray<uint>(BlocksPerPage, pinned: true);
        private readonly int[] _storeLine = GC.AllocateArray<int>(BlocksPerPage, pinned: true);

        /// <summary>
        /// Creates the caches in their power-on state: every tag and data word undefined.
        /// </summary>
        public SuperSparcCaches()
        {
            DataWindow = new DataWindow(_loadKey, _loadLine, _storeKey, _storeLine, _dData, pinned: true);
            PowerOn();
        }

        /// <summary>
        /// Power-on: every tag and data word becomes undefined (pages 68 and 74: "At power-on
        /// reset the contents of the instruction cache are undefined"; "At reset the contents of
        /// the data cache are undefined").
        /// </summary>
        /// <remarks>
        /// A hardware or watchdog reset does not call this: it leaves the arrays as they are
        /// (pages 54, 72, 78).
        /// </remarks>
        public void PowerOn()
        {
            ForgetAllLines();
            Array.Clear(_iPtagKnown);
            Array.Clear(_iStagKnown);
            Array.Clear(_iDataKnown);
            Array.Clear(_dPtagKnown);
            Array.Clear(_dStagKnown);
            Array.Clear(_dDataKnown);
        }

        /// <summary>
        /// A word store to ASI 0x36: instruction cache flash clear (4.7.6.1, page 72).
        /// </summary>
        /// <param name="address">
        /// The store address; bit 31 is the type, the other bits are ignored.
        /// </param>
        /// <remarks>
        /// Type 0 clears both valid bits of every Ptag and every MRU bit of every Stag; type 1
        /// clears every lock bit. The data array is not touched (page 73).
        /// </remarks>
        public void FlashClearInstruction(uint address)
        {
            ForgetAllLines();
            bool locks = (address & 0x8000_0000u) != 0;
            for (int set = 0; set < ISets; set++)
            {
                if (locks)
                {
                    _iStag[set] &= ~IStagLockMask;
                    _iStagKnown[set] |= KnownLock;
                    continue;
                }
                _iStag[set] &= ~IStagMruMask;
                _iStagKnown[set] |= KnownMru;
                int first = set * ILines;
                for (int line = 0; line < ILines; line++)
                {
                    _iPtagHigh[first + line] &= ~ITagVbitsHigh;
                    _iPtagKnown[first + line] |= KnownValid;
                }
            }
        }

        /// <summary>
        /// A word store to ASI 0x37: data cache flash clear (4.8.6.1, pages 77-78).
        /// </summary>
        /// <param name="address">
        /// The store address; bit 31 is the type, the other bits are ignored.
        /// </param>
        /// <remarks>
        /// Type 0 clears the valid bit of every Ptag and every MRU bit of every Stag; type 1
        /// clears every lock bit. The Dirty and Shared bits and the data array are not touched
        /// (page 79), so a line that was dirty loses its data without a copy-back.
        /// </remarks>
        public void FlashClearData(uint address)
        {
            ForgetAllLines();
            bool locks = (address & 0x8000_0000u) != 0;
            for (int set = 0; set < DSets; set++)
            {
                if (locks)
                {
                    _dStag[set] &= ~DStagLockMask;
                    _dStagKnown[set] |= KnownLock;
                    continue;
                }
                _dStag[set] &= ~DStagMruMask;
                _dStagKnown[set] |= KnownMru;
                int first = set * DLines;
                for (int line = 0; line < DLines; line++)
                {
                    _dPtagHigh[first + line] &= ~DTagValidHigh;
                    _dPtagKnown[first + line] |= KnownValid;
                }
            }
        }

        /// <summary>
        /// One 32-bit half of a doubleword load from ASI 0x0C, the instruction cache tags
        /// (4.7.6.2, pages 72-73).
        /// </summary>
        /// <param name="address">
        /// The address: T in bits 31:30, Line in 28:26, Set in 11:6; bit 2 = 1 for the low half.
        /// </param>
        /// <returns>
        /// That half of the Ptag or Stag.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// T = 0 or 3, or Line 5 to 7 (a data_access_exception on the chip, not raised here), or a
        /// field read that software has not set since power-on.
        /// </exception>
        public uint ReadInstructionTag(uint address)
        {
            uint type = DecodeTagType(address, 0x0C);
            int set = (int)((address >> 6) & 0x3F);
            int line = InstructionLine(address, 0x0C);
            bool low = (address & 4) != 0;
            if (type == TypeStag)
            {
                if (!low)
                {
                    return 0;
                }
                RequireKnown(_iStagKnown[set], KnownMru | KnownLock, 0x0C, address, "Stag");
                return _iStag[set];
            }
            int index = (set * ILines) + line;
            if (low)
            {
                RequireKnown(_iPtagKnown[index], KnownAddress, 0x0C, address, "Ptag Paddr");
                return _iPtagLow[index];
            }
            RequireKnown(_iPtagKnown[index], KnownValid, 0x0C, address, "Ptag valid bits");
            return _iPtagHigh[index];
        }

        /// <summary>
        /// One 32-bit half of a doubleword store to ASI 0x0C, the instruction cache tags
        /// (4.7.6.2, pages 72-73).
        /// </summary>
        /// <param name="address">
        /// The address: T in bits 31:30, Line in 28:26, Set in 11:6; bit 2 = 1 for the low half.
        /// </param>
        /// <param name="value">
        /// That half of the tag; reserved bits are ignored (page 73).
        /// </param>
        /// <exception cref="NotSupportedException">
        /// T = 0 or 3, or Line 5 to 7 (a data_access_exception on the chip, not raised here).
        /// </exception>
        public void WriteInstructionTag(uint address, uint value)
        {
            ForgetAllLines();
            uint type = DecodeTagType(address, 0x0C);
            int set = (int)((address >> 6) & 0x3F);
            int line = InstructionLine(address, 0x0C);
            bool low = (address & 4) != 0;
            if (type == TypeStag)
            {
                if (low)
                {
                    _iStag[set] = value & (IStagMruMask | IStagLockMask);
                    _iStagKnown[set] |= KnownMru | KnownLock;
                }
                return;
            }
            int index = (set * ILines) + line;
            if (low)
            {
                _iPtagLow[index] = value & TagPaddrMask;
                _iPtagKnown[index] |= KnownAddress;
            }
            else
            {
                _iPtagHigh[index] = value & ITagVbitsHigh;
                _iPtagKnown[index] |= KnownValid;
            }
        }

        /// <summary>
        /// One 32-bit half of a doubleword load from ASI 0x0D, the instruction cache data
        /// (4.7.6.3, pages 73-74).
        /// </summary>
        /// <param name="address">
        /// The address: Line in bits 28:26, Set in 11:6, DblWrd in 5:3; bit 2 = 1 for the low half.
        /// </param>
        /// <returns>
        /// The data word.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// Line 5 to 7, or a word not written since power-on.
        /// </exception>
        public uint ReadInstructionData(uint address)
        {
            int word = InstructionDataWord(address);
            if (!_iDataKnown[word])
            {
                throw Undefined(0x0D, address, "data word");
            }
            return _iData[word];
        }

        /// <summary>
        /// One 32-bit half of a doubleword store to ASI 0x0D, the instruction cache data
        /// (4.7.6.3, pages 73-74).
        /// </summary>
        /// <param name="address">
        /// The address: Line in bits 28:26, Set in 11:6, DblWrd in 5:3; bit 2 = 1 for the low half.
        /// </param>
        /// <param name="value">
        /// The data word.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Line 5 to 7.
        /// </exception>
        public void WriteInstructionData(uint address, uint value)
        {
            int word = InstructionDataWord(address);
            _iData[word] = value;
            _iDataKnown[word] = true;
            // The CPU may have made host code from the old word.
            FetchWindow.Close();
        }

        /// <summary>
        /// One 32-bit half of a doubleword load from ASI 0x0E, the data cache tags (4.8.6.2,
        /// pages 78-79).
        /// </summary>
        /// <param name="address">
        /// The address: T in bits 31:30, Line in 27:26, Set in 11:5; bit 2 = 1 for the low half.
        /// </param>
        /// <returns>
        /// That half of the Ptag or Stag.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// T = 0 or 3, or a field read that software has not set since power-on.
        /// </exception>
        public uint ReadDataTag(uint address)
        {
            uint type = DecodeTagType(address, 0x0E);
            int set = (int)((address >> 5) & 0x7F);
            int line = (int)((address >> 26) & 3);
            bool low = (address & 4) != 0;
            if (type == TypeStag)
            {
                if (!low)
                {
                    return 0;
                }
                RequireKnown(_dStagKnown[set], KnownMru | KnownLock, 0x0E, address, "Stag");
                return _dStag[set];
            }
            int index = (set * DLines) + line;
            if (low)
            {
                RequireKnown(_dPtagKnown[index], KnownAddress, 0x0E, address, "Ptag Paddr");
                return _dPtagLow[index];
            }
            RequireKnown(_dPtagKnown[index], KnownValid | KnownDirtyShared, 0x0E, address, "Ptag Valid, Dirty and Shared bits");
            return _dPtagHigh[index];
        }

        /// <summary>
        /// One 32-bit half of a doubleword store to ASI 0x0E, the data cache tags (4.8.6.2,
        /// pages 78-79).
        /// </summary>
        /// <param name="address">
        /// The address: T in bits 31:30, Line in 27:26, Set in 11:5; bit 2 = 1 for the low half.
        /// </param>
        /// <param name="value">
        /// That half of the tag; reserved bits are ignored (page 78).
        /// </param>
        /// <exception cref="NotSupportedException">
        /// T = 0 or 3.
        /// </exception>
        public void WriteDataTag(uint address, uint value)
        {
            ForgetAllLines();
            uint type = DecodeTagType(address, 0x0E);
            int set = (int)((address >> 5) & 0x7F);
            int line = (int)((address >> 26) & 3);
            bool low = (address & 4) != 0;
            if (type == TypeStag)
            {
                if (low)
                {
                    _dStag[set] = value & (DStagMruMask | DStagLockMask);
                    _dStagKnown[set] |= KnownMru | KnownLock;
                }
                return;
            }
            int index = (set * DLines) + line;
            if (low)
            {
                _dPtagLow[index] = value & TagPaddrMask;
                _dPtagKnown[index] |= KnownAddress;
            }
            else
            {
                _dPtagHigh[index] = value & (DTagValidHigh | DTagDirtyHigh | DTagSharedHigh);
                _dPtagKnown[index] |= KnownValid | KnownDirtyShared;
            }
        }

        /// <summary>
        /// One 32-bit half of a doubleword load from ASI 0x0F, the data cache data (4.8.6.3,
        /// page 79).
        /// </summary>
        /// <param name="address">
        /// The address: Line in bits 27:26, Set in 11:5, DblWrd in 4:3; bit 2 = 1 for the low half.
        /// </param>
        /// <returns>
        /// The data word.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// A word not written since power-on.
        /// </exception>
        public uint ReadDataData(uint address)
        {
            int word = DataDataWord(address);
            if (!_dDataKnown[word])
            {
                throw Undefined(0x0F, address, "data word");
            }
            return _dData[word];
        }

        /// <summary>
        /// One 32-bit half of a doubleword store to ASI 0x0F, the data cache data (4.8.6.3,
        /// page 79).
        /// </summary>
        /// <param name="address">
        /// The address: Line in bits 27:26, Set in 11:5, DblWrd in 4:3; bit 2 = 1 for the low half.
        /// </param>
        /// <param name="value">
        /// The data word.
        /// </param>
        public void WriteDataData(uint address, uint value)
        {
            int word = DataDataWord(address);
            _dData[word] = value;
            _dDataKnown[word] = true;
        }

        /// <summary>
        /// <c>true</c> when the valid bit of every instruction cache Ptag is known (set by a
        /// flash clear or a tag store since power-on).
        /// </summary>
        /// <remarks>
        /// Turning the instruction cache on while a valid bit is still undefined would let a
        /// fetch hit on whatever the chip powered up with; page 68 makes that software's fault.
        /// </remarks>
        public bool InstructionValidBitsKnown => AllHave(_iPtagKnown, KnownValid);

        /// <summary>
        /// <c>true</c> when the valid bit of every data cache Ptag is known.
        /// </summary>
        public bool DataValidBitsKnown => AllHave(_dPtagKnown, KnownValid);

        // ── Line operations for the cached data path (SuperSparcCachePath) ──────────────
        //
        // A line is named by its index in the Ptag arrays, set * lines + line. A tag is
        // PA[35:12], as the Ptag Paddr field holds it (pages 73 and 78).

        /// <summary>
        /// The instruction cache line of <paramref name="set"/> whose Ptag holds
        /// <paramref name="tag"/> and has at least one valid bit set, or -1.
        /// </summary>
        /// <param name="set">
        /// PA[11:6].
        /// </param>
        /// <param name="tag">
        /// PA[35:12].
        /// </param>
        /// <returns>
        /// The line index (set * 5 + line), or -1.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// A valid bit, or the Paddr of a valid line, of this set is still undefined since power-on.
        /// </exception>
        /// <remarks>
        /// Page 73: "If at least one of the two bits is set, the selected Ptag is valid."
        /// </remarks>
        internal int FindInstructionLine(int set, uint tag)
        {
            int first = set * ILines;
            for (int i = first; i < first + ILines; i++)
            {
                byte known = _iPtagKnown[i];
                if ((known & KnownValid) == 0)
                {
                    throw UndefinedInLookup("instruction", i, "valid bits");
                }
                if ((_iPtagHigh[i] & ITagVbitsHigh) == 0)
                {
                    continue;
                }
                if ((known & KnownAddress) == 0)
                {
                    throw UndefinedInLookup("instruction", i, "Paddr of a valid line");
                }
                if (_iPtagLow[i] == tag)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// Whether the valid bit of one half of an instruction cache line is set (page 73: bit 56
        /// for the low 32-byte half, bit 57 for the high one).
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <param name="half">
        /// 0 for the low half, 1 for the high half.
        /// </param>
        /// <returns>
        /// <c>true</c> when that half is valid.
        /// </returns>
        internal bool InstructionHalfValid(int index, int half)
        {
            return (_iPtagHigh[index] & (1u << (24 + half))) != 0;
        }

        /// <summary>
        /// One word of an instruction cache line.
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <param name="word">
        /// The word in the line, 0 to 15.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The word has not been written since power-on (only a diagnostic tag store can make a
        /// line valid over data nothing wrote).
        /// </exception>
        internal uint InstructionWordAt(int index, int word)
        {
            int w = (index * IWordsPerLine) + word;
            if (!_iDataKnown[w])
            {
                throw UndefinedInLookup("instruction", index, "data word " + word);
            }
            return _iData[w];
        }

        /// <summary>
        /// Writes one word of an instruction cache line and nothing else; the processor itself has no
        /// such store, the debugger does.
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <param name="word">
        /// The word in the line, 0 to 15.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        internal void SetInstructionWordAt(int index, int word, uint value)
        {
            _iData[(index * IWordsPerLine) + word] = value;
            // The CPU may have made host code from the old word.
            FetchWindow.Close();
        }

        /// <summary>
        /// Writes one half of an instruction cache line from a fill and sets that half's valid bit.
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <param name="tag">
        /// PA[35:12] of the line.
        /// </param>
        /// <param name="half">
        /// 0 for the low half, 1 for the high half.
        /// </param>
        /// <param name="newLine">
        /// <c>true</c> when the line is taken for a new tag: the other half's valid bit is cleared.
        /// <c>false</c> when the tag already matches and only this half was missing.
        /// </param>
        /// <param name="words">
        /// The 8 words of the half, in address order.
        /// </param>
        internal void FillInstructionHalf(int index, uint tag, int half, bool newLine, ReadOnlySpan<uint> words)
        {
            ForgetInstructionSet(index / ILines);
            int baseWord = (index * IWordsPerLine) + (half * IWordsPerHalf);
            for (int i = 0; i < IWordsPerHalf; i++)
            {
                _iData[baseWord + i] = words[i];
                _iDataKnown[baseWord + i] = true;
            }
            uint halfBit = 1u << (24 + half);
            _iPtagHigh[index] = newLine ? halfBit : (_iPtagHigh[index] | halfBit);
            _iPtagLow[index] = tag;
            _iPtagKnown[index] |= KnownValid | KnownAddress;
        }

        /// <summary>
        /// Clears the valid bit of one half of an instruction cache line (a snoop hit, 4.7.5).
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <param name="half">
        /// 0 for the low half, 1 for the high half.
        /// </param>
        internal void InvalidateInstructionHalf(int index, int half)
        {
            ForgetInstructionSet(index / ILines);
            _iPtagHigh[index] &= ~(1u << (24 + half));
        }

        /// <summary>
        /// The instruction cache line a fill replaces (4.7.2, pages 69-70).
        /// </summary>
        /// <param name="set">
        /// PA[11:6].
        /// </param>
        /// <returns>
        /// The line index.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The set's MRU or lock bits are undefined, or every line has its MRU or lock bit set
        /// while some line other than 0 is unlocked (a case the manual does not cover).
        /// </exception>
        internal int ChooseInstructionVictim(int set)
        {
            if ((_iStagKnown[set] & (KnownMru | KnownLock)) != (KnownMru | KnownLock))
            {
                throw new NotSupportedException(
                    $"SuperSPARC instruction cache set {set}: a fill needs a victim, and the set's MRU or lock bits have not been set since power-on (Viking manual 4.7.2).");
            }
            uint stag = _iStag[set];
            return (set * ILines) + ChooseVictim(stag >> 8, stag, ILines, "instruction", set);
        }

        /// <summary>
        /// Marks an instruction cache line as the most recently used of its set (4.7.2, page 69,
        /// as the errata of 2/20/91 corrects it: on an instruction fetch hit).
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        internal void TouchInstruction(int index)
        {
            int set = index / ILines;
            if ((_iStagKnown[set] & (KnownMru | KnownLock)) != (KnownMru | KnownLock))
            {
                throw new NotSupportedException(
                    $"SuperSPARC instruction cache set {set}: a hit updates the MRU bits, and the set's MRU or lock bits have not been set since power-on (Viking manual 4.7.2).");
            }
            uint stag = _iStag[set];
            uint mru = UpdateMru(stag >> 8, stag, index - (set * ILines), ILines);
            _iStag[set] = (stag & IStagLockMask) | (mru << 8);
            // Only the line used last keeps its history bit through another use of itself.
            if (_fetchLine[set * 2] != index || _fetchLine[(set * 2) + 1] != index)
            {
                ForgetInstructionSet(set);
            }
        }

        /// <summary>
        /// The data cache line of <paramref name="set"/> whose Ptag holds <paramref name="tag"/>
        /// with its valid bit set, or -1.
        /// </summary>
        /// <param name="set">
        /// PA[11:5].
        /// </param>
        /// <param name="tag">
        /// PA[35:12].
        /// </param>
        /// <returns>
        /// The line index (set * 4 + line), or -1.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// A valid bit of this set, or the Paddr, Dirty or Shared bits of a valid line, are still
        /// undefined since power-on.
        /// </exception>
        internal int FindDataLine(int set, uint tag)
        {
            int first = set * DLines;
            for (int i = first; i < first + DLines; i++)
            {
                if (DataValid(i) && _dPtagLow[i] == tag)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// Whether a data cache line is valid.
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <returns>
        /// <c>true</c> when the line is valid.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The valid bit, or for a valid line its Paddr, Dirty or Shared bits, are undefined.
        /// </exception>
        internal bool DataValid(int index)
        {
            byte known = _dPtagKnown[index];
            if ((known & KnownValid) == 0)
            {
                throw UndefinedInLookup("data", index, "valid bit");
            }
            if ((_dPtagHigh[index] & DTagValidHigh) == 0)
            {
                return false;
            }
            if ((known & (KnownAddress | KnownDirtyShared)) != (KnownAddress | KnownDirtyShared))
            {
                throw UndefinedInLookup("data", index, "Paddr, Dirty or Shared bits of a valid line");
            }
            return true;
        }

        /// <summary>
        /// The Dirty bit of a valid data cache line (bit 48; "the dirty bit being set indicates
        /// ownership", page 77).
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <returns>
        /// <c>true</c> when the line is owned (modified).
        /// </returns>
        internal bool DataDirty(int index)
        {
            return (_dPtagHigh[index] & DTagDirtyHigh) != 0;
        }

        /// <summary>
        /// The Shared bit of a valid data cache line (bit 40, page 77).
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <returns>
        /// <c>true</c> when another cache may hold the line.
        /// </returns>
        internal bool DataShared(int index)
        {
            return (_dPtagHigh[index] & DTagSharedHigh) != 0;
        }

        /// <summary>
        /// PA[35:12] of a valid data cache line.
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <returns>
        /// The tag.
        /// </returns>
        internal uint DataTagOf(int index)
        {
            return _dPtagLow[index];
        }

        /// <summary>
        /// Makes a data cache line valid with the given tag and Dirty and Shared bits.
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <param name="tag">
        /// PA[35:12] of the line.
        /// </param>
        /// <param name="dirty">
        /// The Dirty (owned) bit.
        /// </param>
        /// <param name="shared">
        /// The Shared bit.
        /// </param>
        internal void SetDataLine(int index, uint tag, bool dirty, bool shared)
        {
            ForgetDataSet(index / DLines);
            _dPtagHigh[index] = DTagValidHigh | (dirty ? DTagDirtyHigh : 0u) | (shared ? DTagSharedHigh : 0u);
            _dPtagLow[index] = tag;
            _dPtagKnown[index] |= KnownValid | KnownAddress | KnownDirtyShared;
        }

        /// <summary>
        /// Clears a data cache line's valid bit.
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        internal void InvalidateDataLine(int index)
        {
            ForgetDataSet(index / DLines);
            _dPtagHigh[index] &= ~DTagValidHigh;
        }

        /// <summary>
        /// One word of a data cache line.
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <param name="word">
        /// The word in the line, 0 to 7.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The word has not been written since power-on.
        /// </exception>
        internal uint DataWordAt(int index, int word)
        {
            int w = (index * DWordsPerLine) + word;
            if (!_dDataKnown[w])
            {
                throw UndefinedInLookup("data", index, "data word " + word);
            }
            return _dData[w];
        }

        /// <summary>
        /// Writes one word of a data cache line.
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        /// <param name="word">
        /// The word in the line, 0 to 7.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        internal void SetDataWordAt(int index, int word, uint value)
        {
            int w = (index * DWordsPerLine) + word;
            _dData[w] = value;
            _dDataKnown[w] = true;
        }

        /// <summary>
        /// The data cache line a fill replaces (4.8.3, pages 75-76).
        /// </summary>
        /// <param name="set">
        /// PA[11:5].
        /// </param>
        /// <returns>
        /// The line index.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The set's MRU or lock bits are undefined, or no line can be chosen.
        /// </exception>
        internal int ChooseDataVictim(int set)
        {
            if ((_dStagKnown[set] & (KnownMru | KnownLock)) != (KnownMru | KnownLock))
            {
                throw new NotSupportedException(
                    $"SuperSPARC data cache set {set}: a fill needs a victim, and the set's MRU or lock bits have not been set since power-on (Viking manual 4.8.3).");
            }
            uint stag = _dStag[set];
            return (set * DLines) + ChooseVictim(stag >> 8, stag, DLines, "data", set);
        }

        /// <summary>
        /// Marks a data cache line as the most recently used of its set (4.8.3, page 75, as the
        /// errata of 2/20/91 corrects it: on a load hit).
        /// </summary>
        /// <param name="index">
        /// The line index.
        /// </param>
        internal void TouchData(int index)
        {
            int set = index / DLines;
            if ((_dStagKnown[set] & (KnownMru | KnownLock)) != (KnownMru | KnownLock))
            {
                throw new NotSupportedException(
                    $"SuperSPARC data cache set {set}: a hit updates the MRU bits, and the set's MRU or lock bits have not been set since power-on (Viking manual 4.8.3).");
            }
            uint stag = _dStag[set];
            uint mru = UpdateMru(stag >> 8, stag, index - (set * DLines), DLines);
            _dStag[set] = (stag & DStagLockMask) | (mru << 8);
            // Only the line used last keeps its history bit through another use of itself.
            if (_loadLine[set] != index)
            {
                _loadKey[set] = NoKey;
            }
        }

        /// <summary>
        /// The word a fetch gets from the line remembered for its address.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="asi">
        /// The ASI, 0x08 to 0x0B.
        /// </param>
        /// <param name="word">
        /// The word.
        /// </param>
        /// <returns>
        /// <c>false</c> when no line is remembered for the address.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TryRememberedFetch(uint virtualAddr, int asi, out uint word)
        {
            int block = (int)((virtualAddr >> 5) & (BlocksPerPage - 1));
            if (_fetchKey[block] != ((virtualAddr & BlockMask) | (uint)asi))
            {
                word = 0;
                return false;
            }
            int line = _fetchLine[block] * IWordsPerLine;
            word = _iData[line + (int)((virtualAddr >> 2) & (IWordsPerLine - 1))];
            FetchWindow.Open(virtualAddr, (uint)asi & 1u, _iData, line + ((block & 1) * IWordsPerHalf));
            return true;
        }

        /// <summary>
        /// The word a load gets from the line remembered for its address.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="asi">
        /// The ASI, 0x08 to 0x0B.
        /// </param>
        /// <param name="word">
        /// The word that holds the addressed bytes.
        /// </param>
        /// <returns>
        /// <c>false</c> when no line is remembered for the address.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TryRememberedLoad(uint virtualAddr, int asi, out uint word)
        {
            int block = (int)((virtualAddr >> 5) & (BlocksPerPage - 1));
            if (_loadKey[block] != ((virtualAddr & BlockMask) | (uint)asi))
            {
                word = 0;
                return false;
            }
            word = _dData[(_loadLine[block] * DWordsPerLine) + (int)((virtualAddr >> 2) & (DWordsPerLine - 1))];
            return true;
        }

        /// <summary>
        /// The place of the word a store changes, in the line remembered for its address.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="asi">
        /// The ASI, 0x08 to 0x0B.
        /// </param>
        /// <returns>
        /// The index for <see cref="RememberedWord"/>, or -1 when no line is remembered.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int FindRememberedStore(uint virtualAddr, int asi)
        {
            int block = (int)((virtualAddr >> 5) & (BlocksPerPage - 1));
            return _storeKey[block] == ((virtualAddr & BlockMask) | (uint)asi)
                ? (_storeLine[block] * DWordsPerLine) + (int)((virtualAddr >> 2) & (DWordsPerLine - 1))
                : -1;
        }

        /// <summary>
        /// One word of the data cache by the index <see cref="FindRememberedStore"/> gave.
        /// </summary>
        /// <param name="wordIndex">
        /// The index.
        /// </param>
        /// <returns>
        /// The word, to read and to write.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ref uint RememberedWord(int wordIndex)
        {
            return ref _dData[wordIndex];
        }

        /// <summary>
        /// Remembers the instruction cache line a fetch has just hit.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address of the fetch.
        /// </param>
        /// <param name="asi">
        /// The ASI, 0x08 to 0x0B.
        /// </param>
        /// <param name="index">
        /// The line, the last one used of its set.
        /// </param>
        /// <returns>
        /// <c>true</c> when the fetch window holds the block now.
        /// </returns>
        internal bool RememberFetch(uint virtualAddr, int asi, int index)
        {
            int block = (int)((virtualAddr >> 5) & (BlocksPerPage - 1));
            int first = (index * IWordsPerLine) + ((block & 1) * IWordsPerHalf);
            _fetchLine[block] = index;
            if (AllKnown(_iDataKnown, first, IWordsPerHalf))
            {
                _fetchKey[block] = (virtualAddr & BlockMask) | (uint)asi;
                // At once, and not at the next fetch: a program of many pages comes here about 50 times in 1000
                // instructions, and generated code cannot go on before the window holds the block.
                FetchWindow.Open(virtualAddr, (uint)asi & 1u, _iData, first);
                return true;
            }
            // A half with a word nothing has written is looked up each time, and stops the run there.
            _fetchKey[block] = NoKey;
            // Two virtual pages can share the line, so the window may still hold the other one here.
            FetchWindow.Close(block);
            return false;
        }

        /// <summary>
        /// Remembers the data cache line a load has just hit.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address of the load.
        /// </param>
        /// <param name="asi">
        /// The ASI, 0x08 to 0x0B.
        /// </param>
        /// <param name="index">
        /// The line, the last one used of its set.
        /// </param>
        internal void RememberLoad(uint virtualAddr, int asi, int index)
        {
            int block = (int)((virtualAddr >> 5) & (BlocksPerPage - 1));
            _loadLine[block] = index;
            _loadKey[block] = AllKnown(_dDataKnown, index * DWordsPerLine, DWordsPerLine)
                ? (virtualAddr & BlockMask) | (uint)asi
                : NoKey;
        }

        /// <summary>
        /// Remembers the data cache line a store has just changed.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address of the store.
        /// </param>
        /// <param name="asi">
        /// The ASI, 0x08 to 0x0B.
        /// </param>
        /// <param name="index">
        /// The line, Dirty and not Shared: another store changes nothing but its data.
        /// </param>
        internal void RememberStore(uint virtualAddr, int asi, int index)
        {
            int block = (int)((virtualAddr >> 5) & (BlocksPerPage - 1));
            _storeLine[block] = index;
            _storeKey[block] = AllKnown(_dDataKnown, index * DWordsPerLine, DWordsPerLine)
                ? (virtualAddr & BlockMask) | (uint)asi
                : NoKey;
        }

        /// <summary>
        /// Forgets the lines of the fetches, loads and stores of one 4 KB page: its translation
        /// changed, or its next access has to look the TLB up.
        /// </summary>
        /// <param name="page">
        /// The virtual page number.
        /// </param>
        internal void ForgetLinesOfPage(uint page)
        {
            // Every new page a program touches comes here, so the keys are compared several at a time.
            // A vector holds 4, 8 or 16 of them, and each divides the 128 of a page.
            Vector<uint> pages = new Vector<uint>(page);
            for (int block = 0; block < BlocksPerPage; block += Vector<uint>.Count)
            {
                if (Vector.EqualsAny(new Vector<uint>(_fetchKey, block) >>> 12, pages))
                {
                    ForgetFetchesOfPage(page, block, Vector<uint>.Count);
                }
                ForgetPage(_loadKey, block, pages);
                ForgetPage(_storeKey, block, pages);
            }
        }

        private void ForgetFetchesOfPage(uint page, int first, int count)
        {
            for (int block = first; block < first + count; block++)
            {
                if (_fetchKey[block] >> 12 == page)
                {
                    _fetchKey[block] = NoKey;
                    FetchWindow.Close(block);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ForgetPage(uint[] keys, int first, Vector<uint> page)
        {
            Vector<uint> now = new Vector<uint>(keys, first);
            Vector.ConditionalSelect(Vector.Equals(now >>> 12, page), new Vector<uint>(NoKey), now).CopyTo(keys, first);
        }

        /// <summary>
        /// Forgets the lines of fetches and loads: a translation changed.
        /// </summary>
        internal void ForgetReadLines()
        {
            Array.Fill(_fetchKey, NoKey);
            FetchWindow.Close();
            Array.Fill(_loadKey, NoKey);
        }

        /// <summary>
        /// Forgets the lines of stores: a translation or the TLB changed.
        /// </summary>
        internal void ForgetStoreLines()
        {
            Array.Fill(_storeKey, NoKey);
        }

        private void ForgetAllLines()
        {
            ForgetReadLines();
            ForgetStoreLines();
        }

        private void ForgetInstructionSet(int set)
        {
            _fetchKey[set * 2] = NoKey;
            _fetchKey[(set * 2) + 1] = NoKey;
            FetchWindow.Close(set * 2);
            FetchWindow.Close((set * 2) + 1);
        }

        private void ForgetDataSet(int set)
        {
            _loadKey[set] = NoKey;
            _storeKey[set] = NoKey;
        }

        private static bool AllKnown(bool[] known, int first, int count)
        {
            for (int i = first; i < first + count; i++)
            {
                if (!known[i])
                {
                    return false;
                }
            }
            return true;
        }

        // 4.7.2 / 4.8.3: a hit writes its history (MRU) bit to one; if every other line's history
        // bit, ORed with its lock bit, is already set, the other history bits are all cleared, so
        // the bits are never all set and the last used line's bit always is.
        private static uint UpdateMru(uint mruBits, uint lockBits, int line, int lines)
        {
            uint all = (1u << lines) - 1u;
            uint bit = 1u << line;
            uint others = (mruBits | lockBits) & all & ~bit;
            if (others == (all & ~bit))
            {
                return bit;
            }
            return (mruBits & all) | bit;
        }

        // 4.7.2 / 4.8.3 and Figure 4-2: a locked line is never chosen; if every line but line 0
        // is locked, line 0 is; otherwise a line whose history bit ORed with its lock bit is 0,
        // the highest-numbered first ("for the instruction cache it fills starting line 4, 3, 2,
        // 1, then 0"; Figure 4-2's second example picks line 3 of lines 3 and 2). Invalid lines
        // are not preferred: the manual names only the history and lock bits.
        private static int ChooseVictim(uint mruBits, uint lockBits, int lines, string cache, int set)
        {
            uint all = (1u << lines) - 1u;
            uint locks = lockBits & all & ~1u;
            if (locks == (all & ~1u))
            {
                return 0;
            }
            uint composite = (mruBits | locks) & all;
            for (int line = lines - 1; line >= 0; line--)
            {
                if ((composite & (1u << line)) == 0)
                {
                    return line;
                }
            }
            throw new NotSupportedException(
                $"SuperSPARC {cache} cache set {set}: every line has its history or lock bit set (MRU 0x{mruBits & all:X2}, lock 0x{locks:X2}) and not every line but line 0 is locked; the manual (4.7.2 / 4.8.3) does not say which line is replaced. Only a diagnostic Stag store can make this.");
        }

        private static NotSupportedException UndefinedInLookup(string cache, int index, string what)
        {
            return new NotSupportedException(
                $"SuperSPARC {cache} cache line index {index}: the {what} has not been set since power-on, so a lookup would compare an undefined value (Viking manual pages 68 and 74).");
        }

        // T in address bits 31:30: 1 = Stag, 2 = Ptag; 0 and 3 take a data_access_exception
        // (pages 72 and 78).
        private static uint DecodeTagType(uint address, int asi)
        {
            uint type = address >> 30;
            if (type != TypeStag && type != TypePtag)
            {
                throw new NotSupportedException(
                    $"SuperSPARC ASI 0x{asi:X2} address 0x{address:X8}: tag type {type}; the chip takes a data_access_exception (Viking manual 4.7.6.2 / 4.8.6.2), which is not raised here.");
            }
            return type;
        }

        // Line in address bits 28:26 for the instruction cache; 5 to 7 take a
        // data_access_exception (pages 72 and 74).
        private static int InstructionLine(uint address, int asi)
        {
            int line = (int)((address >> 26) & 7);
            if (line >= ILines)
            {
                throw new NotSupportedException(
                    $"SuperSPARC ASI 0x{asi:X2} address 0x{address:X8}: instruction cache line {line}; the chip takes a data_access_exception (Viking manual 4.7.6.2 / 4.7.6.3), which is not raised here.");
            }
            return line;
        }

        // Index of a word of the instruction cache data array.
        private static int InstructionDataWord(uint address)
        {
            int line = InstructionLine(address, 0x0D);
            int set = (int)((address >> 6) & 0x3F);
            int doubleword = (int)((address >> 3) & 7);
            return (((set * ILines) + line) * IWordsPerLine) + (doubleword * 2) + (int)((address >> 2) & 1);
        }

        // Index of a word of the data cache data array.
        private static int DataDataWord(uint address)
        {
            int line = (int)((address >> 26) & 3);
            int set = (int)((address >> 5) & 0x7F);
            int doubleword = (int)((address >> 3) & 3);
            return (((set * DLines) + line) * DWordsPerLine) + (doubleword * 2) + (int)((address >> 2) & 1);
        }

        private static void RequireKnown(byte known, byte needed, int asi, uint address, string what)
        {
            if ((known & needed) != needed)
            {
                throw Undefined(asi, address, what);
            }
        }

        private static bool AllHave(byte[] known, byte bit)
        {
            for (int i = 0; i < known.Length; i++)
            {
                if ((known[i] & bit) == 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static NotSupportedException Undefined(int asi, uint address, string what)
        {
            return new NotSupportedException(
                $"SuperSPARC ASI 0x{asi:X2} address 0x{address:X8}: the {what} has not been set since power-on, so its value is undefined on the chip (Viking manual pages 68 and 74).");
        }
    }
}
