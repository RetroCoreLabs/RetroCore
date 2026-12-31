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
        microSPARC-I (TI TMS390S10) memory management unit.

        The authority for every rule in this file is the TI TMS390S10
        microSPARC Reference Guide, Revision 02 of 15 December 1992, printed as
        Part Two of the SPARCclassic Engine OEM Technical Manual (801-3137-10).
        Section, figure and table numbers below are from that guide.

        Not the generic SPARC V8 reference MMU (see Srmmu): the microSPARC has
        its own register map, flush and probe tables, fault status layout and a
        32-entry TLB that software can read and write. The LX and Classic boot
        PROMs depend on that last part: they load TLB entries by ASI 6 before
        they turn the MMU on.

        ── Processor Control Register (Figure 4.10) ──
            31:28 IMPL (4, read only)   27:24 VER (1, read only)
            23 STW   22 AV   21 DV   20 MV   19:18 reserved
            17 PC    16 ID   15 AC   14 BM   13 reserved   12 PE
            11:10 RC  9 IE   8 DE    7:2 reserved   1 NF   0 EN
          Reset sets BM and clears IE, DE and EN (4.0.5.1).

        ── ASI 4 register map (Table 4.9, register = VA[12:8]) ──
            0x00 PCR   0x01 CTPR   0x02 CXR   0x03 SFSR   0x04 SFAR
            0x10 TRCR  0x13 SFSR (no clear on read, writable)
            0x14 SFAR (no clear on read, writable)

        ── TLB (4.0.2, 4.0.3) ──
          32 entries, fully associative. A tag (Figure 4.28):
            31:12 VA tag   11:6 context tag   5 V   4:3 level   2 S   1 IO   0 PTP
          V and the two level bits make the 3-bit level code of Table 4.6:
            000 no match   100 VA[31:24]   110 VA[31:18]   111 VA[31:12]
          The context tag must equal CXR, except for a supervisor access
          (ASI 9 or 0xB) to an entry with S set.
          A PTP entry is keyed by the physical address of the table entry it came
          from: tag bits 30:12 hold PA[26:8] and bits 11:6 hold PA[7:2].
          The data word (Figures 4.4, 4.6, 4.8) holds bits 26:2; ET (bits 1:0) is
          not stored, it is derived from the PTP bit of the tag.
          On a miss the entry to replace is the TLB Replacement Counter (TRC),
          which counts CPU clocks modulo 32 unless TCD is set (4.0.2.1, 4.0.5.6).

        ── ASI 6 (Table 4.23) ──
            8n     entry n data     8n + 4  entry n tag     (n = 0..31)
            0x800  ITBR data        0x804   ITBR tag        anything else reserved

        ── Translation modes (Table 4.22) ──
            ASI 8/9,   BM 1, EN 0   PA[30:28] = 7, PA[27:0] = VA[27:0]
            ASI 8/9,   BM 0, EN 0   PA = VA[30:0]
            ASI 0xA/B, EN 0         PA = VA[30:0]
            EN 1                    translated; PA[30:12] from the PTE PPN

        ── Not modelled (each is a known gap, not an approximation) ──
          - The walk's own memory cycles do not advance the TRC, because the CPU
            charges no cycles for them. Every TLB load in one walk therefore
            uses the same TRC value, so the PTE load replaces the PTPs the same
            walk just loaded. The guide does not give the cycle count of a walk.
          - NF: the SFSR is updated, but the fault still traps; the CPU side has
            no "fault, but do not trap" result yet (Sun-4m TODO).
          - The IOMMU half of the shared TLB (4.0.6, 4.0.9): IOPTEs are never
            loaded, the IOMMU still walks on its own (Sun4mIommu).
          - The ITBR is kept as a copy of the last instruction translation, as
            4.0.10 says, but nothing translates through it: it only matters for
            TLB arbitration timing, which is not modelled.
          - A parity error or bus error during a walk (FT 4, FT 5, PERR, TO, BE).
          - A PTE in the context table: the TLB cannot hold one ("root level PTEs
            are not supported", 4.0.3) and the guide does not say what the
            hardware does. The walk throws instead of guessing.
          - BM and EN both set for an instruction fetch is not listed in Table
            4.22. The fetch is translated, as for EN set and BM clear.
    */

    /// <summary>
    /// The microSPARC-I (TI TMS390S10) MMU: processor control registers, the 32-entry TLB, table walk, flush, probe and boot mode.
    /// </summary>
    /// <remarks>
    /// Implements <see cref="IAddressTranslator"/> so it plugs into the SPARC CPU the same way
    /// <see cref="Srmmu"/> does. The host machine wires <see cref="PhysicalReadUInt32"/>,
    /// <see cref="PhysicalWriteUInt32"/> and <see cref="ClockRead"/> before the first access, and
    /// routes ASI 3, 4 and 6 to <see cref="Probe"/> / <see cref="Flush(uint)"/>,
    /// <see cref="ReadRegister"/> / <see cref="WriteRegister"/> and
    /// <see cref="ReadDiagnostic"/> / <see cref="WriteDiagnostic"/>.
    /// </remarks>
    public sealed partial class MicroSparcMmu : IAddressTranslator
    {
        private readonly TlbEntry[] _tlb = new TlbEntry[TlbEntries];

        // Instruction Translation Buffer Register: a copy of the TLB entry that
        // last translated an instruction fetch (4.0.10).
        private TlbEntry _itbr;

        // Which class of fault the SFSR holds, for the overwrite rules of Table 4.16.
        private int _faultClass;

        // TRC as last written, and the CPU clock at that moment (4.0.5.6).
        private uint _trcBase;
        private long _trcClockBase;

        // Lookup memo in front of the associative search (see FindPte). It is host-side only:
        // it remembers which slot the search returned for a page, a context and the supervisor
        // bit, and is stale as soon as _tlbGeneration moves, which every TLB change does.
        private readonly HitMemoEntry[] _hitMemo = new HitMemoEntry[HitMemoEntries];
        private uint _tlbGeneration = 1;

        // The whole result of a translation the TLB answered, by kind of access and page (see
        // TranslateAndRemember). Host-side only, like the search memo above and stale with it.
        private readonly PageMemoEntry[] _pageMemo = new PageMemoEntry[4 << PageMemoIndexBits];

        // The last access the CPU translated. A bus timeout or error acknowledge is reported by
        // the bus with the physical address only, and the SFSR AT field and the SFAR need the
        // access and its virtual address (Table 10.1: "save iu_dva in SFAR").
        private uint _lastVa;
        private AccessKind _lastKind;
        private int _lastAsi;

        // Set once PE (PCR bit 12) has been written as 1 since power-on.
        private bool _parityCheckingEverEnabled;

        // The memory traffic of the last RequestRecordCount instructions, for the memory fault
        // registers (see RecentRequest). An entry is started by each instruction fetch.
        private const uint FetchBlockMask = 31;               // an instruction cache line
        private readonly RequestRecord[] _requests = new RequestRecord[RequestRecordCount];
        private long _fetchCount;

        // Fetches the CPU took from its window do not come here. They are added to the record, all
        // at once, before the next access or before somebody reads it (TakeWindowFetches).
        private long _windowFetchesTaken;
        private uint _windowVirtualBlock;
        private uint _windowPhysicalBlock;
        private int _windowAsi;
        private int _windowInfo;

        // Set by TranslateCore for the access just translated: its PTE, when one took part, and
        // whether a table walk ran. RecordRequest copies them into the record.
        private uint _translatedPte;
        private bool _translatedPteKnown;
        private bool _walked;

        /// <summary>
        /// Processor Control Register, writable bits only (Figure 4.10); IMPL and VER are added on read.
        /// </summary>
        public uint ProcessorControl;

        /// <summary>
        /// Context Table Pointer Register, bits 22:4 (Figure 4.11).
        /// </summary>
        public uint ContextTablePointer;

        /// <summary>
        /// Context Register, bits 5:0 (Figure 4.12).
        /// </summary>
        public uint ContextNumber;

        /// <summary>
        /// Synchronous Fault Status Register (Figure 4.13).
        /// </summary>
        public uint FaultStatus;

        /// <summary>
        /// Synchronous Fault Address Register (Figure 4.14): the virtual address of the data fault in <see cref="FaultStatus"/>.
        /// </summary>
        public uint FaultAddress;

        /// <summary>
        /// TLB Replacement Counter Disable (TCD, TRCR bit 5).
        /// </summary>
        public bool ReplacementCounterDisabled;

        /// <summary>
        /// Reads one 32-bit word of physical memory for the table walk.
        /// </summary>
        public MicroSparcPhysicalRead? PhysicalReadUInt32;

        /// <summary>
        /// Reads one 32-bit word of physical memory for a lookup that must change nothing: no wait
        /// clocks, no trace on the memory bus. Without it such a lookup uses <see cref="PhysicalReadUInt32"/>.
        /// </summary>
        public MicroSparcPhysicalRead? PhysicalPeekUInt32;

        /// <summary>
        /// Writes one 32-bit word of physical memory, for the R and M bit updates of the walk.
        /// </summary>
        public MicroSparcPhysicalWrite? PhysicalWriteUInt32;

        /// <summary>
        /// Reads the CPU clock count that drives the TLB Replacement Counter.
        /// </summary>
        public MicroSparcClockRead? ClockRead;

        /// <summary>
        /// When set, <see cref="Translate"/> puts each access to main memory in one of the four
        /// memory bus spaces (<see cref="BusSpaceFetch"/> and the three after it) instead of space 0.
        /// </summary>
        /// <remarks>
        /// The machine sets it when it models the caches; the bus spaces tell its memory path whether
        /// the access is a fetch or data, and whether the caches take it (5.0.10, 6.0.8). The
        /// side-effect-free lookups (<see cref="TestAddress"/>, <see cref="TranslateAtContext"/>)
        /// keep space 0, so a debugger read never fills a cache line.
        /// Set it before the first translation: the page memo holds the space it gave.
        /// </remarks>
        public bool SplitMemoryBusSpaces;

        // ── Constants ────────────────────────────────────────────────────

        /// <summary>
        /// Bus space of an instruction fetch from main memory that the instruction cache does not take.
        /// </summary>
        public const int BusSpaceFetch = 1;

        /// <summary>
        /// Bus space of a cacheable instruction fetch from main memory.
        /// </summary>
        public const int BusSpaceFetchCached = 2;

        /// <summary>
        /// Bus space of a load or store to main memory that the data cache does not take.
        /// </summary>
        public const int BusSpaceData = 3;

        /// <summary>
        /// Bus space of a cacheable load or store to main memory.
        /// </summary>
        public const int BusSpaceDataCached = 4;

        /// <summary>
        /// Bus space of a supervisor access whose fault the NF bit suppressed (4.0.5.1): the access
        /// is not signalled to the processor, so it must not reach memory or a device.
        /// </summary>
        public const int BusSpaceNoFaultSink = 5;

        private const int TlbEntries = 32;
        private const int RequestRecordCount = 8;          // power of two: indexed by fetch count AND (count - 1)
        private const uint MemorySpaceEnd = 0x1000_0000u;   // physical address space 0, main memory (7.0.2.1)
        private const uint PteCacheableBit = 1u << 7;       // C (Figure 4.4)
        private const int HitMemoEntries = 64;            // direct-mapped by VA[17:12]
        private const int PageMemoIndexBits = 6;          // direct-mapped by VA[17:12], one set per AccessKind
        private const int PageMemoPages = 1 << PageMemoIndexBits;

        // Figure 4.10.
        private const uint PcrImplVer = 0x4100_0000u;     // IMPL 4, VER 1
        private const uint PcrWritableMask = 0x00F3_DF03u; // every bit but IMPL, VER and the reserved ones
        private const uint PcrMemoryDataView = 1u << 20;  // MV (Figure 4.10)
        private const uint PcrAlternateCacheability = 1u << 15; // AC (Figure 4.10)
        private const uint PcrBootMode = 1u << 14;
        private const uint PcrParityEnable = 1u << 12;    // PE (Figure 4.10)
        private const uint PcrParityControl = 1u << 17;   // PC (Figure 4.10, Table 4.11): 1 = odd parity
        private const uint PcrInstructionCache = 1u << 9;
        private const uint PcrDataCache = 1u << 8;
        private const uint PcrNoFault = 1u << 1;
        private const uint PcrEnable = 1u << 0;

        private const uint CtprMask = 0x007F_FFF0u;        // Figure 4.11, bits 22:4
        private const uint CxrMask = 0x3Fu;                // Figure 4.12, bits 5:0
        private const uint SfsrMask = 0x0001_6FFFu;        // Figure 4.13: CS 16, PERR 14:13, TO 11, BE 10, L, AT, FT, FAV, OW

        // Figure 4.13 field positions.
        private const int SfsrLevelShift = 8;
        private const int SfsrAccessTypeShift = 5;
        private const int SfsrFaultTypeShift = 2;
        private const uint SfsrFaultAddressValid = 1u << 1;
        private const uint SfsrOverwrite = 1u << 0;
        private const uint SfsrControlSpaceError = 1u << 16;
        private const uint SfsrTimeout = 1u << 11;
        private const uint SfsrBusError = 1u << 10;

        // Table 4.14.
        private const int FtNone = 0;
        private const int FtInvalidAddress = 1;
        private const int FtProtection = 2;
        private const int FtPrivilege = 3;
        private const int FtTranslation = 4;
        private const int FtAccessBus = 5;
        private const int FtInternal = 6;

        // Table 4.16 fault classes, in overwrite priority order.
        private const int FaultClassNone = 0;
        private const int FaultClassInstruction = 1;
        private const int FaultClassData = 2;
        private const int FaultClassTranslation = 3;

        // Figure 4.28 tag fields.
        private const uint TagVaMask = 0xFFFF_F000u;
        private const int TagContextShift = 6;
        private const uint TagContextMask = 0x3Fu << TagContextShift;
        private const int TagLevelShift = 3;               // V + level = bits 5:3
        private const uint TagLevelMask = 7u << TagLevelShift;
        private const uint TagSupervisor = 1u << 2;
        private const uint TagIo = 1u << 1;
        private const uint TagPtp = 1u << 0;

        // Table 4.6 level codes (V is the top bit).
        private const uint LevelNone = 0;
        private const uint LevelRegion = 4;                // 100: VA[31:24]
        private const uint LevelSegment = 6;               // 110: VA[31:18]
        private const uint LevelPage = 7;                  // 111: VA[31:12]

        // Figure 4.3 / Figure 4.4 PTE fields.
        private const uint EntryTypeMask = 3u;
        private const uint EtInvalid = 0;
        private const uint EtPtp = 1;
        private const uint EtPte = 2;
        private const int PteAccessShift = 2;
        private const uint PteReferenced = 1u << 5;
        private const uint PteModified = 1u << 6;
        private const uint PtePpnMask = 0x07FF_FF00u;      // bits 26:8 = PA[30:12]
        private const uint TlbDataMask = 0x07FF_FFFCu;     // bits 26:2 are stored; ET is derived
        private const uint PtpMask = 0x07FF_FFF0u;         // Figure 4.5, bits 26:4 = PA[30:8]
        private const uint PhysicalMask = 0x7FFF_FFFFu;    // 31-bit physical address

        // ASIs (Table 4.22, Table 4.13).
        private const int AsiUserInstruction = 0x08;
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiUserData = 0x0A;
        private const int AsiSupervisorData = 0x0B;
        private const int AsiBypass = 0x20;                 // MMU bypass, Table 4.22 Pass Through

        // Table 4.23.
        private const uint DiagItbrData = 0x800u;
        private const uint DiagItbrTag = 0x804u;

        /// <summary>
        /// FT for a valid PTE, indexed by <c>AT * 8 + ACC</c>; 0 means the access is allowed.
        /// </summary>
        /// <remarks>
        /// Copied row by row from Table 4.15, the PTE[V] = 1 columns. Rows are AT 0..7,
        /// columns ACC 0..7. The microSPARC-II's Table 26 (microSPARC-II User's Manual, pages 85-86)
        /// is the same cell for cell, so <see cref="MicroSparc2Mmu"/> uses this table too.
        /// </remarks>
        internal static readonly byte[] s_faultTypeByAccess =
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

        // ── Delegates ────────────────────────────────────────────────────

        /// <summary>
        /// Reads one 32-bit word of physical memory.
        /// </summary>
        /// <param name="physicalAddress">
        /// The 31-bit physical address.
        /// </param>
        /// <returns>
        /// The word at <paramref name="physicalAddress"/>.
        /// </returns>
        public delegate uint MicroSparcPhysicalRead(uint physicalAddress);

        /// <summary>
        /// Writes one 32-bit word of physical memory.
        /// </summary>
        /// <param name="physicalAddress">
        /// The 31-bit physical address.
        /// </param>
        /// <param name="value">
        /// The word to write.
        /// </param>
        public delegate void MicroSparcPhysicalWrite(uint physicalAddress, uint value);

        /// <summary>
        /// Reads the number of CPU clock cycles since power-on.
        /// </summary>
        /// <returns>
        /// The CPU clock count.
        /// </returns>
        public delegate long MicroSparcClockRead();

        // ── Events ───────────────────────────────────────────────────────

#pragma warning disable CS0067
        /// <inheritdoc/>
        public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

        /// <summary>
        /// Builds the MMU in its power-on state.
        /// </summary>
        public MicroSparcMmu()
        {
            Reset();
        }

        // ── Properties ───────────────────────────────────────────────────

        /// <summary>
        /// Human-readable name for trace and debugger views.
        /// </summary>
        public string Name { get; set; } = "microSPARC MMU";

        /// <summary>
        /// True when EN (PCR bit 0) is set.
        /// </summary>
        public bool IsEnabled => (ProcessorControl & PcrEnable) != 0;

        /// <summary>
        /// True when BM (PCR bit 14) is set.
        /// </summary>
        public bool BootMode => (ProcessorControl & PcrBootMode) != 0;

        /// <summary>
        /// True when NF (PCR bit 1) is set.
        /// </summary>
        public bool NoFault => (ProcessorControl & PcrNoFault) != 0;

        /// <summary>
        /// How many supervisor faults NF suppressed since the last reset.
        /// </summary>
        public long SuppressedFaults { get; private set; }

        /// <summary>
        /// True when IE (PCR bit 9) is set: instruction fetches from cacheable pages use the instruction cache.
        /// </summary>
        public bool InstructionCacheEnabled => (ProcessorControl & PcrInstructionCache) != 0;

        /// <summary>
        /// True when MV (PCR bit 20) is set: 4.0.5.1 says the CPU cannot get to memory then.
        /// </summary>
        public bool MemoryDataView => (ProcessorControl & PcrMemoryDataView) != 0;

        /// <summary>
        /// True once PE (PCR bit 12) has been set since power-on.
        /// </summary>
        /// <remarks>
        /// PE "enables word parity checking for all non video data entering the processor over the
        /// memory bus" (4.0.5.1).
        /// </remarks>
        public bool ParityCheckingEverEnabled => _parityCheckingEverEnabled;

        /// <summary>
        /// PE (PCR bit 12): parity is checked on data read from memory.
        /// </summary>
        public bool ParityCheckEnabled => (ProcessorControl & PcrParityEnable) != 0;

        /// <summary>
        /// PC (PCR bit 17): parity is generated and checked odd; even when clear (Table 4.11).
        /// </summary>
        public bool OddParity => (ProcessorControl & PcrParityControl) != 0;

        /// <summary>
        /// The number of instruction fetches translated since power-on: one per instruction started.
        /// </summary>
        public long FetchCount
        {
            get
            {
                TakeWindowFetches();
                return _fetchCount;
            }
        }

        /// <summary>
        /// The CPU's window on the block it fetches from.
        /// </summary>
        public InstructionWindow FetchWindow { get; } = new InstructionWindow();

        /// <summary>
        /// Lets the CPU take the next instructions of a block itself, after a fetch from it that the
        /// instruction cache answered.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address of the fetch, the last access translated.
        /// </param>
        /// <param name="asi">
        /// Its ASI, 0x08 or 0x09.
        /// </param>
        /// <param name="words">
        /// The instruction cache's data array.
        /// </param>
        /// <param name="first">
        /// The index of the block's first word.
        /// </param>
        public void OpenFetchWindow(uint virtualAddr, int asi, uint[] words, int first)
        {
            ref RequestRecord e = ref _requests[(int)(_fetchCount & (RequestRecordCount - 1))];
            if ((e.FetchInfo & (RequestRecord.InfoWalked | RequestRecord.InfoPteKnown)) != RequestRecord.InfoPteKnown)
            {
                // The table walk is part of the record, and the next fetch will not walk.
                return;
            }
            _windowVirtualBlock = virtualAddr & ~FetchBlockMask;
            _windowPhysicalBlock = e.FetchAddress & ~FetchBlockMask;
            _windowAsi = asi;
            _windowInfo = e.FetchInfo;
            FetchWindow.Open(virtualAddr, (uint)asi & 1u, words, first);
        }

        /// <summary>
        /// Current value of the TLB Replacement Counter (TRC, TRCR bits 4:0).
        /// </summary>
        public uint ReplacementCounter
        {
            get
            {
                if (ReplacementCounterDisabled || ClockRead == null)
                {
                    return _trcBase;
                }
                return (uint)((_trcBase + (ClockRead() - _trcClockBase)) & (TlbEntries - 1));
            }
        }

        // ── Public methods ───────────────────────────────────────────────

        /// <summary>
        /// Power-on reset: every register cleared, BM set, the TLB and ITBR invalid.
        /// </summary>
        /// <remarks>
        /// 4.0.5.1 lists what a reset does to the PCR: BM set; IE, DE and EN cleared. The
        /// guide does not say what the other PCR bits hold after power-on; this model
        /// clears them. The TRC starts at zero (4.0.2.1).
        /// </remarks>
        public void Reset()
        {
            FetchWindow.Close();
            _windowFetchesTaken = FetchWindow.Fetches;
            ProcessorControl = PcrBootMode;
            SuppressedFaults = 0;
            _parityCheckingEverEnabled = false;
            Array.Clear(_requests, 0, _requests.Length);
            _fetchCount = 0;
            ContextTablePointer = 0;
            ContextNumber = 0;
            FaultStatus = 0;
            FaultAddress = 0;
            _faultClass = FaultClassNone;
            ReplacementCounterDisabled = false;
            _trcBase = 0;
            _trcClockBase = ClockRead?.Invoke() ?? 0;
            Array.Clear(_tlb, 0, _tlb.Length);
            _itbr = default;
            TlbChanged();
        }

        /// <summary>
        /// A reset that is not power-on (SBus reset or watchdog reset): BM set, IE, DE and EN cleared (4.0.5.1).
        /// </summary>
        public void ResetPreservingState()
        {
            TakeWindowFetches();
            FetchWindow.Close();
            ProcessorControl = (ProcessorControl | PcrBootMode) & ~(PcrInstructionCache | PcrDataCache | PcrEnable);
        }

        /// <summary>
        /// Records an SBus timeout or error acknowledge on the CPU read the MMU translated last (Table 10.1).
        /// </summary>
        /// <param name="timeout">
        /// <c>true</c> for a timeout (SFSR TO), <c>false</c> for an error acknowledge (SFSR BE).
        /// </param>
        /// <remarks>
        /// Table 10.1 rows "SBus Controller Time Out" and "SBus Error Acknowledge", initiator
        /// "CPU SBus Read Access": set TO or BE, FT 5 and FAV in the SFSR, save the virtual
        /// address in the SFAR, and take the data access error trap; the caller raises the trap.
        /// The fault class is data or instruction by the access (Table 4.16). Writes are reported
        /// in the AFSR instead, which is not modelled here.
        /// </remarks>
        public void RecordBusError(bool timeout)
        {
            TakeWindowFetches();
            int faultClass = _lastKind == AccessKind.InstructionFetch ? FaultClassInstruction : FaultClassData;
            RecordFault(FtAccessBus, 0, AccessType(_lastKind, _lastAsi), _lastVa, faultClass);
            if (_faultClass == faultClass)
            {
                FaultStatus |= timeout ? SfsrTimeout : SfsrBusError;
            }
        }

        /// <summary>
        /// Records a control space error: a reserved ASI, a size the ASI does not allow, or a reserved address in a valid ASI (4.0.5.4).
        /// </summary>
        /// <param name="virtualAddr">
        /// The address of the alternate space access, saved in the SFAR.
        /// </param>
        /// <remarks>
        /// Table 10.1 row "Control Space Error": set FT 5, L, FAV and CS in the SFSR, save the
        /// address in the SFAR, and take the data access exception trap; the caller raises the
        /// trap. The AT field "is not valid on Control Space Errors" (4.0.5.4); it is written as 0.
        /// </remarks>
        public void RecordControlSpaceError(uint virtualAddr)
        {
            RecordFault(FtAccessBus, 0, 0, virtualAddr, FaultClassData);
            if (_faultClass == FaultClassData)
            {
                FaultStatus |= SfsrControlSpaceError;
            }
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            TakeWindowFetches();
            _lastVa = virtualAddr;
            _lastKind = kind;
            _lastAsi = sideChannel;
            ref PageMemoEntry memo = ref _pageMemo[(((int)kind & 3) << PageMemoIndexBits) | (int)((virtualAddr >> 12) & (PageMemoPages - 1))];
            if (memo.Key == PageMemoKey(virtualAddr, sideChannel)
                && memo.Generation == _tlbGeneration
                && memo.ProcessorControl == ProcessorControl)
            {
                if (kind == AccessKind.InstructionFetch)
                {
                    _itbr = memo.Entry;
                }
                physicalAddr = memo.PhysicalPage | (virtualAddr & 0xFFFu);
                space = memo.Space;
                fault = TranslationFault.None;
                RecordRequest(kind, physicalAddr, memo.RequestInfo);
                return true;
            }
            return TranslateAndRemember(virtualAddr, kind, sideChannel, ref memo, out physicalAddr, out space, out fault);
        }

        // The key of a page in the page memo: the page, the context and the ASI, which picks the
        // supervisor bit and the access type. The context is six bits (Figure 4.12) and so is the
        // ASI (Table 11.1), so the three do not overlap.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint PageMemoKey(uint virtualAddr, int asi)
            => (virtualAddr & TagVaMask) | (ContextNumber << TagContextShift) | (uint)asi;

        // A translation the page memo does not hold. One that the TLB answered is remembered: until
        // a TLB entry, the PCR, the context or the ASI changes, every address of the page gives the
        // same entry, the same access check and the same bus space. One that took a table walk is
        // not, so that the walk's own effects are never skipped.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TranslateAndRemember(
            uint virtualAddr, AccessKind kind, int sideChannel, ref PageMemoEntry memo,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            _walked = false;
            bool ok = TranslateCore(virtualAddr, kind, sideChannel, (int)ContextNumber, live: true,
                out physicalAddr, out space, out fault);
            int info = RequestInfo(sideChannel, ok);
            RecordRequest(kind, physicalAddr, info);
            if (!ok && NoFault && (sideChannel == AsiSupervisorData || sideChannel == AsiSupervisorInstruction))
            {
                // NF (4.0.5.1): "the supervisor accesses which cause exceptions will not be
                // signaled to the processor (will be captured in the SFSR)". The fault is already
                // in the SFSR and SFAR (Fail). The guide does not say what such a load returns;
                // the access goes to a sink that reads 0 and drops stores (ASSUMPTION, BUGS.md).
                SuppressedFaults++;
                physicalAddr = 0;
                space = BusSpaceNoFaultSink;
                fault = TranslationFault.None;
                return true;
            }
            if (ok && SplitMemoryBusSpaces && physicalAddr < MemorySpaceEnd)
            {
                space = MemoryBusSpace(kind == AccessKind.InstructionFetch);
            }
            if (ok && _translatedPteKnown && !_walked)
            {
                memo.Key = PageMemoKey(virtualAddr, sideChannel);
                memo.Generation = _tlbGeneration;
                memo.ProcessorControl = ProcessorControl;
                memo.PhysicalPage = physicalAddr & ~0xFFFu;
                memo.Space = space;
                memo.RequestInfo = info;
                memo.Entry = kind == AccessKind.InstructionFetch ? _itbr : default;
            }
            return ok;
        }

        /// <summary>
        /// The bus space of an MMU bypass access (ASI 0x20) to a physical address.
        /// </summary>
        /// <param name="physicalAddr">
        /// The physical address.
        /// </param>
        /// <returns>
        /// 0 outside main memory, or when <see cref="SplitMemoryBusSpaces"/> is clear; otherwise
        /// <see cref="BusSpaceDataCached"/> when the data cache takes the access, else <see cref="BusSpaceData"/>.
        /// </returns>
        /// <remarks>
        /// 5.0.10: a bypass access is cached only when AC is set, the data cache is on, and the
        /// processor is out of boot mode. No PTE takes part.
        /// </remarks>
        public int BypassBusSpace(uint physicalAddr)
        {
            if (!SplitMemoryBusSpaces || physicalAddr >= MemorySpaceEnd)
            {
                return 0;
            }
            uint pcr = ProcessorControl;
            bool cached = (pcr & PcrAlternateCacheability) != 0 && (pcr & PcrDataCache) != 0 && (pcr & PcrBootMode) == 0;
            return cached ? BusSpaceDataCached : BusSpaceData;
        }

        /// <summary>
        /// Records a CPU access that the MMU did not translate: an ASI 0x20 load or store (Table 4.22, Pass Through).
        /// </summary>
        /// <param name="physicalAddr">
        /// The physical address of the access.
        /// </param>
        /// <param name="kind">
        /// Read or write.
        /// </param>
        /// <remarks>
        /// No PTE takes part, so the record carries no C bit. ASI 0x20 is a supervisor ASI.
        /// </remarks>
        public void RecordBypassAccess(uint physicalAddr, AccessKind kind)
        {
            AddData(physicalAddr, kind, AsiBypass | RequestRecord.InfoTranslated);
        }

        /// <summary>
        /// The memory traffic of an instruction started a few instructions ago.
        /// </summary>
        /// <param name="instructionsBack">
        /// 0 for the instruction now executing, 1 for the one before it, up to 7.
        /// </param>
        /// <param name="record">
        /// What its fetch and its data accesses did.
        /// </param>
        /// <returns>
        /// False when the record does not reach back that far.
        /// </returns>
        public bool RecentRequest(int instructionsBack, out RequestRecord record)
        {
            TakeWindowFetches();
            if (instructionsBack < 0 || instructionsBack >= RequestRecordCount || instructionsBack >= _fetchCount)
            {
                record = default;
                return false;
            }
            record = _requests[(int)((_fetchCount - instructionsBack) & (RequestRecordCount - 1))];
            return true;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Looks in the TLB and walks the tables like <see cref="Translate"/>, but never loads the
        /// TLB, never sets R or M and never touches the fault registers.
        /// </remarks>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            int ctx = contextOverride < 0 ? (int)ContextNumber : contextOverride;
            return TranslateCore(virtualAddr, kind, sideChannel, ctx, live: false,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The same side-effect-free translation as <see cref="TranslateAtContext"/>, in the current context.
        /// </remarks>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            return TranslateCore(virtualAddr, kind, sideChannel, (int)ContextNumber, live: false,
                out physicalAddr, out space, out fault);
        }

        /// <summary>
        /// Finds the PTE that maps a virtual address in the current context, without side effects.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="asi">
        /// The ASI of the access; it decides the supervisor match of the TLB search.
        /// </param>
        /// <param name="pte">
        /// The PTE: the TLB copy on a hit (bits 26:2, Figure 4.2), otherwise the entry the walk reads.
        /// </param>
        /// <returns>
        /// False when the MMU is off (Table 4.22: no PTE takes part) or the walk finds no PTE.
        /// </returns>
        /// <remarks>
        /// Like <see cref="TestAddress"/>, it never loads the TLB, never sets R or M and never
        /// touches the fault registers. Access permissions are not checked.
        /// </remarks>
        public bool TestPte(uint virtualAddr, int asi, out uint pte) => TestPte(virtualAddr, asi, out pte, out _);

        /// <summary>
        /// Finds the PTE that maps a virtual address, and says whether the TLB holds it.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="asi">
        /// The ASI of the access.
        /// </param>
        /// <param name="pte">
        /// The PTE.
        /// </param>
        /// <param name="inTlb">
        /// True when a TLB entry matched, so a real access would make no table walk.
        /// </param>
        /// <returns>
        /// False when the MMU is off or the walk finds no PTE.
        /// </returns>
        public bool TestPte(uint virtualAddr, int asi, out uint pte, out bool inTlb)
        {
            pte = 0;
            inTlb = false;
            if (!IsEnabled)
            {
                return false;
            }
            int hit = FindPte(virtualAddr, asi, (int)ContextNumber);
            if (hit >= 0)
            {
                pte = _tlb[hit].Data;
                inTlb = true;
                return true;
            }
            return WalkToPte(virtualAddr, (int)ContextNumber, live: false, out pte, out _, out _, out _);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// <see cref="FlushScope.All"/> clears the whole TLB. A page flush clears the entries
        /// Table 4.7 type 0 selects, in the given context. The other scopes are not microSPARC
        /// flush types; they clear the whole TLB, which is what flush types 1 to 4 do.
        /// </remarks>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            if (scope == FlushScope.ByVirtualAddress)
            {
                FlushPage(virtualAddr, (uint)context & CxrMask);
                return;
            }
            FlushEntire();
        }

        /// <summary>
        /// An ASI 3 store: TLB flush (4.0.4.1, Figure 4.9, Table 4.7).
        /// </summary>
        /// <param name="flushAddress">
        /// The store address: VFPA in bits 31:12, flush type in bits 11:8.
        /// </param>
        /// <remarks>
        /// Type 0 clears level-3 PTE entries whose VA[31:12] match and whose context matches
        /// CXR or whose ACC is 6 or 7. Types 1 to 4 clear the entire TLB. Types 5 to 0xF are
        /// reserved and do nothing here; the guide does not say what they do.
        /// </remarks>
        public void Flush(uint flushAddress)
        {
            uint type = (flushAddress >> 8) & 0xFu;
            if (type == 0)
            {
                FlushPage(flushAddress, ContextNumber);
            }
            else if (type <= 4)
            {
                FlushEntire();
            }
        }

        /// <summary>
        /// An ASI 3 load: TLB probe (4.0.4.2, Table 4.8).
        /// </summary>
        /// <param name="probeAddress">
        /// The load address: VFPA in bits 31:12, probe type in bits 11:8.
        /// </param>
        /// <returns>
        /// The PTE Table 4.8 selects, or 0 for an invalid address or a translation error.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Type 4 (entire) looks in the TLB, ignoring access permissions (4.0.3), and on a miss
        /// walks the tables like a normal miss: the PTE is loaded into the TLB and R is set.
        /// Types 0 to 3 walk from the context table to level 3, 2, 1 or 0 and return the PTE found
        /// there, or 0. Type 0 uses one TLB entry, which "is invalidated at the end of the probe
        /// operation": the entry the TRC points at is invalidated. Types 5 to 0xF return an
        /// undefined value per the guide; this model returns 0.
        /// </para>
        /// <para>
        /// A probe of type 0 to 3 does not load the TLB, does not set R and does not touch the
        /// fault registers. Whether type 4 records an invalid address in the SFSR is said only
        /// for the FT code (4.0.5.4); the access type it would record is not given, so it does not.
        /// </para>
        /// </remarks>
        public uint Probe(uint probeAddress)
        {
            // Every probe type can read the page tables in memory; the record marks it as a walk.
            MarkDataWalk();
            uint type = (probeAddress >> 8) & 0xFu;
            uint va = probeAddress & TagVaMask;
            if (type == 4)
            {
                int hit = FindPte(va, AsiSupervisorData, (int)ContextNumber);
                if (hit >= 0)
                {
                    return _tlb[hit].Data | EtPte;
                }
                if (!WalkToPte(va, (int)ContextNumber, live: true, out uint pte, out uint pteAddress, out int level, out _))
                {
                    return 0;
                }
                uint withR = pte | PteReferenced;
                if (withR != pte)
                {
                    PhysicalWriteUInt32?.Invoke(pteAddress, withR);
                }
                LoadPte(ReplacementCounter, va, (int)ContextNumber, withR, level);
                return withR;
            }
            if (type > 3)
            {
                return 0;
            }

            uint result = ProbeLevel(va, 3 - (int)type);
            if (type == 0)
            {
                InvalidateEntry((int)ReplacementCounter);
            }
            return result;
        }

        /// <summary>
        /// An ASI 4 load: one of the MMU registers of Table 4.9.
        /// </summary>
        /// <param name="virtualAddr">
        /// The load address; the register is VA[12:8].
        /// </param>
        /// <returns>
        /// The register value, or 0 for a reserved register.
        /// </returns>
        /// <remarks>
        /// Reading the SFSR (0x03) or the SFAR (0x04) clears it; reading them as 0x13 and 0x14
        /// does not (4.0.5.4, 4.0.5.5).
        /// </remarks>
        public uint ReadRegister(uint virtualAddr)
        {
            switch ((virtualAddr >> 8) & 0x1Fu)
            {
                case 0x00:
                    return PcrImplVer | ProcessorControl;
                case 0x01:
                    return ContextTablePointer;
                case 0x02:
                    return ContextNumber;
                case 0x03:
                {
                    uint sfsr = FaultStatus;
                    FaultStatus = 0;
                    _faultClass = FaultClassNone;
                    return sfsr;
                }
                case 0x04:
                {
                    uint sfar = FaultAddress;
                    FaultAddress = 0;
                    return sfar;
                }
                case 0x10:
                    return (ReplacementCounterDisabled ? 0x20u : 0u) | ReplacementCounter;
                case 0x13:
                    return FaultStatus;
                case 0x14:
                    return FaultAddress;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Reads a register of address space 4 for a debugger: a read that changes nothing.
        /// </summary>
        /// <param name="registerIndex">
        /// The register number, address bits 12 to 8.
        /// </param>
        /// <returns>
        /// The value <see cref="ReadRegister"/> would return.
        /// </returns>
        /// <remarks>
        /// The fault status (0x03) and the fault address (0x04) are taken from 0x13 and 0x14, the same registers read
        /// without clearing them.
        /// </remarks>
        public uint PeekRegister(int registerIndex)
        {
            if (registerIndex == 0x03 || registerIndex == 0x04)
            {
                registerIndex += 0x10;
            }
            return ReadRegister((uint)registerIndex << 8);
        }

        /// <summary>
        /// An ASI 4 store: one of the MMU registers of Table 4.9.
        /// </summary>
        /// <param name="virtualAddr">
        /// The store address; the register is VA[12:8].
        /// </param>
        /// <param name="value">
        /// The value stored.
        /// </param>
        /// <remarks>
        /// Writes to the SFSR and SFAR at 0x03 and 0x04 have no effect; at 0x13 and 0x14 they
        /// update the register (4.0.5.4, 4.0.5.5). Changing the context does not flush the TLB:
        /// every tag carries its context.
        /// </remarks>
        public void WriteRegister(uint virtualAddr, uint value)
        {
            // A record holds the PCR its fetch ran with; the PCR and the context decide over the next.
            TakeWindowFetches();
            FetchWindow.Close();
            switch ((virtualAddr >> 8) & 0x1Fu)
            {
                case 0x00:
                    ProcessorControl = value & PcrWritableMask;
                    if ((ProcessorControl & PcrParityEnable) != 0)
                    {
                        _parityCheckingEverEnabled = true;
                    }
                    break;
                case 0x01:
                    ContextTablePointer = value & CtprMask;
                    break;
                case 0x02:
                    ContextNumber = value & CxrMask;
                    break;
                case 0x10:
                    ReplacementCounterDisabled = (value & 0x20u) != 0;
                    _trcBase = value & (TlbEntries - 1);
                    _trcClockBase = ClockRead?.Invoke() ?? 0;
                    break;
                case 0x13:
                    FaultStatus = value & SfsrMask;
                    break;
                case 0x14:
                    FaultAddress = value;
                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// An ASI 6 load: read a TLB entry or the ITBR (4.0.15.1, Table 4.23).
        /// </summary>
        /// <param name="virtualAddr">
        /// The load address, which selects the entry and the half.
        /// </param>
        /// <param name="value">
        /// The tag or data word; 0 when the address is reserved.
        /// </param>
        /// <returns>
        /// <c>false</c> for a reserved address: the SFSR CS bit is set and the caller raises the access error.
        /// </returns>
        /// <remarks>
        /// A data word reads back with ET derived from the tag: 01 for a PTP, 10 otherwise
        /// (Figures 4.4, 4.6, 4.8). The ITBR data reads with bits 5 and 1 set and the top four
        /// PPN bits clear, and the ITBR tag with bits 2:0 clear (Figure 4.27, Figure 4.28).
        /// The guide also calls a non-word access an internal error; the caller checks the size.
        /// </remarks>
        public bool ReadDiagnostic(uint virtualAddr, out uint value)
        {
            if (virtualAddr < TlbEntries * 8u)
            {
                ref TlbEntry e = ref _tlb[(int)(virtualAddr >> 3)];
                value = (virtualAddr & 4u) != 0 ? e.Tag : e.Data | ((e.Tag & TagPtp) != 0 ? EtPtp : EtPte);
                return true;
            }
            if (virtualAddr == DiagItbrData)
            {
                value = (_itbr.Data & 0x007F_FF9Cu) | PteReferenced | EtPte;
                return true;
            }
            if (virtualAddr == DiagItbrTag)
            {
                value = _itbr.Tag & ~7u;
                return true;
            }
            value = 0;
            RecordControlSpaceError(virtualAddr);
            return false;
        }

        /// <summary>
        /// An ASI 6 store: write a TLB entry or the ITBR (4.0.15.1, Table 4.23).
        /// </summary>
        /// <param name="virtualAddr">
        /// The store address, which selects the entry and the half.
        /// </param>
        /// <param name="value">
        /// The tag or data word.
        /// </param>
        /// <returns>
        /// <c>false</c> for a reserved address: the SFSR CS bit is set and the caller raises the access error.
        /// </returns>
        /// <remarks>
        /// Writing any TLB word invalidates the ITBR (4.0.10.1). A data word keeps bits 26:2;
        /// ET is not stored.
        /// </remarks>
        public bool WriteDiagnostic(uint virtualAddr, uint value)
        {
            if (virtualAddr < TlbEntries * 8u)
            {
                ref TlbEntry e = ref _tlb[(int)(virtualAddr >> 3)];
                if ((virtualAddr & 4u) != 0)
                {
                    e.Tag = value;
                }
                else
                {
                    e.Data = value & TlbDataMask;
                }
                _itbr = default;
                TlbChanged();
                return true;
            }
            if (virtualAddr == DiagItbrData)
            {
                FetchWindow.Close();     // the next fetch loads the ITBR again
                _itbr.Data = value & 0x007F_FF9Cu;
                return true;
            }
            if (virtualAddr == DiagItbrTag)
            {
                FetchWindow.Close();
                _itbr.Tag = value & ~7u;
                return true;
            }
            RecordControlSpaceError(virtualAddr);
            return false;
        }

        // ── Private methods ──────────────────────────────────────────────

        /// <summary>
        /// AT field for an access (Table 4.13): bit 2 store, bit 1 instruction space, bit 0 supervisor.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int AccessType(AccessKind kind, int asi)
        {
            int at = kind == AccessKind.Write ? 4 : 0;
            if (asi == AsiUserInstruction || asi == AsiSupervisorInstruction) at |= 2;
            if (asi == AsiSupervisorInstruction || asi == AsiSupervisorData) at |= 1;
            return at;
        }

        /// <summary>
        /// True when the VA bits Table 4.6 selects for <paramref name="level"/> match the tag.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool VaMatches(uint tag, uint va, uint level)
        {
            uint mask = level switch
            {
                LevelPage => 0xFFFF_F000u,
                LevelSegment => 0xFFFC_0000u,
                LevelRegion => 0xFF00_0000u,
                _ => 0u,
            };
            return mask != 0 && ((tag ^ va) & mask) == 0;
        }

        /// <summary>
        /// The memory bus space of the access <see cref="TranslateCore"/> just translated to main memory.
        /// </summary>
        /// <param name="fetch">
        /// True for an instruction fetch.
        /// </param>
        /// <returns>
        /// One of <see cref="BusSpaceFetch"/>, <see cref="BusSpaceFetchCached"/>, <see cref="BusSpaceData"/>
        /// and <see cref="BusSpaceDataCached"/>.
        /// </returns>
        /// <remarks>
        /// 5.0.10 and 6.0.8: an access is not cached when the cache is off (IE or DE clear), in boot
        /// mode, with the MMU off and AC clear, or to a page whose C bit is clear. With the MMU off
        /// and AC set, the cache enables alone decide. The caller has already checked that the
        /// address is in physical space 0.
        /// </remarks>
        private int MemoryBusSpace(bool fetch)
        {
            uint pcr = ProcessorControl;
            bool cached = (pcr & (fetch ? PcrInstructionCache : PcrDataCache)) != 0 && (pcr & PcrBootMode) == 0;
            if (cached)
            {
                cached = (pcr & PcrEnable) != 0
                    ? _translatedPteKnown && (_translatedPte & PteCacheableBit) != 0
                    : (pcr & PcrAlternateCacheability) != 0;
            }
            return fetch
                ? (cached ? BusSpaceFetchCached : BusSpaceFetch)
                : (cached ? BusSpaceDataCached : BusSpaceData);
        }

        /// <summary>
        /// Translation for every ASI the CPU hands the MMU: the modes of Table 4.22, the TLB, then the walk.
        /// </summary>
        private bool TranslateCore(
            uint va, AccessKind kind, int asi, int context, bool live,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            space = 0;
            fault = TranslationFault.None;
            _translatedPteKnown = false;
            bool instructionSpace = asi == AsiUserInstruction || asi == AsiSupervisorInstruction;

            if (!IsEnabled)
            {
                // Table 4.22: boot-mode instruction fetches go to the boot PROM space.
                physicalAddr = instructionSpace && BootMode
                    ? 0x7000_0000u | (va & 0x0FFF_FFFFu)
                    : va & PhysicalMask;
                return true;
            }

            int at = AccessType(kind, asi);
            int hit = FindPte(va, asi, context);
            if (hit >= 0)
            {
                ref TlbEntry e = ref _tlb[hit];
                int ft = s_faultTypeByAccess[(at << 3) | (int)((e.Data >> PteAccessShift) & 7u)];
                if (ft != FtNone)
                {
                    physicalAddr = 0;
                    return Fail(ft, TableLevel(LevelOf(e.Tag)), at, va, kind, live, out fault);
                }
                // A store to a page whose M bit is clear forces a table walk, which sets M (4.0.9).
                if (kind != AccessKind.Write || (e.Data & PteModified) != 0)
                {
                    physicalAddr = PhysicalAddress(e.Data, LevelOf(e.Tag), va);
                    _translatedPte = e.Data;
                    _translatedPteKnown = true;
                    if (live && kind == AccessKind.InstructionFetch)
                    {
                        _itbr = e;
                    }
                    return true;
                }
                return Miss(va, kind, at, context, live, hit, out physicalAddr, out fault);
            }

            return Miss(va, kind, at, context, live, -1, out physicalAddr, out fault);
        }

        /// <summary>
        /// A TLB miss (or a store to an unmodified page): walk, check, set R and M, load the TLB.
        /// </summary>
        /// <param name="va">
        /// The virtual address.
        /// </param>
        /// <param name="kind">
        /// Read, write or instruction fetch.
        /// </param>
        /// <param name="at">
        /// The AT code of the access (Table 4.13).
        /// </param>
        /// <param name="context">
        /// The context the walk starts from.
        /// </param>
        /// <param name="live">
        /// <c>false</c> for a debugger lookup: no TLB load, no R or M update, no fault recorded.
        /// </param>
        /// <param name="slot">
        /// The entry to reload, or -1 to load the entry the TRC points at.
        /// </param>
        /// <param name="physicalAddr">
        /// The translated address on success.
        /// </param>
        /// <param name="fault">
        /// The fault class on failure.
        /// </param>
        /// <returns>
        /// <c>true</c> when the access is allowed.
        /// </returns>
        private bool Miss(
            uint va, AccessKind kind, int at, int context, bool live, int slot,
            out uint physicalAddr, out TranslationFault fault)
        {
            physicalAddr = 0;
            if (live)
            {
                _walked = true;   // the walk reads memory, and its R/M update writes it (4.0.11.1)
            }
            if (!WalkToPte(va, context, live, out uint pte, out uint pteAddress, out int level, out int walkFt))
            {
                return Fail(walkFt, level, at, va, kind, live, out fault);
            }

            int ft = s_faultTypeByAccess[(at << 3) | (int)((pte >> PteAccessShift) & 7u)];
            if (ft != FtNone)
            {
                return Fail(ft, level, at, va, kind, live, out fault);
            }

            fault = TranslationFault.None;
            uint levelCode = level == 3 ? LevelPage : level == 2 ? LevelSegment : LevelRegion;
            if (live)
            {
                uint updated = pte | PteReferenced;
                if (kind == AccessKind.Write)
                {
                    updated |= PteModified;
                }
                if (updated != pte)
                {
                    PhysicalWriteUInt32?.Invoke(pteAddress, updated);
                }
                int index = slot >= 0 ? slot : (int)ReplacementCounter;
                LoadPte((uint)index, va, context, updated, level);
                if (kind == AccessKind.InstructionFetch)
                {
                    _itbr = _tlb[index];
                }
            }
            physicalAddr = PhysicalAddress(pte, levelCode, va);
            _translatedPte = pte;
            _translatedPteKnown = true;
            return true;
        }

        /// <summary>
        /// Walks from the context table to the PTE for <paramref name="va"/> (4.0.9, Figure 4.26).
        /// </summary>
        /// <param name="va">
        /// The virtual address.
        /// </param>
        /// <param name="context">
        /// The context number that selects the context table entry.
        /// </param>
        /// <param name="live">
        /// <c>false</c> for a lookup with no side effects: a PTP read from memory is not loaded into the TLB.
        /// </param>
        /// <param name="pte">
        /// The PTE found, as read from memory.
        /// </param>
        /// <param name="pteAddress">
        /// The physical address the PTE was read from, for the R and M update.
        /// </param>
        /// <param name="level">
        /// The level of the PTE, or of the entry that stopped the walk.
        /// </param>
        /// <param name="ft">
        /// On failure, the FT code: 1 for an invalid entry, 4 for a PTP at level 3 or an entry with ET 3.
        /// </param>
        /// <returns>
        /// <c>true</c> when a PTE was found; <paramref name="level"/> is then its level, 1 to 3.
        /// </returns>
        /// <remarks>
        /// Each PTP is looked up in the TLB by the physical address of the entry that holds it
        /// before memory is read, and on a live access a PTP read from memory is loaded into the TLB (4.0.2.4).
        /// </remarks>
        private bool WalkToPte(uint va, int context, bool live, out uint pte, out uint pteAddress, out int level, out int ft)
        {
            pte = 0;
            ft = FtNone;
            uint entryAddress = ((ContextTablePointer & CtprMask) << 4) | ((uint)context << 2);
            for (level = 0; level <= 3; level++)
            {
                uint entry = ReadTableEntry(entryAddress, live, out bool fromTlb);
                pteAddress = entryAddress;
                switch (entry & EntryTypeMask)
                {
                    case EtPte:
                        if (level == 0)
                        {
                            throw new NotSupportedException(
                                $"microSPARC MMU: PTE in the context table at PA 0x{entryAddress:X8}. " +
                                "The TLB cannot hold a root-level PTE (TMS390S10 guide 4.0.3) and the guide does not say what the hardware does.");
                        }
                        pte = entry;
                        return true;

                    case EtPtp:
                        if (level == 3)
                        {
                            ft = FtTranslation;
                            return false;
                        }
                        if (!fromTlb && live)
                        {
                            LoadPtp(ReplacementCounter, entryAddress, entry);
                        }
                        entryAddress = NextEntryAddress(entry, va, level + 1);
                        continue;

                    case EtInvalid:
                        ft = FtInvalidAddress;
                        return false;

                    default:
                        ft = FtTranslation;
                        return false;
                }
            }
            pteAddress = entryAddress;
            ft = FtTranslation;
            return false;
        }

        /// <summary>
        /// Table 4.8 probe types 0 to 3: the entry at <paramref name="targetLevel"/> if it is a PTE, else 0.
        /// </summary>
        private uint ProbeLevel(uint va, int targetLevel)
        {
            if (PhysicalReadUInt32 == null)
            {
                return 0;
            }
            uint entryAddress = ((ContextTablePointer & CtprMask) << 4) | (ContextNumber << 2);
            for (int level = 0; level <= targetLevel; level++)
            {
                uint entry = PhysicalReadUInt32(entryAddress);
                uint et = entry & EntryTypeMask;
                if (level == targetLevel)
                {
                    return et == EtPte ? entry : 0u;
                }
                if (et != EtPtp)
                {
                    return 0;
                }
                entryAddress = NextEntryAddress(entry, va, level + 1);
            }
            return 0;
        }

        /// <summary>
        /// Reads a table entry, from a cached PTP in the TLB when one matches its physical address.
        /// </summary>
        private uint ReadTableEntry(uint entryAddress, bool live, out bool fromTlb)
        {
            uint key = PtpTag(entryAddress);
            for (int i = 0; i < TlbEntries; i++)
            {
                ref TlbEntry e = ref _tlb[i];
                if ((e.Tag & (TagPtp | TagIo)) == TagPtp && LevelOf(e.Tag) == LevelPage
                    && (e.Tag & 0x7FFF_FFC0u) == (key & 0x7FFF_FFC0u))
                {
                    fromTlb = true;
                    return e.Data | EtPtp;
                }
            }
            fromTlb = false;
            MicroSparcPhysicalRead? read = live ? PhysicalReadUInt32 : PhysicalPeekUInt32 ?? PhysicalReadUInt32;
            return read == null ? 0u : read(entryAddress);
        }

        /// <summary>
        /// Index of the TLB entry holding a PTE for <paramref name="va"/>, or -1 (4.0.3).
        /// </summary>
        /// <remarks>
        /// When more than one entry matches, "the TLB output is not valid" (4.0.15.1); the lowest
        /// matching index is used.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FindPte(uint va, int asi, int context)
        {
            // The search result depends only on VA[31:12] (every level code compares at least
            // those bits), the context, the supervisor bit and the TLB tags. The memo is keyed by
            // the first three and dated by _tlbGeneration, so a memo hit is the slot the search
            // would return; nothing about the hardware's behaviour changes.
            uint supervisorBit = asi == AsiSupervisorInstruction || asi == AsiSupervisorData ? 1u : 0u;
            uint key = (va & TagVaMask) | ((uint)context << TagContextShift) | supervisorBit;
            ref HitMemoEntry memo = ref _hitMemo[(int)((va >> 12) & (HitMemoEntries - 1))];
            if (memo.Key == key && memo.Generation == _tlbGeneration)
            {
                return memo.Slot;
            }
            int slot = SearchPte(va, supervisorBit != 0, context);
            memo.Key = key;
            memo.Slot = slot;
            memo.Generation = _tlbGeneration;
            return slot;
        }

        /// <summary>
        /// The associative search of 4.0.3 over all 32 entries; lowest matching index wins.
        /// </summary>
        private int SearchPte(uint va, bool supervisor, int context)
        {
            uint ctxTag = (uint)context << TagContextShift;
            for (int i = 0; i < TlbEntries; i++)
            {
                uint tag = _tlb[i].Tag;
                if ((tag & (TagPtp | TagIo)) != 0)
                {
                    continue;
                }
                if (!VaMatches(tag, va, LevelOf(tag)))
                {
                    continue;
                }
                if ((tag & TagContextMask) == ctxTag || (supervisor && (tag & TagSupervisor) != 0))
                {
                    return i;
                }
            }
            return -1;
        }

        private void LoadPte(uint index, uint va, int context, uint pte, int level)
        {
            uint levelCode = level == 3 ? LevelPage : level == 2 ? LevelSegment : LevelRegion;
            uint acc = (pte >> PteAccessShift) & 7u;
            ref TlbEntry e = ref _tlb[(int)index];
            e.Tag = (va & TagVaMask) | ((uint)context << TagContextShift) | (levelCode << TagLevelShift)
                  | (acc >= 6 ? TagSupervisor : 0u);
            e.Data = (pte & TlbDataMask) | PteReferenced;
            _itbr = default;
            TlbChanged();
        }

        private void LoadPtp(uint index, uint entryAddress, uint ptp)
        {
            ref TlbEntry e = ref _tlb[(int)index];
            e.Tag = PtpTag(entryAddress);
            e.Data = ptp & PtpMask;
            _itbr = default;
            TlbChanged();
        }

        /// <summary>
        /// The tag of a PTP entry: PA[26:8] in bits 30:12, PA[7:2] in bits 11:6, level 111, PTP set (Figure 4.28).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint PtpTag(uint entryAddress)
        {
            return ((entryAddress & 0x07FF_FF00u) << 4) | ((entryAddress & 0xFCu) << 4)
                 | (LevelPage << TagLevelShift) | TagPtp;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint LevelOf(uint tag) => (tag & TagLevelMask) >> TagLevelShift;

        /// <summary>
        /// The page table level (Table 4.12) a Table 4.6 level code stands for: 111 is 3, 110 is 2, 100 is 1.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int TableLevel(uint levelCode) => levelCode == LevelPage ? 3 : levelCode == LevelSegment ? 2 : 1;

        /// <summary>
        /// PA[30:12] from the PPN, the VA bits below the mapped size passed through.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint PhysicalAddress(uint pte, uint levelCode, uint va)
        {
            uint low = levelCode switch
            {
                LevelPage => 0x0000_0FFFu,
                LevelSegment => 0x0003_FFFFu,
                _ => 0x00FF_FFFFu,
            };
            return (((pte & PtePpnMask) << 4) & ~low & PhysicalMask) | (va & low);
        }

        /// <summary>
        /// Physical address of the next-level entry: the PTP is PA[30:8] of the table (Figure 4.5), indexed by the VA (Figure 4.26).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint NextEntryAddress(uint ptp, uint va, int level)
        {
            uint tableBase = (ptp & PtpMask) << 4;
            uint index = level switch
            {
                1 => (va >> 24) & 0xFFu,
                2 => (va >> 18) & 0x3Fu,
                _ => (va >> 12) & 0x3Fu,
            };
            return (tableBase + (index << 2)) & PhysicalMask;
        }

        private void FlushPage(uint va, uint context)
        {
            uint ctxTag = context << TagContextShift;
            for (int i = 0; i < TlbEntries; i++)
            {
                uint tag = _tlb[i].Tag;
                if ((tag & (TagPtp | TagIo)) != 0 || LevelOf(tag) != LevelPage)
                {
                    continue;
                }
                bool contextOk = (tag & TagContextMask) == ctxTag || ((_tlb[i].Data >> PteAccessShift) & 7u) >= 6;
                if (contextOk && ((tag ^ va) & TagVaMask) == 0)
                {
                    InvalidateEntry(i);
                }
            }
        }

        private void FlushEntire()
        {
            Array.Clear(_tlb, 0, _tlb.Length);
            _itbr = default;
            TlbChanged();
        }

        private void InvalidateEntry(int index)
        {
            _tlb[index] = default;
            _itbr = default;
            TlbChanged();
        }

        /// <summary>
        /// Marks every lookup memo entry stale. Called by every write to a TLB tag or data word.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void TlbChanged()
        {
            FetchWindow.Close();
            if (++_tlbGeneration == 0)
            {
                // After 2^32 changes an old memo could carry the new generation; start clean.
                Array.Clear(_hitMemo, 0, _hitMemo.Length);
                Array.Clear(_pageMemo, 0, _pageMemo.Length);
                _tlbGeneration = 1;
            }
        }

        /// <summary>
        /// Maps FT to <see cref="TranslationFault"/> and, for a live access, records the fault (Tables 4.16, 4.17).
        /// </summary>
        private bool Fail(int ft, int level, int at, uint va, AccessKind kind, bool live, out TranslationFault fault)
        {
            // Table 10.1: a translation error (FT 4) takes the access ERROR trap; invalid
            // address, protection and privilege errors take the access EXCEPTION trap.
            fault = ft switch
            {
                FtProtection => TranslationFault.ProtectionError,
                FtPrivilege => TranslationFault.SupervisorViolation,
                FtTranslation => TranslationFault.AccessError,
                _ => TranslationFault.PageFault,
            };
            if (live)
            {
                int faultClass = ft == FtTranslation || ft == FtInternal
                    ? FaultClassTranslation
                    : kind == AccessKind.InstructionFetch ? FaultClassInstruction : FaultClassData;
                RecordFault(ft, level, at, va, faultClass);
            }
            return false;
        }

        /// <summary>
        /// Latches a fault into the SFSR (and, for a data fault, the SFAR) by the overwrite rules of Table 4.16.
        /// </summary>
        /// <remarks>
        /// A new fault of a lower class than the pending one does not overwrite it. A fault of
        /// the same class overwrites and sets OW; a higher class overwrites and clears OW. The
        /// SFAR holds data fault addresses only (4.0.5.4 FAV, 4.0.5.5).
        /// </remarks>
        private void RecordFault(int ft, int level, int at, uint va, int faultClass)
        {
            if (faultClass < _faultClass)
            {
                return;
            }
            uint overwrite = faultClass == _faultClass ? SfsrOverwrite : 0u;
            bool data = faultClass != FaultClassInstruction;
            FaultStatus = ((uint)(level & 3) << SfsrLevelShift)
                        | ((uint)at << SfsrAccessTypeShift)
                        | ((uint)ft << SfsrFaultTypeShift)
                        | (data ? SfsrFaultAddressValid : 0u)
                        | overwrite;
            if (data)
            {
                FaultAddress = va;
            }
            _faultClass = faultClass;
        }

        /// <summary>
        /// Adds a translated access to the request record: a fetch starts the next instruction's entry.
        /// </summary>
        /// <remarks>
        /// This runs on every translation, so it stores the raw facts only; <see cref="RequestRecord"/>
        /// turns them into <see cref="RequestFlags"/> when asked.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void RecordRequest(AccessKind kind, uint physicalAddr, int info)
        {
            if (kind == AccessKind.InstructionFetch)
            {
                _fetchCount++;
                ref RequestRecord e = ref _requests[(int)(_fetchCount & (RequestRecordCount - 1))];
                e.FetchAddress = physicalAddr;
                e.FetchInfo = info;
                e.ProcessorControl = ProcessorControl;
                e.DataAccesses = 0;
                e.DataKindsMixed = false;
                return;
            }
            AddData(physicalAddr, kind, info);
        }

        // Adds the fetches the CPU took from its window since the last call.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void TakeWindowFetches()
        {
            if (FetchWindow.Fetches != _windowFetchesTaken)
            {
                RecordWindowFetches();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RecordWindowFetches()
        {
            long fetches = FetchWindow.Fetches - _windowFetchesTaken;
            _windowFetchesTaken = FetchWindow.Fetches;
            // The record only holds the last ones.
            int recorded = (int)Math.Min(fetches, RequestRecordCount);
            _fetchCount += fetches - recorded;
            uint words = FetchWindow.RecentWords;
            for (int i = recorded - 1; i >= 0; i--)
            {
                RecordRequest(AccessKind.InstructionFetch, _windowPhysicalBlock | (((words >> (i * 3)) & 7u) << 2), _windowInfo);
            }
            _lastVa = _windowVirtualBlock | ((words & 7u) << 2);
            _lastKind = AccessKind.InstructionFetch;
            _lastAsi = _windowAsi;
        }

        // What the request record keeps of the access TranslateCore just made.
        private int RequestInfo(int asi, bool translated)
        {
            return asi
                | (translated ? RequestRecord.InfoTranslated : 0)
                | (_translatedPteKnown ? RequestRecord.InfoPteKnown | ((int)((_translatedPte >> 7) & 1u) << RequestRecord.InfoCacheableShift) : 0)
                | (_walked ? RequestRecord.InfoWalked : 0);
        }

        /// <summary>
        /// Adds a data access to the entry of the instruction now executing.
        /// </summary>
        private void AddData(uint physicalAddr, AccessKind kind, int info)
        {
            ref RequestRecord e = ref _requests[(int)(_fetchCount & (RequestRecordCount - 1))];
            if (e.DataAccesses == 0)
            {
                e.DataAddress = physicalAddr;
                e.DataKind = kind;
                e.DataInfo = info;
            }
            else
            {
                if (kind != e.DataKind)
                {
                    e.DataKindsMixed = true;
                }
                e.DataInfo |= info & RequestRecord.InfoWalked;
                if ((info & RequestRecord.InfoTranslated) != 0 && physicalAddr < MemorySpaceEnd)
                {
                    e.DataInfo |= RequestRecord.InfoLaterMemory;
                }
            }
            if (e.DataAccesses < byte.MaxValue)
            {
                e.DataAccesses++;
            }
        }

        private void MarkDataWalk()
        {
            _requests[(int)(_fetchCount & (RequestRecordCount - 1))].DataInfo |= RequestRecord.InfoWalked;
        }

        // ── Nested types ─────────────────────────────────────────────────

        /// <summary>
        /// What one access of a <see cref="RequestRecord"/> did.
        /// </summary>
        [Flags]
        public enum RequestFlags : byte
        {
            /// <summary>No flag.</summary>
            None = 0,
            /// <summary>The access reached main memory (PA below 0x10000000): a memory request.</summary>
            Memory = 1 << 0,
            /// <summary>A PTE took part, so <see cref="Cacheable"/> is its C bit.</summary>
            PteKnown = 1 << 1,
            /// <summary>The C bit of the PTE was set.</summary>
            Cacheable = 1 << 2,
            /// <summary>The access was made with a supervisor ASI.</summary>
            Supervisor = 1 << 3,
            /// <summary>The PCR showed boot mode.</summary>
            BootMode = 1 << 4,
            /// <summary>A table walk (a memory read, and maybe an R/M write) ran for the access.</summary>
            Walked = 1 << 5,
            /// <summary>The cache for the access was on: IE for a fetch, DE for a data access.</summary>
            CacheOn = 1 << 6,
        }

        /// <summary>
        /// The memory traffic of one instruction: its fetch and its data accesses, as the MMU saw them.
        /// </summary>
        /// <remarks>
        /// A doubleword access is translated twice and an atomic load-store once as a read and once
        /// as a write, so <see cref="DataAccesses"/> and <see cref="DataKindsMixed"/> say which.
        /// <see cref="DataAddress"/> is the first access's physical address. The info words hold the
        /// ASI in bits 5:0 and the Info bits; <see cref="FetchFlags"/> and <see cref="DataFlags"/> decode them.
        /// </remarks>
        public struct RequestRecord
        {
            /// <summary>
            /// The physical address of the fetch.
            /// </summary>
            public uint FetchAddress;

            /// <summary>
            /// The physical address of the first data access.
            /// </summary>
            public uint DataAddress;

            /// <summary>
            /// The fetch: ASI and Info bits.
            /// </summary>
            public int FetchInfo;

            /// <summary>
            /// The first data access: ASI and Info bits; Walked and LaterMemory cover the later ones.
            /// </summary>
            public int DataInfo;

            /// <summary>
            /// The PCR when the instruction was fetched.
            /// </summary>
            public uint ProcessorControl;

            /// <summary>
            /// How many data accesses the instruction made, 0 for none.
            /// </summary>
            public byte DataAccesses;

            /// <summary>
            /// Read or write, for the first data access.
            /// </summary>
            public AccessKind DataKind;

            /// <summary>
            /// True when the instruction both read and wrote.
            /// </summary>
            public bool DataKindsMixed;

            internal const int InfoAsiMask = 0x3F;
            internal const int InfoTranslated = 1 << 6;
            internal const int InfoPteKnown = 1 << 7;
            internal const int InfoCacheableShift = 8;
            internal const int InfoWalked = 1 << 9;
            internal const int InfoLaterMemory = 1 << 10;

            /// <summary>
            /// What the fetch did.
            /// </summary>
            public RequestFlags FetchFlags => Decode(FetchInfo, FetchAddress, (ProcessorControl & PcrInstructionCache) != 0);

            /// <summary>
            /// What the data accesses did; Memory is set if any of them reached memory.
            /// </summary>
            public RequestFlags DataFlags => DataAccesses == 0
                ? RequestFlags.None
                : Decode(DataInfo, DataAddress, (ProcessorControl & PcrDataCache) != 0)
                  | ((DataInfo & InfoLaterMemory) != 0 ? RequestFlags.Memory : RequestFlags.None);

            /// <summary>
            /// The ASI of the first data access.
            /// </summary>
            public int DataAsi => DataInfo & InfoAsiMask;

            private RequestFlags Decode(int info, uint physicalAddr, bool cacheOn)
            {
                int asi = info & InfoAsiMask;
                RequestFlags flags = RequestFlags.None;
                if ((info & InfoTranslated) != 0 && physicalAddr < MemorySpaceEnd)
                {
                    flags |= RequestFlags.Memory;
                }
                if ((info & InfoPteKnown) != 0)
                {
                    flags |= RequestFlags.PteKnown;
                    if (((info >> InfoCacheableShift) & 1) != 0)
                    {
                        flags |= RequestFlags.Cacheable;
                    }
                }
                if (asi == AsiSupervisorInstruction || asi == AsiSupervisorData || asi == AsiBypass)
                {
                    flags |= RequestFlags.Supervisor;
                }
                if ((ProcessorControl & PcrBootMode) != 0)
                {
                    flags |= RequestFlags.BootMode;
                }
                if ((info & InfoWalked) != 0)
                {
                    flags |= RequestFlags.Walked;
                }
                if (cacheOn)
                {
                    flags |= RequestFlags.CacheOn;
                }
                return flags;
            }
        }

        /// <summary>
        /// One TLB entry: the tag (Figure 4.28) and the data word, bits 26:2 (Figures 4.4, 4.6, 4.8).
        /// </summary>
        private struct TlbEntry
        {
            public uint Tag;
            public uint Data;
        }

        private struct PageMemoEntry
        {
            public uint Key;
            public uint Generation;
            public uint ProcessorControl;
            public uint PhysicalPage;
            public int Space;
            public int RequestInfo;
            // The TLB entry, for the instruction translation buffer register.
            public TlbEntry Entry;
        }

        /// <summary>
        /// One lookup memo entry: the search key, the slot the search returned (or -1), and the TLB generation it is valid for.
        /// </summary>
        private struct HitMemoEntry
        {
            public uint Key;
            public int Slot;
            public uint Generation;
        }
    }
}
