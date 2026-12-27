//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The Sun-4c virtual address cache: its tag and data RAMs, as software sees them in control
    /// space (ASI 2, A31:28 = 0x8 tags and 0x9 data), and the hit, fill and write rules the CPU's
    /// accesses go through.
    /// </summary>
    /// <remarks>
    /// <para><b>Layout</b></para>
    /// SPARCstation 1 Programmer's Model, section 7.3 (S4 Chip Set PDF p21-22):
    ///  - a 64 KB cache, one way, tagged by virtual address. On the SPARCstation 1 it is 4K lines of
    ///    16 bytes, VA15:4 picks the line and VA3:2 the word in it.
    ///  - one 4-byte tag per line: CID in bits 24:22, W bit 21, S bit 20, V bit 19, the 14-bit tag
    ///    id (VA29:16) in bits 15:2, every other bit 0. So a tag holds the bits 0x01F8FFFC.
    ///  - the tag's context field is wider than three bits: "Note that only CID2:0 are present"
    ///    (section 7.3), on a machine of 8 contexts. A board with 16 contexts (the SPARCstation 2
    ///    and IPX) has CID3:0 in bits 25:22, so its tags hold 0x03F8FFFC. That is the value the
    ///    SS2 OpenBoot 2.9 cache tag test wants back ("CTAG = 8000ffe0, Exp = 03f8fffc", measured
    ///    2026-10-29 when the tag kept only CID2:0).
    ///  - the line size is the board's: 16 bytes on the SPARCstation 1 (S4-Cache, "Cache
    ///    Overview"), 32 bytes on the SPARCstation 2 and IPX, whose OpenBoot 2.9 PROMs both declare
    ///    the property vac-linesize 0x20 (read from the PROM files 2026-10-30), and whose cache
    ///    tests step through the tags 32 bytes at a time. The cache stays 64 KB, so a 32-byte
    ///    board has 2048 lines picked by VA15:5.
    /// <para><b>Hits</b></para>
    /// S4-Cache, "Cache Hits": a hit needs device space, a valid tag, the tag id equal to VA29:16,
    /// VA31 = VA30 = VA29, the S bit set on a supervisor cycle or the S bit clear and the tag's
    /// context equal to the context register, and either a read or a write to a line with W set
    /// that is not a store double, with the SBus idle. On a read hit the data comes from the data
    /// RAM and the MMU takes no part.
    /// <para>
    /// That document is the SPARCstation 1's. The SPARCstation 2 and IPX treat stores otherwise;
    /// <see cref="Sun4cCacheRules"/> has both sets of rules and where they come from.
    /// </para>
    /// <para><b>Fills</b></para>
    /// S4-Cache, "Cache Fills": a read in device space fills its line when the page is cacheable
    /// (no Don't Cache bit), the cache is enabled, and the MMU finds no protection error. A fill
    /// reads the whole line from memory; the tag takes CID from the context register and W and S
    /// from the page (Programmer's Model 7.3). Data that came with a parity error is loaded all
    /// the same (Programmer's Model, parity register notes).
    /// <para><b>Writes</b></para>
    /// The cache is write-through (S4-Cache, "Cache Overview"). A write hit updates the bytes it
    /// writes in the data RAM, and the write also goes to memory (S4-Cache, "Cache Write Hits").
    /// "The hardware automatically invalidates a cache line when a cache miss occurs on a write
    /// operation" (Programmer's Model 7.4).
    /// <para><b>Inferred, not stated</b></para>
    ///  - The hit, fill and write-miss rules are applied only while the cache enable bit is set.
    ///    The S4-Cache hit conditions do not list the bit; it is read from the bit's name
    ///    ("1 = Cache enabled", Programmer's Model, system enable register) and from the SS1+ and
    ///    SS2 PROMs, which fill the tags with test patterns while the bit is clear and run on.
    ///  - The SBus is taken as idle on every write, since a buffered write here completes at once.
    ///  - An invalidated line (a write miss, or a flush that matched) has V clear and keeps its
    ///    other tag bits. That V reads back 0 is certain: the SS2 PROM's "Cache TAG Comparator
    ///    Write Hit Test" reads the tag after a write miss (ss2-29.rom 0xFFE8E1A4) and tests that
    ///    bit alone. What the other bits hold is stated nowhere.
    /// <para><b>Fails loudly</b></para>
    ///  - A line not written since reset is unknown: a lookup or a control-space read of it throws.
    ///    Programming Note 1 says software must clear the valid bits before turning the cache on.
    ///  - A byte or halfword control-space access to the data RAM reads or writes only those
    ///    bytes. The documents state the byte write enables for write hits: "four byte writes
    ///    (CD_WE(3:0)) to the cache data RAMs ... depend on the low-order address bits and the
    ///    size bits" (S4-Cache, "Cache Write Hits"). That control-space access uses the same
    ///    enables is inferred: it writes the same RAMs, which "directly drive the IU data bus"
    ///    (S4-Cache, "Cache Data").
    ///  - A byte or halfword control-space access to a tag throws: the documents describe
    ///    fullword access only.
    ///  - A read of a data byte never filled or written since reset throws, by a hit or in
    ///    control space.
    /// </remarks>
    public sealed class Sun4cCacheArrays
    {
        // Line state: nothing known since reset, or the tag known.
        private const byte LineUnknown = 0;
        private const byte LineKnown = 1;

        private readonly uint[] _tags;
        private readonly byte[] _lineState;
        private readonly uint[] _data = new uint[DataWords];
        // Which bytes of each data word are known: bit 3 is the byte at offset 0 (bits 31:24).
        private readonly byte[] _dataKnown = new byte[DataWords];

        // Where each valid filled line came from, so a DVMA write can be checked against it.
        private readonly uint[] _linePhysical;
        private readonly bool[] _lineHasPhysical;
        private readonly Dictionary<uint, int> _heldPhysicalLines = new Dictionary<uint, int>();
        private int _validLinesWithoutPhysical;

        private readonly int _lineShift;
        private readonly uint _lineMask;
        private readonly int _lineBytes;
        private bool _cacheOn;

        // What one hardware flush covers.
        private const int PageBytes = 4096;

        // The bits a tag holds and the context field mask, from the board's context count.
        private readonly uint _tagBits;
        private readonly uint _contextMask;
        private readonly Sun4cCacheRules _rules;

        /// <summary>
        /// Number of 32-bit words in the 64 KB data RAM.
        /// </summary>
        public const int DataWords = 16384;

        /// <summary>
        /// Size of the cache in bytes (Programmer's Model 7.3).
        /// </summary>
        public const int CacheBytes = 65536;

        /// <summary>
        /// The tag bits that exist with 8 contexts: CID2:0, W, S, V and the 14-bit tag id
        /// (Programmer's Model 7.3).
        /// </summary>
        public const uint TagMask = 0x01F8_FFFC;

        /// <summary>
        /// Tag bit 21, W: writes to the line's page are allowed (Programmer's Model 7.3).
        /// </summary>
        public const uint TagWritable = 1u << 21;

        /// <summary>
        /// Tag bit 20, S: the line holds a supervisor-only page (Programmer's Model 7.3).
        /// </summary>
        public const uint TagSupervisor = 1u << 20;

        /// <summary>
        /// Tag bit 19, V: the line is valid (Programmer's Model 7.3).
        /// </summary>
        public const uint TagValid = 1u << 19;

        /// <summary>
        /// Tag and data arrays for a board of <paramref name="contexts"/> contexts and
        /// <paramref name="lineBytes"/>-byte lines.
        /// </summary>
        /// <param name="contexts">
        /// How many contexts the tag can tell apart: 8 (the SPARCstation 1 family: CID2:0) or 16
        /// (CID3:0). The IPX has 8 contexts and a tag for 16.
        /// </param>
        /// <param name="lineBytes">
        /// 16 (SPARCstation 1) or 32 (SPARCstation 2 and IPX).
        /// </param>
        /// <param name="rules">
        /// What a store does to a line on this board.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Any other context count or line size; no Sun-4c has one.
        /// </exception>
        public Sun4cCacheArrays(int contexts = 8, int lineBytes = 16, Sun4cCacheRules rules = Sun4cCacheRules.SparcStation1)
        {
            if (contexts != 8 && contexts != 16)
            {
                throw new ArgumentOutOfRangeException(nameof(contexts), contexts, "a Sun-4c has 8 or 16 contexts");
            }
            if (lineBytes != 16 && lineBytes != 32)
            {
                throw new ArgumentOutOfRangeException(nameof(lineBytes), lineBytes, "a Sun-4c cache line is 16 or 32 bytes");
            }
            _contextMask = (uint)contexts - 1;
            _rules = rules;
            _tagBits = (TagMask & ~(7u << 22)) | (_contextMask << 22);
            _lineBytes = lineBytes;
            _lineShift = lineBytes == 16 ? 4 : 5;
            int lines = CacheBytes / lineBytes;
            _lineMask = (uint)lines - 1;
            _tags = new uint[lines];
            _lineState = new byte[lines];
            _linePhysical = new uint[lines];
            _lineHasPhysical = new bool[lines];
        }

        /// <summary>
        /// The tag bits this board's tags hold: <see cref="TagMask"/> with 8 contexts, 0x03F8FFFC
        /// with 16.
        /// </summary>
        public uint TagBits => _tagBits;

        /// <summary>
        /// Bytes in one line: 16 or 32.
        /// </summary>
        public int LineBytes => _lineBytes;

        /// <summary>
        /// Number of lines: 4096 with 16-byte lines, 2048 with 32-byte lines.
        /// </summary>
        public int LineCount => _tags.Length;

        /// <summary>
        /// <c>true</c> while the system enable register's cache bit is set.
        /// </summary>
        public bool Enabled => _cacheOn;

        /// <summary>
        /// Power-on: nothing is known and the cache is off.
        /// </summary>
        public void Reset()
        {
            Array.Clear(_tags);
            Array.Clear(_lineState);
            Array.Clear(_data);
            Array.Clear(_dataKnown);
            Array.Clear(_lineHasPhysical);
            _heldPhysicalLines.Clear();
            _validLinesWithoutPhysical = 0;
            _cacheOn = false;
        }

        /// <summary>
        /// Tells the cache the state of the system enable register's cache bit after a write.
        /// </summary>
        /// <param name="enabled">
        /// The cache bit (ENA_CACHE) is set.
        /// </param>
        public void SetCacheEnabled(bool enabled)
        {
            _cacheOn = enabled;
        }

        // ── CPU accesses ────────────────────────────────────────────────

        /// <summary>
        /// A read in device space: the data when it hits.
        /// </summary>
        /// <param name="virtualAddress">
        /// The address the CPU presents.
        /// </param>
        /// <param name="supervisor">
        /// A supervisor cycle (ASI 0x09 or 0x0B).
        /// </param>
        /// <param name="context">
        /// The context register.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned, on a hit.
        /// </param>
        /// <returns>
        /// <c>true</c> on a hit.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// The line is unknown, or the hit word was never filled or written.
        /// </exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadHit(uint virtualAddress, bool supervisor, int context, int sizeBytes, out uint value)
        {
            int line = (int)((virtualAddress >> _lineShift) & _lineMask);
            if (!Hits(line, virtualAddress, supervisor, context))
            {
                value = 0;
                return false;
            }
            value = ReadLanes(virtualAddress, sizeBytes, "a hit");
            return true;
        }

        /// <summary>
        /// A write in device space: updates the line on a hit, invalidates it on a miss.
        /// </summary>
        /// <param name="virtualAddress">
        /// The address the CPU presents.
        /// </param>
        /// <param name="supervisor">
        /// A supervisor cycle (ASI 0x0B).
        /// </param>
        /// <param name="context">
        /// The context register.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned.
        /// </param>
        /// <param name="storeDouble">
        /// The store is half of a store double.
        /// </param>
        /// <param name="cacheable">
        /// The page may be cached (its Don't Cache bit is clear).
        /// </param>
        /// <returns>
        /// <c>true</c> on a hit. Either way the write must also go to memory.
        /// </returns>
        public bool WriteThrough(uint virtualAddress, bool supervisor, int context, int sizeBytes, uint value, bool storeDouble, bool cacheable)
        {
            int line = (int)((virtualAddress >> _lineShift) & _lineMask);
            byte state = _lineState[line];
            if (state == LineUnknown)
            {
                // Hit or miss cannot be told; either way memory takes the write. The line stays unknown.
                return false;
            }
            if ((!storeDouble || _rules == Sun4cCacheRules.SparcStation2) && Hits(line, virtualAddress, supervisor, context) && (_tags[line] & TagWritable) != 0)
            {
                WriteLanes(virtualAddress, sizeBytes, value);
                return true;
            }
            if (cacheable || _rules == Sun4cCacheRules.SparcStation1) Invalidate(line);
            return false;
        }

        /// <summary>
        /// Loads a line read from memory and sets its tag.
        /// </summary>
        /// <param name="virtualAddress">
        /// The address of the read that missed.
        /// </param>
        /// <param name="context">
        /// The context register, copied into the tag.
        /// </param>
        /// <param name="writable">
        /// The page's W bit.
        /// </param>
        /// <param name="supervisorOnly">
        /// The page's S bit.
        /// </param>
        /// <param name="lineWords">
        /// The line's words, first word of the line first.
        /// </param>
        /// <param name="physicalLine">
        /// Physical address of the line's first byte.
        /// </param>
        /// <param name="physicalSpace">
        /// Bus space of that address.
        /// </param>
        public void Fill(uint virtualAddress, int context, bool writable, bool supervisorOnly,
            ReadOnlySpan<uint> lineWords, uint physicalLine, int physicalSpace)
        {
            int line = (int)((virtualAddress >> _lineShift) & _lineMask);
            Release(line);
            int firstWord = (int)((virtualAddress >> 2) & (DataWords - 1)) & ~((_lineBytes >> 2) - 1);
            for (int i = 0; i < lineWords.Length; i++)
            {
                _data[firstWord + i] = lineWords[i];
                _dataKnown[firstWord + i] = 0xF;
            }
            uint tag = TagValid | (((virtualAddress >> 16) & 0x3FFFu) << 2) | (((uint)context & _contextMask) << 22);
            if (writable) tag |= TagWritable;
            if (supervisorOnly) tag |= TagSupervisor;
            _tags[line] = tag & _tagBits;
            _lineState[line] = LineKnown;
            uint key = PhysicalKey(physicalLine, physicalSpace);
            _linePhysical[line] = key;
            _lineHasPhysical[line] = true;
            _heldPhysicalLines.TryGetValue(key, out int count);
            _heldPhysicalLines[key] = count + 1;
        }

        /// <summary>
        /// Makes a line unknown, for an access whose effect on the cache the documents do not give.
        /// </summary>
        /// <param name="virtualAddress">
        /// An address in the line.
        /// </param>
        public void MarkUnknown(uint virtualAddress)
        {
            int line = (int)((virtualAddress >> _lineShift) & _lineMask);
            Release(line);
            _lineState[line] = LineUnknown;
        }

        /// <summary>
        /// <c>true</c> when a valid line may hold data from the line at <paramref name="physicalAddress"/>:
        /// a valid line filled from it, or any valid line whose tag software wrote (its data's
        /// physical address is not known).
        /// </summary>
        /// <remarks>
        /// An unknown line is not counted: any lookup of it throws, so stale data in it can never
        /// be used.
        /// </remarks>
        /// <param name="physicalAddress">
        /// A physical address.
        /// </param>
        /// <param name="physicalSpace">
        /// Its bus space.
        /// </param>
        /// <returns>
        /// Whether a DMA write there could leave a line out of step with memory.
        /// </returns>
        public bool MayHold(uint physicalAddress, int physicalSpace)
        {
            if (_validLinesWithoutPhysical != 0) return true;
            if (_heldPhysicalLines.Count == 0) return false;
            return _heldPhysicalLines.ContainsKey(PhysicalKey(physicalAddress & ~(uint)(_lineBytes - 1), physicalSpace));
        }

        // ── Control space ───────────────────────────────────────────────

        /// <summary>
        /// Control-space load from the tag RAM (A31:28 = 0x8).
        /// </summary>
        /// <param name="address">
        /// Control-space address; A15:4 (16-byte lines) or A15:5 (32-byte lines) picks the line.
        /// </param>
        /// <param name="sizeBytes">
        /// Access size; must be 4.
        /// </param>
        /// <returns>
        /// The tag.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// A part that is not modelled; see the class remarks.
        /// </exception>
        public uint ReadTag(uint address, int sizeBytes)
        {
            CheckWord("tag", address, sizeBytes);
            int line = (int)((address >> _lineShift) & _lineMask);
            if (_lineState[line] != LineKnown)
            {
                throw new InvalidOperationException(
                    $"Sun-4c cache tag 0x{address:X8} read while its value is not known: not written since reset");
            }
            return _tags[line];
        }

        /// <summary>
        /// Control-space store to the tag RAM (A31:28 = 0x8).
        /// </summary>
        /// <param name="address">
        /// Control-space address; A15:4 (16-byte lines) or A15:5 (32-byte lines) picks the line.
        /// </param>
        /// <param name="sizeBytes">
        /// Access size; must be 4.
        /// </param>
        /// <param name="value">
        /// The tag; bits outside <see cref="TagBits"/> do not exist and read back 0.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// A byte or halfword store.
        /// </exception>
        public void WriteTag(uint address, int sizeBytes, uint value)
        {
            CheckWord("tag", address, sizeBytes);
            int line = (int)((address >> _lineShift) & _lineMask);
            Release(line);
            uint tag = value & _tagBits;
            _tags[line] = tag;
            _lineState[line] = LineKnown;
            if ((tag & TagValid) != 0) _validLinesWithoutPhysical++;
        }

        /// <summary>
        /// Control-space load from the data RAM (A31:28 = 0x9).
        /// </summary>
        /// <param name="address">
        /// Control-space address; A15:2 picks the word, A1:0 the bytes in it.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4, aligned.
        /// </param>
        /// <returns>
        /// The data, right-aligned.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// A part that is not modelled; see the class remarks.
        /// </exception>
        public uint ReadData(uint address, int sizeBytes)
        {
            CheckAligned("data", address, sizeBytes);
            return ReadLanes(address, sizeBytes, "a control-space read");
        }

        /// <summary>
        /// Control-space store to the data RAM (A31:28 = 0x9).
        /// </summary>
        /// <param name="address">
        /// Control-space address; A15:2 picks the word, A1:0 the bytes in it.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4, aligned.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// A misaligned store.
        /// </exception>
        public void WriteData(uint address, int sizeBytes, uint value)
        {
            CheckAligned("data", address, sizeBytes);
            WriteLanes(address, sizeBytes, value);
        }

        /// <summary>
        /// A store to a flush ASI (0x0C segment, 0x0D page, 0x0E context): invalidates the line the
        /// address picks if its tag meets the match rule.
        /// </summary>
        /// <remarks>
        /// S4 Chip Set, S4-Cache pages 19-20, where CT_A is the tag's address field (tag bits 15:2,
        /// VA29:16), CT_S its S bit, CT_C its context and CID the context register:
        ///  - context: CT_C == CID and not CT_S.
        ///  - page: CT_A(29:16) == A29:16, and CT_S or (not CT_S and CT_C == CID).
        ///  - segment: CT_A(29:18) == A29:18, and CT_S or (not CT_S and CT_C == CID).
        /// Only CID2:0 exist on the SPARCstation 1 (Programmer's Model 7.3). What the flush writes
        /// into a matching tag is shown only as a write strobe in the timing diagram; the flush
        /// exists to remove the line, so V becomes clear (see the class remarks). A line whose
        /// tag is unknown stays unknown. The documents do not tie the flush to the cache-enable
        /// bit, so it is applied whether or not the cache is on.
        /// </remarks>
        /// <param name="kind">
        /// Which of the three flushes.
        /// </param>
        /// <param name="address">
        /// The store address.
        /// </param>
        /// <param name="sizeBytes">
        /// Access size; must be 4 (the documents describe fullword stores).
        /// </param>
        /// <param name="context">
        /// The context register.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// A byte or halfword store.
        /// </exception>
        public void Flush(Sun4cCacheFlushKind kind, uint address, int sizeBytes, int context)
        {
            CheckWord("flush", address, sizeBytes);
            FlushLine(kind, (int)((address >> _lineShift) & _lineMask), address, context);
        }

        /// <summary>
        /// A store to a hardware flush ASI of the SPARCstation 2 and IPX (0x05 segment, 0x06 page,
        /// 0x07 context, 0x0F any): one store does the 4 KB of lines that A15:12 pick.
        /// </summary>
        /// <remarks>
        /// From the tag flush tests of the OpenBoot 2.9 PROMs (ss2-29.rom 0xFFE84560 to
        /// 0xFFE84EAC): after one store to 0xE000 the lines at 0xE000 and up to 0xEF80 are gone
        /// when their tag matches, by the same rule as the one-line flush of that name, and the
        /// line at 0xF000 is still valid. ASI 0x0F takes lines of all contexts. That it takes
        /// supervisor lines too follows from the name of its test, "Unconditional Block Flush
        /// Test"; the test itself has none.
        /// </remarks>
        /// <param name="kind">
        /// Which lines go.
        /// </param>
        /// <param name="address">
        /// The store address.
        /// </param>
        /// <param name="sizeBytes">
        /// Access size; must be 4 (the PROM stores words).
        /// </param>
        /// <param name="context">
        /// The context register.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Any other size.
        /// </exception>
        public void FlushPageOfLines(Sun4cCacheFlushKind kind, uint address, int sizeBytes, int context)
        {
            CheckWord("flush", address, sizeBytes);
            int lines = PageBytes >> _lineShift;
            int first = (int)((address >> _lineShift) & _lineMask) & ~(lines - 1);
            for (int i = 0; i < lines; i++)
            {
                FlushLine(kind, first + i, address, context);
            }
        }

        private void FlushLine(Sun4cCacheFlushKind kind, int line, uint address, int context)
        {
            if (_lineState[line] != LineKnown) return;

            uint tag = _tags[line];
            bool supervisor = (tag & TagSupervisor) != 0;
            bool contextMatch = ((tag >> 22) & _contextMask) == ((uint)context & _contextMask);
            bool match;
            switch (kind)
            {
                case Sun4cCacheFlushKind.Context:
                    match = contextMatch && !supervisor;
                    break;
                case Sun4cCacheFlushKind.Page:
                    match = ((tag >> 2) & 0x3FFFu) == ((address >> 16) & 0x3FFFu) && (supervisor || contextMatch);
                    break;
                case Sun4cCacheFlushKind.Any:
                    match = true;
                    break;
                default:
                    match = ((tag >> 4) & 0xFFFu) == ((address >> 18) & 0xFFFu) && (supervisor || contextMatch);
                    break;
            }
            if (match)
            {
                Invalidate(line);
            }
        }

        /// <summary>
        /// Debugger read of a tag, without any check.
        /// </summary>
        /// <param name="line">
        /// Line number.
        /// </param>
        /// <returns>
        /// The stored tag, 0 if never written.
        /// </returns>
        public uint PeekTag(int line) => _tags[line & (int)_lineMask];

        /// <summary>
        /// Debugger read of a data word, without any check.
        /// </summary>
        /// <param name="word">
        /// Word number, 0 to 16383.
        /// </param>
        /// <returns>
        /// The stored word, 0 if never written.
        /// </returns>
        public uint PeekData(int word) => _data[word & (DataWords - 1)];

        // ── Private ─────────────────────────────────────────────────────

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Hits(int line, uint virtualAddress, bool supervisor, int context)
        {
            byte state = _lineState[line];
            if (state != LineKnown)
            {
                ThrowUnknownLine(line, virtualAddress);
            }
            uint tag = _tags[line];
            if ((tag & TagValid) == 0) return false;
            if (((tag >> 2) & 0x3FFFu) != ((virtualAddress >> 16) & 0x3FFFu)) return false;
            uint top = virtualAddress >> 29;
            if (top != 0 && top != 7) return false;
            if ((tag & TagSupervisor) != 0) return supervisor;
            return ((tag >> 22) & _contextMask) == ((uint)context & _contextMask);
        }

        // Clears V. The line's tag must be known: both callers have just compared it.
        private void Invalidate(int line)
        {
            Release(line);
            _tags[line] &= ~TagValid;
        }

        // Drops what the line held from the bookkeeping, before its state changes.
        private void Release(int line)
        {
            byte state = _lineState[line];
            if (state == LineKnown && (_tags[line] & TagValid) != 0)
            {
                if (_lineHasPhysical[line])
                {
                    uint key = _linePhysical[line];
                    int count = _heldPhysicalLines[key] - 1;
                    if (count == 0) _heldPhysicalLines.Remove(key);
                    else _heldPhysicalLines[key] = count;
                }
                else
                {
                    _validLinesWithoutPhysical--;
                }
            }
            _lineHasPhysical[line] = false;
        }

        // One key per physical line: the line address with the bus space in the low bits it does not use.
        private static uint PhysicalKey(uint physicalLine, int space) => physicalLine | ((uint)space & 0xF);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowUnknownLine(int line, uint virtualAddress)
        {
            throw new InvalidOperationException(
                $"Sun-4c cache: an access to VA 0x{virtualAddress:X8} looks up line {line}, whose tag is not known (not written since reset, or touched by an access the documents do not describe), so hit or miss cannot be told");
        }

        // Byte-lane mask of an aligned access: bit 3 is the byte at offset 0.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int LaneMask(uint address, int sizeBytes)
        {
            switch (sizeBytes)
            {
                case 1: return 8 >> (int)(address & 3);
                case 2: return (address & 2) == 0 ? 0xC : 0x3;
                default: return 0xF;
            }
        }

        private uint ReadLanes(uint address, int sizeBytes, string how)
        {
            int word = (int)((address >> 2) & (DataWords - 1));
            int lanes = LaneMask(address, sizeBytes);
            if ((_dataKnown[word] & lanes) != lanes)
            {
                throw new InvalidOperationException(
                    $"Sun-4c cache data: {how} at 0x{address:X8} reads bytes never filled or written since reset: their value is not known");
            }
            uint data = _data[word];
            switch (sizeBytes)
            {
                case 1: return (data >> (int)((3 - (address & 3)) * 8)) & 0xFF;
                case 2: return (data >> (int)((2 - (address & 2)) * 8)) & 0xFFFF;
                default: return data;
            }
        }

        private void WriteLanes(uint address, int sizeBytes, uint value)
        {
            int word = (int)((address >> 2) & (DataWords - 1));
            uint old = _data[word];
            switch (sizeBytes)
            {
                case 1:
                    {
                        int shift = (int)((3 - (address & 3)) * 8);
                        _data[word] = (old & ~(0xFFu << shift)) | ((value & 0xFF) << shift);
                        break;
                    }
                case 2:
                    {
                        int shift = (int)((2 - (address & 2)) * 8);
                        _data[word] = (old & ~(0xFFFFu << shift)) | ((value & 0xFFFF) << shift);
                        break;
                    }
                default:
                    _data[word] = value;
                    break;
            }
            _dataKnown[word] |= (byte)LaneMask(address, sizeBytes);
        }

        private static void CheckAligned(string what, uint address, int sizeBytes)
        {
            if ((sizeBytes != 1 && sizeBytes != 2 && sizeBytes != 4) || (address & (uint)(sizeBytes - 1)) != 0)
            {
                throw new InvalidOperationException(
                    $"Sun-4c cache {what}: a misaligned {sizeBytes}-byte access at 0x{address:X8}");
            }
        }

        private static void CheckWord(string what, uint address, int sizeBytes)
        {
            if (sizeBytes != 4 || (address & 3) != 0)
            {
                throw new InvalidOperationException(
                    $"Sun-4c cache {what}: a {sizeBytes}-byte access at 0x{address:X8} is not modelled; the documents describe fullword access only");
            }
        }
    }

    /// <summary>
    /// The three Sun-4c cache flushes (S4-Cache page 19), one per flush ASI.
    /// </summary>
    public enum Sun4cCacheFlushKind
    {
        /// <summary>
        /// ASI 0x0C, Flush Cache (Segment).
        /// </summary>
        Segment,

        /// <summary>
        /// ASI 0x0D, Flush Cache (Page).
        /// </summary>
        Page,

        /// <summary>
        /// ASI 0x0E, Flush Cache (Context).
        /// </summary>
        Context,

        /// <summary>
        /// ASI 0x0F of the SPARCstation 2 and IPX: every line, whatever its tag.
        /// </summary>
        Any,
    }
}
