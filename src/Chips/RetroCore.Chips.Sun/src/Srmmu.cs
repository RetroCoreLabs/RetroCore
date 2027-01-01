//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;

namespace RetroCore.Chips.Sun
{
    /*
        SPARC Reference MMU.

        Sources, with the page numbers printed in them:
          V8      "The SPARC Architecture Manual, Version 8", SPARC International, Appendix H (pages 241 to
                  259) and Appendix I (pages 261 to 267).
          Viking  "The Viking Microprocessor (T.I. TMS390Z50) User Documentation", Sun part 800-4510-02,
                  Revision 2.00 of November 1, 1990. Only what the SuperSPARC does in its own way.

        The tables (V8 H.3, pages 242 to 249). An address leads through up to four words in memory:

          level  table                entries  index        a PTE here maps (Table H-1, page 249)
            0    Context Table                 context       4 GB
            1    Level-1 Page Table     256    VA[31:24]    16 MB
            2    Level-2 Page Table      64    VA[23:18]   256 KB
            3    Level-3 Page Table      64    VA[17:12]     4 KB

          Each word is, by its ET field in bits 1:0 (page 247):
            0  invalid
            1  Page Table Descriptor (PTD): bits 31:2 are PA[35:6] of the next table (Figure H-7)
            2  Page Table Entry (PTE): PPN 31:8, C 7, M 6, R 5, ACC 4:2 (Figure H-8)
            3  reserved

        What stands between the processor and the tables:
          - Here, 256 places for translations of 4 KB pages, one for each value of VA[19:12]. They take the
            part of the Page Descriptor Cache (PDC, page 244). How many entries a PDC has, and which one goes,
            is left to each chip, and no register shows it.
          - On the SuperSPARC its real TLB of 64 entries as well (DescriptorCache). A place here then only
            saves looking the TLB up again, and ends when the TLB entry it came from is replaced or loses
            its used mark (Viking pages 88 and 89).

        What is not built:
          - An external bus error while an entry is read from a table (V8 page 257, FT 4 with the EBE field).
            PhysicalReadUInt32 has no way to tell of one.
          - Tables above the first 4 GB: PTD bits 31:28 are PA[35:32], and PhysicalReadUInt32 takes 32 address
            bits. A program that comes to such a table stops the run with a NotSupportedException.
          - No Fault (NF, V8 page 253): the fault is put in the registers and counted, and Translate returns
            false whatever NF is. Whether the processor traps is for the caller
            (SuperSparcMmu.FaultTraps).
          - The diagnostic registers (Tables H-6 and H-7, page 255), which are only a suggestion.
    */

    /// <summary>
    /// The SPARC Reference MMU: three levels of page tables in memory behind a context table, the access check, the five MMU registers, probe and flush.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The SPARC Architecture Manual, Version 8, Appendix H. The MMU has no bus of its own: the machine gives it
    /// <see cref="PhysicalReadUInt32"/> and <see cref="PhysicalWriteUInt32"/> to reach the tables, and sends ASI 3
    /// (flush and probe) and ASI 4 (registers) to <see cref="Flush"/>, <see cref="Probe"/>,
    /// <see cref="ReadControlRegister"/> and <see cref="WriteControlRegister"/>.
    /// </para>
    /// <para>
    /// <see cref="SuperSparcMmu"/> uses it for the table walk and connects its TLB.
    /// </para>
    /// </remarks>
    public sealed partial class Srmmu : IAddressTranslator, IProgramNumberSource
    {
        // ── MMU Control Register (V8 Figure H-10, page 253) ─────────────
        private const uint ControlEnable = 1u << 0;            // E
        private const uint ControlNoFault = 1u << 1;           // NF

        // ── Register numbers, VA[31:8] (V8 Table H-5, page 253) ─────────
        private const uint RegisterControl = 0;
        private const uint RegisterContextTablePointer = 1;
        private const uint RegisterContext = 2;
        private const uint RegisterFaultStatus = 3;
        private const uint RegisterFaultAddress = 4;

        // ── Entry Type, bits 1:0 of every table word (V8 page 247) ──────
        private const uint EntryTypeMask = 3u;
        private const uint EntryInvalid = 0u;
        private const uint EntryPtd = 1u;
        private const uint EntryPte = 2u;

        // ── Page Table Entry (V8 Figure H-8, page 247) ──────────────────
        private const int PteAccessShift = 2;                  // ACC, bits 4:2
        private const uint PteReferenced = 1u << 5;            // R
        private const uint PteModified = 1u << 6;              // M
        private const uint PteCacheable = 1u << 7;             // C
        private const uint PtePageNumber = 0xFFFF_FF00u;       // PPN, PA[35:12]
        private const int FirstSupervisorAccess = 6;           // ACC 6 and 7: a supervisor page (page 249)

        private const int PageLevel = 3;                       // the level of the entry of one 4 KB page

        // ── Fault Status Register (V8 Figure H-13, page 256) ────────────
        private const uint FaultOverwrite = 1u << 0;           // OW
        private const uint FaultAddressValid = 1u << 1;        // FAV
        private const int FaultTypeShift = 2;                  // FT, bits 4:2
        private const int FaultAccessShift = 5;                // AT, bits 7:5
        private const int FaultLevelShift = 8;                 // L, bits 9:8

        // FT (V8 page 257).
        private const int FaultNone = 0;
        private const int FaultInvalidAddress = 1;
        private const int FaultProtection = 2;
        private const int FaultPrivilege = 3;
        private const int FaultTranslation = 4;
        private const int FaultAccessBus = 5;

        // AT (V8 page 257): what each of its three bits says.
        private const int AccessSupervisor = 1;
        private const int AccessInstructionSpace = 2;
        private const int AccessStore = 4;

        // The classes of faults (V8 page 256). One with a higher number takes the register from one with a
        // lower number, never the other way round.
        private const int ClassNone = 0;
        private const int ClassInstruction = 1;
        private const int ClassData = 2;
        private const int ClassTranslation = 3;

        // The bits of the External Bus Error field that the SuperSPARC puts elsewhere than beside a fault
        // type (Viking pages 102 and 103): SB, a store buffer error, and CS, a control space error.
        internal const uint FsrStoreBufferError = 1u << 15;
        private const uint FsrControlSpaceError = 1u << 16;

        // ── ASIs (V8 Table I-1, page 263) ───────────────────────────────
        private const int AsiUserInstruction = 0x08;
        private const int AsiSupervisorData = 0x0B;

        private const uint PageOffsetMask = 0xFFFu;

        // The SuperSPARC's Context Register has 16 bits (Viking page 99). V8 leaves the highest number to the
        // chip: one less than a power of two (page 255).
        private const uint ContextNumberLimit = 0xFFFFu;

        // ── The places for translations ─────────────────────────────────
        private const int KeptCount = 256;
        // KeptTranslation.Rights: bit n says that an access with AT n needs nothing more. C and PA[35:32] stand above.
        private const uint RightsOfStores = 0xF0u;
        private const int RightsCacheableShift = 8;
        private const uint RightsCacheable = 1u << RightsCacheableShift;
        private const int RightsSpaceShift = 12;

        // The VA bits that lie inside what an entry maps, by its level (V8 Table H-1, page 249).
        private static readonly uint[] s_offsetMaskByLevel = { 0xFFFF_FFFFu, 0x00FF_FFFFu, 0x0003_FFFFu, PageOffsetMask };

        // For each ACC the accesses it allows, bit n for AT n.
        private static readonly byte[] s_allowedByAccess = BuildAllowedAccesses();

        private readonly KeptTranslation[] _kept = new KeptTranslation[KeptCount];
        private readonly TablePages _tablePages = new TablePages();
        private bool _anyKept;
        private bool _tlbEnabled = true;

        // The fault held in FaultStatus is known to come from a load or store. A load of ASI 8 or 9 has the AT of a
        // fetch (V8 page 256), and its fault is a data access fault all the same.
        private bool _heldFaultIsNoFetch;

        /// <summary>
        /// The Control Register (V8 Figure H-10, page 253): E in bit 0, NF in bit 1, PSO in bit 7.
        /// </summary>
        /// <remarks>
        /// All 32 bits are kept as written. What IMPL, VER and SC hold is the matter of each chip.
        /// </remarks>
        public uint ControlRegister;

        /// <summary>
        /// The Context Table Pointer Register (V8 Figure H-11, page 254): bits 31:2 are PA[35:6] of the Context Table.
        /// </summary>
        public uint ContextTablePointer;

        /// <summary>
        /// The Context Register (V8 Figure H-12, page 255): the number of the address space in use.
        /// </summary>
        public uint ContextNumber;

        /// <summary>
        /// The Fault Status Register (V8 Figure H-13, page 256). Reading this field does not clear it; a load from
        /// ASI 4 does (<see cref="ReadControlRegister"/>).
        /// </summary>
        public uint FaultStatus;

        /// <summary>
        /// The Fault Address Register (V8 Figure H-14, page 258): the virtual address of the fault in <see cref="FaultStatus"/>.
        /// </summary>
        public uint FaultAddress;

        /// <summary>
        /// Reads a word of the page tables from physical memory. The machine sets it.
        /// </summary>
        public PhysicalWordRead? PhysicalReadUInt32;

        /// <summary>
        /// Reads a word of physical memory for the debugger, with no effect on the machine. Without it
        /// <see cref="PhysicalReadUInt32"/> is used.
        /// </summary>
        public PhysicalWordRead? PhysicalPeekUInt32;

        /// <summary>
        /// Writes a page table entry back to physical memory when its R or M bit is set. The machine sets it.
        /// </summary>
        public PhysicalWordWrite? PhysicalWriteUInt32;

        /// <summary>
        /// The TLB of the SuperSPARC, which then answers before the tables are walked, or null.
        /// </summary>
        internal SuperSparcTlb? DescriptorCache;

        /// <summary>
        /// The caches that remember lines by virtual address, or null. They hear of every translation that ends here.
        /// </summary>
        internal SuperSparcCaches? RememberedLines;

        /// <summary>
        /// Counts the changes that can give any fetch or load another translation. A new translation for one page is not
        /// counted: <see cref="RememberedLines"/> then forgets the lines of that page.
        /// </summary>
        internal int TranslationGeneration;

        /// <summary>
        /// The CPU's window on the blocks it fetches from. <see cref="SuperSparcCachePath"/> opens it; each change of the
        /// translations closes it.
        /// </summary>
        internal readonly InstructionWindow FetchWindow = new InstructionWindow(manyBlocks: true);

        // Accesses answered from the places here, and those the SuperSPARC's cache path answers itself. What the CPU
        // takes from its windows is counted there (WindowReads), and taken off here at a reset.
        internal long _tlbHits;

        // Accesses that had to go on to the SuperSPARC's TLB or to the tables, and stores the cache path answers itself.
        // WindowStores are counted apart, as WindowReads are.
        internal long _tlbMisses;

        /// <summary>
        /// The number of flushes asked for.
        /// </summary>
        public long TlbFlushes;

        /// <summary>
        /// The number of stores to the Control Register with NF set.
        /// </summary>
        public long NoFaultWrites;

        /// <summary>
        /// The number of faults that came while NF was set, on any ASI.
        /// </summary>
        public long FaultsWhileNoFault;

        /// <summary>
        /// The number of times a write to a page of the tables ended all translations held here.
        /// </summary>
        public long TlbSnoopFlushes;

        /// <summary>
        /// Above 0 while the MMU itself writes a page table entry: <see cref="OnBusWrite"/> then does nothing.
        /// </summary>
        internal int _suppressSnoop;

        /// <summary>
        /// Reads a word of physical memory.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        public delegate uint PhysicalWordRead(uint address);

        /// <summary>
        /// Writes a word of physical memory.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        public delegate void PhysicalWordWrite(uint address, uint value);

        /// <summary>
        /// Creates an MMU that is switched off, with all registers 0.
        /// </summary>
        public Srmmu()
        {
        }

        /// <inheritdoc/>
        // The processor tells of its accesses itself; the interface asks for the event, which is never raised here.
        public event MemoryAccessedHandler? VirtualMemoryAccessed
        {
            add { }
            remove { }
        }

        /// <summary>
        /// The accesses answered without a look at the SuperSPARC's TLB or the tables, since the last reset. Those the CPU took
        /// from its fetch window or data window are among them.
        /// </summary>
        public long TlbHits => _tlbHits + WindowReads;

        /// <summary>
        /// The other translated accesses since the last reset.
        /// </summary>
        /// <remarks>
        /// On the SuperSPARC these are all stores too, for each of them belongs to its TLB.
        /// </remarks>
        public long TlbMisses => _tlbMisses + WindowStores;

        /// <summary>
        /// True while addresses are translated: the E bit (V8 page 254).
        /// </summary>
        public bool IsEnabled => (ControlRegister & ControlEnable) != 0;

        /// <summary>
        /// True while the NF bit is set (V8 page 253).
        /// </summary>
        public bool NoFault => (ControlRegister & ControlNoFault) != 0;

        /// <summary>
        /// The name shown in lists and traces.
        /// </summary>
        public string Name { get; set; } = "SPARC Reference MMU";

        /// <inheritdoc/>
        public uint HighestProgramNumber => ContextNumberLimit;

        /// <summary>
        /// Whether translations are held here between accesses. When <c>false</c>, each access goes to the SuperSPARC's TLB if
        /// there is one, or else to the tables.
        /// </summary>
        public bool TlbEnabled
        {
            get => _tlbEnabled;
            set
            {
                _tlbEnabled = value;
                ForgetTranslations();
            }
        }

        private long WindowReads => FetchWindow.Fetches + (RememberedLines?.DataWindow.Loads ?? 0);

        private long WindowStores => RememberedLines?.DataWindow.Stores ?? 0;

        /// <inheritdoc/>
        public bool TryGetProgramNumber(out uint number)
        {
            number = ContextNumber;
            return IsEnabled;
        }

        /// <summary>
        /// Puts the MMU in the state it has when the machine is switched on: off, all registers 0, no translation held.
        /// </summary>
        /// <remarks>
        /// The reset of V8 (page 259) clears E and PSO and leaves the rest. Here the reset of the machine stands for
        /// power-on, where the other registers have no value of their own. The counters go to 0 too.
        /// </remarks>
        public void Reset()
        {
            ControlRegister = 0;
            ContextTablePointer = 0;
            ContextNumber = 0;
            FaultStatus = 0;
            FaultAddress = 0;
            _heldFaultIsNoFetch = false;
            ForgetTranslations();
            _tlbHits = -WindowReads;
            _tlbMisses = -WindowStores;
            TlbFlushes = 0;
            TlbSnoopFlushes = 0;
            NoFaultWrites = 0;
            FaultsWhileNoFault = 0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// V8 pages 245 to 249 and 259. A fault is put in the fault registers. <see cref="TranslationFault"/> has no value
        /// for a translation error (FT 4): it comes as <see cref="TranslationFault.PageFault"/>, as an invalid address does,
        /// and FT tells them apart.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            return TranslateCacheable(virtualAddr, kind, sideChannel, out physicalAddr, out space, out _, out fault);
        }

        /// <summary>
        /// The translation of <see cref="Translate"/>, with the C bit of the page table entry.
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
        /// The C bit (V8 Figure H-8, page 248). <c>false</c> while the MMU is off: "all virtual addresses are
        /// non-cacheable" (page 254).
        /// </param>
        /// <param name="fault">
        /// Why the access is refused, or <see cref="TranslationFault.None"/>.
        /// </param>
        /// <returns>
        /// <c>false</c> when the access is refused.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TranslateCacheable(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out bool cacheable, out TranslationFault fault)
        {
            if ((ControlRegister & ControlEnable) == 0)
            {
                // V8 page 254: the address passes through, and PA[35:32] are zero.
                physicalAddr = virtualAddr;
                space = 0;
                cacheable = false;
                fault = TranslationFault.None;
                return true;
            }
            int access = AccessType(kind, sideChannel);
            ref KeptTranslation kept = ref PlaceOf(virtualAddr);
            if (Holds(in kept, virtualAddr, access))
            {
                _tlbHits++;
                uint rights = kept.Rights;
                physicalAddr = kept.Frame | (virtualAddr & PageOffsetMask);
                space = (int)(rights >> RightsSpaceShift);
                cacheable = (rights & RightsCacheable) != 0;
                fault = TranslationFault.None;
                return true;
            }
            return LookUp(virtualAddr, kind, access, out physicalAddr, out space, out cacheable, out fault);
        }

        /// <summary>
        /// The translation of a fetch from a cacheable page, when it is held here and the page may be fetched from. Nothing
        /// changes and nothing is counted.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="asi">
        /// 0x08 or 0x09.
        /// </param>
        /// <param name="physicalAddr">
        /// PA bits 31:0.
        /// </param>
        /// <param name="space">
        /// PA bits 35:32.
        /// </param>
        /// <returns>
        /// <c>false</c> when <see cref="Translate"/> has to answer.
        /// </returns>
        internal bool TryHeldFetchTranslation(uint virtualAddr, int asi, out uint physicalAddr, out int space)
        {
            ref KeptTranslation kept = ref PlaceOf(virtualAddr);
            if (!IsEnabled
                || !Holds(in kept, virtualAddr, AccessType(AccessKind.InstructionFetch, asi))
                || (kept.Rights & RightsCacheable) == 0)
            {
                physicalAddr = 0;
                space = 0;
                return false;
            }
            physicalAddr = kept.Frame | (virtualAddr & PageOffsetMask);
            space = (int)(kept.Rights >> RightsSpaceShift);
            return true;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// From the tables in memory, with the access check of <see cref="Translate"/>. Nothing in the MMU or in the tables
        /// changes. A table above the first 4 GB gives <see cref="TranslationFault.BusError"/>.
        /// </remarks>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            uint context = contextOverride < 0 ? ContextNumber : (uint)contextOverride;
            return Look(virtualAddr, kind, sideChannel, context, out physicalAddr, out space, out _, out fault);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// As <see cref="TranslateAtContext"/>, in the current context.
        /// </remarks>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            return Look(virtualAddr, kind, sideChannel, ContextNumber, out physicalAddr, out space, out _, out fault);
        }

        /// <summary>
        /// A probe, a load from ASI 3 (V8 pages 249 to 252).
        /// </summary>
        /// <param name="probeAddress">
        /// The load address (Figure H-9, page 249): the address probed in bits 31:12, the type in bits 11:8.
        /// </param>
        /// <returns>
        /// The word Table H-4 (page 252) names, or 0.
        /// </returns>
        /// <remarks>
        ///  - Types 0 page, 1 segment, 2 region and 3 context ask for the word at level 3, 2, 1 and 0. A
        ///    reserved word gives 0, and so does a PTD at level 3.
        ///  - Type 4 entire asks for the PTE at any level; what is no PTE gives 0.
        ///  - Types 5 to 0xF are undefined. They give 0 here and read no memory.
        /// The words come from memory. R is not set, which page 252 leaves open for type 4, and the fault registers stay:
        /// only a memory error would change them (page 251).
        /// </remarks>
        public uint Probe(uint probeAddress)
        {
            const uint TypeEntire = 4;
            uint type = (probeAddress >> 8) & 0xF;
            if (type > TypeEntire)
            {
                return 0;
            }
            int wanted = type == TypeEntire ? PageLevel : PageLevel - (int)type;
            uint entry = Descend(Reader(), probeAddress, ContextNumber, wanted, out int level, out _);
            uint entryType = entry & EntryTypeMask;
            if (type == TypeEntire)
            {
                return entryType == EntryPte ? entry : 0;
            }
            // Anything but a PTD above the level asked for ends the walk there, and the answer is 0.
            if (level != wanted)
            {
                return 0;
            }
            bool answers = entryType == EntryPte || entryType == EntryInvalid || (entryType == EntryPtd && level != PageLevel);
            return answers ? entry : 0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// V8 pages 250 and 251. "It may remove more than one PTE or PTD, as long as it removes the indicated one." A flush by
        /// address takes the page, and the whole segment or region when the address is the first one of a segment or a
        /// region: that is how a machine hands on the types 1 and 2, and the address alone does not tell them from a page flush.
        /// The tables keep no PTD here, so the PTD rules of Table H-3 have nothing to remove. The TLB of the SuperSPARC
        /// has its own demap (<see cref="SuperSparcMmu.Demap"/>).
        /// </remarks>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            TlbFlushes++;
            switch (scope)
            {
                case FlushScope.ByContext:
                    ForgetContext((uint)context);
                    break;
                case FlushScope.ByVirtualAddress:
                    ForgetAddress(virtualAddr);
                    break;
                default:
                    ForgetTranslations();
                    return;
            }
            TranslationsChanged();
        }

        /// <summary>
        /// A load from ASI 4, the MMU registers (V8 Table H-5, page 253).
        /// </summary>
        /// <param name="virtualAddr">
        /// The load address. Bits 31:8 name the register, bits 7:0 are not used.
        /// </param>
        /// <returns>
        /// The register; 0 for an address the table lists as reserved or unassigned.
        /// </returns>
        /// <remarks>
        /// "Reading the Fault Status Register clears it" (page 258). The Fault Address Register stays.
        /// </remarks>
        public uint ReadControlRegister(uint virtualAddr)
        {
            uint register = virtualAddr >> 8;
            uint value = RegisterValue(register);
            if (register == RegisterFaultStatus)
            {
                SetFaultStatus(0);
            }
            return value;
        }

        /// <summary>
        /// A store to ASI 4, the MMU registers (V8 Table H-5, page 253).
        /// </summary>
        /// <param name="virtualAddr">
        /// The store address. Bits 31:8 name the register, bits 7:0 are not used.
        /// </param>
        /// <param name="value">
        /// The value stored.
        /// </param>
        /// <remarks>
        /// Stores to the Fault Status Register and the Fault Address Register are ignored (page 258), and so are those to
        /// an address the table lists as reserved or unassigned.
        /// </remarks>
        public void WriteControlRegister(uint virtualAddr, uint value)
        {
            switch (virtualAddr >> 8)
            {
                case RegisterControl:
                    ControlRegister = value;
                    if ((value & ControlNoFault) != 0)
                    {
                        NoFaultWrites++;
                    }
                    TranslationsChanged();
                    return;
                case RegisterContextTablePointer:
                    ContextTablePointer = value;
                    ForgetTranslations();
                    return;
                case RegisterContext:
                    // Translations stay, each with the number of its context: "the SPARC Reference MMU can retain
                    // translations for several process address spaces at the same time" (page 246).
                    ContextNumber = value;
                    TranslationsChanged();
                    return;
                default:
                    return;
            }
        }

        /// <summary>
        /// Hears of each access on the bus, and ends all translations held here when a page is written that their tables lie in.
        /// </summary>
        /// <param name="address">
        /// PA bits 31:0.
        /// </param>
        /// <param name="space">
        /// PA bits 35:32.
        /// </param>
        /// <param name="value">
        /// The byte; not used.
        /// </param>
        /// <param name="isWrite">
        /// Whether it is a write.
        /// </param>
        /// <param name="deviceName">
        /// The device; not used.
        /// </param>
        /// <param name="accessType">
        /// The nature of the access; not used.
        /// </param>
        /// <remarks>
        /// V8 asks no MMU to do this: a program that changes a table flushes. The machine connects it for programs that do
        /// not.
        /// </remarks>
        public void OnBusWrite(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
        {
            if (!isWrite || space != 0 || _suppressSnoop != 0 || !_tablePages.Has(address))
            {
                return;
            }
            TlbSnoopFlushes++;
            ForgetTranslations();
        }

        /// <summary>
        /// Ends all that is remembered of the translations outside this class: the fetch window, the data window and the
        /// lines of the caches. The translations held here stay.
        /// </summary>
        internal void TranslationsChanged()
        {
            TranslationGeneration++;
            FetchWindow.Close();
            RememberedLines?.DataWindow.Close();
        }

        /// <summary>
        /// Ends every translation held here, and all that is remembered of them.
        /// </summary>
        internal void ForgetTranslations()
        {
            if (_anyKept)
            {
                Array.Clear(_kept, 0, KeptCount);
                _anyKept = false;
            }
            _tablePages.Clear();
            TranslationsChanged();
        }

        /// <summary>
        /// Ends the translation held here for one page, and the lines remembered by it.
        /// </summary>
        /// <param name="page">
        /// VA bits 31:12.
        /// </param>
        internal void ForgetTranslationOfPage(uint page)
        {
            ref KeptTranslation kept = ref _kept[page & (KeptCount - 1)];
            if (kept.Tag == ((page << 12) | PageOffsetMask))
            {
                kept = default;
            }
            RememberedLines?.ForgetLinesOfPage(page);
        }

        /// <summary>
        /// Notes the bus error that answered a translated or bypassed access of the SuperSPARC (FT 5, V8 page 257).
        /// </summary>
        /// <param name="va">
        /// The address of the access.
        /// </param>
        /// <param name="kind">
        /// Read, write or instruction fetch.
        /// </param>
        /// <param name="asi">
        /// The ASI of the access.
        /// </param>
        /// <param name="errorBits">
        /// The bits of the EBE field that name the error (Viking page 103).
        /// </param>
        internal void RecordBusError(uint va, AccessKind kind, int asi, uint errorBits)
        {
            uint status = errorBits | StatusOf(0, AccessType(kind, asi), FaultAccessBus);
            bool isFetch = kind == AccessKind.InstructionFetch;
            Record(status, isFetch ? ClassInstruction : ClassData, va, isFetch);
        }

        /// <summary>
        /// Notes an illegal access of the SuperSPARC to an alternate space (Viking pages 100, 102 and 103). FT stays 0.
        /// </summary>
        /// <param name="address">
        /// The address of the access.
        /// </param>
        /// <param name="isStore">
        /// Whether it was a store.
        /// </param>
        /// <param name="errorBits">
        /// The CS bit.
        /// </param>
        internal void RecordControlSpaceError(uint address, bool isStore, uint errorBits)
        {
            int access = AccessSupervisor | (isStore ? AccessStore : 0);
            Record(errorBits | StatusOf(0, access, FaultNone), ClassData, address, isFetch: false);
        }

        /// <summary>
        /// Notes a store of the SuperSPARC that failed on its way out of the store buffer (Viking pages 100 and 101).
        /// </summary>
        /// <param name="errorBits">
        /// The bits that name the error. They go in only when the register holds no other fault, whose own bits they would
        /// mix with.
        /// </param>
        /// <remarks>
        /// The fault address stays: the buffer holds physical addresses.
        /// </remarks>
        internal void RecordStoreBufferError(uint errorBits)
        {
            FaultStatus |= FsrStoreBufferError | (ClassOfHeldFault() == ClassNone ? errorBits : 0);
        }

        /// <summary>
        /// Stores a value in the Fault Status Register, as the SuperSPARC's second address of it allows (Viking page 101).
        /// </summary>
        /// <param name="value">
        /// The value.
        /// </param>
        internal void SetFaultStatus(uint value)
        {
            FaultStatus = value;
            _heldFaultIsNoFetch = false;
        }

        // The accesses each ACC allows. Page 248 gives the rights of user and supervisor; the FT table of page 257 adds
        // that a load from instruction space needs the right to execute, and a store there those to write and to execute.
        private static byte[] BuildAllowedAccesses()
        {
            const int R = 1;
            const int W = 2;
            const int X = 4;
            ReadOnlySpan<int> user = stackalloc int[] { R, R | W, R | X, R | W | X, X, R, 0, 0 };
            ReadOnlySpan<int> supervisor = stackalloc int[] { R, R | W, R | X, R | W | X, X, R | W, R | X, R | W | X };
            byte[] allowed = new byte[8];
            for (int acc = 0; acc < allowed.Length; acc++)
            {
                for (int access = 0; access < 8; access++)
                {
                    bool instructionSpace = (access & AccessInstructionSpace) != 0;
                    int needed = (access & AccessStore) == 0
                        ? (instructionSpace ? X : R)
                        : (instructionSpace ? W | X : W);
                    int rights = (access & AccessSupervisor) != 0 ? supervisor[acc] : user[acc];
                    if ((rights & needed) == needed)
                    {
                        allowed[acc] |= (byte)(1 << access);
                    }
                }
            }
            return allowed;
        }

        // FT of a valid entry (V8 page 257): none, privilege violation for a user on a supervisor page, else protection.
        private static int CheckAccess(uint pte, int access)
        {
            int acc = (int)(pte >> PteAccessShift) & 7;
            if (((s_allowedByAccess[acc] >> access) & 1) != 0)
            {
                return FaultNone;
            }
            return acc >= FirstSupervisorAccess && (access & AccessSupervisor) == 0 ? FaultPrivilege : FaultProtection;
        }

        // AT (V8 page 257). ASI 8 and 9 are instruction space, 0xA and 0xB data space; the odd ones are the supervisor's
        // (Table I-1, page 263).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int AccessType(AccessKind kind, int asi)
        {
            int access = asi & AccessSupervisor;
            if (kind == AccessKind.InstructionFetch || (asi & ~1) == AsiUserInstruction)
            {
                access |= AccessInstructionSpace;
            }
            if (kind == AccessKind.Write)
            {
                access |= AccessStore;
            }
            return access;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint StatusOf(int level, int access, int faultType)
        {
            return ((uint)level << FaultLevelShift) | ((uint)access << FaultAccessShift) | ((uint)faultType << FaultTypeShift);
        }

        // The physical address an entry gives (V8 page 249): the PPN or-ed with the address bits below what the entry maps.
        private static ulong PhysicalAddress(uint pte, int level, uint virtualAddr)
        {
            return ((ulong)(pte & PtePageNumber) << 4) | (virtualAddr & s_offsetMaskByLevel[level]);
        }

        // The word of a table that a pointer leads to. Bits 31:2 of the pointer are PA[35:6], and the index gives the
        // bits below. A table lies on a multiple of its size (V8 pages 247 and 254), so no bit comes from both. The
        // SuperSPARC allows a context table smaller than all its contexts need, and ors the bits (Viking page 98).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong EntryAddress(uint pointer, uint index)
        {
            return ((ulong)(pointer & ~EntryTypeMask) << 4) | ((ulong)index << 2);
        }

        // The index into the table of a level (V8 Figure H-4, page 243).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint IndexOf(uint virtualAddr, int level)
        {
            return level switch
            {
                1 => virtualAddr >> 24,
                2 => (virtualAddr >> 18) & 0x3F,
                _ => (virtualAddr >> 12) & 0x3F,
            };
        }

        private static TranslationFault Report(int faultType)
        {
            return faultType switch
            {
                FaultPrivilege => TranslationFault.SupervisorViolation,
                FaultProtection => TranslationFault.ProtectionError,
                _ => TranslationFault.PageFault,
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ref KeptTranslation PlaceOf(uint virtualAddr)
        {
            return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_kept), (nint)((virtualAddr >> 12) & (KeptCount - 1)));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Holds(in KeptTranslation kept, uint virtualAddr, int access)
        {
            return kept.Tag == (virtualAddr | PageOffsetMask)
                && kept.Context == ContextNumber
                && ((kept.Rights >> access) & 1) != 0;
        }

        // An access no place here answers: the SuperSPARC's TLB when there is one, then the tables (V8 pages 246 and 259).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool LookUp(
            uint virtualAddr, AccessKind kind, int access,
            out uint physicalAddr, out int space, out bool cacheable, out TranslationFault fault)
        {
            _tlbMisses++;
            bool store = (access & AccessStore) != 0;
            SuperSparcTlb? tlb = DescriptorCache;
            uint pte;
            int level;
            int faultType;
            if (tlb != null)
            {
                int found = tlb.Find(virtualAddr, ContextNumber);
                if (found >= 0)
                {
                    // The cached form has the level where memory has ET (Viking page 108).
                    pte = tlb.CachedPte(found);
                    level = (int)(pte & EntryTypeMask);
                    faultType = CheckAccess(pte, access);
                    if (faultType != FaultNone)
                    {
                        return Refuse(virtualAddr, kind, access, level, faultType, out physicalAddr, out space, out cacheable, out fault);
                    }
                    if (!store || (pte & PteModified) != 0)
                    {
                        return Grant(virtualAddr, pte, level, keep: true, out physicalAddr, out space, out cacheable, out fault);
                    }
                    // The first store: M has to be set in memory too, so the entry is read again.
                }
            }

            pte = Walk(virtualAddr, out level, out uint address);
            uint entryType = pte & EntryTypeMask;
            if (entryType == EntryPte)
            {
                faultType = CheckAccess(pte, access);
            }
            else
            {
                // V8 page 257: a PTD comes here only from a level-3 table, and that or ET 3 is a translation error.
                faultType = entryType == EntryInvalid ? FaultInvalidAddress : FaultTranslation;
            }
            if (faultType != FaultNone)
            {
                return Refuse(virtualAddr, kind, access, level, faultType, out physicalAddr, out space, out cacheable, out fault);
            }

            // V8 page 259: only "a successful translation" sets R, and M for a write, before the access is made.
            uint marked = pte | PteReferenced | (store ? PteModified : 0);
            if (marked != pte)
            {
                WriteEntry(address, marked);
            }
            bool keep = true;
            if (tlb != null)
            {
                tlb.Fill(virtualAddr, ContextNumber, marked, level);
                // With all 64 entries locked the PTE is not stored (Viking page 89). Then nothing is held here either.
                keep = tlb.Find(virtualAddr, ContextNumber) >= 0;
            }
            return Grant(virtualAddr, marked, level, keep, out physicalAddr, out space, out cacheable, out fault);
        }

        private bool Grant(
            uint virtualAddr, uint pte, int level, bool keep,
            out uint physicalAddr, out int space, out bool cacheable, out TranslationFault fault)
        {
            ulong physical = PhysicalAddress(pte, level, virtualAddr);
            physicalAddr = (uint)physical;
            space = (int)(physical >> 32);
            cacheable = (pte & PteCacheable) != 0;
            fault = TranslationFault.None;
            if (keep && _tlbEnabled)
            {
                Keep(virtualAddr, pte, physicalAddr, space);
            }
            return true;
        }

        private bool Refuse(
            uint virtualAddr, AccessKind kind, int access, int level, int faultType,
            out uint physicalAddr, out int space, out bool cacheable, out TranslationFault fault)
        {
            physicalAddr = 0;
            space = 0;
            cacheable = false;
            fault = Report(faultType);
            bool isFetch = kind == AccessKind.InstructionFetch;
            int faultClass = faultType == FaultTranslation ? ClassTranslation : isFetch ? ClassInstruction : ClassData;
            Record(StatusOf(level, access, faultType), faultClass, virtualAddr, isFetch);
            return false;
        }

        // Holds the translation of one 4 KB page, also when the entry maps more.
        private void Keep(uint virtualAddr, uint pte, uint physicalAddr, int space)
        {
            uint allowed = s_allowedByAccess[(int)(pte >> PteAccessShift) & 7];
            // A store has to come to the tables while M is clear. On the SuperSPARC each store goes to its TLB.
            if (DescriptorCache != null || (pte & PteModified) == 0)
            {
                allowed &= ~RightsOfStores;
            }
            uint cacheable = (pte & PteCacheable) != 0 ? RightsCacheable : 0;
            KeptTranslation now;
            now.Tag = virtualAddr | PageOffsetMask;
            now.Context = ContextNumber;
            now.Frame = physicalAddr & ~PageOffsetMask;
            now.Rights = allowed | cacheable | ((uint)space << RightsSpaceShift);

            ref KeptTranslation place = ref PlaceOf(virtualAddr);
            if (RememberedLines != null && place.Tag != 0
                && (place.Tag != now.Tag || place.Context != now.Context || place.Frame != now.Frame || place.Rights != now.Rights))
            {
                // What the caches remember rests on the translation that leaves this place.
                RememberedLines.ForgetLinesOfPage(place.Tag >> 12);
            }
            place = now;
            _anyKept = true;
        }

        // The walk for an access (V8 page 246).
        private uint Walk(uint virtualAddr, out int level, out uint address)
        {
            PhysicalWordRead read = Reader();
            SuperSparcTlb? tlb = DescriptorCache;
            uint pointer = ContextTablePointer;
            uint index = ContextNumber;
            level = 0;
            while (true)
            {
                address = BusAddress(EntryAddress(pointer, index), virtualAddr);
                if (tlb == null && _tlbEnabled)
                {
                    _tablePages.Add(address);
                }
                uint entry = read(address);
                if ((entry & EntryTypeMask) != EntryPtd || level == PageLevel)
                {
                    return entry;
                }
                if (tlb != null)
                {
                    // The pointers the SuperSPARC keeps beside its entries (Viking page 89).
                    if (level == 0)
                    {
                        tlb.KeepRootPointer(entry);
                    }
                    else if (level == 2)
                    {
                        tlb.KeepLevel2Pointer(virtualAddr, entry);
                    }
                }
                pointer = entry;
                level++;
                index = IndexOf(virtualAddr, level);
            }
        }

        // The way down the tables with no trace: the word at the level asked for, or the first one above it that is no PTD.
        private uint Descend(PhysicalWordRead read, uint virtualAddr, uint context, int wanted, out int level, out ulong address)
        {
            uint pointer = ContextTablePointer;
            uint index = context;
            level = 0;
            while (true)
            {
                address = EntryAddress(pointer, index);
                uint entry = read(BusAddress(address, virtualAddr));
                if ((entry & EntryTypeMask) != EntryPtd || level == wanted)
                {
                    return entry;
                }
                pointer = entry;
                level++;
                index = IndexOf(virtualAddr, level);
            }
        }

        // A translation for the debugger.
        private bool Look(
            uint virtualAddr, AccessKind kind, int asi, uint context,
            out uint physicalAddr, out int space, out uint pte, out TranslationFault fault)
        {
            physicalAddr = virtualAddr;
            space = 0;
            pte = 0;
            fault = TranslationFault.None;
            if (!IsEnabled)
            {
                return true;
            }
            physicalAddr = 0;
            int level;
            try
            {
                pte = Descend(PhysicalPeekUInt32 ?? Reader(), virtualAddr, context, PageLevel, out level, out _);
            }
            catch (TableOutOfReachException)
            {
                fault = TranslationFault.BusError;
                return false;
            }
            uint entryType = pte & EntryTypeMask;
            int faultType = entryType == EntryPte ? CheckAccess(pte, AccessType(kind, asi))
                : entryType == EntryInvalid ? FaultInvalidAddress : FaultTranslation;
            if (faultType != FaultNone)
            {
                fault = Report(faultType);
                return false;
            }
            ulong physical = PhysicalAddress(pte, level, virtualAddr);
            physicalAddr = (uint)physical;
            space = (int)(physical >> 32);
            return true;
        }

        private PhysicalWordRead Reader()
        {
            return PhysicalReadUInt32 ?? throw new InvalidOperationException("The reference MMU has no way to read its page tables: PhysicalReadUInt32 is not set.");
        }

        private static uint BusAddress(ulong address, uint virtualAddr)
        {
            return address <= uint.MaxValue ? (uint)address : throw new TableOutOfReachException(address, virtualAddr);
        }

        private void WriteEntry(uint address, uint entry)
        {
            PhysicalWordWrite write = PhysicalWriteUInt32
                ?? throw new InvalidOperationException("The reference MMU has no way to set R and M in its page tables: PhysicalWriteUInt32 is not set.");
            _suppressSnoop++;
            try
            {
                write(address, entry);
            }
            finally
            {
                _suppressSnoop--;
            }
        }

        // Ends the translations of one context.
        private void ForgetContext(uint context)
        {
            for (int i = 0; i < KeptCount; i++)
            {
                if (_kept[i].Tag != 0 && _kept[i].Context == context)
                {
                    _kept[i] = default;
                }
            }
        }

        // Ends the translations an address flush can mean: of a page, or of a segment or region that begins at the address.
        // The context is not compared, which removes more than a precise flush and never less.
        private void ForgetAddress(uint virtualAddr)
        {
            uint first = virtualAddr & ~PageOffsetMask;
            uint covered = (first & s_offsetMaskByLevel[1]) == 0 ? s_offsetMaskByLevel[1]
                : (first & s_offsetMaskByLevel[2]) == 0 ? s_offsetMaskByLevel[2] : PageOffsetMask;
            if (covered == PageOffsetMask)
            {
                ForgetTranslationOfPage(first >> 12);
                return;
            }
            for (int i = 0; i < KeptCount; i++)
            {
                if (_kept[i].Tag != 0 && ((_kept[i].Tag ^ first) & ~covered) == 0)
                {
                    _kept[i] = default;
                }
            }
        }

        private uint RegisterValue(uint register)
        {
            return register switch
            {
                RegisterControl => ControlRegister,
                RegisterContextTablePointer => ContextTablePointer,
                RegisterContext => ContextNumber,
                RegisterFaultStatus => FaultStatus,
                RegisterFaultAddress => FaultAddress,
                _ => 0u,
            };
        }

        // Puts a fault in the fault registers, or leaves the one that is there (V8 pages 256 and 258; the same rules as a
        // table: Viking Table 4-10, page 102):
        //  - an instruction access fault never replaces a data access fault, and neither replaces a translation fault;
        //  - a fault of the class that is held replaces it and sets OW;
        //  - a fault of a higher class replaces it and leaves OW clear.
        // V8 names the highest class after errors on the bus during a walk; the SuperSPARC puts every translation error in it
        // (pages 101, 102 and 104), and so does this MMU: Table H-8 of V8 puts them first as well.
        private void Record(uint status, int faultClass, uint virtualAddr, bool isFetch)
        {
            if (NoFault)
            {
                FaultsWhileNoFault++;
            }
            int held = ClassOfHeldFault();
            if (faultClass < held)
            {
                return;
            }
            // SB "will not be overwritten by the occurence of any other exceptions" (Viking page 101).
            status |= FaultStatus & FsrStoreBufferError;
            if (faultClass == held)
            {
                status |= FaultOverwrite;
            }
            // V8 page 258: the address "need not be valid for instruction faults". The SuperSPARC "will never place
            // instruction fault addresses in the FAR" (Viking page 105), and FAV is then clear (page 104).
            if (!isFetch || DescriptorCache == null)
            {
                status |= FaultAddressValid;
                FaultAddress = virtualAddr;
            }
            FaultStatus = status;
            _heldFaultIsNoFetch = !isFetch;
        }

        private int ClassOfHeldFault()
        {
            uint status = FaultStatus;
            int faultType = (int)(status >> FaultTypeShift) & 7;
            if (faultType == FaultNone && (status & FsrControlSpaceError) == 0)
            {
                return ClassNone;
            }
            if (faultType == FaultTranslation)
            {
                return ClassTranslation;
            }
            int access = (int)(status >> FaultAccessShift) & 7;
            bool fetch = (access & (AccessStore | AccessInstructionSpace)) == AccessInstructionSpace && !_heldFaultIsNoFetch;
            return fetch ? ClassInstruction : ClassData;
        }

        // The translation of one 4 KB page.
        private struct KeptTranslation
        {
            // VA[31:12] with all lower bits set; 0 in an empty place.
            public uint Tag;
            public uint Context;
            // PA[31:12].
            public uint Frame;
            public uint Rights;
        }

        // The physical pages that words of the tables were read from since the last Clear.
        private sealed class TablePages
        {
            private const int ListLength = 1024;

            // One bit for each 4 KB page of the first 4 GB.
            private readonly uint[] _bits = new uint[1 << 15];
            private readonly uint[] _pages = new uint[ListLength];
            private int _count;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Has(uint address)
            {
                return ((_bits[address >> 17] >> (int)((address >> 12) & 31)) & 1) != 0;
            }

            public void Add(uint address)
            {
                if (Has(address))
                {
                    return;
                }
                _bits[address >> 17] |= 1u << (int)((address >> 12) & 31);
                if (_count < ListLength)
                {
                    _pages[_count] = address >> 12;
                }
                _count++;
            }

            public void Clear()
            {
                if (_count > ListLength)
                {
                    Array.Clear(_bits, 0, _bits.Length);
                }
                else
                {
                    for (int i = 0; i < _count; i++)
                    {
                        _bits[_pages[i] >> 5] = 0;
                    }
                }
                _count = 0;
            }
        }

        // A table pointer leads above the first 4 GB.
        private sealed class TableOutOfReachException : NotSupportedException
        {
            public TableOutOfReachException(ulong address, uint virtualAddr)
                : base($"SPARC Reference MMU: the page tables for address 0x{virtualAddr:X8} lead to physical address 0x{address:X9}. Tables above the first 4 GB are not built (V8 Figure H-7, page 247).")
            {
            }
        }
    }
}
