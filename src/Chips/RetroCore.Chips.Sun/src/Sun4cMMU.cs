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
        Sun-4c MMU — the SPARCstation 1 family memory management unit
        ===============================================================

        Spec: src/docs/architecture/sun4c-hardware-spec.md §3 (MMU) and §4
        (boot state). Primary source is the Sun Programmer's Model inside 960-1043-03
        "SPARCstation 1 S4 Chip Set" (cited "CS pN", PDF page). The per-model numbers the
        documents leave out are marked as such in the spec.

        Two-level translation (CS p28-29):
          - Segment map: context CID ‖ VA[29:18] (12 bits) → PMEG number.
          - Page map:    PMEG ‖ VA[17:12] (6 bits) → 32-bit PTE.
          - 4 KB pages, 64 PTEs per PMEG, 256 KB segments, 4096 segments per context.

        Address breakdown:
            31 30 29                18 17     12 11            0
           +--------+-----------------+---------+---------------+
           |  hole  | Segment Index   | PTE     | Page Offset   |
           | (=b29) |   (12 bits)     | (6 bits)|   (12 bits)   |
           +--------+-----------------+---------+---------------+

        The VA hole: "VA31:29 must all be the same ... An SE_INVALID error results
        otherwise." (CS p29). Each context therefore covers 0x00000000-0x1FFFFFFF and
        0xE0000000-0xFFFFFFFF. (The S4-MMU chip page, CS p229-230, words this as VA31:28
        all 0 or all 1 — spec conflict F, open.)

        PTE format (CS p29):
          31    30     29     28    27:26   25    24    23:16   15:0
         +----+------+------+-----+-------+----+-----+-------+----------+
         | V  |  W   |  S   |  X  |  TYP  | A  |  M  |   0   |   PPN    |
         +----+------+------+-----+-------+----+-----+-------+----------+

          V    — valid; "implies read access" (CS p230)
          W    — writable (checked for supervisor and user alike, CS p234)
          S    — supervisor only (user access refused, CS p234)
          X    — do not cache
          TYP  — 0 main memory, 1 I/O (onboard + SBus), 2/3 VMEbus: reserved on
                 Sun-4c, an access there times out on the bus (CS p17)
          A, M — accessed / modified, set by the hardware (CS p233)
          PPN  — 16-bit page number; PPN ‖ VA[11:0] = 28-bit physical address

        Contexts and PMEGs per model (spec "Per-model numbers"): 8 / 128 on SS1, SS1+,
        SLC, IPC; 8 / 256 on ELC and IPX; 16 / 256 on SS2. The S4-MMU chip can hold 16 /
        256 (CS p230-231); the SS1 is wired for 8 / 128.

        Side channel: the SPARC ASI. The CPU hands the translator only the four device-
        space ASIs (CS p10): 0x08 user instruction, 0x09 supervisor instruction, 0x0A
        user data, 0x0B supervisor data. Every other ASI is control space, which is not
        mapped (SE1E: "System space accesses ... are not mapped") and is decoded by the
        machine. A control ASI arriving here is a wiring defect and throws.

        Boot state (system enable bit 7 ENA_NOTBOOT = 0, the power-up state):
          supervisor instruction fetches (ASI 0x09) go to the EPROM at type 1, PA
          0xF6000000, with "PA[16:0] ... from VA[16:0]" (CS p21) — the PROM size picks
          how many VA bits pass through. Every other access, supervisor data included,
          goes through the maps. The S4-Cache (CS p81), the S4-MMU (CS p232) and the
          SPARCengine 1E manual say instruction fetches only; the Programmer's Model
          (CS p11) says "all supervisor references" — spec conflict A, decided for the
          chip pages because they describe the logic that does it.
          The machine's system enable register sets BootState; it lives here because
          this is the one place that sees AccessKind.InstructionFetch with its ASI.
    */

    /// <summary>
    /// Sun-4c PTE bit layout. See header for the full diagram.
    /// </summary>
    [Flags]
    public enum Sun4cPteBits : uint
    {
        /// <summary>
        /// Page is valid (mapped).
        /// </summary>
        Valid       = 1u << 31,
        /// <summary>
        /// Supervisor write allowed (user write gated additionally by <see cref="System"/>).
        /// </summary>
        Write       = 1u << 30,
        /// <summary>
        /// Supervisor-only — user access raises <see cref="TranslationFault.SupervisorViolation"/>.
        /// </summary>
        System      = 1u << 29,
        /// <summary>
        /// Non-cacheable (VAC bypass).
        /// </summary>
        NonCacheable = 1u << 28,
        /// <summary>
        /// Page type high bit (bit 27).
        /// </summary>
        PgTypeHi    = 1u << 27,
        /// <summary>
        /// Page type low bit (bit 26).
        /// </summary>
        PgTypeLo    = 1u << 26,
        /// <summary>
        /// Referenced bit (set by MMU on any successful access).
        /// </summary>
        Ref         = 1u << 25,
        /// <summary>
        /// Modified bit (set by MMU on successful writes).
        /// </summary>
        Mod         = 1u << 24,
    }

    /// <summary>
    /// Sun-4c page types — bus selection via PTE bits 27:26. Returned as the
    /// <c>space</c> out parameter of <see cref="Sun4cMMU.Translate"/>.
    /// </summary>
    public enum Sun4cMemorySpace
    {
        /// <summary>
        /// On-board memory (DRAM, SBus framebuffer).
        /// </summary>
        OBMEM = 0,
        /// <summary>
        /// On-board I/O (PROM, serial, NVRAM, timer, interrupt register, AUX-IO).
        /// </summary>
        OBIO = 1,
        /// <summary>
        /// VMEbus 16-bit data — only present on Sun-4/3xx server VME backplane (out of sun4c scope).
        /// </summary>
        VME_D16 = 2,
        /// <summary>
        /// VMEbus 32-bit data — only present on Sun-4/3xx server VME backplane (out of sun4c scope).
        /// </summary>
        VME_D32 = 3,
    }

    /// <summary>
    /// Sun-4c MMU (segment map + page map, boot-state PROM redirect) as a sealed <see cref="IAddressTranslator"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two-level translation: a per-context segment map maps 256 KB segments
    /// to PMEGs (0..PmegCount-1), and a flat PMEG × 64 page map holds 32-bit
    /// PTEs. Translation is a straight table walk — the hardware has no TLB either
    /// (CS p29). Total state = contexts × 4096 segment map bytes + PMEGs × 64 × 4
    /// page map bytes, at most 64 KiB + 64 KiB.
    /// </para>
    /// <para>
    /// The machine owns control space (ASI 2/3/4): it calls <see cref="ReadSegmap"/>,
    /// <see cref="WriteSegmap"/>, <see cref="ReadPagemapByte"/>, <see cref="WritePagemapByte"/>
    /// and <see cref="Context"/> from its control-space decoder, and sets
    /// <see cref="BootState"/> from the system enable register.
    /// </para>
    /// </remarks>
    public sealed partial class Sun4cMMU : IAddressTranslator, IProgramNumberSource
    {
        private const int PageSizeLog2 = 12;                  // 4 KB pages
        private const int PageSize = 1 << PageSizeLog2;
        private const uint PageOffsetMask = PageSize - 1;     // 0x0FFF

        private const int PagesPerPmeg = 64;                  // 256 KB / 4 KB
        private const int PageIndexBits = 6;                  // VA[17:12]
        private const uint PageIndexMask = 0x3F;

        private const int SegmentSizeLog2 = 18;               // 256 KB segments
        private const int SegmentIndexBits = 12;              // VA[29:18], CS p28-29
        private const uint SegmentIndexMask = 0xFFF;
        private const int SegmentsPerContext = 1 << SegmentIndexBits;  // 4096

        private const int HoleShift = 29;                     // VA31:29 must all be equal, CS p29

        private const uint PgframeMask = 0xFFFFu;             // sun4c: 16-bit page frame
        private const uint PteImplementedMask = 0xFF00_FFFFu; // bits 23:16 hold no field (CS p230)
        private const int PgTypeShift = 26;
        private const uint PgTypeMask = 0x0C00_0000;          // bits 27:26
        private const uint ObioFixupBase = 0xF000_0000;       // type 1 PAs are written 0xFxxxxxxx in the documents (CS p17)
        private const uint PromPhysicalBase = 0xF600_0000;    // EPROM, type 1 (CS p21)

        // The four device-space ASIs (CS p10) — the only ones the CPU hands a translator.
        private const int AsiUserInstruction = 0x08;
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiUserData = 0x0A;
        private const int AsiSupervisorData = 0x0B;

        private readonly int _contextCount;
        private readonly int _pmegCount;
        private readonly int _totalPtes;
        private readonly uint _promOffsetMask;

        private readonly Sun4cBusErrorRegisters _errors = new Sun4cBusErrorRegisters();

        private byte _context;
        private bool _bootState;

        // The VA and direction of the last CPU access translated (Translate only, not
        // the debugger paths). A bus timeout is seen by the machine as a physical
        // address; SEVAR needs the VA, which is the one on the bus at that moment.
        private uint _lastVa;
        private bool _lastIsWrite;
        private bool _lastWasCpuAccess;

        // The PTE the last successful CPU translation used, 0 for a boot-state EPROM fetch
        // (which uses no PTE). The cache fill takes the page's W, S and NC bits from it.
        private uint _lastPte;

        /// <summary>
        /// Flattened segment map: index = context * SegmentsPerContext + segindex.
        /// </summary>
        private readonly byte[] _segmapFlat;

        /// <summary>
        /// Page map: PmegCount × 64 32-bit PTEs.
        /// </summary>
        private readonly uint[] _pagemap;

        /// <inheritdoc/>
        /// <remarks>
        /// Pre-translation event for virtual watchpoints. The CPU's MemoryAccess
        /// fires this before calling <see cref="Translate"/> once that wiring
        /// lands. Off-path cost when no subscriber is one null-check and skip.
        /// </remarks>
#pragma warning disable CS0067 // Event is never used — fires from CPU's MemoryAccess once that path is wired.
        public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

        /// <summary>
        /// Create a Sun-4c MMU sized for the target machine variant.
        /// </summary>
        /// <param name="contexts">
        /// Number of contexts: <c>8</c> or <c>16</c> (see the per-model table in the spec).
        /// </param>
        /// <param name="pmegs">
        /// Number of PMEGs: <c>128</c> or <c>256</c>.
        /// </param>
        /// <param name="promSize">
        /// EPROM size in bytes, 128 KiB or 256 KiB; decides how many VA bits a boot-state fetch passes to the EPROM.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// A count or size no Sun-4c model has.
        /// </exception>
        public Sun4cMMU(int contexts = 16, int pmegs = 256, uint promSize = 256 * 1024)
        {
            if (contexts != 8 && contexts != 16)
                throw new ArgumentOutOfRangeException(nameof(contexts), "Sun-4c models have 8 or 16 contexts.");
            if (pmegs != 128 && pmegs != 256)
                throw new ArgumentOutOfRangeException(nameof(pmegs), "Sun-4c models have 128 or 256 PMEGs.");
            if (promSize != 128 * 1024 && promSize != 256 * 1024)
                throw new ArgumentOutOfRangeException(nameof(promSize), "Sun-4c models have a 128 KiB or 256 KiB EPROM.");

            _contextCount = contexts;
            _pmegCount = pmegs;
            _totalPtes = pmegs * PagesPerPmeg;
            _promOffsetMask = promSize - 1;
            _segmapFlat = new byte[contexts * SegmentsPerContext];
            _pagemap = new uint[_totalPtes];
            Reset();
        }

        /// <summary>
        /// Number of contexts this MMU instance was built for: 8, or 16 (SS2).
        /// </summary>
        public int ContextCount => _contextCount;

        /// <summary>
        /// Number of PMEGs this MMU instance was built for: 128 (SS1, SS1+, SLC, IPC) or 256 (ELC, IPX, SS2).
        /// </summary>
        public int PmegCount => _pmegCount;

        /// <summary>
        /// Size in bytes of the EPROM that boot-state instruction fetches reach (128 KiB or 256 KiB).
        /// </summary>
        public uint PromSize => _promOffsetMask + 1;

        /// <summary>
        /// Current MMU context (0..ContextCount-1). Exposed so the machine's
        /// control-space decoder can read / write it.
        /// </summary>
        public byte Context
        {
            get => _context;
            set => _context = (byte)(value & (_contextCount - 1));
        }

        /// <summary>
        /// Boot state: <c>true</c> while system enable bit 7 (ENA_NOTBOOT) is 0. Then
        /// supervisor instruction fetches go to the EPROM; nothing else changes
        /// (spec §4, CS p81, p232). Set by the machine's system enable register;
        /// <see cref="Reset"/> sets it, because reset clears every enable bit (CS p11).
        /// </summary>
        public bool BootState
        {
            get => _bootState;
            set => _bootState = value;
        }

        /// <summary>
        /// The SER / SEVAR / ASER / ASEVAR registers (control space 0x6000000x). The
        /// MMU writes them on its own faults; the machine writes them on bus timeouts
        /// through <see cref="LatchSyncTimeout"/> / <see cref="LatchAsyncTimeout"/> and
        /// reads them from its control-space decoder.
        /// </summary>
        public Sun4cBusErrorRegisters ErrorRegisters => _errors;

        /// <summary>
        /// <c>true</c> when the most recent translation came from <see cref="Translate"/>
        /// (a CPU access); <c>false</c> after <see cref="TranslateAtContext"/> or
        /// <see cref="TestAddress"/> (a debugger peek or a DVMA cycle). The machine's
        /// bus timeout handler uses it to decide whether the CPU must take a trap.
        /// </summary>
        public bool LastWasCpuAccess => _lastWasCpuAccess;

        /// <summary>
        /// The page table entry the last successful <see cref="Translate"/> used, as it was
        /// before that access set its Ref and Mod bits; 0 after a boot-state supervisor fetch
        /// from the EPROM, which goes through no PTE (CS p21).
        /// </summary>
        /// <remarks>
        /// The cache copies the page's W and S bits into the tag on a fill and does not fill a
        /// page with <see cref="Sun4cPteBits.NonCacheable"/> set (Programmer's Model 7.3,
        /// S4-Cache "Cache Fills"), so the machine reads them here after a miss.
        /// </remarks>
        public uint LastPte => _lastPte;

        /// <inheritdoc/>
        public uint HighestProgramNumber => (uint)(_contextCount - 1);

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
            return Walk(virtualAddr, kind, sideChannel, _context, isCpuAccess: true,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            byte ctx = contextOverride < 0 ? _context : (byte)(contextOverride & (_contextCount - 1));
            return Walk(virtualAddr, kind, sideChannel, ctx, isCpuAccess: false,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            return Walk(virtualAddr, kind, sideChannel, _context, isCpuAccess: false,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The Sun-4c MMU has no TLB: every access reads the segment and page map RAM
        /// (CS p29), and this model does the same, so there is nothing to invalidate.
        /// The flush ASIs 0x0C-0x0E flush the CACHE, not the MMU (CS p30); that is the
        /// machine's control-space decoder's job.
        /// </remarks>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
        }

        /// <inheritdoc/>
        public void Reset()
        {
            Array.Clear(_pagemap, 0, _pagemap.Length);
            _context = 0;
            _bootState = true;   // reset clears ENA_NOTBOOT (CS p11)
            _lastVa = 0;
            _lastIsWrite = false;
            _lastWasCpuAccess = false;
            _lastPte = 0;
            _errors.Reset();

            // What the map RAM holds after power-up is not in any Sun document
            // (spec §3 "MMU RAM after reset", open). Every entry here points at the
            // last PMEG and every PTE is invalid, the layout the PROM uses for "nothing
            // mapped" (not in the documents). Whether
            // the PROM reads a map entry before writing it is still to be checked
            // against a boot trace.
            byte invalidPmeg = (byte)(_pmegCount - 1);
            for (int i = 0; i < _segmapFlat.Length; i++)
            {
                _segmapFlat[i] = invalidPmeg;
            }
        }

        /// <summary>
        /// A synchronous bus timeout on the access last translated: SE_TIMEOUT, SE_WRITE
        /// for a write, SEVAR = its VA (spec §5, Programmer's Model PDF p12-15).
        /// </summary>
        public void LatchSyncTimeout()
        {
            _errors.LatchSync(Sun4cSyncErrorBits.Timeout, _lastVa, _lastIsWrite);
        }

        /// <summary>
        /// A synchronous memory (parity) error on the access last translated: SE_MEMERR, SE_WRITE
        /// for a write, SEVAR = its VA. The SS2 OpenBoot 2.9 parity test wants SER 0x08 and SEVAR
        /// the VA of the byte read.
        /// </summary>
        public void LatchSyncMemoryError()
        {
            _errors.LatchSync(Sun4cSyncErrorBits.MemoryError, _lastVa, _lastIsWrite);
        }

        /// <summary>
        /// An asynchronous (buffered write) timeout on the access last translated:
        /// ASE_TIMEOUT, ASEVAR = its VA (spec §5, PDF p15). The machine raises level 15.
        /// </summary>
        public void LatchAsyncTimeout()
        {
            _errors.LatchAsync(Sun4cAsyncErrorBits.Timeout, _lastVa);
            // "SER records every error, including asynchronous ones" (PDF p12-13), so the
            // matching bit is also set in the sync register.
            _errors.MarkSync(Sun4cSyncErrorBits.Timeout | Sun4cSyncErrorBits.Write);
        }

        /// <summary>
        /// A buffered CPU write timed out: as <see cref="LatchAsyncTimeout"/>, plus the write's
        /// size and data on boards whose cache chip records them
        /// (<see cref="Sun4cBusErrorRegisters.LatchAsyncWrite"/>).
        /// </summary>
        /// <param name="sizeCode">
        /// The IU's SIZE[1:0]: 0 byte, 1 halfword, 2 word, 3 store double.
        /// </param>
        /// <param name="data1">
        /// The (first) data word written.
        /// </param>
        /// <param name="data2">
        /// The second data word of a store double.
        /// </param>
        public void LatchAsyncWriteTimeout(int sizeCode, uint data1, uint data2)
        {
            _errors.LatchAsyncWrite(Sun4cAsyncErrorBits.Timeout, _lastVa, sizeCode, data1, data2);
            // That SER also records an asynchronous error is a bug of the SPARCstation 1 cache
            // chip: the Programmer's Model lists "SER records asynchronous errors (won't be
            // fixed)" among "the bugs in various levels of hardware" (Draft 6 changes). The later
            // cache chip with the async data registers does not do it: the SS2 OpenBoot 2.9
            // "Asynchronous Timeout Test" reads SER after its buffered-write timeout and wants 0
            // (PROM 0xFFE83080, measured 2026-10-29: "Exp = 00000000, Obs = 00008020" while SER
            // was marked).
            if (!_errors.AsyncDataRegistersPresent)
            {
                _errors.MarkSync(Sun4cSyncErrorBits.Timeout | Sun4cSyncErrorBits.Write);
            }
        }

        // ── Control-space access (called by the machine's control-space decoder) ──
        // These methods give the machine a non-bus-layer way to mutate MMU state.
        // Kept as explicit methods (not Read/Write) so they don't get wired into a
        // generic bus path by accident.

        /// <summary>
        /// Read the segment map entry for a virtual address (control-space SEGMAP register access). Uses current context.
        /// </summary>
        /// <param name="va">
        /// Virtual address — the segment index is VA[29:18].
        /// </param>
        public byte ReadSegmap(uint va)
        {
            uint segindex = (va >> SegmentSizeLog2) & SegmentIndexMask;
            return _segmapFlat[(_context * SegmentsPerContext) + (int)segindex];
        }

        /// <summary>
        /// Write the segment map entry for a virtual address (control-space SEGMAP register access). Uses current context.
        /// </summary>
        /// <remarks>
        /// Entries are 7 bits on a 128-PMEG machine (bit 7 reads 0, CS p29) and 8 bits on a 256-PMEG one, so the value is masked to PmegCount-1.
        /// </remarks>
        public void WriteSegmap(uint va, byte pmeg)
        {
            uint segindex = (va >> SegmentSizeLog2) & SegmentIndexMask;
            _segmapFlat[(_context * SegmentsPerContext) + (int)segindex] = (byte)(pmeg & (_pmegCount - 1));
        }

        /// <summary>
        /// Read a byte of a page table entry at the given byte address (control-space PGMAP register access). VA selects segment + PTE; address bits [1:0] select the byte within the 32-bit PTE.
        /// </summary>
        /// <param name="address">
        /// Full 32-bit control-space address. Bits 29:12 select the PTE via VA decoding; bits 1:0 select the byte within the 32-bit value.
        /// </param>
        public byte ReadPagemapByte(uint address)
        {
            uint pte = _pagemap[PageMapIndex(_context, address)];
            int byteOffset = (int)(address & 0x03);
            return (byte)((pte >> (24 - byteOffset * 8)) & 0xFF);
        }

        /// <summary>
        /// Write one byte of a page table entry at the given byte address (control-space PGMAP register access). VA selects segment + PTE; address bits [1:0] select the byte within the 32-bit PTE.
        /// </summary>
        /// <param name="address">
        /// Control-space address: A29:12 select the entry, A1:0 the byte.
        /// </param>
        /// <param name="value">
        /// The byte stored. Bits that land in PTE bits 23:16 are not kept (see <see cref="WritePte"/>).
        /// </param>
        public void WritePagemapByte(uint address, byte value)
        {
            uint pageMapIndex = PageMapIndex(_context, address);
            int byteOffset = (int)(address & 0x03);
            int shift = 24 - byteOffset * 8;
            uint mask = ~(0xFFu << shift);
            _pagemap[pageMapIndex] = ((_pagemap[pageMapIndex] & mask) | ((uint)value << shift)) & PteImplementedMask;
        }

        /// <summary>
        /// Read a full 32-bit page-table entry by virtual address using the current context (control-space word access, ASI 4).
        /// </summary>
        public uint ReadPte(uint va)
        {
            return _pagemap[PageMapIndex(_context, va)];
        }

        /// <summary>
        /// Write a full 32-bit page-table entry by virtual address using the current context (control-space word access, ASI 4).
        /// </summary>
        /// <remarks>
        /// <para>
        /// PTE bits 23:16 hold no field (CS p230; spec §3 table: "23:16 0"), so the map
        /// RAM keeps only V W S X TYP A M and the 16-bit PPN, and a read gives 0 there.
        /// </para>
        /// <para>
        /// The SS1+ PROM depends on it. It builds a PTE as flags OR (PA shifted right
        /// 12) with PA in the 0xFxxxxxxx form, so the AuxIO page at 0xF7400000 is stored
        /// as 0xF40F7400. It then reads the entry back and loops at 0xFFE81538 until the
        /// value is 0xF4007400. Measured 2026-10-28 with
        /// <c>Sun4cSS1PlusResetBootTests</c>: before this mask the PROM spun there.
        /// </para>
        /// </remarks>
        /// <param name="va">
        /// Virtual address whose entry is written (segment VA29:18, page VA17:12).
        /// </param>
        /// <param name="pte">
        /// The value stored. Bits 23:16 are not kept.
        /// </param>
        public void WritePte(uint va, uint pte)
        {
            _pagemap[PageMapIndex(_context, va)] = pte & PteImplementedMask;
        }

        // ── Diagnostics ──────────────────────────────────────────────────

        /// <summary>
        /// Diagnostic: dump all 64 PTEs in a given PMEG. Empty PTEs are skipped.
        /// </summary>
        public string DumpPmeg(byte pmeg)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int page = 0; page < PagesPerPmeg; page++)
            {
                uint idx = ((uint)pmeg * PagesPerPmeg) + (uint)page;
                if (idx >= (uint)_pagemap.Length) break;
                uint pte = _pagemap[idx];
                if (pte == 0) continue;
                uint pgf = pte & PgframeMask;
                byte pgt = (byte)((pte & PgTypeMask) >> PgTypeShift);
                bool v = (pte & (uint)Sun4cPteBits.Valid) != 0;
                sb.AppendLine($"    PTE[{idx}] page={page} pte=0x{pte:X8} valid={v} pgtype={pgt} pgframe=0x{pgf:X4} -> PA=0x{(pgf << PageSizeLog2):X8}");
            }
            return sb.Length > 0 ? sb.ToString() : "    (all empty)\n";
        }

        /// <summary>
        /// Diagnostic: dump MMU mapping info for a given VA using the current context.
        /// </summary>
        public string DumpMapping(uint va)
        {
            byte ctx = _context;
            uint segindex = (va >> SegmentSizeLog2) & SegmentIndexMask;
            byte pmeg = _segmapFlat[(ctx * SegmentsPerContext) + (int)segindex];
            uint pageMapIndex = PageMapIndex(ctx, va);
            uint pte = _pagemap[pageMapIndex];
            uint pgframe = pte & PgframeMask;
            byte pgtype = (byte)((pte & PgTypeMask) >> PgTypeShift);
            bool valid = (pte & (uint)Sun4cPteBits.Valid) != 0;
            uint pa = (pgframe << PageSizeLog2) | (va & PageOffsetMask);
            if (pgtype == (int)Sun4cMemorySpace.OBIO) pa |= ObioFixupBase;
            return $"ctx={ctx} seg=0x{segindex:X3} pmeg=0x{pmeg:X2} pte[{pageMapIndex}]=0x{pte:X8} valid={valid} pgtype={pgtype} pgframe=0x{pgframe:X4} -> PA=0x{pa:X8}";
        }

        // ── Internal walker ──────────────────────────────────────────────

        /// <summary>
        /// One translation: boot-state redirect, VA hole, segment map, page map, protection, A / M.
        /// </summary>
        /// <param name="virtualAddr">
        /// Virtual address of the access.
        /// </param>
        /// <param name="kind">
        /// Fetch, read or write.
        /// </param>
        /// <param name="sideChannel">
        /// The ASI (0x08-0x0B only).
        /// </param>
        /// <param name="ctx">
        /// Context whose maps are used.
        /// </param>
        /// <param name="physicalAddr">
        /// Physical address on success (type 1 in the 0xFxxxxxxx form).
        /// </param>
        /// <param name="space">
        /// Page type, which is the bus space.
        /// </param>
        /// <param name="fault">
        /// Why the translation failed, or <see cref="TranslationFault.None"/>.
        /// </param>
        /// <param name="isCpuAccess">
        /// <c>true</c> for <see cref="Translate"/>: sets A / M, writes the error registers on a fault and records the VA. <c>false</c> for the side-effect-free debugger paths.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Walk(
            uint virtualAddr, AccessKind kind, int sideChannel, byte ctx, bool isCpuAccess,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            physicalAddr = 0;
            space = (int)Sun4cMemorySpace.OBMEM;
            fault = TranslationFault.None;

            // Only device-space ASIs are translated (CS p10). Anything else is a
            // machine wiring defect — control space must never reach the translator.
            if ((uint)(sideChannel - AsiUserInstruction) > (uint)(AsiSupervisorData - AsiUserInstruction))
            {
                ThrowNotDeviceSpace(sideChannel);
            }

            _lastWasCpuAccess = isCpuAccess;
            if (isCpuAccess)
            {
                _lastVa = virtualAddr;
                _lastIsWrite = kind == AccessKind.Write;
            }

            // Boot state: supervisor instruction fetches go to the EPROM, untranslated
            // and unchecked. VA[16:0] (VA[17:0] for a 256 KiB part) become the EPROM
            // address (CS p21).
            if (_bootState && sideChannel == AsiSupervisorInstruction && kind == AccessKind.InstructionFetch)
            {
                physicalAddr = PromPhysicalBase | (virtualAddr & _promOffsetMask);
                space = (int)Sun4cMemorySpace.OBIO;
                if (isCpuAccess) _lastPte = 0;
                return true;
            }

            // The VA hole: VA31:29 must all be equal, otherwise SE_INVALID (CS p29).
            // SE_INVALID is the same error an invalid PTE gives, so it is a PageFault.
            uint top = virtualAddr >> HoleShift;
            if (top != 0 && top != 7)
            {
                fault = TranslationFault.PageFault;
                if (isCpuAccess) _errors.LatchSync(Sun4cSyncErrorBits.Invalid, virtualAddr, kind == AccessKind.Write);
                return false;
            }

            // Translate via segmap → pagemap.
            uint pageMapIndex = PageMapIndex(ctx, virtualAddr);
            uint pte = _pagemap[pageMapIndex];

            // Invalid PTE — page fault.
            if ((pte & (uint)Sun4cPteBits.Valid) == 0)
            {
                fault = TranslationFault.PageFault;
                if (isCpuAccess) _errors.LatchSync(Sun4cSyncErrorBits.Invalid, virtualAddr, kind == AccessKind.Write);
                return false;
            }

            // Protection (CS p234): the user signal is checked against S, a write
            // against W. V alone gives read access (CS p230).
            bool pteSystem = (pte & (uint)Sun4cPteBits.System) != 0;
            bool pteWrite = (pte & (uint)Sun4cPteBits.Write) != 0;
            bool isRead = kind != AccessKind.Write;
            bool isSupervisor = sideChannel == AsiSupervisorData
                || sideChannel == AsiSupervisorInstruction;

            if (!isSupervisor && pteSystem)
            {
                fault = TranslationFault.SupervisorViolation;
                if (isCpuAccess) _errors.LatchSync(Sun4cSyncErrorBits.ProtectionError, virtualAddr, !isRead);
                return false;
            }
            if (!isRead && !pteWrite)
            {
                fault = TranslationFault.WriteToReadOnly;
                if (isCpuAccess) _errors.LatchSync(Sun4cSyncErrorBits.ProtectionError, virtualAddr, true);
                return false;
            }

            // Update accessed / modified bits (CS p233). Skipped for TranslateAtContext
            // and TestAddress so debugger inspection is side-effect-free.
            if (isCpuAccess)
            {
                _lastPte = pte;
                uint amBits = (uint)Sun4cPteBits.Ref;
                if (!isRead) amBits |= (uint)Sun4cPteBits.Mod;
                uint cur = _pagemap[pageMapIndex];
                if ((cur & amBits) != amBits)
                {
                    _pagemap[pageMapIndex] = cur | amBits;
                }
            }

            physicalAddr = PhysicalAddress(pte, virtualAddr, out space);
            return true;
        }

        /// <summary>
        /// The physical address a page map entry gives an address, and the page type, which is the bus space.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint PhysicalAddress(uint pte, uint va, out int space)
        {
            int pageType = (int)((pte & PgTypeMask) >> PgTypeShift);
            space = pageType;
            uint pgframe = pte & PgframeMask;
            uint pa = (pgframe << PageSizeLog2) | (va & PageOffsetMask);

            // Type 1 physical addresses are 28 bits like all others; the documents
            // write them with PA31:28 as ones (CS p17), and the machine's OBIO space
            // is laid out the same way, so the translator hands back that form.
            if (pageType == (int)Sun4cMemorySpace.OBIO)
            {
                pa |= ObioFixupBase;

                // The EPROM's address pins are wired to the VIRTUAL address bus (CS
                // p236): "PA[16:0] into the EPROM always come from VA[16:0]", and when
                // PA27:24 select the EPROM, PA23:12 are ignored (CS p21). So the byte
                // read is chosen by the VA, whatever page frame the PTE holds. The
                // physical address handed to the bus is the one the EPROM actually
                // sees, which keeps it inside the EPROM's own 128 / 256 KiB window.
                if ((pa & 0xFF00_0000u) == PromPhysicalBase)
                {
                    pa = PromPhysicalBase | (va & _promOffsetMask);
                }
            }
            return pa;
        }

        /// <summary>
        /// Segment map + page index → page map index. Always in range: <see cref="WriteSegmap"/> masks every entry to PmegCount-1.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint PageMapIndex(byte context, uint va)
        {
            uint segindex = (va >> SegmentSizeLog2) & SegmentIndexMask;
            byte pmeg = _segmapFlat[(context * SegmentsPerContext) + (int)segindex];
            uint pageIndex = (va >> PageSizeLog2) & PageIndexMask;
            return ((uint)pmeg * PagesPerPmeg) + pageIndex;
        }

        /// <summary>
        /// Thrown out of line so the hot path stays small.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowNotDeviceSpace(int asi)
        {
            throw new InvalidOperationException(
                $"Sun4cMMU was asked to translate ASI 0x{asi:X2}. Only device-space ASIs 0x08-0x0B are mapped; control space (ASI 0x02-0x07, 0x0C-0x0F) belongs to the machine's control-space decoder.");
        }
    }
}
