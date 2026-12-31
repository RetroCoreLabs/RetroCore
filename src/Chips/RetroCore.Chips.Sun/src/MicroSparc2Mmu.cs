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
        microSPARC-II (Fujitsu MB86904, the SPARCstation 4 and 5 processor) memory management unit.

        The authority for every rule in this file is the microSPARC-II User's Manual, Sun
        Microsystems, Rev 1.1 July 1994 (archive.org item "SPARCDocs"). Page numbers are the
        printed page numbers. Most of its tables and register figures exist only as scanned
        images; every one this file depends on was read from the page image.

        A separate class from MicroSparcMmu (the microSPARC-I): the register layouts, the TLB
        size, the tag format, the level codes and the ASI 6 map all differ. What is the same on
        both chips is shared, not copied: the FT table for a valid PTE (Table 26 here, Table
        4.15 there, equal cell for cell) and the AT codes (Table 24 / Table 4.13).

        ── Processor Control Register (Figure 5.10, page 79) ──
            31:28 IMPL (0, read only)   27:24 VER (4, read only)
            23 ST    22 WP   21 BF   20:19 PMC   18 PE   17 PC   16 AP   15 AC   14 BM
            13:10 RC   9 IE   8 DE   7 SA   6:2 reserved   1 NF   0 EN
          Reset sets BM and clears IE, DE and EN (page 78); PMC and AP are cleared (page 79).
          CONFLICT page 79: the text calls bits 22:21, 16 and 7:2 unimplemented, while the figure
          and the field definitions on the same page give them WP, BF, AP and SA. The figure is
          followed: those bits are writable.

        ── ASI 4 register map (Table 19, page 78; register = VA[12:8]) ──
            0x00 PCR   0x01 CTPR   0x02 CXR   0x03 SFSR   0x04 SFAR   0x10 TRCR
            0x13 SFSR (no clear on read, writable)   0x14 SFAR (no clear on read, writable)
          The SFSR at 0x03 and the SFAR at 0x04 clear on read (pages 83 and 87, and Table 54 on
          page 204; Table 19's footnote says the opposite, two sources against one).
          CTPR (Figure 5.11, page 82): bits 23:6 = PA[27:10] of the context table.
          CXR (Figure 5.12, page 82): bits 7:0, 256 contexts.
          SFSR (Figure 5.13, page 83): the microSPARC-I layout, codes and overwrite table
          (Tables 23 to 28, pages 84 to 87).

        ── TRCR (Figure 5.15, page 88) ──
            24:23 SBSP  22:21 MEMSP  20 VP  16:14 PL  13 IL  12:7 WP  6 TC  5:0 TLBRC
          TLBRC counts CPU clocks modulo 64 unless TC is set; its value is the entry a miss
          replaces (pages 65 and 89). WP is a wrap-around point that locks the entries above it
          (pages 65, 89). IL puts IO PTEs in entries 48 to 63; PL keeps entries 0 to 2 for the
          level 0, 1 and 2 PTPs; VP gives level-2 PTPs a virtual tag (page 89).

        ── TLB (pages 66 to 75, 117 to 120) ──
          64 entries. Each holds (ASI 6 view, Table 41 page 120):
            0x000 + 4n  the PTE, PTP or IOPTE word (Figures 5.4, 5.6, 5.8)
                        31:29 Lvl (Table 11)  26:8 PPN  7 C  6 M  5 1 for a PTE, 0 for an IOPTE
                        4:2 ACC; bits 28:27 read 0; ET (1:0) is not stored, it reads 01 for a
                        PTP and 10 otherwise
            0x100 + 4n  lower tag (Figure 5.36, page 118)
                        9 UE  8 UR  7 UW  6 SE  5 SR  4 SW  3 S  2 IO  1 PTP  0 M
            0x300 + 4n  upper tag (Figure 5.35, page 117)
                        31:12 VA tag  11:4 context  3 V  2:0 level
            0x200-0x2FF and 0x400 up are reserved; only word accesses (page 117).
          Level codes (Table 16, page 75): 000 VA[31:12], 001 VA[31:18], 011 VA[31:24], 111 none.
          The data word's own level (Table 11, page 70): 000 root, 100 level 1, 110 level 2,
          111 level 3 or IOPTE.
          Match (page 75): VA by the level code, and the context tag equal to CXR unless the
          access is supervisor (ASI 9 or 0xB) and the entry has S set.
          The six permission bits are "the decoded ACC bits from the matching PTE" and are what
          the protection check uses (page 67); Table 9 (page 69) gives what each ACC allows. The
          fault type then follows from the bits (see FaultTypeFromPermissions).
          A PTP entry is keyed by the physical address of the table entry it came from: upper
          tag bits 31:12 hold PA[27:8] and bits 11:6 PA[7:2] (page 118).

        ── Translation modes (Table 40, page 116) ──
            ASI 8/9,   BM 1, EN any   PA[30:28] = 7, PA[27:0] = VA[27:0]
            ASI 8/9,   BM 0, EN 0     PA = VA[30:0]
            ASI 0xA/B,       EN 0     PA = VA[30:0]
            EN 1 (and not the first row)   translated; PA[30:12] from the PTE PPN
            ASI 0x20 (bypass) is the machine's: PA = VA[30:0].

        ── Flush and probe (ASI 3; Figure 5.9, Tables 17 and 18, pages 76 and 77) ──
          See Flush(uint) and Probe(uint).

        ── Not modelled. Each one fails loudly when software reaches it; none is approximated ──
          - Software table walk (PCR ST) and the watch point trap (PCR WP): a store setting either throws.
          - NF through Translate, which has no way to give the data of an access without a page:
            a fault NF suppresses throws there. The CPU's accesses go through
            MicroSparc2CachePath, which follows page 81 (see FaultIsSuppressed).
          - The replacement rules the manual leaves open: when the counter turns over at WP, what
            WP holds after reset, how a slot in 48-63 is picked under IL, and which of entries 3-5
            a PTE goes to under PL. A replacement that needs one of them throws. The counter is
            used only once software has written WP.
          - VP (virtually tagged level-2 PTPs) is built for the walk (pages 65, 89, 114): with VP
            set the walk first looks for a level-2 PTP tagged with the context and VA index 1 and
            index 2; on a hit it reads the level 3 entry at once, on a miss it starts at the
            context table and loads the level-2 PTP it reads with that virtual tag. The bit layout
            of that tag is not given, so the model keeps the tag in its own fields: an ASI 6 read
            of such an entry's upper tag throws, and so does an ASI 6 write while VP is set that
            leaves a level-2 PTP, or a write to a virtually tagged entry. "The TLB should be
            flushed after setting, or resetting this bit to avoid mixing" the two kinds (page
            89): a walk that meets a level-2 PTP of the other kind throws, because what the TLB
            then does is not given.
          - Probe types 0 to 3 invalidate "one entry of the TLB" (page 77) without saying which:
            they throw.
          - A PTE in the context table, a PTE entry with level code 111 or an unlisted code: page 75
            says root level PTEs are not supported, Tables 8, 11, 16 and 18 describe them. Throws.
          - IOPTEs share this TLB (pages 67, 73, 89, 93; see TranslateIo). The manual does not say
            whether a CPU lookup can match an entry with IO set, or a DVMA lookup an entry without
            it, so a CPU lookup that meets a valid IO entry matching its address throws, and so
            does a DVMA lookup that meets a valid PTE matching its address.
          - The caches, the memory controller, page mode and the refresh and parity settings: the
            bits are kept, nothing acts on them here.
          - The walk's own memory cycles do not advance the counter (the manual gives no walk
            timing), so every TLB load in one walk uses the same counter value.
    */

    /// <summary>
    /// The microSPARC-II (Fujitsu MB86904) MMU: processor control registers, the 64-entry TLB, table walk, flush, probe and boot mode.
    /// </summary>
    /// <remarks>
    /// Implements <see cref="IAddressTranslator"/> like <see cref="MicroSparcMmu"/>. The host machine
    /// wires <see cref="PhysicalReadUInt32"/>, <see cref="PhysicalWriteUInt32"/> and
    /// <see cref="ClockRead"/> before the first access, and routes ASI 3, 4 and 6 to
    /// <see cref="Probe"/> / <see cref="Flush(uint)"/>, <see cref="ReadRegister"/> /
    /// <see cref="WriteRegister"/> and <see cref="ReadDiagnostic"/> / <see cref="WriteDiagnostic"/>.
    /// </remarks>
    public sealed partial class MicroSparc2Mmu : IAddressTranslator, IProgramNumberSource
    {
        private readonly TlbEntry[] _tlb = new TlbEntry[TlbEntries];

        // Which class of fault the SFSR holds, for the overwrite rules of Table 28.
        private int _faultClass;

        // TLBRC as last written, and the CPU clock at that moment (page 89).
        private uint _trcBase;
        private long _trcClockBase;

        // The TRCR fields other than TLBRC and TC, as written (Figure 5.15).
        private uint _trcrFields;

        // Set once software has written the TRCR: until then WP holds a value the manual does not give.
        private bool _wrapPointWritten;

        // The last access the CPU translated, for a bus error reported after the fact.
        private uint _lastVa;
        private AccessKind _lastKind;
        private int _lastAsi;

        /// <summary>
        /// Processor Control Register, writable bits only (Figure 5.10); IMPL and VER are added on read.
        /// </summary>
        public uint ProcessorControl;

        /// <summary>
        /// Number of PCR stores that set NF (bit 1).
        /// </summary>
        /// <remarks>
        /// SunOS sets it around the saving and loading of a register window on a user's stack.
        /// </remarks>
        public long NoFaultWrites;

        /// <summary>
        /// Number of live translation faults while NF was set, on any ASI.
        /// </summary>
        public long FaultsWhileNoFault;

        /// <summary>
        /// Context Table Pointer Register, bits 23:6 (Figure 5.11).
        /// </summary>
        public uint ContextTablePointer;

        /// <summary>
        /// Context Register, bits 7:0 (Figure 5.12).
        /// </summary>
        public uint ContextNumber;

        /// <summary>
        /// Synchronous Fault Status Register (Figure 5.13).
        /// </summary>
        public uint FaultStatus;

        /// <summary>
        /// Synchronous Fault Address Register (Figure 5.14): the virtual address of the data fault in <see cref="FaultStatus"/>.
        /// </summary>
        public uint FaultAddress;

        /// <summary>
        /// TLB Replacement Counter disable (TC, TRCR bit 6).
        /// </summary>
        public bool ReplacementCounterDisabled;

        /// <summary>
        /// Reads one 32-bit word of physical memory for the table walk.
        /// </summary>
        public MicroSparcMmu.MicroSparcPhysicalRead? PhysicalReadUInt32;

        /// <summary>
        /// Reads one 32-bit word of physical memory for a lookup that must change nothing and leave no trace on the
        /// memory bus. Without it such a lookup uses <see cref="PhysicalReadUInt32"/>.
        /// </summary>
        public MicroSparcMmu.MicroSparcPhysicalRead? PhysicalPeekUInt32;

        /// <summary>
        /// Writes one 32-bit word of physical memory, for the R and M bit updates of the walk.
        /// </summary>
        public MicroSparcMmu.MicroSparcPhysicalWrite? PhysicalWriteUInt32;

        /// <summary>
        /// Reads the CPU clock count that drives the TLB Replacement Counter.
        /// </summary>
        public MicroSparcMmu.MicroSparcClockRead? ClockRead;

        /// <summary>
        /// Told about each table entry a live walk reads from memory: a memory request of its own,
        /// for the memory fault registers (<see cref="MicroSparc2MemoryRequests"/>). A debugger
        /// lookup does not call it.
        /// </summary>
        public TableWalkRead? TableWalkReadMade;

        // ── Constants ────────────────────────────────────────────────────

        private const int TlbEntries = 64;

        // Figure 5.10.
        private const uint PcrImplVer = 0x0400_0000u;      // IMPL 0, VER 4
        private const uint PcrWritableMask = 0x00FF_FF83u; // 23:7 and 1:0 (see the CONFLICT note above)
        private const uint PcrSoftwareTablewalk = 1u << 23; // ST
        private const uint PcrWatchPoint = 1u << 22;       // WP
        private const uint PcrParityEnable = 1u << 18;     // PE
        private const uint PcrParityControl = 1u << 17;    // PC, Table 21: 1 = odd parity
        private const uint PcrAlternateCacheability = 1u << 15; // AC
        private const uint PcrBootMode = 1u << 14;         // BM
        private const uint PcrBranchFolding = 1u << 21;    // BF
        private const uint PcrInstructionCache = 1u << 9;  // IE
        private const uint PcrDataCache = 1u << 8;         // DE
        private const uint PcrStoreAllocate = 1u << 7;     // SA, Table 22
        private const uint PcrNoFault = 1u << 1;           // NF
        private const uint PcrEnable = 1u << 0;            // EN

        private const uint CtprMask = 0x00FF_FFC0u;         // Figure 5.11, bits 23:6
        private const uint CxrMask = 0xFFu;                 // Figure 5.12, bits 7:0
        private const uint SfsrMask = 0x0001_6FFFu;         // Figure 5.13: CS 16, PERR 14:13, TO 11, BE 10, L, AT, FT, FAV, OW

        // Figure 5.13 field positions.
        private const int SfsrLevelShift = 8;
        private const int SfsrAccessTypeShift = 5;
        private const int SfsrFaultTypeShift = 2;
        private const uint SfsrFaultAddressValid = 1u << 1;
        private const uint SfsrOverwrite = 1u << 0;
        private const uint SfsrControlSpaceError = 1u << 16;
        private const uint SfsrTimeout = 1u << 11;
        private const uint SfsrBusError = 1u << 10;

        // Table 25.
        private const int FtNone = 0;
        private const int FtInvalidAddress = 1;
        private const int FtProtection = 2;
        private const int FtPrivilege = 3;
        private const int FtTranslation = 4;
        private const int FtAccessBus = 5;
        private const int FtInternal = 6;

        // Table 28 fault classes, in overwrite priority order.
        private const int FaultClassNone = 0;
        private const int FaultClassInstruction = 1;
        private const int FaultClassData = 2;
        private const int FaultClassTranslation = 3;

        // Figure 5.15.
        private const uint TrcrCounterMask = 0x3Fu;        // TLBRC, 5:0
        private const uint TrcrCounterDisable = 1u << 6;   // TC
        private const int TrcrWrapPointShift = 7;          // WP, 12:7
        private const uint TrcrWrapPointMask = 0x3Fu << TrcrWrapPointShift;
        private const uint TrcrIoLock = 1u << 13;          // IL
        private const uint TrcrPtpLockMask = 7u << 14;     // PL, 16:14
        private const uint TrcrVirtualPtp2 = 1u << 20;     // VP
        private const uint VirtualPtp2VaMask = 0xFFFC_0000u; // VA index 1 and index 2 (page 114)
        private const uint TrcrFieldsMask = 0x0011_FF80u;  // VP, PL, IL, WP; SBSP and MEMSP are pins
        private const int TrcrSbspShift = 23;              // SBSP, bits 24:23 (Figure 5.15)
        private const int TrcrMemspShift = 21;             // MEMSP, bits 22:21

        // Figure 5.35 upper tag.
        private const uint UpperVaMask = 0xFFFF_F000u;
        private const int UpperContextShift = 4;
        private const uint UpperContextMask = 0xFFu << UpperContextShift;
        private const uint UpperValid = 1u << 3;
        private const uint UpperLevelMask = 7u;

        // Figure 5.36 lower tag.
        private const uint LowerMask = 0x3FFu;
        private const uint LowerUserExecute = 1u << 9;
        private const uint LowerUserRead = 1u << 8;
        private const uint LowerUserWrite = 1u << 7;
        private const uint LowerSupervisorExecute = 1u << 6;
        private const uint LowerSupervisorRead = 1u << 5;
        private const uint LowerSupervisorWrite = 1u << 4;
        private const uint LowerPermissionMask = 0x3F0u;
        private const uint LowerSupervisor = 1u << 3;
        private const uint LowerIo = 1u << 2;
        private const uint LowerPtp = 1u << 1;
        private const uint LowerModified = 1u << 0;

        // Table 16 level codes.
        private const uint LevelPage = 0;                   // 000: VA[31:12]
        private const uint LevelSegment = 1;                // 001: VA[31:18]
        private const uint LevelRegion = 3;                 // 011: VA[31:24]
        private const uint LevelNone = 7;                   // 111: no VA bits compared

        // Figures 5.4, 5.6 and 5.8: the data word in the TLB.
        private const uint DataMask = 0xE7FF_FFFCu;         // Lvl 31:29 and 26:2 stored; 28:27 read 0; ET derived
        private const int DataLevelShift = 29;
        private const uint DataLevel1 = 4;                  // Table 11: 100
        private const uint DataLevel2 = 6;                  // 110
        private const uint DataLevel3 = 7;                  // 111

        // Figure 5.3 PTE fields (in memory and in the TLB).
        private const uint EntryTypeMask = 3u;
        private const uint EtInvalid = 0;
        private const uint EtPtp = 1;
        private const uint EtPte = 2;
        private const int PteAccessShift = 2;
        private const uint PteReferenced = 1u << 5;
        private const uint PteModified = 1u << 6;
        private const uint PtePpnMask = 0x07FF_FF00u;       // bits 26:8 = PA[30:12]
        private const uint PteStoredMask = 0x07FF_FFFCu;    // bits 26:2 of a PTE or PTP read from memory
        private const uint PtpMask = 0x07FF_FFF0u;          // Figure 5.5, bits 26:4 = PA[30:8]
        private const uint PhysicalMask = 0x7FFF_FFFFu;     // 31-bit physical address

        // IOCR (Figure 5.16) and the IOPTE (Figure 5.7, and Figure 5.8 in the TLB).
        private const uint IocrEnable = 1u << 0;            // ME
        private const int IocrRangeShift = 2;               // RANGE 4:2
        private const uint IoPteWritable = 1u << 2;         // W
        private const uint IoPteValid = 1u << 1;            // V

        // ASIs (Table 40).
        private const int AsiUserInstruction = 0x08;
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiSupervisorData = 0x0B;

        // Table 41.
        private const uint DiagLowerTagBase = 0x100u;
        private const uint DiagReservedBase = 0x200u;
        private const uint DiagUpperTagBase = 0x300u;
        private const uint DiagEnd = 0x400u;

        /// <summary>
        /// The six permission bits of the lower tag for each ACC value: Table 9 (page 69) decoded.
        /// </summary>
        /// <remarks>
        /// ACC 0 read only, 1 read/write, 2 read/execute, 3 read/write/execute, 4 execute only,
        /// 5 user read only and supervisor read/write, 6 supervisor read/execute only,
        /// 7 supervisor read/write/execute only.
        /// </remarks>
        private static readonly uint[] s_permissionsByAccess =
        {
            LowerUserRead | LowerSupervisorRead,
            LowerUserRead | LowerUserWrite | LowerSupervisorRead | LowerSupervisorWrite,
            LowerUserRead | LowerUserExecute | LowerSupervisorRead | LowerSupervisorExecute,
            LowerUserRead | LowerUserWrite | LowerUserExecute | LowerSupervisorRead | LowerSupervisorWrite | LowerSupervisorExecute,
            LowerUserExecute | LowerSupervisorExecute,
            LowerUserRead | LowerSupervisorRead | LowerSupervisorWrite,
            LowerSupervisorRead | LowerSupervisorExecute,
            LowerSupervisorRead | LowerSupervisorWrite | LowerSupervisorExecute,
        };

        // ── Delegates ────────────────────────────────────────────────────

        /// <summary>
        /// Reports a table entry a live walk read from memory.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address of the entry.
        /// </param>
        public delegate void TableWalkRead(uint physicalAddress);

        // ── Events ───────────────────────────────────────────────────────

#pragma warning disable CS0067
        /// <inheritdoc/>
        public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

        /// <summary>
        /// Builds the MMU in its power-on state.
        /// </summary>
        public MicroSparc2Mmu()
        {
            Reset();
        }

        // ── Properties ───────────────────────────────────────────────────

        /// <summary>
        /// Human-readable name for trace and debugger views.
        /// </summary>
        public string Name { get; set; } = "microSPARC-II MMU";

        /// <summary>
        /// True when EN (PCR bit 0) is set.
        /// </summary>
        public bool IsEnabled => (ProcessorControl & PcrEnable) != 0;

        /// <summary>
        /// True when BM (PCR bit 14) is set.
        /// </summary>
        public bool BootMode => (ProcessorControl & PcrBootMode) != 0;

        /// <summary>
        /// Whether the integer unit may fold branches into their delay slots (BF, PCR bit 21).
        /// </summary>
        public bool BranchFolding => (ProcessorControl & PcrBranchFolding) != 0;

        /// <summary>
        /// True when NF (PCR bit 1) is set.
        /// </summary>
        public bool NoFault => (ProcessorControl & PcrNoFault) != 0;

        /// <summary>
        /// True when IE (PCR bit 9) is set.
        /// </summary>
        public bool InstructionCacheEnabled => (ProcessorControl & PcrInstructionCache) != 0;

        /// <summary>
        /// True when DE (PCR bit 8) is set.
        /// </summary>
        public bool DataCacheEnabled => (ProcessorControl & PcrDataCache) != 0;

        /// <summary>
        /// SA (PCR bit 7): a user store miss to a cacheable page fills the line (Table 22, page 81).
        /// </summary>
        /// <remarks>
        /// Supervisor store misses never fill, whatever SA holds.
        /// </remarks>
        public bool StoreAllocate => (ProcessorControl & PcrStoreAllocate) != 0;

        /// <summary>
        /// True when AC (PCR bit 15) is set.
        /// </summary>
        public bool AlternateCacheability => (ProcessorControl & PcrAlternateCacheability) != 0;

        /// <summary>
        /// PE (PCR bit 18): parity is checked on data entering the processor over the memory bus (page 80).
        /// </summary>
        public bool ParityCheckEnabled => (ProcessorControl & PcrParityEnable) != 0;

        /// <summary>
        /// The number the CPU clock is divided by to make the SBus clock, 2 to 5: the board's
        /// DIV_CTL pins, read in TRCR SBSP (bits 24:23) as 0 to 3 (Table 29, page 88).
        /// </summary>
        /// <remarks>
        /// The microSPARC-II manual says only that the bits "indicate" the divider. The
        /// microSPARC-IIep manual (802-7100, page 70) says of the same bits that they are "defined
        /// by a hard-wired input pins (DIV_CTL)". So a write does not change them: the SS5 PROM
        /// writes 0 to the whole register and then reads the divider from it.
        /// </remarks>
        public int SbusClockDivisor { get; init; } = 2;

        /// <summary>
        /// The board's sp_sel pins, 0 to 3: the speed the DRAM interface is set for, 70, 85, 100 or
        /// 125 MHz, read in TRCR MEMSP (bits 22:21, Table 30, page 89).
        /// </summary>
        public int MemorySpeedSelect { get; init; }

        /// <summary>
        /// PC (PCR bit 17): parity is generated and checked odd; even when clear (Table 21).
        /// </summary>
        public bool OddParity => (ProcessorControl & PcrParityControl) != 0;

        /// <summary>
        /// Current value of the TLB Replacement Counter (TLBRC, TRCR bits 5:0).
        /// </summary>
        /// <remarks>
        /// Counts CPU clocks unless TC is set (page 89), from 0 up to the wrap-around point WP and
        /// back to 0 (see <see cref="CounterUnderWrapPoint"/>). Before software writes the TRCR the
        /// reset value of WP is not given, and the counter counts modulo 64 as before.
        /// </remarks>
        public uint ReplacementCounter
        {
            get
            {
                if (ReplacementCounterDisabled || ClockRead == null)
                {
                    return _trcBase;
                }
                long elapsed = ClockRead() - _trcClockBase;
                uint wrapPoint = (_trcrFields & TrcrWrapPointMask) >> TrcrWrapPointShift;
                if (!_wrapPointWritten || wrapPoint == 63 || wrapPoint == NoWrapPoint)
                {
                    return (uint)((_trcBase + elapsed) & TrcrCounterMask);
                }
                return CounterUnderWrapPoint(_trcBase, elapsed, wrapPoint);
            }
        }

        // ASSUMPTION (BUGS.md): WP 0 sets no wrap point, so all 64 entries are replaced in turn. Read
        // to the letter, a roll-over at 0 would leave one entry of the 64 in use; but the SS5 PROM
        // writes 0 to the TRCR, and SunOS 4.1.4 sets only VP and runs with WP still 0 (measured).
        private const uint NoWrapPoint = 0;

        private uint SpeedPins => ((uint)(SbusClockDivisor - 2) & 3u) << TrcrSbspShift | ((uint)MemorySpeedSelect & 3u) << TrcrMemspShift;

        // ── Public methods ───────────────────────────────────────────────

        /// <summary>
        /// Power-on reset: BM set, every other register cleared, the TLB invalid.
        /// </summary>
        /// <remarks>
        /// Page 78: a reset sets BM and clears IE, DE and EN; page 79: PMC and AP are cleared. The
        /// manual does not give the other PCR bits after power-on; they start clear here. TLBRC
        /// starts at zero (page 65). The WP field's reset value is not given (see
        /// <see cref="ReplacementSlot"/>).
        /// </remarks>
        public void Reset()
        {
            ProcessorControl = PcrBootMode;
            NoFaultWrites = 0;
            FaultsWhileNoFault = 0;
            ContextTablePointer = 0;
            ContextNumber = 0;
            FaultStatus = 0;
            FaultAddress = 0;
            _faultClass = FaultClassNone;
            ReplacementCounterDisabled = false;
            _trcBase = 0;
            _trcClockBase = ClockRead?.Invoke() ?? 0;
            _trcrFields = 0;
            _wrapPointWritten = false;
            Array.Clear(_tlb, 0, _tlb.Length);
        }

        /// <summary>
        /// Records an SBus timeout or error acknowledge on the CPU read the MMU translated last.
        /// </summary>
        /// <param name="timeout">
        /// <c>true</c> for a timeout (SFSR TO), <c>false</c> for an error acknowledge (SFSR BE).
        /// </param>
        /// <remarks>
        /// Page 84: TO is no SBus acknowledge within 256 SBus cycles on a CPU read, BE an error
        /// acknowledge or late error on a CPU read; page 86: both are FT 5. The fault class is data
        /// or instruction by the access (Table 28). The caller raises the trap.
        /// </remarks>
        public void RecordBusError(bool timeout)
        {
            int faultClass = _lastKind == AccessKind.InstructionFetch ? FaultClassInstruction : FaultClassData;
            RecordFault(FtAccessBus, 0, MicroSparcMmu.AccessType(_lastKind, _lastAsi), _lastVa, faultClass);
            if (_faultClass == faultClass)
            {
                FaultStatus |= timeout ? SfsrTimeout : SfsrBusError;
            }
        }

        /// <summary>
        /// Notes an ASI 0x20 access, which the MMU does not translate, as the last access, so that a
        /// bus error on it records the right address (<see cref="RecordBusError"/>).
        /// </summary>
        /// <param name="virtualAddr">
        /// The address of the access; the SFAR gets it.
        /// </param>
        /// <param name="isWrite">
        /// True for a store.
        /// </param>
        /// <remarks>
        /// The AT field of Table 24 names user or supervisor, data or instruction, load or store.
        /// ASI 0x20 is reached only by the privileged load and store alternate instructions, on
        /// data, so the access is a supervisor data load or store.
        /// </remarks>
        public void NoteBypassAccess(uint virtualAddr, bool isWrite)
        {
            _lastVa = virtualAddr;
            _lastKind = isWrite ? AccessKind.Write : AccessKind.Read;
            _lastAsi = AsiSupervisorData;
        }

        /// <summary>
        /// Records a control space error: an invalid ASI, ASI size, address in a valid ASI, or ASI operation (page 83).
        /// </summary>
        /// <param name="virtualAddr">
        /// The address of the alternate space access, saved in the SFAR.
        /// </param>
        /// <remarks>
        /// FT 5 with CS set (pages 83, 86); "AT is not valid on CS errors" (page 84), written as 0.
        /// The caller raises the data access exception.
        /// </remarks>
        public void RecordControlSpaceError(uint virtualAddr)
        {
            RecordFault(FtAccessBus, 0, 0, virtualAddr, FaultClassData);
            if (_faultClass == FaultClassData)
            {
                FaultStatus |= SfsrControlSpaceError;
            }
        }

        /// <summary>
        /// Records an internal error: an ASI 6 access that is not a word (page 117, FT 6).
        /// </summary>
        /// <param name="virtualAddr">
        /// The address of the access, saved in the SFAR.
        /// </param>
        public void RecordInternalError(uint virtualAddr)
        {
            RecordFault(FtInternal, 0, 0, virtualAddr, FaultClassTranslation);
        }

        /// <inheritdoc/>
        public uint HighestProgramNumber => CxrMask;

        /// <inheritdoc/>
        public bool TryGetProgramNumber(out uint number)
        {
            number = ContextNumber;
            return IsEnabled;
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            _lastVa = virtualAddr;
            _lastKind = kind;
            _lastAsi = sideChannel;
            bool ok = TranslateCore(virtualAddr, kind, sideChannel, (int)ContextNumber, live: true,
                out physicalAddr, out space, out _, out fault);
            if (!ok && FaultIsSuppressed(sideChannel))
            {
                throw new NotSupportedException(
                    $"microSPARC-II MMU: NF is set and an access with ASI 0x{sideChannel:X2} to VA 0x{virtualAddr:X8} faulted. " +
                    "Page 81 says the fault is recorded but not signalled; what the access then returns is not stated.");
            }
            return ok;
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
                out physicalAddr, out space, out _, out fault);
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
                out physicalAddr, out space, out _, out fault);
        }

        /// <summary>
        /// Whether an access would translate without a table walk: the MMU is off, it is a
        /// boot-mode instruction fetch (Table 40), or the TLB holds its PTE (for a store, with M
        /// set, page 114). No state changes.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="kind">
        /// The kind of access.
        /// </param>
        /// <param name="sideChannel">
        /// The ASI of the access.
        /// </param>
        /// <returns>
        /// False when a translation now would walk the tables, a memory request of its own.
        /// </returns>
        public bool TranslatesWithoutWalk(uint virtualAddr, AccessKind kind, int sideChannel)
        {
            bool instructionSpace = sideChannel == AsiUserInstruction || sideChannel == AsiSupervisorInstruction;
            if ((instructionSpace && BootMode) || !IsEnabled)
            {
                return true;
            }
            int hit = FindPte(virtualAddr, sideChannel, (int)ContextNumber);
            if (hit < 0)
            {
                return false;
            }
            return kind != AccessKind.Write || (_tlb[hit].Lower & LowerModified) != 0;
        }

        /// <summary>
        /// Translates an access like <see cref="Translate"/>, and also gives the page table entry
        /// the translation used.
        /// </summary>
        /// <remarks>
        /// The caches need it on a miss: a line is filled only from a page with C set (page 130,
        /// 6.11), and the line's tag takes its ACC and context "from the TLB" (pages 127 and 135).
        /// </remarks>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="kind">
        /// The kind of access.
        /// </param>
        /// <param name="sideChannel">
        /// The ASI of the access.
        /// </param>
        /// <param name="physicalAddr">
        /// The physical address, PA[30:0].
        /// </param>
        /// <param name="space">
        /// The bus space; always 0.
        /// </param>
        /// <param name="pte">
        /// The PTE the translation used: the TLB data word on a TLB hit (Figure 5.4, which adds the
        /// level code in bits 31:29), the PTE read from memory on a walk. C (bit 7) and ACC (bits
        /// 4:2) are the same in both. 0 when no PTE took part (the MMU off, or a boot-mode
        /// instruction fetch).
        /// </param>
        /// <param name="fault">
        /// Why the access failed, or <see cref="TranslationFault.None"/>.
        /// </param>
        /// <returns>
        /// False when the access faulted.
        /// </returns>
        public bool TranslateWithPte(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out uint pte, out TranslationFault fault)
        {
            _lastVa = virtualAddr;
            _lastKind = kind;
            _lastAsi = sideChannel;
            return TranslateCore(virtualAddr, kind, sideChannel, (int)ContextNumber, live: true,
                out physicalAddr, out space, out pte, out fault);
        }

        /// <summary>
        /// Whether the processor is not told about a fault: NF is set and the address space is not
        /// 8 or 9 (page 81). The SFSR and SFAR hold the fault all the same.
        /// </summary>
        /// <param name="sideChannel">
        /// The address space identifier of the access that faulted.
        /// </param>
        /// <returns>
        /// True when no trap follows.
        /// </returns>
        public bool FaultIsSuppressed(int sideChannel)
        {
            return NoFault && sideChannel != AsiUserInstruction && sideChannel != AsiSupervisorInstruction;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// <see cref="FlushScope.ByVirtualAddress"/> is flush type 0 (page) in the given context;
        /// every other scope is flush type 4 (entire).
        /// </remarks>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            if (scope == FlushScope.ByVirtualAddress)
            {
                FlushMatching(virtualAddr, 0xFFFF_F000u, (uint)context & CxrMask, compareVa: true, removePtps: false);
                return;
            }
            Array.Clear(_tlb, 0, _tlb.Length);
        }

        /// <summary>
        /// An ASI 3 store: TLB flush (Figure 5.9, Table 17, pages 76 and 77).
        /// </summary>
        /// <param name="flushAddress">
        /// The store address: VFPA in bits 31:12, flush type in bits 11:8.
        /// </param>
        /// <remarks>
        /// <para>
        /// Type 0 (page) removes the PTEs whose VA[31:12] match and whose context matches CXR or
        /// whose ACC is 6 or 7. Types 1 (segment) and 2 (region) do the same on VA[31:18] and
        /// VA[31:24], type 3 (context) on the context alone; each of them also removes every PTP
        /// ("Page flush only removes matching PTEs from the TLB. All other flushes will remove
        /// matching PTEs and all PTPs", page 76). Type 4 empties the TLB. Types 5 to 0xF "will not
        /// affect the TLB".
        /// </para>
        /// <para>
        /// CONFLICT page 70: there PTPs leave the TLB "by natural replacement ... or by flushing the
        /// entire TLB". Page 76, the flush section itself, is followed.
        /// </para>
        /// </remarks>
        public void Flush(uint flushAddress)
        {
            uint type = (flushAddress >> 8) & 0xFu;
            switch (type)
            {
                case 0:
                    FlushMatching(flushAddress, 0xFFFF_F000u, ContextNumber, compareVa: true, removePtps: false);
                    break;
                case 1:
                    FlushMatching(flushAddress, 0xFFFC_0000u, ContextNumber, compareVa: true, removePtps: true);
                    break;
                case 2:
                    FlushMatching(flushAddress, 0xFF00_0000u, ContextNumber, compareVa: true, removePtps: true);
                    break;
                case 3:
                    FlushMatching(flushAddress, 0u, ContextNumber, compareVa: false, removePtps: true);
                    break;
                case 4:
                    Array.Clear(_tlb, 0, _tlb.Length);
                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// Invalidates every TLB entry that holds an IOPTE: the control space write to
        /// <c>0x10000014</c> (manual section 5.7.3, page 94).
        /// </summary>
        /// <remarks>
        /// "All I/O TLB entries are flushed by writing to control space address PA=0x10000014."
        /// An I/O entry is one with the IO bit set in its lower tag (Figure 5.36).
        /// </remarks>
        public void FlushIoEntries()
        {
            for (int i = 0; i < _tlb.Length; i++)
            {
                if ((_tlb[i].Lower & LowerIo) != 0)
                {
                    _tlb[i] = default;
                }
            }
        }

        /// <summary>
        /// Invalidates the I/O TLB entry for one I/O virtual page: the control space write to the
        /// address flush register at <c>0x10000018</c> (manual section 5.7.4, page 94).
        /// </summary>
        /// <param name="flushAddress">
        /// The value written: FA, "the virtual page address of the IOPTE entry to be flushed", in
        /// bits 31:12 (Figure 5.18); bits 11:0 "should be written as zero" and are ignored.
        /// </param>
        /// <remarks>
        /// Rules:
        ///  - only entries with the IO bit set (Figure 5.36) are IOPTE entries; the others are left
        ///    alone.
        ///  - FA is compared with the upper tag's VA field, bits 31:12 (Figure 5.35). An IOPTE has
        ///    no context, so the context field is not compared.
        ///  - the entry's V bit is cleared and the rest of its tag is kept.
        /// The SS5 boot PROM tests exactly this (ss5.bin 0x70005C1C): it loads 64 I/O entries
        /// through ASI 6, flushes each page by address, and expects V clear in that entry and set
        /// in every other one. It then sets V again by ASI 6 and goes on, so it expects the tag to
        /// be kept. The manual does not say how an I/O entry whose level code is not 000 compares,
        /// so meeting one throws.
        /// </remarks>
        /// <exception cref="NotSupportedException">
        /// A valid I/O entry has a level code other than 000.
        /// </exception>
        public void FlushIoEntry(uint flushAddress)
        {
            for (int i = 0; i < _tlb.Length; i++)
            {
                ref TlbEntry e = ref _tlb[i];
                if ((e.Upper & UpperValid) == 0 || (e.Lower & LowerIo) == 0)
                {
                    continue;
                }
                if ((e.Upper & UpperLevelMask) != 0)
                {
                    throw new NotSupportedException(
                        $"microSPARC-II MMU: an I/O TLB address flush of 0x{flushAddress:X8} meets I/O entry {i} with level code {e.Upper & UpperLevelMask}; " +
                        "the manual does not say how such an entry compares (section 5.7.4).");
                }
                if (((e.Upper ^ flushAddress) & UpperVaMask) == 0)
                {
                    e.Upper &= ~UpperValid;
                }
            }
        }

        /// <summary>
        /// Translates one DVMA address from an SBus master through the IOPTEs (sections 5.7.1 to
        /// 5.7.3 and the IO table walk on page 115).
        /// </summary>
        /// <param name="va">
        /// The DVMA virtual address on the SBus.
        /// </param>
        /// <param name="isWrite">
        /// True when the master writes memory.
        /// </param>
        /// <param name="ioControl">
        /// The IOCR (Figure 5.16): RANGE in bits 4:2, ME in bit 0.
        /// </param>
        /// <param name="ioBase">
        /// The IBAR (Figure 5.17): IBA[30:14] in bits 26:10.
        /// </param>
        /// <param name="physicalAddress">
        /// The physical address, when the result is <see cref="IoTranslation.Translated"/>.
        /// </param>
        /// <returns>
        /// Translated, or the reason the master gets an SBus error acknowledge.
        /// </returns>
        /// <remarks>
        /// <para><b>The range</b></para>
        /// RANGE R maps 16 MB times 2 to the R (Table 31), so X, "the highest VA bit in the
        /// translatable range", is 23 + R. "VA[31:X+1] must be all 1s in order for translation to
        /// take place; otherwise an error is signalled to the DVMA master" (page 115).
        /// <para><b>The TLB</b></para>
        /// An IOPTE entry has the IO bit set (Figure 5.36), no context ("This field is not used when
        /// referencing IOPTEs", page 67) and S clear (page 73), and matches VA[31:12]: "IOPTE's and
        /// PTP's will have this field set to use Index 1, 2 and 3 (b'000')" (page 67). CONFLICT page
        /// 73: "the Level field in a IOPTE tag is always set to 0x7". Level 111 compares no VA bits
        /// (Table 16), so every DVMA address would hit the first IOPTE; page 67 is followed, and the
        /// SS5 PROM's own I/O TLB test writes level 000 into the tags it loads (ss5.bin
        /// 0x70005C1C). A valid IO entry with any other level code throws.
        /// <para><b>The walk</b></para>
        /// "IO accesses only the first level page table" (page 114). The entry is at PA[30:X-9] =
        /// IBA[30:X-9], PA[X-10:2] = VA[X:12], PA[1:0] = 00 (page 115, Table 31). Its V bit (Figure
        /// 5.7, bit 1) clear is an error to the master (the page 198 table); the invalid entry is
        /// not loaded, as a CPU walk loads no invalid PTE. A valid one is loaded at the entry the
        /// replacement counter names (page 65) with Lvl 111, its PPN and W, bit 5 = 0 for an IOPTE
        /// (Figure 5.8). With TRCR IL set "the TLB will place all IO PTEs in entries 48-63"
        /// (page 65); which of them is not given, so that throws.
        /// The bypass of section 5.8 (VA[31:30] = 0) needs the BY bit of the master's slot. The only
        /// masters here are the board's own, on SSCR4, whose BY is hard-wired to non-bypass (page
        /// 96), so such an address is translated like any other and is out of range.
        /// NOT BUILT: a bypassing master in slot 0 to 3; this method is not told the slot.
        /// <para><b>Not given, failing loudly</b></para>
        ///  - ME clear: Figure 5.16 names the bit but no page says what a DVMA transfer does then.
        /// The walk's read is an IO request to memory; it is not reported to
        /// <see cref="TableWalkReadMade"/>, which is the CPU's own memory requests.
        /// </remarks>
        /// <exception cref="NotSupportedException">
        /// One of the cases in the remarks.
        /// </exception>
        public IoTranslation TranslateIo(uint va, bool isWrite, uint ioControl, uint ioBase, out uint physicalAddress)
        {
            physicalAddress = 0;
            if ((ioControl & IocrEnable) == 0)
            {
                throw new NotSupportedException(
                    $"microSPARC-II IOMMU: DVMA {(isWrite ? "write" : "read")} of 0x{va:X8} with IOCR ME clear; what the transfer does then is not given (Figure 5.16).");
            }
            int range = (int)((ioControl >> IocrRangeShift) & 7u);
            int top = 23 + range;
            uint high = 0xFFFF_FFFFu << (top + 1);
            if ((va & high) != high)
            {
                return IoTranslation.OutOfRange;
            }

            int hit = FindIoPte(va);
            if (hit < 0)
            {
                uint tableBase = (ioBase << 4) & PhysicalMask & ~((1u << (top - 9)) - 1u);
                uint index = (va >> 12) & ((1u << (top - 11)) - 1u);
                uint entryAddress = tableBase | (index << 2);
                if (PhysicalReadUInt32 == null)
                {
                    throw new NotSupportedException("microSPARC-II IOMMU: an IO table walk with no physical memory reader wired.");
                }
                uint iopte = PhysicalReadUInt32(entryAddress);
                if ((iopte & IoPteValid) == 0)
                {
                    return IoTranslation.Invalid;
                }
                if ((_trcrFields & TrcrIoLock) != 0)
                {
                    throw new NotSupportedException(
                        $"microSPARC-II IOMMU: loading the IOPTE for DVMA 0x{va:X8} with TRCR IL set; which of entries 48 to 63 it goes to is not given (page 65).");
                }
                hit = ReplacementSlot(isPtp: false, ptpLevel: 0);
                ref TlbEntry load = ref _tlb[hit];
                load.Upper = (va & UpperVaMask) | UpperValid | LevelPage;
                load.Lower = LowerIo;
                load.Data = (DataLevel3 << DataLevelShift) | (iopte & (PtePpnMask | IoPteWritable));
                load.VirtualPtp2 = false;
            }

            ref TlbEntry e = ref _tlb[hit];
            if (isWrite && (e.Data & IoPteWritable) == 0)
            {
                return IoTranslation.WriteProtected;
            }
            physicalAddress = (((e.Data & PtePpnMask) << 4) & PhysicalMask) | (va & 0xFFFu);
            return IoTranslation.Translated;
        }

        /// <summary>
        /// An ASI 3 load: TLB probe (Figure 5.9, Table 18, page 77).
        /// </summary>
        /// <param name="probeAddress">
        /// The load address: VFPA in bits 31:12, probe type in bits 11:8.
        /// </param>
        /// <returns>
        /// The entry Table 18 selects, or 0.
        /// </returns>
        /// <remarks>
        /// Type 4 (entire) returns the PTE from the TLB, or walks the tables: it "brings the accessed
        /// PTE and any PTPs that were needed into the TLB" and sets R when the PTE was not there
        /// (page 77). Types 0 to 3 "affect one entry of the TLB which is invalidated at the end of
        /// the probe operation"; the manual does not say which entry, so they throw. Types 5 to 0xF
        /// are undefined and throw.
        /// </remarks>
        public uint Probe(uint probeAddress)
        {
            uint type = (probeAddress >> 8) & 0xFu;
            uint va = probeAddress & UpperVaMask;
            if (type != 4)
            {
                throw new NotSupportedException(
                    $"microSPARC-II MMU: probe type {type} at VA 0x{va:X8}. " +
                    (type <= 3
                        ? "Types 0 to 3 invalidate one TLB entry and the manual does not say which (page 77)."
                        : "Types 5 to 0xF are undefined (Table 18)."));
            }

            int hit = FindPte(va, AsiSupervisorData, (int)ContextNumber);
            if (hit >= 0)
            {
                // ASSUMPTION (BUGS.md): a PTE probed from the TLB is returned as a PTE in memory
                // looks (bits 26:2 and ET), without the TLB's Lvl bits 31:29; Table 18 says only
                // that the PTE is returned.
                return (_tlb[hit].Data & PteStoredMask) | EtPte;
            }
            if (!WalkToPte(va, (int)ContextNumber, live: true, out uint pte, out uint pteAddress, out int level, out _))
            {
                // Table 18 type 4: an invalid entry, a reserved entry or a PTP at level 3 returns 0.
                return 0;
            }
            uint withR = pte | PteReferenced;
            if (withR != pte)
            {
                PhysicalWriteUInt32?.Invoke(pteAddress, withR);
            }
            LoadPte(ReplacementSlot(isPtp: false, ptpLevel: 0), va, (int)ContextNumber, withR, level);
            return withR;
        }

        /// <summary>
        /// An ASI 4 load: one of the MMU registers of Table 19.
        /// </summary>
        /// <param name="virtualAddr">
        /// The load address; the register is VA[12:8].
        /// </param>
        /// <returns>
        /// The register value, or 0 for a reserved register.
        /// </returns>
        /// <remarks>
        /// Reading the SFSR (0x03) or the SFAR (0x04) clears it; reading them as 0x13 and 0x14
        /// does not (pages 83, 87).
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
                    return _trcrFields | SpeedPins | (ReplacementCounterDisabled ? TrcrCounterDisable : 0u) | ReplacementCounter;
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
        /// An ASI 4 store: one of the MMU registers of Table 19.
        /// </summary>
        /// <param name="virtualAddr">
        /// The store address; the register is VA[12:8].
        /// </param>
        /// <param name="value">
        /// The value stored.
        /// </param>
        /// <remarks>
        /// Writes to the SFSR and SFAR at 0x03 and 0x04 have no effect; at 0x13 and 0x14 they update
        /// the register (pages 83, 87). Changing the context does not flush the TLB: every tag
        /// carries its context. A PCR store that sets ST or WP throws: software table walk and the
        /// watch point trap are not modelled.
        /// </remarks>
        public void WriteRegister(uint virtualAddr, uint value)
        {
            switch ((virtualAddr >> 8) & 0x1Fu)
            {
                case 0x00:
                    if ((value & (PcrSoftwareTablewalk | PcrWatchPoint)) != 0)
                    {
                        throw new NotSupportedException(
                            $"microSPARC-II MMU: PCR store 0x{value:X8} sets ST (software table walk) or WP (watch point trap); neither is modelled.");
                    }
                    ProcessorControl = value & PcrWritableMask;
                    if (NoFault)
                    {
                        NoFaultWrites++;
                    }
                    break;
                case 0x01:
                    ContextTablePointer = value & CtprMask;
                    break;
                case 0x02:
                    ContextNumber = value & CxrMask;
                    break;
                case 0x10:
                    ReplacementCounterDisabled = (value & TrcrCounterDisable) != 0;
                    _trcBase = value & TrcrCounterMask;
                    _trcClockBase = ClockRead?.Invoke() ?? 0;
                    _trcrFields = value & TrcrFieldsMask;
                    _wrapPointWritten = true;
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
        /// An ASI 6 load: read a TLB word (Table 41, page 120).
        /// </summary>
        /// <param name="virtualAddr">
        /// The load address, which selects the entry and the word.
        /// </param>
        /// <param name="value">
        /// The word; 0 when the address is reserved.
        /// </param>
        /// <returns>
        /// <c>false</c> for a reserved address: the SFSR CS bit is set and the caller raises the access error.
        /// </returns>
        /// <remarks>
        /// The data word reads with ET derived from the PTP bit of the lower tag: 01 for a PTP, 10
        /// otherwise (Figures 5.4, 5.6, 5.8). The caller checks that the access is a word (page 117)
        /// and calls <see cref="RecordInternalError"/> when it is not.
        /// </remarks>
        public bool ReadDiagnostic(uint virtualAddr, out uint value)
        {
            if (!DiagnosticSlot(virtualAddr, out int index, out int word))
            {
                value = 0;
                RecordControlSpaceError(virtualAddr);
                return false;
            }
            ref TlbEntry e = ref _tlb[index];
            if (e.VirtualPtp2 && word == 2)
            {
                throw new NotSupportedException(
                    $"microSPARC-II MMU: ASI 6 read of the upper tag of TLB entry {index}, a virtually tagged level-2 PTP (TRCR VP). " +
                    "Its bit layout is not given (pages 65, 89, 114).");
            }
            value = word switch
            {
                0 => (e.Data & DataMask) | ((e.Lower & LowerPtp) != 0 ? EtPtp : EtPte),
                1 => e.Lower & LowerMask,
                _ => e.Upper,
            };
            return true;
        }

        /// <summary>
        /// An ASI 6 store: write a TLB word (Table 41, page 120).
        /// </summary>
        /// <param name="virtualAddr">
        /// The store address, which selects the entry and the word.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        /// <returns>
        /// <c>false</c> for a reserved address: the SFSR CS bit is set and the caller raises the access error.
        /// </returns>
        /// <remarks>
        /// The data word keeps bits 31:29 and 26:2; bits 28:27 are not implemented and ET is not
        /// stored (Figure 5.4). The lower tag keeps bits 9:0 (Figure 5.36).
        /// </remarks>
        public bool WriteDiagnostic(uint virtualAddr, uint value)
        {
            if (!DiagnosticSlot(virtualAddr, out int index, out int word))
            {
                RecordControlSpaceError(virtualAddr);
                return false;
            }
            ref TlbEntry e = ref _tlb[index];
            if (e.VirtualPtp2)
            {
                throw new NotSupportedException(
                    $"microSPARC-II MMU: ASI 6 write of 0x{value:X8} to TLB entry {index}, a virtually tagged level-2 PTP (TRCR VP). " +
                    "The tag's bit layout is not given, so what the entry holds after the write is not known.");
            }
            switch (word)
            {
                case 0:
                    e.Data = value & DataMask;
                    break;
                case 1:
                    e.Lower = value & LowerMask;
                    break;
                default:
                    e.Upper = value;
                    break;
            }
            if ((_trcrFields & TrcrVirtualPtp2) != 0 && (e.Upper & UpperValid) != 0 && (e.Lower & LowerPtp) != 0
                && (e.Data >> DataLevelShift) == DataLevel2)
            {
                throw new NotSupportedException(
                    $"microSPARC-II MMU: ASI 6 write leaves TLB entry {index} a valid level-2 PTP while TRCR VP is set. " +
                    "Whether its tag is then read as virtual, and in what layout, is not given (pages 65, 89, 114).");
            }
            return true;
        }

        // ── Private methods ──────────────────────────────────────────────

        /// <summary>
        /// Which TLB entry and which of its three words an ASI 6 address selects (Table 41).
        /// </summary>
        /// <returns>
        /// False for a reserved address.
        /// </returns>
        private static bool DiagnosticSlot(uint virtualAddr, out int index, out int word)
        {
            index = (int)((virtualAddr >> 2) & (TlbEntries - 1));
            if (virtualAddr < DiagLowerTagBase)
            {
                word = 0;
                return true;
            }
            if (virtualAddr < DiagReservedBase)
            {
                word = 1;
                return true;
            }
            if (virtualAddr >= DiagUpperTagBase && virtualAddr < DiagEnd)
            {
                word = 2;
                return true;
            }
            word = -1;
            return false;
        }

        /// <summary>
        /// The VA bits a Table 16 level code compares, or 0 for a code the model cannot match.
        /// </summary>
        /// <remarks>
        /// Throws for 111 ("None", a root-level entry: page 75 says the TLB does not support one,
        /// Table 16 lists it) and for the codes Table 16 does not list.
        /// </remarks>
        private static uint LevelMask(uint levelCode, int index)
        {
            switch (levelCode)
            {
                case LevelPage:
                    return 0xFFFF_F000u;
                case LevelSegment:
                    return 0xFFFC_0000u;
                case LevelRegion:
                    return 0xFF00_0000u;
                case LevelNone:
                    throw new NotSupportedException(
                        $"microSPARC-II MMU: TLB entry {index} is a valid PTE with level code 111 (no VA bits compared). " +
                        "Page 75 says root level PTEs are not supported; Table 16 lists the code. What the hardware matches is not settled.");
                default:
                    throw new NotSupportedException(
                        $"microSPARC-II MMU: TLB entry {index} is a valid PTE with level code {levelCode}, which Table 16 does not list.");
            }
        }

        /// <summary>
        /// Translation for every ASI the CPU hands the MMU: the modes of Table 40, the TLB, then the walk.
        /// </summary>
        private bool TranslateCore(
            uint va, AccessKind kind, int asi, int context, bool live,
            out uint physicalAddr, out int space, out uint pte, out TranslationFault fault)
        {
            space = 0;
            pte = 0;
            fault = TranslationFault.None;
            bool instructionSpace = asi == AsiUserInstruction || asi == AsiSupervisorInstruction;

            // Table 40: a boot-mode instruction fetch goes to the boot PROM whatever EN says.
            if (instructionSpace && BootMode)
            {
                physicalAddr = 0x7000_0000u | (va & 0x0FFF_FFFFu);
                return true;
            }
            if (!IsEnabled)
            {
                physicalAddr = va & PhysicalMask;
                return true;
            }

            int at = MicroSparcMmu.AccessType(kind, asi);
            int hit = FindPte(va, asi, context);
            if (hit >= 0)
            {
                ref TlbEntry e = ref _tlb[hit];
                pte = e.Data;
                int ft = FaultTypeOf(hit, at);
                if (ft != FtNone)
                {
                    physicalAddr = 0;
                    return Fail(ft, TableLevel(e.Upper & UpperLevelMask), at, va, kind, live, out fault);
                }
                // "A table walk which was forced by a store operation to an unmodified region of
                // memory causes the M bit in the PTE to be set" (page 114): M is in the tag (page 67).
                if (kind != AccessKind.Write || (e.Lower & LowerModified) != 0)
                {
                    physicalAddr = PhysicalAddress(e.Data, e.Upper & UpperLevelMask, va);
                    return true;
                }
                return Miss(va, kind, at, context, live, hit, out physicalAddr, out pte, out fault);
            }

            return Miss(va, kind, at, context, live, -1, out physicalAddr, out pte, out fault);
        }

        /// <summary>
        /// The FT of an access to a TLB entry, from the entry's permission bits and S bit (page 67).
        /// </summary>
        private int FaultTypeOf(int index, int at) => FaultTypeFromPermissions(_tlb[index].Lower, at);

        /// <summary>
        /// The FT of an access, given the lower tag of the entry it hits.
        /// </summary>
        /// <param name="lower">
        /// The lower tag: the six permission bits and S (Figure 5.36).
        /// </param>
        /// <param name="at">
        /// The AT code of the access (Table 24): bit 2 store, bit 1 instruction space, bit 0 supervisor.
        /// </param>
        /// <returns>
        /// 0 when allowed, 2 for a protection error, 3 for a privilege violation (Table 25).
        /// </returns>
        /// <remarks>
        /// <para>
        /// The protection check uses "the decoded ACC bits from the matching PTE" held in the tag
        /// (page 67), not the ACC field: ss5.bin itself loads an entry with all six bits and S set
        /// next to ACC 3, which alone would not set S. The manual gives the fault types only by ACC
        /// (Table 26). The rule here is: a user access to an entry with S set is a privilege
        /// violation; otherwise a load needs R, a store W, an instruction fetch X and a store in
        /// instruction space W and X, of the user or the supervisor set by the access, and a
        /// missing bit is a protection error. For every entry a walk loads (the bits decoded from
        /// ACC by Table 9, S set for ACC 6 and 7) this gives Table 26 cell for cell
        /// (MicroSparc2MmuSpecTests.FaultRule_ReproducesTable26ForEveryAcc).
        /// </para>
        /// <para>
        /// ASSUMPTION (BUGS.md): an entry written by ASI 6 with other combinations of bits follows the
        /// same rule; the manual does not describe the check beyond page 67.
        /// </para>
        /// </remarks>
        internal static int FaultTypeFromPermissions(uint lower, int at)
        {
            bool supervisor = (at & 1) != 0;
            bool instruction = (at & 2) != 0;
            bool store = (at & 4) != 0;
            if (!supervisor && (lower & LowerSupervisor) != 0)
            {
                return FtPrivilege;
            }
            uint read = supervisor ? LowerSupervisorRead : LowerUserRead;
            uint write = supervisor ? LowerSupervisorWrite : LowerUserWrite;
            uint execute = supervisor ? LowerSupervisorExecute : LowerUserExecute;
            uint needed = store
                ? (instruction ? write | execute : write)
                : (instruction ? execute : read);
            return (lower & needed) == needed ? FtNone : FtProtection;
        }

        /// <summary>
        /// The lower tag a walk gives a PTE with the given ACC: the Table 9 permission bits, and S for ACC 6 and 7.
        /// </summary>
        internal static uint LowerTagForAccess(uint acc) => s_permissionsByAccess[acc & 7u] | ((acc & 7u) >= 6 ? LowerSupervisor : 0u);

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
        /// The AT code of the access (Table 24).
        /// </param>
        /// <param name="context">
        /// The context the walk starts from.
        /// </param>
        /// <param name="live">
        /// <c>false</c> for a debugger lookup: no TLB load, no R or M update, no fault recorded.
        /// </param>
        /// <param name="slot">
        /// The entry to reload, or -1 to load the entry the replacement rules pick.
        /// </param>
        /// <param name="physicalAddr">
        /// The translated address on success.
        /// </param>
        /// <param name="pte">
        /// The PTE the walk found, as read from memory (before R and M are set).
        /// </param>
        /// <param name="fault">
        /// The fault class on failure.
        /// </param>
        /// <returns>
        /// <c>true</c> when the access is allowed.
        /// </returns>
        private bool Miss(
            uint va, AccessKind kind, int at, int context, bool live, int slot,
            out uint physicalAddr, out uint pte, out TranslationFault fault)
        {
            physicalAddr = 0;
            if (!WalkToPte(va, context, live, out pte, out uint pteAddress, out int level, out int walkFt))
            {
                return Fail(walkFt, level, at, va, kind, live, out fault);
            }

            // Table 26, by the ACC of the PTE the walk found.
            int ft = MicroSparcMmu.s_faultTypeByAccess[(at << 3) | (int)((pte >> PteAccessShift) & 7u)];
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
                int index = slot >= 0 ? slot : ReplacementSlot(isPtp: false, ptpLevel: 0);
                LoadPte(index, va, context, updated, level);
            }
            physicalAddr = PhysicalAddress(pte, levelCode, va);
            return true;
        }

        /// <summary>
        /// Walks from the context table to the PTE for <paramref name="va"/> (page 113, Figure 5.34).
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
        /// On failure, the FT code: 1 for an invalid entry, 4 for a PTP at level 3 or an entry with ET 3 (page 86).
        /// </param>
        /// <returns>
        /// <c>true</c> when a PTE was found; <paramref name="level"/> is then its level, 1 to 3.
        /// </returns>
        /// <remarks>
        /// The root entry is at CTPR[23:6] as PA[27:10] and CXR[7:0] as PA[9:2] (page 83). Each PTP
        /// is looked up in the TLB by the physical address of its table entry before memory is read,
        /// and on a live access a PTP read from memory is loaded into the TLB (page 70).
        /// With TRCR VP set, the walk first looks for a level-2 PTP tagged with the context and VA
        /// index 1 and index 2; when one is found the root, level 1 and level 2 look-ups are
        /// bypassed and the level 3 entry is read at once (pages 65, 89, 114). Without one the
        /// walk starts at the context table, and the level-2 PTP it reads is loaded with that
        /// virtual tag.
        /// </remarks>
        private bool WalkToPte(uint va, int context, bool live, out uint pte, out uint pteAddress, out int level, out int ft)
        {
            bool virtualPtp2 = (_trcrFields & TrcrVirtualPtp2) != 0;
            CheckNoMixedPtp2(virtualPtp2);
            pte = 0;
            ft = FtNone;
            uint entryAddress = ((ContextTablePointer & CtprMask) << 4) | ((uint)context << 2);
            int startLevel = 0;
            if (virtualPtp2)
            {
                int hit = FindVirtualPtp2(va, context);
                if (hit >= 0)
                {
                    // "If a VPTP2 is found, the tablewalk goes directly to the level3 pte lookup" (page 89).
                    entryAddress = NextEntryAddress(_tlb[hit].Data & PtpMask, va, 3);
                    startLevel = 3;
                }
            }
            for (level = startLevel; level <= 3; level++)
            {
                uint entry = ReadTableEntry(entryAddress, live, out bool fromTlb);
                if (live && !fromTlb)
                {
                    TableWalkReadMade?.Invoke(entryAddress);
                }
                pteAddress = entryAddress;
                switch (entry & EntryTypeMask)
                {
                    case EtPte:
                        if (level == 0)
                        {
                            throw new NotSupportedException(
                                $"microSPARC-II MMU: PTE in the context table at PA 0x{entryAddress:X8}. " +
                                "Page 75 says root level PTEs are not supported; Tables 11, 16 and 18 describe them. What the hardware does is not settled.");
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
                            int slot = ReplacementSlot(isPtp: true, ptpLevel: level);
                            if (virtualPtp2 && level == 2)
                            {
                                LoadVirtualPtp2(slot, va, context, entry);
                            }
                            else
                            {
                                LoadPtp(slot, entryAddress, entry, level);
                            }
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
        /// Reads a table entry, from a PTP held in the TLB when one matches its physical address.
        /// </summary>
        private uint ReadTableEntry(uint entryAddress, bool live, out bool fromTlb)
        {
            // Bits 31:6 of the tag carry PA[27:2] of the table entry (page 118).
            uint key = PtpUpperTag(entryAddress) & 0xFFFF_FFC0u;
            for (int i = 0; i < TlbEntries; i++)
            {
                ref TlbEntry e = ref _tlb[i];
                if ((e.Upper & UpperValid) != 0 && (e.Lower & (LowerPtp | LowerIo)) == LowerPtp
                    && !e.VirtualPtp2 && (e.Upper & 0xFFFF_FFC0u) == key)
                {
                    fromTlb = true;
                    return (e.Data & PtpMask) | EtPtp;
                }
            }
            fromTlb = false;
            MicroSparcMmu.MicroSparcPhysicalRead? read = live ? PhysicalReadUInt32 : PhysicalPeekUInt32 ?? PhysicalReadUInt32;
            return read == null ? 0u : read(entryAddress);
        }

        /// <summary>
        /// Index of the TLB entry holding the IOPTE for the DVMA page of <paramref name="va"/>, or -1.
        /// </summary>
        /// <remarks>
        /// See <see cref="TranslateIo"/>. When more than one entry matches, the lowest index is used,
        /// as for a PTE. Only entries with the IO bit take part; a CPU PTE for the same address is
        /// passed over, by the rule on <see cref="FindPte"/>.
        /// </remarks>
        private int FindIoPte(uint va)
        {
            for (int i = 0; i < TlbEntries; i++)
            {
                ref TlbEntry e = ref _tlb[i];
                if ((e.Upper & UpperValid) == 0 || (e.Lower & LowerPtp) != 0)
                {
                    continue;
                }
                if ((e.Lower & LowerIo) == 0)
                {
                    continue;
                }
                if ((e.Upper & UpperLevelMask) != LevelPage)
                {
                    throw new NotSupportedException(
                        $"microSPARC-II IOMMU: DVMA address 0x{va:X8} meets I/O entry {i} with level code {e.Upper & UpperLevelMask}; " +
                        "the manual does not say how such an entry compares (page 67 gives 000).");
                }
                if (((e.Upper ^ va) & UpperVaMask) == 0)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// Index of the TLB entry holding a PTE for <paramref name="va"/>, or -1 (page 75).
        /// </summary>
        /// <remarks>
        /// <para>
        /// When more than one entry matches, "the TLB output is not valid" (page 119); the lowest
        /// matching index is used.
        /// </para>
        /// <para>
        /// ASSUMPTION (BUGS.md, decided by Ronny 2026-11-04): a CPU lookup passes over an entry with
        /// the IO bit, and a DVMA lookup (<see cref="FindIoPte"/>) passes over one without it. The
        /// manual does not say so in one sentence. It is read from:
        ///  - page 75: the CPU lookup is described for "a PTE", with context matching, while the
        ///    context tag "is not used when referencing IOPTEs" (page 67) and an IOPTE carries no
        ///    CPU permission bits (Figure 5.8).
        ///  - page 76: the CPU flush types "remove the PTEs and PTPs", and page 94: the IOMMU
        ///    address flush removes only IOPTEs. If either lookup used the other kind of entry, a
        ///    changed page table could leave an entry that the matching flush cannot remove.
        ///  - Figure 5.8: bit 5 of the data word tells a PTE from an IOPTE, and the TRCR IL bit
        ///    keeps IOPTEs apart "preventing the displacement of application PTEs by I/O activity"
        ///    (page 65).
        /// Measured on the SS5 PROM: its CPU page table and its IOPTE for VA 0xFFED9000 both give
        /// physical page 0x01FAC000, so the PROM gives the same result under either rule.
        /// </para>
        /// </remarks>
        private int FindPte(uint va, int asi, int context)
        {
            bool supervisor = asi == AsiSupervisorInstruction || asi == AsiSupervisorData;
            uint ctxTag = (uint)context << UpperContextShift;
            for (int i = 0; i < TlbEntries; i++)
            {
                ref TlbEntry e = ref _tlb[i];
                if ((e.Upper & UpperValid) == 0 || (e.Lower & LowerPtp) != 0)
                {
                    continue;
                }
                uint mask = LevelMask(e.Upper & UpperLevelMask, i);
                if (((e.Upper ^ va) & mask) != 0)
                {
                    continue;
                }
                if ((e.Lower & LowerIo) != 0)
                {
                    continue;
                }
                if ((e.Upper & UpperContextMask) == ctxTag || (supervisor && (e.Lower & LowerSupervisor) != 0))
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// The entry a TLB load replaces: the TLB Replacement Counter, under the TRCR's WP, IL and PL rules (pages 65, 89, 90).
        /// </summary>
        /// <param name="isPtp">
        /// True for a PTP load.
        /// </param>
        /// <param name="ptpLevel">
        /// The PTP's level, 0 to 2.
        /// </param>
        /// <remarks>
        /// With PL set for the PTP's level, the PTP goes to entry 0, 1 or 2 for level 0, 1 or 2
        /// (Figure 5.1, page 66). Otherwise the entry is the counter, which runs from 0 to WP
        /// (<see cref="ReplacementCounter"/>). Two rules the manual does not give throw: what WP
        /// holds before software writes it, and which of entries 3 to 5 a PTE uses when PL keeps
        /// 0 to 2.
        /// </remarks>
        private int ReplacementSlot(bool isPtp, int ptpLevel)
        {
            uint ptpLock = (_trcrFields & TrcrPtpLockMask) >> 14;
            if (isPtp && (ptpLock & (1u << ptpLevel)) != 0)
            {
                return ptpLevel;
            }
            if (!_wrapPointWritten)
            {
                throw new NotSupportedException(
                    "microSPARC-II MMU: TLB replacement before software wrote the TRCR. The reset value of WP (TRCR 12:7) is not given (page 89).");
            }
            if (ptpLock != 0)
            {
                throw new NotSupportedException(
                    "microSPARC-II MMU: TLB replacement with PL set. Which of entries 3 to 5 the MMU uses for a PTE then is not given (page 90).");
            }
            return (int)ReplacementCounter;
        }

        /// <summary>
        /// The TLB Replacement Counter some clocks after it was written, with a wrap-around point
        /// below 63.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Page 65: the counter "is incremented by one during each CPU clock cycle", and WP
        /// "defines the counter roll-over point. This effectively locks down entries beyond the
        /// roll-over point". Neither page says whether entry WP itself is still replaced.
        /// ASSUMPTION (BUGS.md), derived from page 89: the counter runs from 0 to WP inclusive.
        /// The IL text there says entries locked by WP "should be manually placed above entry 48,
        /// and the WP set to 47-(63-old WP setting)"; with nothing locked (WP 63) that gives WP 47,
        /// and IL keeps PTEs out of entries 48 to 63 only if entry 47 is still in use.
        /// </para>
        /// <para>
        /// A counter written above WP counts on and reaches 0 only when the 6-bit count turns over.
        /// Whether it is reset at WP on the way is not stated, so a value asked for in that window
        /// throws.
        /// </para>
        /// </remarks>
        /// <param name="start">
        /// The counter value written to the TRCR.
        /// </param>
        /// <param name="elapsed">
        /// CPU clocks since the write.
        /// </param>
        /// <param name="wrapPoint">
        /// WP, 1 to 62.
        /// </param>
        /// <returns>
        /// The counter value.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// The counter was written above WP and has not turned over yet.
        /// </exception>
        internal static uint CounterUnderWrapPoint(uint start, long elapsed, uint wrapPoint)
        {
            long period = wrapPoint + 1;
            if (start <= wrapPoint)
            {
                long toWrapPoint = wrapPoint - start;
                return elapsed <= toWrapPoint
                    ? (uint)(start + elapsed)
                    : (uint)((elapsed - toWrapPoint - 1) % period);
            }
            long toTurnOver = 64 - start;
            if (elapsed < toTurnOver)
            {
                throw new NotSupportedException(
                    $"microSPARC-II MMU: the TLB replacement counter was written as {start}, above WP = {wrapPoint}, and has not turned over yet; " +
                    "whether it is reset at WP on the way is not given (pages 65, 89).");
            }
            return (uint)((elapsed - toTurnOver) % period);
        }

        private void LoadPte(int index, uint va, int context, uint pte, int level)
        {
            uint levelCode = level == 3 ? LevelPage : level == 2 ? LevelSegment : LevelRegion;
            uint dataLevel = level == 3 ? DataLevel3 : level == 2 ? DataLevel2 : DataLevel1;
            uint acc = (pte >> PteAccessShift) & 7u;
            ref TlbEntry e = ref _tlb[index];
            e.Upper = (va & UpperVaMask) | ((uint)context << UpperContextShift) | UpperValid | levelCode;
            e.Lower = LowerTagForAccess(acc) | ((pte & PteModified) != 0 ? LowerModified : 0u);
            // Bit 5 is "set to one by hardware indicating that every PTE in the TLB has been referenced" (page 70).
            e.Data = (dataLevel << DataLevelShift) | (pte & PteStoredMask) | PteReferenced;
            // The entry may have held a virtually tagged level-2 PTP; a PTE in its place is no PTP
            // of any kind, or the next VP walk would take this data word for a level-2 PTP.
            e.VirtualPtp2 = false;
        }

        /// <summary>
        /// Loads a PTP read by the walk, keyed by its table entry's physical address (page 118).
        /// </summary>
        /// <remarks>
        /// The data word's level is 000, 100 or 110 for a level 0, 1 or 2 PTP (Table 14). The tag's
        /// level code is 111: "the Level field in a PTP tag is always set to 0x7" (page 70).
        /// CONFLICT page 67: there PTPs have level 000. Only an ASI 6 read of the tag shows the
        /// difference; the lookup keys a PTP by its physical tag and the PTP bit.
        /// </remarks>
        private void LoadPtp(int index, uint entryAddress, uint ptp, int level)
        {
            uint dataLevel = level == 2 ? DataLevel2 : level == 1 ? DataLevel1 : 0u;
            ref TlbEntry e = ref _tlb[index];
            e.Upper = PtpUpperTag(entryAddress);
            e.Lower = LowerPtp;
            e.Data = (dataLevel << DataLevelShift) | (ptp & PtpMask);
            // Physically tagged: clear what a virtually tagged level-2 PTP left in this entry.
            e.VirtualPtp2 = false;
        }

        /// <summary>
        /// Loads a level-2 PTP with a virtual tag: the context and VA index 1 and index 2 (VA[31:18],
        /// page 114).
        /// </summary>
        /// <remarks>
        /// The data word is as for any level-2 PTP (Table 14). The tag's bit layout is not given,
        /// so the key is kept in the model's own fields and the upper tag holds only V.
        /// </remarks>
        private void LoadVirtualPtp2(int index, uint va, int context, uint ptp)
        {
            ref TlbEntry e = ref _tlb[index];
            e.Upper = UpperValid;
            e.Lower = LowerPtp;
            e.Data = (DataLevel2 << DataLevelShift) | (ptp & PtpMask);
            e.VirtualPtp2 = true;
            e.VirtualKey = va & VirtualPtp2VaMask;
            e.VirtualContext = context;
        }

        /// <summary>
        /// Index of the virtually tagged level-2 PTP for the context and VA[31:18], or -1 (page 114).
        /// </summary>
        private int FindVirtualPtp2(uint va, int context)
        {
            uint key = va & VirtualPtp2VaMask;
            for (int i = 0; i < TlbEntries; i++)
            {
                ref TlbEntry e = ref _tlb[i];
                if ((e.Upper & UpperValid) != 0 && e.VirtualPtp2 && e.VirtualKey == key && e.VirtualContext == context)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// Throws when the TLB holds a level-2 PTP of the kind VP does not now select: "The TLB
        /// should be flushed after setting, or resetting this bit to avoid mixing physically
        /// tagged level2 PTPs and virtually tagged level2 PTPs" (page 89). What a walk does with
        /// both kinds present is not given.
        /// </summary>
        private void CheckNoMixedPtp2(bool virtualPtp2)
        {
            for (int i = 0; i < TlbEntries; i++)
            {
                ref TlbEntry e = ref _tlb[i];
                if ((e.Upper & UpperValid) == 0 || (e.Lower & LowerPtp) == 0)
                {
                    continue;
                }
                bool level2 = (e.Data >> DataLevelShift) == DataLevel2;
                if (level2 && e.VirtualPtp2 != virtualPtp2)
                {
                    throw new NotSupportedException(
                        $"microSPARC-II MMU: a table walk with TRCR VP {(virtualPtp2 ? "set" : "clear")} meets TLB entry {i}, a " +
                        $"{(e.VirtualPtp2 ? "virtually" : "physically")} tagged level-2 PTP. Page 89 says to flush the TLB after changing VP; " +
                        "what the walk does with both kinds present is not given.");
                }
            }
        }

        /// <summary>
        /// The upper tag of a PTP entry: PA[27:8] in bits 31:12, PA[7:2] in bits 11:6, V set, level 111 (page 118, page 70).
        /// </summary>
        /// <remarks>
        /// CONFLICT page 67 says the tag holds PA[26:8]. Page 118 (the diagnostic format) is
        /// followed: the context table and the page tables lie anywhere in PA[27:0] (page 83).
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint PtpUpperTag(uint entryAddress)
        {
            return ((entryAddress & 0x0FFF_FF00u) << 4) | ((entryAddress & 0xFCu) << 4) | UpperValid | LevelNone;
        }

        /// <summary>
        /// The page table level (Table 23) a Table 16 level code stands for.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int TableLevel(uint levelCode) => levelCode == LevelPage ? 3 : levelCode == LevelSegment ? 2 : 1;

        /// <summary>
        /// PA[30:12] from the PPN (Table 40), the VA bits below the mapped size passed through.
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
        /// Physical address of the next-level entry: the PTP is PA[30:8] of the table (Figure 5.5), indexed by the VA (Figure 5.34).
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

        /// <summary>
        /// Flush types 0 to 3: remove the valid PTEs that match, and every PTP when <paramref name="removePtps"/> is set (Table 17).
        /// </summary>
        /// <remarks>
        /// A PTE matches when its context tag equals <paramref name="context"/> or its ACC is 6 or 7,
        /// and (when <paramref name="compareVa"/>) its tag equals the address in the bits of
        /// <paramref name="vaMask"/>.
        /// ASSUMPTION: a PTE that maps more than the flush compares (a region PTE under a page
        /// flush, for example) is removed when it maps the flushed address; Table 17 does not say.
        /// Removing it is safe: the next access reads it from the page tables again.
        /// An IOPTE stays: these flushes remove "the PTEs and PTPs" (page 76), and IOPTEs have a
        /// flush of their own (5.7.4, page 94).
        /// </remarks>
        private void FlushMatching(uint va, uint vaMask, uint context, bool compareVa, bool removePtps)
        {
            uint ctxTag = context << UpperContextShift;
            for (int i = 0; i < TlbEntries; i++)
            {
                ref TlbEntry e = ref _tlb[i];
                if ((e.Upper & UpperValid) == 0)
                {
                    continue;
                }
                if ((e.Lower & LowerPtp) != 0)
                {
                    if (removePtps)
                    {
                        e = default;
                    }
                    continue;
                }
                if ((e.Lower & LowerIo) != 0)
                {
                    continue;
                }
                bool contextOk = (e.Upper & UpperContextMask) == ctxTag || ((e.Data >> PteAccessShift) & 7u) >= 6;
                if (!contextOk)
                {
                    continue;
                }
                if (compareVa)
                {
                    uint entryMask = LevelMask(e.Upper & UpperLevelMask, i);
                    if (((e.Upper ^ va) & vaMask & entryMask) != 0)
                    {
                        continue;
                    }
                }
                e = default;
            }
        }

        /// <summary>
        /// Maps FT to <see cref="TranslationFault"/> and, for a live access, records the fault (Tables 25, 28).
        /// </summary>
        private bool Fail(int ft, int level, int at, uint va, AccessKind kind, bool live, out TranslationFault fault)
        {
            // Page 117: the MMU signals instruction and data access errors and exceptions.
            // ASSUMPTION (BUGS.md): a translation error (FT 4) is the access ERROR and invalid
            // address, protection and privilege the access EXCEPTION, as in the microSPARC-I's
            // Table 10.1; the microSPARC-II manual names the four traps but no such table was found.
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
                if (NoFault)
                {
                    FaultsWhileNoFault++;
                }
            }
            return false;
        }

        /// <summary>
        /// Latches a fault into the SFSR (and, for a data or translation fault, the SFAR) by the overwrite rules of Table 28.
        /// </summary>
        /// <remarks>
        /// A new fault of a lower class than the pending one does not overwrite it; the same class
        /// overwrites and sets OW; a higher class overwrites and clears OW. The SFAR holds the
        /// address "of any data fault or translation reported in the SFSR" (page 87).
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

        // ── Nested types ─────────────────────────────────────────────────

        /// <summary>
        /// The result of a DVMA translation (<see cref="TranslateIo"/>).
        /// </summary>
        /// <remarks>
        /// Every result but Translated returns an SBus error acknowledge to the master (page 198).
        /// </remarks>
        public enum IoTranslation
        {
            /// <summary>
            /// The address was translated.
            /// </summary>
            Translated,

            /// <summary>
            /// VA[31:X+1] are not all ones for the IOCR range (page 115).
            /// </summary>
            OutOfRange,

            /// <summary>
            /// The IOPTE in memory has V clear.
            /// </summary>
            Invalid,

            /// <summary>
            /// A write to a page whose IOPTE has W clear.
            /// </summary>
            WriteProtected,
        }

        /// <summary>
        /// One TLB entry: the upper tag (Figure 5.35), the lower tag (Figure 5.36) and the data word (Figures 5.4, 5.6, 5.8).
        /// </summary>
        private struct TlbEntry
        {
            public uint Upper;
            public uint Lower;
            public uint Data;
            // A level-2 PTP loaded with TRCR VP set: its tag is the context and VA[31:18] (page
            // 114). The hardware's bit layout for that tag is not given, so the key is kept here.
            public bool VirtualPtp2;
            public uint VirtualKey;
            public int VirtualContext;
        }
    }
}
