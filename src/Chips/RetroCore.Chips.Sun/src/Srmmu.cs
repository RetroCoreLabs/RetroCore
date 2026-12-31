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
using RetroCore.Abstractions.Memory;

namespace RetroCore.Chips.Sun
{
    /*
        SPARC v8 Reference MMU (SRMMU) — Sun-4m + every other v8 implementation.

        Replaces the sun4c hardware segmap/pagemap with an in-memory 3-level
        page-table walk:

            Context base register  +  context number * 4
                                                |
                                                v
                              Context table entry (CTE) — 32-bit PDE
                                                |
                                                | bits 1:0 = entry type
                                                |   00 = Invalid (fault)
                                                |   01 = PDE → descend
                                                |   10 = PTE  → leaf at this level
                                                |   11 = Reserved (fault)
                                                v
                                       L1 PDE → L2 PDE → L3 PTE

        A PTE leaf can appear at any level 0..3 (V8 Appendix H.3.3: "If a PTE
        is found in the Context Table or a Level-1 or Level-2 Page Table, the
        address translation process stops and that PTE is used"). The size it
        maps depends on the level: L3 = 4 KB, L2 = 256 KB, L1 = 16 MB,
        L0 (context table) = 4 GB. The PA is the PTE's page-frame field
        (bits 31:8) shifted left 4 then combined with the original VA's
        low-order bits (how many depends on the level).

        References:
          The SPARC Architecture Manual, Version 8, Appendix H
            ("SPARC Reference MMU Architecture"), pp. 241-259:
            H.3.2 PTD, H.3.3 PTE + ACC table, Table H-4 probe return values,
            H.4 control register (Figure H-10), H.5 fault status register
            (Figure H-13 and the FT-by-AT-and-ACC table), H.6 fault address.
          SunOS 4.1.x sys/sun4m/srmmu.h

        ── Page Table Entry (Figure H-8) ──
            bits 31:8   PPN   physical page number (PA bits 35:12)
            bit  7      C     cacheable
            bit  6      M     modified
            bit  5      R     referenced
            bits 4:2    ACC   access permissions
            bits 1:0    ET    0 invalid, 1 PTD, 2 PTE, 3 reserved

        ── ACC (H.3.3) ──   user (ASI 8 / 0xA)   supervisor (ASI 9 / 0xB)
            0                  read only            read only
            1                  read/write           read/write
            2                  read/execute         read/execute
            3                  read/write/execute   read/write/execute
            4                  execute only         execute only
            5                  read only            read/write
            6                  no access            read/execute
            7                  no access            read/write/execute

        ── Control register (Figure H-10) ──
            bits 31:28  IMPL                 (read-only chip identity)
            bits 27:24  VER                  (read-only mask number)
            bits 23:8   SC                   (implementation-defined)
            bit  7      PSO                  (partial store ordering)
            bit  1      NF                   (no-fault)
            bit  0      E                    (MMU enable — when 0, VA = PA)

        ── Fault Status Register (Figure H-13) ──
            bits 17:10  EBE   external bus error (implementation-defined)
            bits 9:8    L     table level of the entry that caused the fault
            bits 7:5    AT    access type (load/store x user/supervisor x data/instruction)
            bits 4:2    FT    0 none, 1 invalid address, 2 protection,
                              3 privilege, 4 translation, 5 access bus, 6 internal
            bit  1      FAV   fault address valid
            bit  0      OW    overwritten
          Reading the FSR clears it. Writes to the FSR and FAR are ignored.

        ── ASI map (Appendix I; handled via the machine's ASI dispatcher) ──
            ASI 0x03   MMU flush (write) / probe (read) — see Probe
            ASI 0x04   MMU registers          (R/W, index = VA bits 11:8)
            ASI 0x08   User instruction       (translated)
            ASI 0x09   Supervisor instruction (translated)
            ASI 0x0A   User data              (translated)
            ASI 0x0B   Supervisor data        (translated)
            ASI 0x20-0x2F  MMU physical pass-through

        ── Not modelled (each one is a known gap, not an approximation) ──
          - Translation-table access faults (a bus error while the walk reads
            a table entry): PhysicalReadUInt32 has no way to report one, so
            FT=4 from a bus error and the EBE field are never produced.
          - NF = 1: the FSR and FAR are updated, but the fault still traps,
            because IAddressTranslator has no "fault, but do not trap"
            result. The spec says no fault reaches the processor for an ASI
            other than 9. The SuperSPARC boards do it by
            the rule: SuperSparcCachePath asks SuperSparcMmu.FaultTraps.
          - IMPL and VER are not read-only, and Reset clears every register;
            the spec says reset clears only E and PSO.
    */

    /// <summary>
    /// SPARC v8 Reference MMU (SRMMU). 3-level page-table walk for Sun-4m,
    /// implements <see cref="IAddressTranslator"/> so it slots into
    /// <c>SPARCCpu.CpuState.Translator</c> exactly like
    /// <see cref="Sun4cMMU"/> does for sun4c.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The walk reads page-table entries from physical memory via the
    /// <see cref="PhysicalReadUInt32"/> callback the host machine wires up
    /// at construction. That keeps the chip free of any direct bus
    /// reference and matches the way <see cref="Sun4cMMU"/> stays
    /// bus-agnostic (sun4c stores its segmap/pagemap on-chip; SRMMU lives
    /// in main RAM, so it needs a reader).
    /// </para>
    /// <para>
    /// No software TLB yet — every translation walks the table. A
    /// direct-mapped 256-entry TLB is the obvious optimisation (see
    /// retrocore-cpu-mmu §"Software TLB"); deferred until a real boot
    /// shows the per-translation cost matters.
    /// </para>
    /// </remarks>
    public sealed partial class Srmmu : IAddressTranslator, IProgramNumberSource
    {
        // ── Page-walk constants (V8 Appendix H.3) ───────────────────────
        private const uint EntryTypeMask = 0x3u;
        private const int EntryInvalid = 0;
        private const int EntryPde = 1;
        private const int EntryPte = 2;
        private const int EntryReserved = 3;

        private const int PteAccessShift = 2;         // ACC = bits 4:2
        private const uint PteAccessedBit = 0x20u;    // bit 5 (R)
        private const uint PteModifiedBit = 0x40u;    // bit 6 (M)
        private const uint PteCacheableBit = 0x80u;   // bit 7 (C), Figure H-8
        private const uint PteAddrMask = 0xFFFF_FF00u; // bits 31:8 = physical frame >> 4

        // ASI constants (matches the machine-level dispatcher's keys).
        private const int AsiUserInstruction = 0x08;
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiUserData = 0x0A;
        private const int AsiSupervisorData = 0x0B;

        // ── Control register (Figure H-10) ──────────────────────────────
        private const uint ControlEnableBit = 0x1u;   // bit 0 (E)
        private const uint ControlNoFaultBit = 0x2u;  // bit 1 (NF)

        // ── Fault Status Register fields (Figure H-13) ──────────────────
        private const int FsrLevelShift = 8;          // L  = bits 9:8
        private const int FsrAccessTypeShift = 5;     // AT = bits 7:5
        private const int FsrFaultTypeShift = 2;      // FT = bits 4:2
        private const uint FsrFaultAddressValid = 0x2u; // FAV = bit 1
        private const uint FsrOverwrite = 0x1u;       // OW = bit 0

        // SB, bit 15, of the SuperSPARC only, which sets it (RecordStoreBufferError): no other error
        // takes it away, only a read of the register or a store to its read/write address (Sun
        // 800-4510-02, page 101).
        internal const uint FsrStoreBufferError = 1u << 15;

        // FT values (H.5).
        private const int FtNone = 0;
        private const int FtInvalidAddress = 1;
        private const int FtProtection = 2;
        private const int FtPrivilege = 3;
        private const int FtTranslation = 4;
        private const int FtAccessBus = 5;

        // Which class of fault the FSR currently holds (H.5 overwrite rules).
        private const int FaultClassNone = 0;
        private const int FaultClassInstruction = 1;
        private const int FaultClassData = 2;

        /// <summary>
        /// FT for a valid PTE, indexed by <c>AT * 8 + ACC</c>; 0 means the access is allowed.
        /// </summary>
        /// <remarks>
        /// Copied row by row from the FT table in V8 Appendix H.5 (p. 257), the
        /// PTE.V = 1 columns. Rows are AT 0..7, columns ACC 0..7:
        ///  - AT 0 load user data:              ok ok ok ok 2 ok 3 3
        ///  - AT 1 load supervisor data:        ok ok ok ok 2 ok ok ok
        ///  - AT 2 load/execute user instr:     2 2 ok ok ok 2 3 3
        ///  - AT 3 load/execute supv instr:     2 2 ok ok ok 2 ok ok
        ///  - AT 4 store user data:             2 ok 2 ok 2 2 3 3
        ///  - AT 5 store supervisor data:       2 ok 2 ok 2 ok 2 ok
        ///  - AT 6 store user instr:            2 2 2 ok 2 2 3 3
        ///  - AT 7 store supervisor instr:      2 2 2 ok 2 2 2 ok
        /// An invalid PTE (V = 0) gives FT 1 for every AT, handled in the walk.
        /// </remarks>
        private static readonly byte[] s_faultTypeByAccess =
        {
            0, 0, 0, 0, 2, 0, 3, 3,
            0, 0, 0, 0, 2, 0, 0, 0,
            2, 2, 0, 0, 0, 2, 3, 3,
            2, 2, 0, 0, 0, 2, 0, 0,
            2, 0, 2, 0, 2, 2, 3, 3,
            2, 0, 2, 0, 2, 0, 2, 0,
            2, 2, 2, 0, 2, 2, 3, 3,
            2, 2, 2, 0, 2, 2, 2, 0,
        };

        /// <summary>
        /// MMU control register (Figure H-10). Bit 0 = E (enable), bit 1 = NF (no-fault), bit 7 = PSO.
        /// </summary>
        public uint ControlRegister;

        /// <summary>Context table pointer register (mmuregs[1]). Physical address shifted right by 4.</summary>
        public uint ContextTablePointer;

        /// <summary>Context number register (mmuregs[2]). 0..MaxContext-1.</summary>
        public uint ContextNumber;

        /// <summary>
        /// Fault status register (Figure H-13). Cleared by an ASI 0x04 read of index 3.
        /// </summary>
        public uint FaultStatus;

        /// <summary>
        /// Fault address register (H.6): the virtual address of the fault held in <see cref="FaultStatus"/>.
        /// </summary>
        public uint FaultAddress;

        // Class of the fault now held in FaultStatus: FaultClassNone after a
        // read of the FSR, otherwise instruction or data (H.5 overwrite rules).
        private int _faultClass;

        /// <summary>Physical-memory reader callback. Set by the host machine after construction.</summary>
        public Func<uint, uint>? PhysicalReadUInt32;

        /// <summary>
        /// Reads physical memory for a translation that must change nothing: the debugger's.
        /// Without it such a walk uses <see cref="PhysicalReadUInt32"/>.
        /// </summary>
        public Func<uint, uint>? PhysicalPeekUInt32;

        /// <summary>Physical-memory writer callback for accessed/modified bit updates. Set by the host machine.</summary>
        public Action<uint, uint>? PhysicalWriteUInt32;

        // ── Software TLB (direct-mapped, 256 entries) ─────────────────────
        // Without this every fetch + every data access walks the 3-level
        // page table = 3 RAM reads per translation. With it, hit rate on
        // sequential code is >99 % and the cost drops to one struct-array
        // hit. On an 85 MHz SS-5 emulation that's the difference between
        // ~5 MHz throughput (interpreted SPARC with walk-per-fetch) and
        // ~50-80 MHz (TLB-hit fast path), which is what makes the demo
        // reach the OBP banner in ~1 s instead of minutes.
        //
        // 256 entries (8 bits) gives >99 % hit rate for the working sets
        // OpenBIOS exhibits. Direct-mapped (no associativity) because
        // branchless index + 1 comparison is fastest; collisions are
        // tolerable at 4 KB pages with 256 buckets (1 MB working-set window).
        //
        // Each entry keeps the PTE's ACC field, and a hit is checked against
        // it exactly as the walk would check it. Without that, a page first
        // touched by a supervisor read would then be served to a user access
        // or an instruction fetch that the PTE does not allow.
        private const int TlbBits = 8;
        private const int TlbSize = 1 << TlbBits;    // 256
        private const uint TlbIndexMask = TlbSize - 1;

#pragma warning disable CS0649  // TLB scaffold parked — fields used when fast path is re-enabled.
        private struct TlbEntry
        {
            public uint Vpn;        // virtual page number (VA >> 12)
            public uint PaPage;     // 4 KB-aligned physical address of the page
            public int Space;       // PA bits 35:32 (Srmmu's space output)
            public int Kind;        // bit 0 = valid
            public int Acc;         // PTE ACC field (bits 4:2), checked on every hit
            public bool Cacheable;  // PTE C bit (bit 7), for a machine whose caches use it
            public bool Modified;   // PTE M bit (bit 6) is set in memory: a store needs no walk
        }
#pragma warning restore CS0649

        private readonly TlbEntry[] _tlb = new TlbEntry[TlbSize];

        // The TLB of a processor that shows it to software, or null. The array above is then only a
        // faster way to it: it is emptied whenever software changes that TLB (SuperSparcMmu), and it
        // forgets each page that TLB gives up (SuperSparcTlb.ReadTranslations).
        internal SuperSparcTlb? DescriptorCache;

        /// <summary>Diagnostic counters. Reset on <see cref="Reset"/>. Reads are cheap field accesses, not properties.</summary>
        public long TlbHits => _tlbHits + FetchWindow.Fetches + (RememberedLines?.DataWindow.Loads ?? 0);

        // Without the fetches and loads the CPU took from its windows, which count them.
        internal long _tlbHits;

        /// <summary>Number of full page-table walks performed (TLB miss path).</summary>
        public long TlbMisses => _tlbMisses + (RememberedLines?.DataWindow.Stores ?? 0);

        // Without the stores the CPU did through its window. A store always takes the walk path.
        internal long _tlbMisses;

        /// <summary>Number of TLB flushes issued by the OS via ASI 0x05 / Flush().</summary>
        public long TlbFlushes;
        /// <summary>
        /// Number of control register writes that set NF (bit 1).
        /// </summary>
        /// <remarks>
        /// Counted to find out whether the PROM or SunOS ever runs with NF set. The CPU
        /// side still traps every fault, NF or not (see the Sun-4m TODO, item 1).
        /// </remarks>
        public long NoFaultWrites;
        /// <summary>
        /// Number of live faults recorded while NF was set, on any ASI.
        /// </summary>
        public long FaultsWhileNoFault;

        // ── PT-region snoop ──────────────────────────────────────────────
        // Set of page-aligned PAs the walker has used as page-table-entry
        // sources. Populated lazily by Walk() each time it reads a PDE/PTE
        // from physical RAM. When the OS writes to any of these pages, our
        // cached TLB translations may be stale — flush the whole TLB.
        //
        // Why a HashSet not a bitmap: PT pages are typically a tiny
        // fraction of total RAM (a few KB out of 32 MB for SS-5). The OS
        // grows the table on demand; we add as we discover. Lookup is
        // O(1) average, suitable for the bus's per-write-event call rate.
        //
        // Why not per-TLB-entry snooping: cheaper to flush all and let the
        // next access repopulate than to walk the TLB looking for entries
        // whose PtePa matches the write. The OS writes PT entries rarely
        // (every map / unmap / protection-change), so the cost of a flush
        // is amortised.
        private readonly System.Collections.Generic.HashSet<uint> _ptPages
            = new System.Collections.Generic.HashSet<uint>();

        /// <summary>Number of TLB flushes triggered by PT-region snoop (a memory write hit a page our walker had read PT entries from).</summary>
        public long TlbSnoopFlushes;

        /// <summary>
        /// Bus-write snoop. The host machine subscribes this to
        /// <c>SystemBus.MemoryAccessed</c> so any write that lands in a
        /// page our walker has fetched PT entries from invalidates the
        /// TLB. Without this, the OS modifies a PTE in RAM and our
        /// software TLB serves stale translations because real SPARC
        /// hardware would have snooped the write internally.
        /// </summary>
        // Re-entrancy guard. The walker writes A/M bits via the bus, which
        // fires MemoryAccessed. Without this flag we'd snoop our own write
        // (the PTE page IS in _ptPages by definition), flush the TLB on
        // every walk, and regress throughput below no-TLB rates. The flag
        // is set around the A/M-bit-update write and checked here.
        internal int _suppressSnoop;

        /// <summary>Bus-write snoop handler: invalidates any TLB entry whose PA matches the written page so subsequent translations re-walk through the just-updated PTE.</summary>
        public void OnBusWrite(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
        {
            if (!isWrite) return;
            if (!TlbEnabled) return;
            if (_suppressSnoop != 0) return;        // walker's own A/M update — ignore
            // Strip page offset; only the 4 KB-aligned PA matters.
            uint pageBase = address & ~0xFFFu;
            if (_ptPages.Contains(pageBase))
            {
                ForgetTranslations();
                TlbSnoopFlushes++;
            }
        }

#pragma warning disable CS0067
        /// <inheritdoc/>
        public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

        /// <summary>True when the MMU is currently translating accesses (control register bit 0 set).</summary>
        public bool IsEnabled => (ControlRegister & ControlEnableBit) != 0;

        /// <summary>
        /// True when the no-fault bit (NF, control register bit 1, Figure H-10) is set.
        /// </summary>
        public bool NoFault => (ControlRegister & ControlNoFaultBit) != 0;

        /// <summary>Construct a fresh SRMMU. Caller wires <see cref="PhysicalReadUInt32"/> + <see cref="PhysicalWriteUInt32"/> before the first translation.</summary>
        /// <summary>Human-readable name for trace / debugger UIs.</summary>
        public string Name { get; set; } = "SRMMU";

        /// <summary>Construct a fresh SRMMU. Caller wires <see cref="PhysicalReadUInt32"/> + <see cref="PhysicalWriteUInt32"/> before the first translation.</summary>
        public Srmmu()
        {
            Reset();
        }

        /// <summary>Hardware reset — clears every control register and invalidates the TLB.</summary>
        public void Reset()
        {
            ControlRegister = 0;
            ContextTablePointer = 0;
            ContextNumber = 0;
            FaultStatus = 0;
            FaultAddress = 0;
            _faultClass = FaultClassNone;
            ForgetTranslations();
            _ptPages.Clear();
            _tlbHits = 0;
            FetchWindow.Fetches = 0;
            _tlbMisses = 0;
            if (RememberedLines != null)
            {
                RememberedLines.DataWindow.Loads = 0;
                RememberedLines.DataWindow.Stores = 0;
            }
            TlbFlushes = 0;
            TlbSnoopFlushes = 0;
            NoFaultWrites = 0;
            FaultsWhileNoFault = 0;
        }

        /// <inheritdoc/>
        public uint HighestProgramNumber => 0xFFFF;

        /// <inheritdoc/>
        public bool TryGetProgramNumber(out uint number)
        {
            number = ContextNumber;
            return IsEnabled;
        }

        // ── IAddressTranslator ───────────────────────────────────────────

        /// <summary>
        /// When <c>true</c>, the TLB fast path is consulted on every
        /// translation. When <c>false</c>, every translation walks the
        /// page table — slower but reproduces the canonical reference
        /// behaviour for diagnostic purposes. Default: <c>true</c> in
        /// perf tests, <c>false</c> for boot-correctness tests until
        /// the 601 M-instr halt is rooted out (see investigation notes
        /// in the Sun-4m <c>docs</c> folder).
        /// </summary>
        public bool TlbEnabled
        {
            get => _tlbEnabled;
            set
            {
                _tlbEnabled = value;
                TranslationsChanged();
            }
        }

        private bool _tlbEnabled = true;

        /// <summary>
        /// The caches that remember lines by virtual address, on a processor that has them
        /// (<see cref="SuperSparcCachePath"/>), or null. They have to hear of each translation that
        /// changes here.
        /// </summary>
        internal SuperSparcCaches? RememberedLines;

        /// <summary>
        /// Counts the changes to the translations kept for reads and fetches. While it stands still,
        /// a read or fetch that was translated from them gets the same answer again.
        /// </summary>
        internal int TranslationGeneration;

        /// <summary>
        /// The CPU's window on the block it fetches from (<see cref="SuperSparcCachePath"/> opens it).
        /// </summary>
        internal readonly InstructionWindow FetchWindow = new InstructionWindow(manyBlocks: true);

        /// <summary>
        /// Ends everything remembered of the translations for reads and fetches.
        /// </summary>
        internal void TranslationsChanged()
        {
            TranslationGeneration++;
            FetchWindow.Close();
            RememberedLines?.DataWindow.Close();
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            return TranslateCore(virtualAddr, kind, sideChannel, out physicalAddr, out space, out _, out fault);
        }

        /// <summary>
        /// The same translation as <see cref="Translate"/>, also giving the C (cacheable) bit of
        /// the page table entry that mapped the address.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="kind">
        /// Read, write or instruction fetch.
        /// </param>
        /// <param name="sideChannel">
        /// The ASI of the access.
        /// </param>
        /// <param name="physicalAddr">
        /// PA bits 31:0.
        /// </param>
        /// <param name="space">
        /// PA bits 35:32.
        /// </param>
        /// <param name="cacheable">
        /// The PTE's C bit (bit 7, SPARC V8 Figure H-8); <c>false</c> when the MMU is off, where
        /// no PTE takes part and the caller decides cacheability itself.
        /// </param>
        /// <param name="fault">
        /// Why the translation failed, or <see cref="TranslationFault.None"/>.
        /// </param>
        /// <returns>
        /// <c>false</c> when the translation faulted.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TranslateCacheable(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out bool cacheable, out TranslationFault fault)
        {
            return TranslateCore(virtualAddr, kind, sideChannel, out physicalAddr, out space, out cacheable, out fault);
        }

        // Translate and TranslateCacheable: the TLB fast path, then the walk.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TranslateCore(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out bool cacheable, out TranslationFault fault)
        {
            // Software TLB fast path. Direct-mapped 256-entry cache of
            // (VA → PA, space) pairs; one array index, one VPN compare,
            // one OR on hit. Coherency comes from OpenBIOS/SunOS issuing
            // ASI 0x03 (ASI_M_FLUSH_PROBE) writes on every PTE mutation
            // — Sun4mMachine's AsiWrite dispatcher routes those to
            // Flush() so stale entries are invalidated before the OS
            // touches the now-remapped VA.
            //
            // Currently gated behind TlbEnabled because we have an
            // intermittent halt at PC 0x000065E4 around the 601 M-instr
            // mark when the TLB is hot — boot reaches "CPUs: 1 x FMI,
            // MB86904" then crashes. Perf tests at 100 M instr pass
            // cleanly with 99 %+ hit rate (21.6 MHz throughput vs 5.4
            // MHz unguarded); the bug only manifests deeper into the
            // FCode interpreter. Default off in machine ctor so demo
            // boots stay correct; perf tests opt in.
            // Reads and instruction fetches use the TLB. A WRITE uses it only when
            // the entry says that the Modified bit of the PTE is set in physical RAM;
            // the first write to a page falls through to the walker, which sets it.
            // Without this, OpenBIOS's ofmem layer sees stale PTE state (Modified=0
            // on pages we've actually written to) and its allocator / page-management
            // logic diverges from the emulator's view, eventually leading
            // to a trap into BTRAP -> bug -> unhandled exception halt. When software
            // clears the bit in RAM, OnBusWrite empties the TLB, so the next write walks.
            //
            // A hit is only taken when the cached ACC allows this access type.
            // When it does not, the walk runs and records the fault exactly
            // as it would without a TLB.
            if (TlbEnabled && IsEnabled)
            {
                uint vpn = virtualAddr >> 12;
                int idx = (int)(vpn & TlbIndexMask);
                ref TlbEntry e = ref _tlb[idx];
                if ((e.Kind & 1) != 0 && e.Vpn == vpn && (kind != AccessKind.Write || e.Modified)
                    && s_faultTypeByAccess[(AccessType(kind, sideChannel) << 3) | e.Acc] == FtNone)
                {
                    physicalAddr = e.PaPage | (virtualAddr & 0xFFFu);
                    space = e.Space;
                    cacheable = e.Cacheable;
                    fault = TranslationFault.None;
                    _tlbHits++;
                    return true;
                }
            }

            _tlbMisses++;
            bool ok = DescriptorCache != null && IsEnabled
                ? TranslateThroughDescriptorCache(DescriptorCache, virtualAddr, kind, sideChannel,
                    out physicalAddr, out space, out fault, out int acc, out uint pte)
                : Walk(virtualAddr, kind, sideChannel, (int)ContextNumber, live: true,
                    out physicalAddr, out space, out fault, out acc, out pte, out _);
            cacheable = (pte & PteCacheableBit) != 0;

            // Cache successful translations. Only when MMU is enabled —
            // identity translations from MMU-off mode must not poison
            // the cache for the post-MMU-enable view of the same VA.
            if (ok && TlbEnabled && IsEnabled)
            {
                uint vpn = virtualAddr >> 12;
                int idx = (int)(vpn & TlbIndexMask);
                ref TlbEntry e = ref _tlb[idx];
                uint paPage = physicalAddr & ~0xFFFu;
                // The first store to a page comes here with the translation already kept, and on the
                // SuperSPARC every store: only another translation ends what is remembered of it.
                if (e.Vpn != vpn || e.Kind != 1 || e.PaPage != paPage || e.Space != space || e.Acc != acc || e.Cacheable != cacheable)
                {
                    if (RememberedLines == null)
                    {
                        TranslationsChanged();
                    }
                    else
                    {
                        // Every new page a program touches comes here, about 8 times for 1000
                        // instructions in a program of many pages, so only two pages are forgotten:
                        // the one that gets a translation, and the one that loses its place in this
                        // array. The next access to that one has to look in the processor's TLB
                        // again, because it sets the used mark there, and the used marks decide
                        // which entry is given up.
                        RememberedLines.ForgetLinesOfPage(vpn);
                        if (e.Kind == 1 && e.Vpn != vpn)
                        {
                            RememberedLines.ForgetLinesOfPage(e.Vpn);
                        }
                    }
                    e.Vpn = vpn;
                    e.PaPage = paPage;
                    e.Space = space;
                    e.Kind = 1;
                    e.Acc = acc;
                    e.Cacheable = cacheable;
                }
                // The SuperSPARC's stores go to the processor's own TLB, which has the bit and the used marks.
                e.Modified = DescriptorCache == null && (kind == AccessKind.Write || (pte & PteModifiedBit) != 0);
            }
            return ok;
        }

        /// <summary>
        /// The kept translation of a fetch from a cacheable page, when there is one the fetch may use. Nothing changes
        /// and nothing is counted.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="asi">
        /// The ASI of the fetch.
        /// </param>
        /// <param name="physicalAddr">
        /// PA bits 31:0.
        /// </param>
        /// <param name="space">
        /// PA bits 35:32.
        /// </param>
        /// <returns>
        /// <c>false</c> when <see cref="Translate"/> has to do it.
        /// </returns>
        internal bool TryHeldFetchTranslation(uint virtualAddr, int asi, out uint physicalAddr, out int space)
        {
            uint vpn = virtualAddr >> 12;
            ref TlbEntry e = ref _tlb[(int)(vpn & TlbIndexMask)];
            physicalAddr = e.PaPage | (virtualAddr & 0xFFFu);
            space = e.Space;
            return TlbEnabled && IsEnabled && (e.Kind & 1) != 0 && e.Vpn == vpn && e.Cacheable
                && s_faultTypeByAccess[(AccessType(AccessKind.InstructionFetch, asi) << 3) | e.Acc] == FtNone;
        }

        /// <summary>
        /// Forgets every translation kept for reads and fetches, and every line remembered by them.
        /// </summary>
        internal void ForgetTranslations()
        {
            Array.Clear(_tlb, 0, _tlb.Length);
            TranslationsChanged();
        }

        /// <summary>
        /// Forgets the translation kept for one page, and the lines remembered by it.
        /// </summary>
        /// <param name="page">
        /// The virtual page number.
        /// </param>
        internal void ForgetTranslationOfPage(uint page)
        {
            ref TlbEntry e = ref _tlb[(int)(page & TlbIndexMask)];
            if (e.Kind == 1 && e.Vpn == page)
            {
                e.Kind = 0;
            }
            // A line can be remembered only while its page is in the array, or for a store, which looks the
            // TLB up each time.
            RememberedLines?.ForgetLinesOfPage(page);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Applies the same access checks as <see cref="Translate"/>, but leaves the
        /// fault registers, the R and M bits and the TLB untouched.
        /// </remarks>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            int ctx = contextOverride < 0 ? (int)ContextNumber : contextOverride;
            return Walk(virtualAddr, kind, sideChannel, ctx, live: false,
                out physicalAddr, out space, out fault, out _, out _, out _);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Applies the same access checks as <see cref="Translate"/>, but leaves the
        /// fault registers, the R and M bits and the TLB untouched.
        /// </remarks>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            return Walk(virtualAddr, kind, sideChannel, (int)ContextNumber, live: false,
                out physicalAddr, out space, out fault, out _, out _, out _);
        }

        /// <summary>
        /// MMU probe: the value an ASI 0x03 load returns (V8 Appendix H.3, Table H-4).
        /// </summary>
        /// <param name="probeAddress">
        /// The load address: VFPA in bits 31:12, probe type in bits 11:8.
        /// </param>
        /// <returns>
        /// The page-table entry Table H-4 selects, or 0.
        /// </returns>
        /// <remarks>
        /// <para>
        /// The walk uses the current context register. Probe types:
        ///  - 0 page: the entry at level 3.
        ///  - 1 segment: the entry at level 2.
        ///  - 2 region: the entry at level 1.
        ///  - 3 context: the entry at level 0 (the context table).
        ///  - 4 entire: the first PTE on the way down, wherever it is.
        ///  - 5 to 0xF: reserved; the spec says the value is undefined. 0 is returned.
        /// </para>
        /// <para>
        /// For types 0 to 3, a PTD at a level above the probed one is followed and
        /// anything else there returns 0. At the probed level a PTE or an invalid
        /// entry is returned as it is, a reserved entry returns 0, and a PTD is
        /// returned except at level 3, where it returns 0. For type 4, a PTE is
        /// returned, a PTD is followed (0 at level 3) and anything else returns 0.
        /// </para>
        /// <para>
        /// A probe never traps and never touches the fault registers, the R bit or
        /// the TLB. The spec allows a type 4 probe to set R; this model does not.
        /// A memory error during the probe walk would return 0 and set the fault
        /// registers; that is not modelled, see the class header.
        /// </para>
        /// </remarks>
        public uint Probe(uint probeAddress)
        {
            if (PhysicalReadUInt32 == null)
            {
                return 0;
            }

            uint type = (probeAddress >> 8) & 0xFu;
            if (type > 4)
            {
                return 0;
            }

            // Level the probe stops at: page 3, segment 2, region 1, context 0.
            // Type 4 (entire) runs down to level 3.
            int targetLevel = type == 4 ? 3 : 3 - (int)type;
            uint va = probeAddress & 0xFFFF_F000u;
            uint entryPa = (ContextTablePointer << 4) + (ContextNumber << 2);

            for (int level = 0; level <= 3; level++)
            {
                uint entry = PhysicalReadUInt32(entryPa);
                int et = (int)(entry & EntryTypeMask);

                if (type == 4)
                {
                    if (et == EntryPte)
                    {
                        return entry;
                    }
                    if (et != EntryPde || level == 3)
                    {
                        return 0;
                    }
                }
                else if (level == targetLevel)
                {
                    if (et == EntryReserved || (et == EntryPde && level == 3))
                    {
                        return 0;
                    }
                    return entry;
                }
                else if (et != EntryPde)
                {
                    return 0;
                }

                entryPa = NextEntryAddress(entry, va, level + 1);
            }
            return 0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// SunOS issues TLB flushes via ASI 0x05 (or 0x18 on some sun4m
        /// variants) when it modifies page tables — without honouring
        /// these, the OS's stale-PTE write goes unobserved by the TLB
        /// and translation diverges from what the OS expects.
        /// </remarks>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            TlbFlushes++;
            if (scope == FlushScope.All)
            {
                ForgetTranslations();
                return;
            }
            // Page-granular flush: just invalidate the single bucket the
            // VA hashes to. Other VAs that collided into that bucket
            // would also get cleared, but the page-walker repopulates on
            // next access — fine.
            uint vpn = virtualAddr >> 12;
            int idx = (int)(vpn & TlbIndexMask);
            _tlb[idx].Kind = 0;
            TranslationsChanged();
        }

        // ── ASI 0x04 control-space dispatch helpers ──────────────────────
        // The host machine routes ASI 0x04 reads / writes through these
        // by-offset accessors. Register index = VA bits 11:8 (V8 Table H-5).

        /// <summary>
        /// Read one of the five MMU registers by ASI 0x04 address (index in VA bits 11:8, Table H-5).
        /// </summary>
        /// <param name="virtualAddr">
        /// The ASI 0x04 load address.
        /// </param>
        /// <returns>
        /// The register value; 0 for a reserved or unassigned index.
        /// </returns>
        /// <remarks>
        /// Reading the fault status register (index 3) clears it (H.5: "Reading the
        /// Fault Status Register clears it"). The fault address register is not cleared.
        /// </remarks>
        public uint ReadControlRegister(uint virtualAddr)
        {
            int idx = (int)((virtualAddr >> 8) & 0xF);
            switch (idx)
            {
                case 0: return ControlRegister;
                case 1: return ContextTablePointer;
                case 2: return ContextNumber;
                case 3:
                {
                    uint fsr = FaultStatus;
                    FaultStatus = 0;
                    _faultClass = FaultClassNone;
                    return fsr;
                }
                case 4: return FaultAddress;
                default: return 0;
            }
        }

        /// <summary>
        /// Write one of the five MMU registers by ASI 0x04 address (index in VA bits 11:8, Table H-5).
        /// </summary>
        /// <param name="virtualAddr">
        /// The ASI 0x04 store address.
        /// </param>
        /// <param name="value">
        /// The value stored.
        /// </param>
        /// <remarks>
        /// Writes to the fault status register and the fault address register are
        /// ignored (H.5 and H.6).
        /// </remarks>
        public void WriteControlRegister(uint virtualAddr, uint value)
        {
            int idx = (int)((virtualAddr >> 8) & 0xF);
            switch (idx)
            {
                case 0:
                    // Control register: toggling the enable bit, changing
                    // PSO / NF / etc. all conceptually change the
                    // observable mapping — invalidate every TLB entry to
                    // be safe. (Cheap: 256 entries × 16 bytes = 4 KB
                    // memset, amortised over many subsequent accesses.)
                    if (ControlRegister != value) { ForgetTranslations(); TlbFlushes++; }
                    ControlRegister = value;
                    if ((value & ControlNoFaultBit) != 0)
                    {
                        NoFaultWrites++;
                    }
                    break;
                case 1:
                    // Context-table pointer: changing it means the entire
                    // VA space's root moves to a different RAM location —
                    // every cached translation is now wrong.
                    if (ContextTablePointer != value) { ForgetTranslations(); TlbFlushes++; }
                    ContextTablePointer = value;
                    break;
                case 2:
                    // Context-number: switching to a different process
                    // context is a full TLB flush. SunOS does this on
                    // every context switch.
                    if (ContextNumber != value) { ForgetTranslations(); TlbFlushes++; }
                    ContextNumber = value;
                    break;
                case 3:     // FSR: "Writes to the Fault Status Register are ignored." (H.5)
                case 4:     // FAR: "Writes to the Fault Address Register are ignored." (H.6)
                default:
                    break;
            }
        }

        // ── Internal walker ──────────────────────────────────────────────

        /// <summary>
        /// AT field for an access (Figure H-13): bit 2 = store, bit 1 = instruction space, bit 0 = supervisor.
        /// </summary>
        /// <remarks>
        /// The ASI says user or supervisor and data or instruction space (H.3.3):
        /// 8 user instruction, 9 supervisor instruction, 0xA user data, 0xB supervisor
        /// data. A load from ASI 8 or 9 is AT 2 or 3, the same as an instruction fetch
        /// (H.5: "Loads and stores to user/supervisor instruction space can be caused
        /// by load/store alternate instructions with ASI = 8 or 9").
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int AccessType(AccessKind kind, int asi)
        {
            int at = kind == AccessKind.Write ? 4 : 0;
            if (asi == AsiUserInstruction || asi == AsiSupervisorInstruction) at |= 2;
            if (asi == AsiSupervisorInstruction || asi == AsiSupervisorData) at |= 1;
            return at;
        }

        /// <summary>
        /// Physical address of the entry for <paramref name="va"/> in the table a PTD points at.
        /// </summary>
        /// <remarks>
        /// The PTP (PTD bits 31:2) is PA bits 35:6 of the table (H.3.2), so the table
        /// base is the PTD with its ET bits cleared, shifted left 4. The index comes
        /// from the VA (Figure H-5): level 1 uses bits 31:24 (256 entries), level 2
        /// bits 23:18 and level 3 bits 17:12 (64 entries each), 4 bytes per entry.
        /// Bits 35:32 of the table address are dropped, so page tables must sit in
        /// the low 4 GB of physical memory.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint NextEntryAddress(uint ptd, uint va, int level)
        {
            uint tableBase = (ptd & ~EntryTypeMask) << 4;
            uint index = level switch
            {
                1 => (va >> 24) & 0xFFu,
                2 => (va >> 18) & 0x3Fu,
                _ => (va >> 12) & 0x3Fu,
            };
            return tableBase + (index << 2);
        }

        private uint PeekTableEntry(uint physicalAddress)
            => PhysicalPeekUInt32 != null ? PhysicalPeekUInt32(physicalAddress) : PhysicalReadUInt32!(physicalAddress);

        private bool Walk(
            uint virtualAddr, AccessKind kind, int sideChannel, int context, bool live,
            out uint physicalAddr, out int space, out TranslationFault fault, out int acc, out uint leafPte, out int leafLevel)
        {
            physicalAddr = 0;
            space = 0;
            fault = TranslationFault.None;
            acc = 0;
            leafPte = 0;
            leafLevel = -1;

            // ASI 0x03 (flush/probe) and 0x04 (MMU registers) never reach the
            // walk: the machine's ASI dispatcher handles both. There is no
            // pass-through for them here; V8 Appendix I gives pass-through
            // only to ASI 0x20-0x2F.

            // MMU disabled → identity translation. The boot-mode PROM mirror
            // is the machine's responsibility (per Sun4mMachine's PROM
            // mirror region at 0xFFD00000), not the MMU's.
            if (!IsEnabled)
            {
                physicalAddr = virtualAddr;
                return true;
            }

            if (PhysicalReadUInt32 == null)
            {
                fault = TranslationFault.PageFault;
                return false;
            }

            int accessType = AccessType(kind, sideChannel);

            // SPARC reference MMU table walk: Context table → L1 → L2 → L3.
            // The context table pointer register holds the table's PA >> 4;
            // the entry for a context is at (base << 4) + context * 4.
            uint entryPa = (ContextTablePointer << 4) + ((uint)context << 2);
            uint pte = 0;

            for (int level = 0; level <= 3; level++)
            {
                if (live && TlbEnabled) _ptPages.Add(entryPa & ~0xFFFu);     // PT-region snoop
                uint entry = live ? PhysicalReadUInt32(entryPa) : PeekTableEntry(entryPa);

                switch ((int)(entry & EntryTypeMask))
                {
                    case EntryPte:
                        pte = entry;
                        leafLevel = level;
                        break;

                    case EntryPde:
                        // "A translation error is indicated if ... a PTD is found
                        // in a level-3 page table" (H.5).
                        if (level == 3)
                        {
                            return Fail(FtTranslation, level, accessType, virtualAddr, kind, live, out fault);
                        }
                        if (live && DescriptorCache != null)
                        {
                            KeepTablePointer(DescriptorCache, level, virtualAddr, entry);
                        }
                        entryPa = NextEntryAddress(entry, virtualAddr, level + 1);
                        continue;

                    case EntryInvalid:
                        // PTE.V = 0 → FT 1 for every access type (H.5 table).
                        return Fail(FtInvalidAddress, level, accessType, virtualAddr, kind, live, out fault);

                    default:
                        // ET = 3 (reserved) → translation error (H.5).
                        return Fail(FtTranslation, level, accessType, virtualAddr, kind, live, out fault);
                }
                break;
            }

            // Permission check (H.5 table, PTE.V = 1 columns). L is the level of
            // the PTE that refused the access.
            acc = (int)((pte >> PteAccessShift) & 7u);
            leafPte = pte;
            int ft = s_faultTypeByAccess[(accessType << 3) | acc];
            if (ft != FtNone)
            {
                return Fail(ft, leafLevel, accessType, virtualAddr, kind, live, out fault);
            }

            // Update referenced / modified bits (H.7: a successful translation
            // sets R; a successful write also sets M). Always run — TLB-on and
            // TLB-off must produce identical PTE state in RAM so OpenBIOS
            // sees the same R/M bits in both modes. The re-entrancy guard
            // (_suppressSnoop) prevents the snoop hook from flushing the
            // TLB on this write — the walker just read from this PT page,
            // so writing R/M to it isn't a remap event, just a hardware-
            // side bookkeeping update.
            if (live && PhysicalWriteUInt32 != null)
            {
                uint newPte = pte | PteAccessedBit;
                if (kind == AccessKind.Write) newPte |= PteModifiedBit;
                if (newPte != pte)
                {
                    _suppressSnoop++;
                    try { PhysicalWriteUInt32(entryPa, newPte); }
                    finally { _suppressSnoop--; }
                }
            }

            ComposeAddress(pte, leafLevel, virtualAddr, out physicalAddr, out space);
            return true;
        }

        private static void ComposeAddress(uint pte, int leafLevel, uint virtualAddr, out uint physicalAddr, out int space)
        {
            // Physical address reconstruction. SRMMU PTE bits 31:8 hold a
            // 24-bit page-frame number; shifted left 4 (per spec) it becomes
            // PA bits 35:12. Result is a 36-bit physical address — wider
            // than the 32-bit uint we propagate to ISystemBus.
            //
            // We split it into a (low 32-bit, upper-nibble) pair: low 32
            // bits land in `physicalAddr`, upper nibble lands in `space`.
            // Bits 35:32 of the PA route to a different bus memory region
            // (e.g. 0xD = fw_cfg at PA 0xD_0000_0510).
            //
            // The VA bits below the mapped size pass straight through: a PTE
            // at level 3 maps 4 KB, level 2 256 KB, level 1 16 MB, level 0 4 GB.
            ulong pageFrame36 = ((ulong)(pte & PteAddrMask)) << 4;   // PA[35:0] page-aligned
            uint vaLowMask = leafLevel switch
            {
                3 => 0x0000_0FFFu,                          // 4 KB
                2 => 0x0003_FFFFu,                          // 256 KB
                1 => 0x00FF_FFFFu,                          // 16 MB
                _ => 0xFFFF_FFFFu,                          // 4 GB (context table PTE)
            };
            ulong pa36 = (pageFrame36 & ~(ulong)vaLowMask) | (virtualAddr & vaLowMask);

            physicalAddr = (uint)(pa36 & 0xFFFF_FFFFu);
            space = (int)((pa36 >> 32) & 0xFu);
        }

        // A processor whose TLB can be seen and written by software (SuperSparcTlb): its entries come
        // before the tables. A store to an entry with M = 0 walks the tables, which sets M in memory
        // and in the entry (Sun 800-4510-02, 4.11.3).
        private bool TranslateThroughDescriptorCache(
            SuperSparcTlb cache, uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault, out int acc, out uint pte)
        {
            int entry = cache.Find(virtualAddr, ContextNumber);
            if (entry >= 0)
            {
                pte = cache.CachedPte(entry);
                if (kind != AccessKind.Write || (pte & PteModifiedBit) != 0)
                {
                    int level = (int)(pte & EntryTypeMask);
                    acc = (int)((pte >> PteAccessShift) & 7u);
                    int accessType = AccessType(kind, sideChannel);
                    int ft = s_faultTypeByAccess[(accessType << 3) | acc];
                    if (ft != FtNone)
                    {
                        physicalAddr = 0;
                        space = 0;
                        return Fail(ft, level, accessType, virtualAddr, kind, live: true, out fault);
                    }
                    fault = TranslationFault.None;
                    ComposeAddress(pte, level, virtualAddr, out physicalAddr, out space);
                    return true;
                }
            }

            bool ok = Walk(virtualAddr, kind, sideChannel, (int)ContextNumber, live: true,
                out physicalAddr, out space, out fault, out acc, out pte, out int leafLevel);
            if (ok)
            {
                cache.Fill(virtualAddr, ContextNumber, kind == AccessKind.Write ? pte | PteModifiedBit : pte, leafLevel);
            }
            return ok;
        }

        private static void KeepTablePointer(SuperSparcTlb cache, int level, uint virtualAddr, uint pointer)
        {
            if (level == 0)
            {
                cache.KeepRootPointer(pointer);
            }
            else if (level == 2)
            {
                cache.KeepLevel2Pointer(virtualAddr, pointer);
            }
        }

        /// <summary>
        /// Ends a failed walk: maps FT to <see cref="TranslationFault"/> and, for a live access, records the fault.
        /// </summary>
        /// <remarks>
        /// <see cref="TranslationFault"/> has no translation-error member, so FT 4 is
        /// reported as <see cref="TranslationFault.PageFault"/>, the same as FT 1. The
        /// SPARC CPU raises the same access-exception trap for both; the guest tells
        /// them apart by the FT field of the FSR, which carries the real value.
        /// </remarks>
        private bool Fail(int ft, int level, int accessType, uint va, AccessKind kind, bool live,
            out TranslationFault fault)
        {
            fault = ft switch
            {
                FtProtection => TranslationFault.ProtectionError,
                FtPrivilege => TranslationFault.SupervisorViolation,
                _ => TranslationFault.PageFault,
            };
            if (live)
            {
                RecordFault(ft, level, accessType, va, kind == AccessKind.InstructionFetch);
                if (NoFault)
                {
                    FaultsWhileNoFault++;
                }
            }
            return false;
        }

        /// <summary>
        /// Records an external bus error on a translated read, with the overwrite rules of the SuperSPARC.
        /// </summary>
        /// <param name="va">
        /// The virtual address of the access.
        /// </param>
        /// <param name="kind">
        /// <see cref="AccessKind.Read"/> or <see cref="AccessKind.InstructionFetch"/>.
        /// </param>
        /// <param name="asi">
        /// The ASI of the access.
        /// </param>
        /// <param name="errorBits">
        /// The FSR bits that name the bus answer.
        /// </param>
        /// <remarks>
        /// Sun 800-4510-02: FT 5 is "access bus error" (page 104). Table 4-10 (page 102): OW is set
        /// when the pending error is of the same class, unchanged when it is a translation error,
        /// cleared when a data access error replaces an instruction access error. The order of
        /// Table 4-11 keeps a fetch error from replacing a pending data or translation error. The
        /// address of a fetch is never put in the FAR, and FAV is then clear (pages 104, 105).
        /// </remarks>
        internal void RecordBusError(uint va, AccessKind kind, int asi, uint errorBits)
        {
            bool isFetch = kind == AccessKind.InstructionFetch;
            if (isFetch && _faultClass == FaultClassData)
            {
                return;
            }
            int faultClass = isFetch ? FaultClassInstruction : FaultClassData;
            uint overwrite = 0;
            if (_faultClass == faultClass)
            {
                bool pendingBusError = ((FaultStatus >> FsrFaultTypeShift) & 7) == FtAccessBus;
                overwrite = pendingBusError ? FsrOverwrite : FaultStatus & FsrOverwrite;
            }
            FaultStatus = ((uint)AccessType(kind, asi) << FsrAccessTypeShift)
                        | ((uint)FtAccessBus << FsrFaultTypeShift)
                        | errorBits
                        | (isFetch ? 0u : FsrFaultAddressValid)
                        | overwrite
                        | (FaultStatus & FsrStoreBufferError);
            if (!isFetch)
            {
                FaultAddress = va;
            }
            _faultClass = faultClass;
        }

        /// <summary>
        /// Latches a fault into the FSR and FAR, following the overwrite rules of V8 Appendix H.5.
        /// </summary>
        /// <remarks>
        /// The rules, from H.5:
        ///  - "An instruction access fault may not overwrite a data access fault."
        ///  - A second fault of the same class since the last FSR read sets OW.
        ///  - "If data fault status overwrites previous instruction fault status, the
        ///    overwrite bit (OW) is cleared."
        /// FAV is always set: the full address is latched for both classes.
        /// </remarks>
        // A SuperSPARC control space error: the CS bit and the address; the other fields are not
        // described for it. AT is the supervisor data load or store it was: an alternate space
        // instruction is privileged.
        internal void RecordControlSpaceError(uint va, bool isStore, uint errorBits)
        {
            uint overwrite = _faultClass == FaultClassData ? FsrOverwrite : 0u;
            AccessKind kind = isStore ? AccessKind.Write : AccessKind.Read;
            FaultStatus = ((uint)AccessType(kind, AsiSupervisorData) << FsrAccessTypeShift) | errorBits | FsrFaultAddressValid | overwrite
                        | (FaultStatus & FsrStoreBufferError);
            FaultAddress = va;
            _faultClass = FaultClassData;
        }

        private void RecordFault(int ft, int level, int accessType, uint va, bool isInstruction)
        {
            int faultClass = isInstruction ? FaultClassInstruction : FaultClassData;
            if (faultClass == FaultClassInstruction && _faultClass == FaultClassData)
            {
                return;
            }

            // A pending bus error (only the SuperSPARC records one here) is not of the same class
            // as a translation error: OW is then clear (Sun 800-4510-02, Table 4-10, page 102).
            bool pendingBusError = ((FaultStatus >> FsrFaultTypeShift) & 7) == FtAccessBus;
            uint overwrite = _faultClass == faultClass && !pendingBusError ? FsrOverwrite : 0u;
            FaultStatus = ((uint)level << FsrLevelShift)
                        | ((uint)accessType << FsrAccessTypeShift)
                        | ((uint)ft << FsrFaultTypeShift)
                        | FsrFaultAddressValid
                        | overwrite
                        | (FaultStatus & FsrStoreBufferError);
            FaultAddress = va;
            _faultClass = faultClass;
        }

        /// <summary>
        /// Notes a failed buffered store of the SuperSPARC in the FSR.
        /// </summary>
        /// <param name="errorBits">
        /// The kind of bus error, kept only when no other fault is waiting to be read.
        /// </param>
        /// <remarks>
        /// The FAR and FAV stay: the processor has only the physical address of such a store.
        /// </remarks>
        internal void RecordStoreBufferError(uint errorBits)
        {
            FaultStatus |= FsrStoreBufferError | (FaultStatus == 0 ? errorBits : 0u);
        }

        /// <summary>
        /// Stores a value in the FSR, for the SuperSPARC's read/write address of it.
        /// </summary>
        /// <param name="value">
        /// The value, as the register shows it.
        /// </param>
        internal void SetFaultStatus(uint value)
        {
            FaultStatus = value;
            uint accessType = (value >> FsrAccessTypeShift) & 7;
            bool isInstruction = accessType == 2 || accessType == 3;
            bool holdsFault = (value & ~FsrStoreBufferError) != 0;
            _faultClass = !holdsFault ? FaultClassNone : isInstruction ? FaultClassInstruction : FaultClassData;
        }
    }
}
