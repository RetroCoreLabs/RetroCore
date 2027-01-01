//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Sun.Sun4mBus;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The microSPARC-II "SBus, IO MMU, and Perf Counter Control Space" at physical address
    /// <c>0x10000000</c> (manual Table 30).
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// microSPARC-II User's Manual (Sun Microsystems, Rev 1.1, July 1994): Table 30 (pages 90 and
    /// 91), section 5.7 (pages 92 to 112), and the reset rule of section 10.2 (page 173): "All
    /// other registers in microSPARC-II CPU reset to zero", apart from the hardwired fields.
    /// <para><b>Why not the microSPARC-I model</b></para>
    /// <see cref="Sun4mIommu"/> follows the microSPARC-I guide. On the microSPARC-II the IOCR
    /// reads IMPL 0 / VER 4, the memory fault registers moved from 0x1020 / 0x1024 to
    /// 0x1050 / 0x1054 (0x1020 is the fifth slot configuration register), the slot
    /// configuration registers have no 16-byte burst bit, the MID register's arbitration field
    /// is six bits with the SCSI / Ethernet master at bit 21, and the trigger, breakpoint,
    /// counter, VA mask / compare and local graphics queue registers are new.
    /// <para><b>Built</b></para>
    ///  - IOCR, IBAR, the I/O TLB flush (into <see cref="MicroSparc2Mmu.FlushIoEntries"/>) and the
    ///    address flush (into <see cref="MicroSparc2Mmu.FlushIoEntry"/>).
    ///  - DVMA translation with the IOCR and IBAR as written (<see cref="TranslateDvma"/>, into
    ///    <see cref="MicroSparc2Mmu.TranslateIo"/>).
    ///  - SSCR4 has only its BA8 bit. Its BY reads 0 (DERIVED, page 96): the devices that share it
    ///    "must be NON-BYPASS SBus device since the BY bits are hard-wired", and BY set would mean
    ///    bypass. ASSUMPTION: SA30, "not used", reads 0 too; its value is not given. The SunOS
    ///    4.1.4 kernel reads the register on the SS5 and throws the value away.
    ///  - The five slot configuration registers, MID, and the local graphics queue level and status.
    ///  - Trigger A / B, assertion control, MMU breakpoint control, the counters and the VA compare
    ///    register as stored values, while every trigger and breakpoint is off.
    ///  - A read of the MFSR and MFAR (5.7.8, 5.7.9): with no parity error they are not locked and
    ///    show the last request to memory, which the machine supplies
    ///    (<see cref="LastMemoryRequest"/>, built on <see cref="MicroSparc2MemoryRequests"/>).
    ///    MFSR (Figure 5.22): ERR 31, S 24, CP 23, ME 19, ATO 15, PERR 14:13, BM 12, C 11, Type
    ///    7:4. The figure puts ATO at bit 15 while the text lists 18:15 as reserved; ATO is never
    ///    set here (no local graphics), so the two agree on what is read. MFAR (Table 33): PA
    ///    30:0, bit 31 reads zero.
    ///  - A write of the MFSR or MFAR (Table 30 marks both RW). What the written value does is not
    ///    given, but it cannot outlive the next request to memory, which loads both registers
    ///    (pages 96 and 98). The write goes to the machine (<see cref="MemoryFaultWritten"/>),
    ///    which makes a read throw until a request to memory is made after it.
    ///  - The AFSR with no asynchronous fault recorded (5.7.5, page 94). It records faults "during
    ///    IO initiated transactions and CPU write operations"; only CPU write faults are recorded
    ///    here (see the next item), as no device makes IO transactions. Every field resets to zero (10.2,
    ///    page 173) except bits 23:20, "forced to" binary 1000 (page 94; the microSPARC-IIep
    ///    manual, 5.9.1: "Hard-wired"). So it reads 0x00800000 (DERIVED from those three
    ///    facts). A write of that same value leaves it as it is whatever a write does: whether a
    ///    write is ignored, stored, clears the bits written as one, or clears the register, the
    ///    result is 0x00800000 (DERIVED); any other value written throws, because what it does
    ///    is not given.
    ///  - Recording an SBus error acknowledge or time-out on a CPU write
    ///    (<see cref="RecordAsyncWriteFault"/>, the page 198 row): ERR, BE or TO, SIZE, S, FAV and
    ///    RD = 0 in the AFSR, the PA in the AFAR, and the level-15 request
    ///    (<see cref="OnModuleErrorChanged"/>). The AFAR then reads the PA.
    ///  - A read of the AFSR that holds a fault returns it and empties the register: it reads
    ///    0x00800000 again and the level-15 request drops. Page 94 says only "Reading this
    ///    register unlocks it". ASSUMPTION, Ronny's decision of 2026-11-02: a read clears it, as
    ///    the microSPARC-I guide says for its AFSR (4.0.6.5). The SS5 PROM reads the fault and
    ///    then writes 0, which this leaves with nothing to do. The AFAR keeps the PA (see below).
    ///  - A read of the AFAR with no fault recorded. It "is only held when an error is reflected
    ///    in the AFSR" (page 95), and what it reads otherwise is not given. ASSUMPTION, Ronny's
    ///    decision of 2026-11-02: nothing loads it except a fault, so it keeps its last value,
    ///    zero from reset (10.2) or the PA of the last fault recorded. The SS5 PROM
    ///    reads it in its routine that clears the fault registers (offset 0xBA5C) and throws the
    ///    value away. The other choice the text allows, that it follows every SBus transfer while
    ///    no error is held, would read differently.
    /// <para><b>Not built, and failing loudly (NotSupportedException)</b></para>
    ///  - A write of the AFSR while a fault is held, before any read of it (what a write does to
    ///    a held fault is not given), and a write of the AFAR.
    ///  - A second write fault while one is held: ME is set (Figure 5.19), but whether the other
    ///    fields and the AFAR keep the first fault is not given.
    ///  - A write of the AFSR with a value other than 0x00800000.
    ///  - A write of the MFSR or MFAR with no machine to take it.
    ///  - A trigger, assertion or breakpoint setting other than zero: the counting is not modelled.
    ///  - A read of the VA mask register with no mask ID set: its bits 31:24 are the chip's mask
    ///    ID (Table 38, page 111), which depends on the part fitted, so the machine says which
    ///    part it has (<see cref="MaskId"/>).
    ///  - Any address not in Table 30: what it does is not stated.
    /// </remarks>
    [Chip(0,
        Name = "microSPARC-II control space",
        Description = "microSPARC-II SBus, IO MMU and performance counter control space at 0x10000000 (manual Table 30).",
        Manufacturer = "Sun Microsystems",
        PartNumber = "microSPARC-II",
        Year = 1994)]
    [ChipRegisterMap(typeof(MicroSparc2ControlRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(MicroSparc2MmuRegister), RegionName = "Memory management registers", RegisterWidthBytes = 4)]
    public sealed partial class MicroSparc2ControlSpace : MmioRegisterAdapter
    {
        private readonly MicroSparc2Mmu _mmu;

        private uint _iocr;
        private uint _ibar;
        private readonly uint[] _sscr = new uint[5];
        private uint _sbae;
        private uint _graphicsQueueLevel;
        private uint _counterA;
        private uint _counterB;
        private uint _vaCompare;
        // AFAR (5.7.6). Only a recorded fault loads it (RecordAsyncWriteFault).
        private uint _afar;
        // AFSR fields of the fault held, with ERR set; zero while none is held.
        private uint _afsr;
        // The mask ID of the part fitted (Table 38); set by the machine.
        private byte _maskId;
        private bool _maskIdSet;

        // Table 30 offsets from 0x10000000.
        private const uint OffIocr = 0x0000;
        private const uint OffIbar = 0x0004;
        private const uint OffFlushAll = 0x0014;
        private const uint OffAddressFlush = 0x0018;
        private const uint OffAfsr = 0x1000;
        private const uint OffAfar = 0x1004;
        private const uint OffSscr0 = 0x1010;
        private const uint OffSscr4 = 0x1020;
        private const uint OffMfsr = 0x1050;
        private const uint OffMfar = 0x1054;
        private const uint OffMid = 0x2000;
        private const uint OffTriggerA = 0x3000;
        private const uint OffTriggerB = 0x3004;
        private const uint OffAssertion = 0x3008;
        private const uint OffBreakpoint = 0x300C;
        private const uint OffCounterA = 0x3010;
        private const uint OffCounterB = 0x3014;
        private const uint OffVaMask = 0x3018;
        private const uint OffVaCompare = 0x301C;
        private const uint OffGraphicsLevelWrite = 0x4000;
        private const uint OffGraphicsLevelRead = 0x6000;
        private const uint OffGraphicsStatus = 0x7000;

        /// <summary>
        /// The window size: up to and including the local graphics queue status at 0x7000.
        /// </summary>
        public const uint WindowSize = 0x7004u;

        // IOCR (Figure 5.17, page 92): IMPL 31:28 = 0 and VER 27:24 = 4, hardwired; RANGE 4:2, ME 0.
        private const uint IocrImplVer = 0x0400_0000u;
        private const uint IocrWritable = 0x1Du;

        // IBAR (page 93): IBA[30:14] in bits 26:10.
        private const uint IbarWritable = 0x07FF_FC00u;

        // SSCR (Figure 5.21, page 96): SA30 16, BA8 1, BY 0; bit 2 reserved.
        private const uint SscrWritable = 0x0001_0003u;
        // SSCR4: "BY and SA30 bits are not used"; only BA8 is the slaves' setting, the others
        // read 0 (see the class remarks).
        private const uint Sscr4Ba8 = 0x2u;

        // MFSR (Figure 5.22, page 97) and MFAR (Table 33, page 98).
        private const uint MfsrSupervisor = 1u << 24;  // S
        private const uint MfsrCpu = 1u << 23;         // CP
        private const uint MfsrBootMode = 1u << 12;    // BM
        private const uint MfsrCacheable = 1u << 11;   // C
        private const int MfsrTypeShift = 4;           // Type 7:4, Table 32
        private const uint MfarMask = 0x7FFF_FFFFu;    // bit 31 reads zero

        // AFSR (Figure 5.19, page 94): bits 23:20 hard-wired to binary 1000; every other field
        // zero while no fault is recorded (see the remarks).
        private const uint AfsrNoFault = 0x0080_0000u;
        private const uint AfarMask = 0x7FFF_FFFFu;           // PA 30:0; bit 31 reads zero (Figure 5.20)
        private const uint AfsrForcedBits = 0x00F0_0000u;   // bits 23:20, forced to binary 1000 (Figure 5.19)
        private const uint AfsrError = 1u << 31;             // ERR
        private const uint AfsrTimeout = 1u << 29;           // TO
        private const uint AfsrBusError = 1u << 28;          // BE
        private const int AfsrSizeShift = 25;                // SIZE 27:25
        private const uint AfsrSupervisor = 1u << 24;        // S
        private const uint AfsrFaultAddressValid = 1u << 17; // FAV

        // MID (Figure 5.23, page 99): SBAE[5:0] in bits 21:16, MID 3:0 = 0x8 read only.
        private const uint MidSbaeMask = 0x003F_0000u;
        private const uint MidConstant = 0x8u;

        /// <summary>
        /// Returns the last request to memory before the MFSR or MFAR read now being made.
        /// </summary>
        /// <param name="forAddress">
        /// True for the MFAR, which needs the request's physical address as well.
        /// </param>
        /// <returns>
        /// The request; the source throws <see cref="NotSupportedException"/> when it cannot know it.
        /// </returns>
        public delegate Sun4mIommu.MemoryRequest LastMemoryRequestSource(bool forAddress);

        /// <summary>
        /// Tells the machine software wrote the MFSR or the MFAR.
        /// </summary>
        /// <param name="address">
        /// True for the MFAR.
        /// </param>
        /// <param name="value">
        /// The value written.
        /// </param>
        public delegate void MemoryFaultWriteSink(bool address, uint value);

        /// <summary>
        /// Tells the machine the CPU's level-15 request for an asynchronous fault changed.
        /// </summary>
        /// <param name="asserted">
        /// True while the request is up.
        /// </param>
        public delegate void ModuleErrorChange(bool asserted);

        /// <summary>
        /// Raised when the level-15 request for a recorded write fault changes. The machine routes
        /// it to the system interrupt controller as ME (NCR89C105 Figure 6-11, bit 30).
        /// </summary>
        public event ModuleErrorChange? OnModuleErrorChanged;

        /// <summary>
        /// Builds the control space at <paramref name="baseAddress"/>.
        /// </summary>
        /// <param name="mmu">
        /// The CPU's MMU, whose TLB also holds the I/O entries (section 5.7.3).
        /// </param>
        /// <param name="baseAddress">
        /// Physical address of the window, <c>0x10000000</c>.
        /// </param>
        public MicroSparc2ControlSpace(MicroSparc2Mmu mmu, uint baseAddress)
            : base(baseAddress, WindowSize)
        {
            _mmu = mmu;
            Name = "microSPARC-II control space";
        }

        /// <summary>
        /// The source of the last memory request, for a read of the MFSR or MFAR. Set by the host
        /// machine; with none, a read throws.
        /// </summary>
        public LastMemoryRequestSource? LastMemoryRequest { get; set; }

        /// <summary>
        /// Takes a write of the MFSR or MFAR. Set by the host machine; with none, a write throws.
        /// </summary>
        public MemoryFaultWriteSink? MemoryFaultWritten { get; set; }

        /// <summary>
        /// The mask ID of the part fitted, which reads in bits 31:24 of the VA mask register: one
        /// of the Table 38 entries (page 111). Null until the machine sets it; a read of the
        /// register then throws.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The value is not an entry of Table 38.
        /// </exception>
        public byte? MaskId
        {
            get => _maskIdSet ? _maskId : null;
            set
            {
                if (value == null)
                {
                    _maskIdSet = false;
                    return;
                }
                if (!IsTable38MaskId(value.Value))
                {
                    throw new ArgumentOutOfRangeException(nameof(value), $"0x{value.Value:X2} is not a mask ID in Table 38 (0x00, 0x11, 0x20, 0x24, 0x30).");
                }
                _maskId = value.Value;
                _maskIdSet = true;
            }
        }

        /// <summary>
        /// The IO MMU control register as software reads it.
        /// </summary>
        public uint IoControl => IocrImplVer | _iocr;

        /// <summary>
        /// The IO MMU base address register.
        /// </summary>
        public uint IoBaseAddress => _ibar;

        /// <summary>
        /// The MID register as software reads it.
        /// </summary>
        public uint ModuleId => _sbae | MidConstant;

        /// <summary>
        /// Power-on reset: every register zero apart from the hardwired fields (section 10.2, page 173).
        /// </summary>
        /// <remarks>
        /// The I/O TLB entries are in the TLB RAM, which a reset leaves unchanged (page 173).
        /// </remarks>
        public override void Reset()
        {
            _iocr = 0;
            _ibar = 0;
            Array.Clear(_sscr, 0, _sscr.Length);
            _sbae = 0;
            _graphicsQueueLevel = 0;
            _counterA = 0;
            _counterB = 0;
            _vaCompare = 0;
            _afar = 0;
            _afsr = 0;
        }

        /// <summary>
        /// Translates a DVMA address from an SBus master with the IOCR and IBAR as they stand
        /// (section 5.7, page 115).
        /// </summary>
        /// <param name="va">
        /// The DVMA virtual address.
        /// </param>
        /// <param name="isWrite">
        /// True when the master writes memory.
        /// </param>
        /// <param name="physicalAddress">
        /// The physical address, when translated.
        /// </param>
        /// <returns>
        /// Translated, or why the master gets an SBus error acknowledge.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// A case <see cref="MicroSparc2Mmu.TranslateIo"/> does not build.
        /// </exception>
        public MicroSparc2Mmu.IoTranslation TranslateDvma(uint va, bool isWrite, out uint physicalAddress)
        {
            return _mmu.TranslateIo(va, isWrite, _iocr, _ibar, out physicalAddress);
        }

        /// <summary>
        /// Records an SBus error acknowledge or time-out on a CPU write in the AFSR and AFAR, and
        /// raises the level-15 request (page 198, the error table).
        /// </summary>
        /// <remarks>
        /// The page 198 row for an error acknowledge on a CPU write: "set BE, ERR, SIZE, ~RD, FAV in
        /// AFSR, save PA in AFAR, cause L15 interrupt using CP_STAT". A time-out sets TO in place of
        /// BE. S is the mode of the write (Figure 5.19).
        /// SIZE codes (DERIVED): byte 001, half-word 010, word 000, as in the microSPARC-I guide;
        /// the SS5 PROM's own test of a byte write expects 0x93820000, so byte is 001 here too.
        /// A second fault while one is held throws: Figure 5.19 has ME for it, but no page says
        /// whether the AFAR and the other fields then keep the first fault or take the new one.
        /// </remarks>
        /// <param name="physicalAddress">
        /// The physical address of the write.
        /// </param>
        /// <param name="timeout">
        /// True for an SBus time-out, false for an error acknowledge.
        /// </param>
        /// <param name="widthBytes">
        /// The size of the write: 1, 2 or 4 bytes.
        /// </param>
        /// <param name="supervisor">
        /// True when the CPU was in supervisor mode.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// A fault is already held, or the size is not 1, 2 or 4 bytes.
        /// </exception>
        public void RecordAsyncWriteFault(uint physicalAddress, bool timeout, int widthBytes, bool supervisor)
        {
            uint size;
            switch (widthBytes)
            {
                case 4:
                    size = 0;
                    break;
                case 1:
                    size = 1;
                    break;
                case 2:
                    size = 2;
                    break;
                default:
                    throw Unstated(OffAfsr, $"SBus write fault of {widthBytes} bytes at PA 0x{physicalAddress:X8}; the SIZE code for it is not given");
            }
            if (_afsr != 0)
            {
                throw Unstated(OffAfsr, $"second SBus write fault at PA 0x{physicalAddress:X8} while the AFSR holds 0x{_afsr | AfsrNoFault:X8}; ME is set, but whether the AFAR and the other fields keep the first fault is not given");
            }
            _afsr = AfsrError
                  | (timeout ? AfsrTimeout : AfsrBusError)
                  | (size << AfsrSizeShift)
                  | (supervisor ? AfsrSupervisor : 0u)
                  | AfsrFaultAddressValid;
            _afar = physicalAddress & AfarMask;
            OnModuleErrorChanged?.Invoke(true);
        }

        /// <inheritdoc/>
        protected override uint ReadRegister(uint wordOffset)
        {
            uint offset = wordOffset;
            switch (offset)
            {
                case OffIocr:
                    return IoControl;
                case OffIbar:
                    return _ibar;
                case OffMid:
                    return ModuleId;
                case OffTriggerA:
                case OffTriggerB:
                case OffAssertion:
                case OffBreakpoint:
                    // Only zero is ever stored (WriteRegister).
                    return 0;
                case OffCounterA:
                    return _counterA;
                case OffCounterB:
                    return _counterB;
                case OffVaCompare:
                    return _vaCompare;
                case OffGraphicsLevelRead:
                    return _graphicsQueueLevel;
                case OffGraphicsStatus:
                    // The number of local graphics operations queued (page 112). This model has no
                    // local graphics bus, so none is ever queued.
                    return 0;
                case OffSscr4:
                    return _sscr[4];
                case OffVaMask:
                    if (!_maskIdSet)
                    {
                        throw Unstated(offset, "read of the VA mask register, whose bits 31:24 are the chip's mask ID (Table 38), and the machine has not said which part it has");
                    }
                    // Bits 23:0 are the compare enables, zero from reset (10.2); a write of them
                    // throws (the breakpoint logic is not modelled), so they are still zero.
                    return (uint)_maskId << 24;
                case OffMfsr:
                    return MfsrValue(LastRequestOrThrow(offset, forAddress: false));
                case OffMfar:
                    return LastRequestOrThrow(offset, forAddress: true).PhysicalAddress & MfarMask;
                case OffAfsr:
                    if (_afsr == 0)
                    {
                        return AfsrNoFault;
                    }
                    {
                        // RD is 0: only a write fault is recorded here (~RD, page 198). The read
                        // empties the register and drops the level-15 request (ASSUMPTION, see the
                        // class remarks); the AFAR keeps the PA.
                        uint held = _afsr | AfsrNoFault;
                        _afsr = 0;
                        OnModuleErrorChanged?.Invoke(false);
                        return held;
                    }
                case OffAfar:
                    // Its last value: only a fault loads it (ASSUMPTION, see the class remarks).
                    // Bit 31 is unimplemented and reads as zero (Figure 5.20).
                    return _afar & AfarMask;
                case OffFlushAll:
                case OffAddressFlush:
                case OffGraphicsLevelWrite:
                    throw Unstated(offset, "read of a write-only address; what it returns is not stated (pages 94, 111)");
            }
            if (offset >= OffSscr0 && offset < OffSscr4)
            {
                return _sscr[(offset - OffSscr0) >> 2];
            }
            throw Unstated(offset, "read of an address not in Table 30");
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The same values as a read, with no change to the model.
        /// </remarks>
        protected override uint PeekRegister(uint wordOffset)
        {
            if (wordOffset == OffMfsr || wordOffset == OffMfar)
            {
                throw Unstated(wordOffset, "debugger read of a memory fault register; it holds the last memory request before a CPU load, which the machine works out during that load");
            }
            if (wordOffset == OffAfsr)
            {
                // A read empties a held fault; the debugger must not.
                return _afsr | AfsrNoFault;
            }
            return ReadRegister(wordOffset);
        }

        /// <summary>
        /// Whether a value is a mask ID listed in Table 38 (page 111).
        /// </summary>
        /// <param name="maskId">
        /// The mask ID.
        /// </param>
        /// <returns>
        /// True for 0x00 (1.0), 0x11 (1.1), 0x20 (2.0), 0x24 (2.4) and 0x30 (3.0).
        /// </returns>
        public static bool IsTable38MaskId(byte maskId)
        {
            return maskId == 0x00 || maskId == 0x11 || maskId == 0x20 || maskId == 0x24 || maskId == 0x30;
        }

        // The MFSR for a request (Figure 5.22, page 97).
        private static uint MfsrValue(Sun4mIommu.MemoryRequest last)
        {
            return (last.Supervisor ? MfsrSupervisor : 0u)
                 | (last.FromCpu ? MfsrCpu : 0u)
                 | (last.BootMode ? MfsrBootMode : 0u)
                 | (last.Cacheable ? MfsrCacheable : 0u)
                 | ((uint)last.Type << MfsrTypeShift);
        }

        private Sun4mIommu.MemoryRequest LastRequestOrThrow(uint offset, bool forAddress)
        {
            if (LastMemoryRequest == null)
            {
                throw Unstated(offset, "read of a memory fault register, and no machine supplies the last memory request");
            }
            return LastMemoryRequest(forAddress);
        }

        /// <inheritdoc/>
        protected override void WriteRegister(uint wordOffset, uint value)
        {
            uint offset = wordOffset;
            switch (offset)
            {
                case OffIocr:
                    _iocr = value & IocrWritable;
                    return;
                case OffIbar:
                    _ibar = value & IbarWritable;
                    return;
                case OffFlushAll:
                    _mmu.FlushIoEntries();
                    return;
                case OffMid:
                    _sbae = value & MidSbaeMask;
                    return;
                case OffSscr4:
                    _sscr[4] = value & Sscr4Ba8;
                    return;
                case OffTriggerA:
                case OffTriggerB:
                case OffAssertion:
                case OffBreakpoint:
                    if (value != 0)
                    {
                        throw Unstated(offset, $"write of 0x{value:X8} to a trigger, assertion or breakpoint register; the performance counter and breakpoint logic is not modelled");
                    }
                    return;
                case OffCounterA:
                    _counterA = value;
                    return;
                case OffCounterB:
                    _counterB = value;
                    return;
                case OffVaMask:
                    throw Unstated(offset, $"write of 0x{value:X8} to the VA mask register; the breakpoint VA compare is not modelled");
                case OffVaCompare:
                    _vaCompare = value;
                    return;
                case OffGraphicsLevelWrite:
                    // "may only be set to 0x0, or 0x1" (page 111).
                    if (value > 1)
                    {
                        throw Unstated(offset, $"write of 0x{value:X8} to the local graphics queue level, which may only be 0 or 1 (page 111)");
                    }
                    _graphicsQueueLevel = value;
                    return;
                case OffAddressFlush:
                    _mmu.FlushIoEntry(value);
                    return;
                case OffMfsr:
                case OffMfar:
                    if (MemoryFaultWritten == null)
                    {
                        throw Unstated(offset, $"write of 0x{value:X8} to a memory fault register, and no machine takes it");
                    }
                    MemoryFaultWritten(offset == OffMfar, value);
                    return;
                case OffAfsr:
                    // Table 30 gives the AFSR as RW, but no page says what a write does. While it
                    // holds no fault, a write that is zero outside the forced bits 23:20 leaves it
                    // 0x00800000 whether a write stores, clears the ones written, sets them, or is
                    // ignored; the PROM's trap handler writes 0 after an SBus timeout. Any other
                    // write throws.
                    if (_afsr != 0)
                    {
                        throw Unstated(offset, $"write of 0x{value:X8} to the AFSR while it holds the fault 0x{_afsr | AfsrNoFault:X8}; whether a write clears the fault, and when the level-15 request drops, is not given");
                    }
                    if ((value & ~AfsrForcedBits) != 0)
                    {
                        throw Unstated(offset, $"write of 0x{value:X8} to the AFSR, which holds 0x{AfsrNoFault:X8}; what a written value does is not given");
                    }
                    return;
                case OffAfar:
                    throw Unstated(offset, $"write of 0x{value:X8} to the AFAR; what a written value does is not given");
            }
            if (offset >= OffSscr0 && offset < OffSscr4)
            {
                _sscr[(offset - OffSscr0) >> 2] = value & SscrWritable;
                return;
            }
            throw Unstated(offset, $"write of 0x{value:X8} to an address not in Table 30");
        }

        private static NotSupportedException Unstated(uint offset, string what)
        {
            return new NotSupportedException(
                $"microSPARC-II control space 0x{0x1000_0000u + offset:X8}: {what}.");
        }
    }
}
