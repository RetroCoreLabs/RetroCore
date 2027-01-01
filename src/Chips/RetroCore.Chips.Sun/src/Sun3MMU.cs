//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /*
        Sun-3 MMU Architecture (MC68020 / 28-bit virtual address space)
        ================================================================

        References:
          - Sun-3 Architecture Manual, Revision 2.0 Preliminary, May 1985:
            section 4.6 (page map, page types) and section 5.8 (EPROM)
          - SunOS 4.1.3 headers: sun3/pte.h (names of the page types), sun3/mmu.h
            (PMGRP_INVALID), mon/sunromvec.h (address of the PROM)

        The Sun-3 MMU provides address translation, protection, and sharing for multiple
        processes executing on the MC68020 CPU. It uses an 8KB page size and a two-level
        translation scheme (segment map -> page map).

        Key parameters:
          - Virtual address: 28 bits (256 MB per context)
          - Page size: 8 KB (13-bit offset)
          - Pages per PMEG: 16 (4-bit PTE index)
          - Segments per context: 2048 (11-bit segment index)
          - Contexts: 8 (3-bit context register)
          - PMEGs: 256 (8-bit segment map entries)
          - Total PTEs: 4096 (256 PMEGs x 16 pages)

        Address breakdown:
          28-bit Virtual Address:
            27           17  16     13  12            0
           +---------------+--------+-----------------+
           | Segment Index | PTE    | Page Offset     |
           |  (11 bits)    | Index  |   (13 bits)     |
           |               |(4 bits)|                 |
           +---------------+--------+-----------------+

        Translation flow:
          1. Context register (3 bits) selects one of 8 contexts
          2. Segment index (11 bits) indexes segment map -> PMEG number (0-255)
          3. PTE index (4 bits) indexes into PMEG -> 32-bit PTE
          4. Physical address = PTE.PGFRAME[18:0] << 13 | page_offset[12:0]
          5. PTE page type field selects target bus

        PTE format:
          31   30    29    28    27:26   25   24   23:19   18:0
         +----+-----+-----+-----+------+----+----+-------+-----------+
         | V  |WRITE| SYS | NC  |PGTYPE| REF| MOD|      | PGFRAME   |
         +----+-----+-----+-----+------+----+----+-------+-----------+

        Protection model (simpler than Sun-2's 6-bit rwx/rwx):
          SYSTEM | WRITE | System Access | User Access
          -------|-------|---------------|------------
            1    |   1   |   Read/Write  |   Error
            1    |   0   |   Read-Only   |   Error
            0    |   1   |   Read/Write  |   Read/Write
            0    |   0   |   Read-Only   |   Read-Only

        Control space (FC=3):
          Upper 4 bits of the 32-bit address select the register type:
            0x0 = IDPROM        0x4 = Enable      0x8 = VAC Tags
            0x1 = Page Map      0x5 = UDVMA       0x9 = VAC Data
            0x2 = Segment Map   0x6 = Bus Error   0xA = VAC Flush
            0x3 = Context       0x7 = Diagnostic  0xF = UART Bypass

        Boot state (Enable bit 7 = 0):
          FC=6 (supervisor program) fetches all go to the EPROM, whatever the
          maps say. The EPROM gets VA[15:0] straight from the CPU. Programs
          find it at virtual address 0x0FEF0000 (mon/sunromvec.h).
          All other accesses go through normal MMU translation.

        ──────────────────────────────────────────────────────────────────────
        Port note (2026-05): lifted from Emulated.HW/Sun/MMU/Sun3/Sun3MMU.cs as
        a sealed IAddressTranslator implementation for the Option E plug-in
        architecture (src/docs/architecture/mmu-bus-pattern-review.md, skill
        retrocore-cpu-mmu). The translation algorithm is preserved verbatim;
        only the dispatch shell changed:
          - Inheritance from IOMemoryBase dropped (the FC=3 control-space
            chip wrappers land separately when the Sun-3 machine port
            arrives — see "FC=3 control-space access" section below).
          - MapCpuAddress(va, CpuFunctionCode, isRead) became
            Translate(va, kind, fc, out pa, out space, out fault).
          - PageFault / ProtectionError properties replaced by the
            TranslationFault out enum on the interface.
          - The "boot mode redirect" (FC=6 + Enable.NOTBOOT=0 → PROM
            bypass) is NOT in this translator — it lives in the Sun-3
            machine's Enable register chip wrapper, which gates whether
            instruction fetches reach the MMU at all. Keeping it out of
            the translator means tests can exercise pure translation
            semantics without faking the Enable register.
    */

    /// <summary>
    /// Sun-3 PTE bit layout. See header for the full diagram.
    /// </summary>
    [Flags]
    public enum Sun3PteBits : uint
    {
        /// <summary>Page is valid.</summary>
        Valid       = 1u << 31,
        /// <summary>Page is writable (for system; user depends on SYSTEM bit).</summary>
        Write       = 1u << 30,
        /// <summary>System-only page (user gets protection error).</summary>
        System      = 1u << 29,
        /// <summary>Non-cacheable (VAC bypass).</summary>
        NonCacheable = 1u << 28,
        /// <summary>Page type high bit (bit 27).</summary>
        PgTypeHi    = 1u << 27,
        /// <summary>Page type low bit (bit 26).</summary>
        PgTypeLo    = 1u << 26,
        /// <summary>Referenced bit (set by MMU on any access).</summary>
        Ref         = 1u << 25,
        /// <summary>Modified bit (set by MMU on writes).</summary>
        Mod         = 1u << 24,
    }

    /// <summary>
    /// The page type, bits 27 and 26 of a page map entry: which address space the physical address is in
    /// (Sun-3 Architecture Manual, section 4.6). The names are those of SunOS, <c>sun3/pte.h</c>. Returned as the
    /// <c>space</c> out parameter of <see cref="Sun3MMU.Translate"/>.
    /// </summary>
    public enum Sun3MemorySpace
    {
        /// <summary>Type 0: main memory.</summary>
        OBMEM = 0,
        /// <summary>Type 1: the I/O devices of the processor board, and its EPROM.</summary>
        OBIO = 1,
        /// <summary>Type 2: VMEbus with 16 data bits.</summary>
        VME_D16 = 2,
        /// <summary>Type 3: VMEbus with 32 data bits.</summary>
        VME_D32 = 3,
    }

    /// <summary>
    /// Sun-3 custom MMU as a pluggable <see cref="IAddressTranslator"/>.
    ///
    /// <para>
    /// Two-level translation: an 8-context × 2048-entry segment map maps
    /// segments to PMEGs (0–255), and a 256-PMEG × 16-entry page map holds
    /// 32-bit PTEs. Total state = 16 KiB segmap + 16 KiB pagemap = 32 KiB.
    /// Translation is a straight table walk — no software TLB at present.
    /// </para>
    ///
    /// <para>
    /// Machine usage (Sun-3 / Sun-3x machine ports, when those land):
    /// </para>
    /// <code>
    /// Sun3MMU mmu = new Sun3MMU();
    /// cpu.State.PhysicalBus = bus;
    /// cpu.State.Translator  = mmu;
    /// // Install per-register chip wrappers in MachineBuilder.Space(ControlSpace):
    /// //   .Chip(new Sun3SegmapRegister(mmu), "Segmap")
    /// //   .Chip(new Sun3PagemapRegister(mmu), "Pagemap")
    /// //   .Chip(new Sun3ContextRegister(mmu), "Context")
    /// // (Those chip wrappers are part of the Sun-3 machine port.)
    /// </code>
    /// </summary>
    public sealed class Sun3MMU : IAddressTranslator, IProgramNumberSource
    {
        private const int SegmapContexts = 8;
        private const int SegmapEntriesPerContext = 2048;
        private const int SegmapTotal = SegmapContexts * SegmapEntriesPerContext;
        private const int PmegCount = 256;
        private const int PagesPerPmeg = 16;
        private const int TotalPTEs = PmegCount * PagesPerPmeg; // 4096
        private const byte InvalidPmeg = PmegCount - 1; // PMGRP_INVALID in SunOS sun3/mmu.h
        private const int PageSizeLog2 = 13; // 8KB pages
        private const int PageSize = 1 << PageSizeLog2;
        private const uint PageOffsetMask = PageSize - 1; // 0x1FFF
        private const uint PteIndexMask = 0xF;
        private const uint SegmentIndexMask = 0x7FF; // 11 bits
        private const uint PgframeMask = 0x0007_FFFF; // 19 bits
        private const int PgTypeShift = 26;
        private const uint PgTypeMask = 0x0C00_0000; // bits 27:26

        // 68K function-code values (the side-channel int passed to Translate)
        private const int FcUserData = 1;
        private const int FcUserProgram = 2;
        private const int FcControlSpace = 3;
        private const int FcSupervisorData = 5;
        private const int FcSupervisorProgram = 6;

        private byte _context; // Single context register (3 bits used)

        /// <summary>
        /// The virtual address of the last translation. The EPROM needs it: its address lines are
        /// bits 15 to 0 of the virtual address and do not go through the page map, so every page
        /// mapped to type 1, address 0x00100000, shows the part of the EPROM that the virtual
        /// address names (Sun-3 Architecture Manual, section 5.8).
        /// </summary>
        public uint LastTranslatedVA { get; private set; }

        /// <summary>Flattened segment map: index = context * 2048 + segindex.</summary>
        private readonly byte[] _segmapFlat = new byte[SegmapTotal];

        /// <summary>Page map: 4096 × 32-bit PTEs.</summary>
        private readonly uint[] _pagemap = new uint[TotalPTEs];

        /// <summary>Builds the MMU as <see cref="Reset"/> leaves it.</summary>
        public Sun3MMU()
        {
            Reset();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Pre-translation event for virtual watchpoints. The CPU's MemoryAccess
        /// fires this before calling <see cref="Translate"/> once that wiring
        /// lands. Off-path cost when no subscriber is one null-check and skip.
        /// </remarks>
#pragma warning disable CS0067 // Event is never used — fires from CPU's MemoryAccess once that path is wired.
        public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

        /// <summary>Current context register (3 bits, 0–7). Exposed so the Context chip wrapper can read / write it from FC=3 space.</summary>
        public byte Context
        {
            get => _context;
            set => _context = (byte)(value & 0x07);
        }

        /// <inheritdoc/>
        public uint HighestProgramNumber => 7;

        /// <inheritdoc/>
        public bool TryGetProgramNumber(out uint number)
        {
            number = _context;
            return true;
        }

        // ── IAddressTranslator ────────────────────────────────────────────

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            LastTranslatedVA = virtualAddr;
            return Walk(virtualAddr, kind, sideChannel, _context, updateRefMod: true,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            byte ctx = contextOverride < 0 ? _context : (byte)(contextOverride & 0x07);
            return Walk(virtualAddr, kind, sideChannel, ctx, updateRefMod: false,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            return Walk(virtualAddr, kind, sideChannel, _context, updateRefMod: false,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// No software TLB — translation walks the table on every access. PFLUSH
        /// instruction handlers may call this; semantically a no-op until a TLB
        /// is added (see retrocore-cpu-mmu §"Software TLB" for the trigger).
        /// </remarks>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            // No TLB to invalidate yet.
        }

        /// <inheritdoc/>
        public void Reset()
        {
            Array.Clear(_pagemap, 0, _pagemap.Length);
            _context = 0;

            // The manual gives the maps no value after a reset: they are RAM that the PROM fills. Here every
            // segment starts at the group SunOS keeps for invalid segments, and all its pages are invalid.
            Array.Fill(_segmapFlat, InvalidPmeg);
        }

        // ── Internal walker ──────────────────────────────────────────────

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Walk(
            uint virtualAddr, AccessKind kind, int sideChannel, byte ctx, bool updateRefMod,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            physicalAddr = 0;
            space = 0;
            fault = TranslationFault.None;

            // FC=3 (control space) bypasses MMU entirely. Caller dispatches the
            // FC=3 access to the per-register chip wrappers installed in the
            // ControlSpace memory space.
            if (sideChannel == FcControlSpace)
            {
                physicalAddr = virtualAddr;
                space = (int)Sun3MemorySpace.OBMEM; // caller routes via FC=3, not space; this value is informational
                return true;
            }

            uint pte = LoadPte(_segmapFlat, _pagemap, ctx, virtualAddr,
                out uint pageMapIndex, out _);

            // Invalid PTE — page fault (not classified as protection violation).
            if ((pte & (uint)Sun3PteBits.Valid) == 0)
            {
                fault = TranslationFault.PageFault;
                return false;
            }

            // Sun-3 protection check:
            //   SYSTEM(29) + WRITE(30) determine access for supervisor and user.
            //   SYSTEM=1 means user gets protection error.
            //   WRITE determines read-only vs read-write for system (and user if SYSTEM=0).
            bool pteSystem = (pte & (uint)Sun3PteBits.System) != 0;
            bool pteWrite = (pte & (uint)Sun3PteBits.Write) != 0;
            bool isRead = kind != AccessKind.Write;

            switch (sideChannel)
            {
                case FcUserData:
                case FcUserProgram:
                    if (pteSystem)
                    {
                        // System-only page — all user access is denied
                        fault = TranslationFault.SupervisorViolation;
                        return false;
                    }
                    if (!isRead && !pteWrite)
                    {
                        // User write to read-only page
                        fault = TranslationFault.WriteToReadOnly;
                        return false;
                    }
                    break;

                case FcSupervisorData:
                case FcSupervisorProgram:
                    if (!isRead && !pteWrite)
                    {
                        // Supervisor write to read-only page
                        fault = TranslationFault.WriteToReadOnly;
                        return false;
                    }
                    break;
            }

            // Update statistics — accessed bit on every successful access; modified on writes.
            // Skipped for TranslateAtContext / TestAddress (debugger inspection MUST be
            // side-effect-free from the program's viewpoint).
            if (updateRefMod)
            {
                uint amBits = (uint)Sun3PteBits.Ref;
                if (!isRead) amBits |= (uint)Sun3PteBits.Mod;
                uint cur = _pagemap[pageMapIndex];
                if ((cur & amBits) != amBits)
                {
                    _pagemap[pageMapIndex] = cur | amBits;
                }
            }

            // Extract page type (bus routing) and physical address.
            space = (int)((pte & PgTypeMask) >> PgTypeShift);
            uint pgframe = pte & PgframeMask;
            physicalAddr = (pgframe << PageSizeLog2) | (virtualAddr & PageOffsetMask);
            return true;
        }

        /// <summary>Virt→PTE: one segmap fetch + one pagemap read. Pure — used by both Translate and the FC=3 PGMAP/SEGMAP chip wrappers.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint LoadPte(byte[] segmapFlat, uint[] pagemap, byte context3, uint va,
            out uint pageMapIndex, out byte pmeg)
        {
            // VA[27:17] → 11-bit segment index (2048 segments per context).
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            pmeg = segmapFlat[(context3 * SegmapEntriesPerContext) + segindex];
            // PMEG << 4 | VA[16:13] → page map index.
            pageMapIndex = ((uint)pmeg << 4) | ((va >> PageSizeLog2) & PteIndexMask);
            return pagemap[pageMapIndex];
        }

        // ── FC=3 control-space access (called by chip wrappers in the Sun-3 machine package) ──
        // These methods give the per-register chip wrappers a non-bus-layer way
        // to mutate MMU state. The wrappers are simple IMemoryDevice classes
        // that translate FC=3 reads / writes into calls here. Kept as
        // explicit methods (not Read/Write) so they don't accidentally get
        // wired into a generic bus path.

        /// <summary>Read the segment map entry for a virtual address (FC=3 SEGMAP register access). Uses current context.</summary>
        /// <param name="va">Virtual address — the segment index is derived from VA[27:17].</param>
        public byte ReadSegmap(uint va)
        {
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            return _segmapFlat[(_context * SegmapEntriesPerContext) + segindex];
        }

        /// <summary>Write the segment map entry for a virtual address (FC=3 SEGMAP register access). Uses current context. PMEG value is mod 256 per silicon.</summary>
        public void WriteSegmap(uint va, byte pmeg)
        {
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            _segmapFlat[(_context * SegmapEntriesPerContext) + segindex] = (byte)(pmeg % PmegCount);
        }

        /// <summary>Read a byte of a page table entry at the given byte address (FC=3 PGMAP register access). VA selects segment + PTE; address bits [1:0] select the byte within the 32-bit PTE.</summary>
        /// <param name="address">Full 32-bit FC=3 address. Bits 27:2 select the PTE via VA decoding; bits 1:0 select the byte within the 32-bit value.</param>
        public byte ReadPagemapByte(uint address)
        {
            uint mappedAddr = address & 0x0FFFFFFC;
            uint segindex = (mappedAddr >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            byte pmeg = _segmapFlat[(_context * SegmapEntriesPerContext) + segindex];
            uint pteIndex = (mappedAddr >> PageSizeLog2) & PteIndexMask;
            uint pageMapIndex = ((uint)pmeg << 4) | pteIndex;
            uint pte = _pagemap[pageMapIndex];

            int byteOffset = (int)(address & 0x03);
            return (byte)((pte >> (24 - byteOffset * 8)) & 0xFF);
        }

        /// <summary>Write one byte of a page table entry at the given byte address (FC=3 PGMAP register access). VA selects segment + PTE; address bits [1:0] select the byte within the 32-bit PTE.</summary>
        public void WritePagemapByte(uint address, byte value)
        {
            uint mappedAddr = address & 0x0FFFFFFC;
            uint segindex = (mappedAddr >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            byte pmeg = _segmapFlat[(_context * SegmapEntriesPerContext) + segindex];
            uint pteIndex = (mappedAddr >> PageSizeLog2) & PteIndexMask;
            uint pageMapIndex = ((uint)pmeg << 4) | pteIndex;

            int byteOffset = (int)(address & 0x03);
            int shift = 24 - byteOffset * 8;
            uint mask = ~(0xFFu << shift);
            _pagemap[pageMapIndex] = (_pagemap[pageMapIndex] & mask) | ((uint)value << shift);
        }

        /// <summary>Read a full 32-bit page-table entry by virtual address using the current context. Test/diagnostic helper — silicon reads bytes via <see cref="ReadPagemapByte"/>.</summary>
        public uint ReadPte(uint va)
        {
            return LoadPte(_segmapFlat, _pagemap, _context, va, out _, out _);
        }

        /// <summary>Write a full 32-bit page-table entry by virtual address using the current context. Test/diagnostic helper — silicon writes bytes via <see cref="WritePagemapByte"/>.</summary>
        public void WritePte(uint va, uint pte)
        {
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            byte pmeg = _segmapFlat[(_context * SegmapEntriesPerContext) + segindex];
            uint pteIndex = (va >> PageSizeLog2) & PteIndexMask;
            uint pageMapIndex = ((uint)pmeg << 4) | pteIndex;
            _pagemap[pageMapIndex] = pte;
        }

        // ── Diagnostics ──────────────────────────────────────────────────

        /// <summary>Diagnostic: dump all 16 PTEs in a given PMEG. Empty PTEs are skipped.</summary>
        public string DumpPmeg(byte pmeg)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int page = 0; page < PagesPerPmeg; page++)
            {
                uint idx = (uint)((pmeg << 4) | page);
                uint pte = _pagemap[idx];
                if (pte == 0) continue; // skip empty
                uint pgf = pte & PgframeMask;
                byte pgt = (byte)((pte & PgTypeMask) >> PgTypeShift);
                bool v = (pte & (uint)Sun3PteBits.Valid) != 0;
                sb.AppendLine($"    PTE[{idx}] page={page} pte=0x{pte:X8} valid={v} pgtype={pgt} pgframe=0x{pgf:X5} -> PA=0x{(pgf << PageSizeLog2):X8}");
            }
            return sb.Length > 0 ? sb.ToString() : "    (all empty)\n";
        }

        /// <summary>Diagnostic: dump MMU mapping info for a given VA using the current context.</summary>
        public string DumpMapping(uint va)
        {
            byte ctx = _context;
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            byte pmeg = _segmapFlat[(ctx * SegmapEntriesPerContext) + segindex];
            uint pteIndex = (va >> PageSizeLog2) & PteIndexMask;
            uint pageMapIndex = ((uint)pmeg << 4) | pteIndex;
            uint pte = _pagemap[pageMapIndex];
            uint pgframe = pte & PgframeMask;
            byte pgtype = (byte)((pte & PgTypeMask) >> PgTypeShift);
            bool valid = (pte & (uint)Sun3PteBits.Valid) != 0;
            uint pa = (pgframe << PageSizeLog2) | (va & PageOffsetMask);
            return $"ctx={ctx} seg=0x{segindex:X3} pmeg=0x{pmeg:X2} pte[{pageMapIndex}]=0x{pte:X8} valid={valid} pgtype={pgtype} pgframe=0x{pgframe:X5} -> PA=0x{pa:X8}";
        }
    }
}
