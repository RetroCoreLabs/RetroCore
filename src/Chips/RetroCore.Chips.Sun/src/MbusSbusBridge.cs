//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /*
        The MBus-to-SBus bridge of the SPARCstation 10 and 20, the registers at PA 0xF_E0000000
        that the real Sun PROM (OBP 2.25) reads first.

        No Sun document for this chip has been found. What is built comes from:
          - NetBSD sys/arch/sparc/sparc/iommureg.h: the IOMMU control register at offset 0
            (IMPL bits 31:28, VER 27:24, RANGE 4:2, DE 1, ME 0) and the base register at 4
            (IBA bits 31:10).
          - NetBSD sys/arch/sparc/dev/sbusreg.h: the SBus registers at offset 0x1000, and the
            Arbiter Enable register at 0x1008 (bits 3:0 MBus masters 8 to 11, bits 20:16 SBus
            slots 0 to 3 and the on-board devices, bit 31 S-to-M synchronous writes).
          - The IMPL and VER of each machine, given by the machine (Sun4mMachine cites them):
            the OpenBoot iommu node's implementation and version properties in the SS10 and SS20
            prtconfs of the kernel.org prtconfs tree, and real boot logs, where NetBSD iommu.c
            prints them as "version VER/IMPL". "cpu0 at mainbus0: mid 8" in a real SS20 log.
          - The PROM itself (PROM offset 0x262FC): it reads 0xE0002000 and compares the word with
            8, the module ID of the processor that boots, to decide whether it is that processor.

        ASSUMPTIONS, marked here and in the Sun-4m BUGS.md row:
          - The register at 0x2000 reads the MBus module ID of the processor that reads it, and
            nothing else in the word. Only one processor is built, MID 8.
          - The writable bits of the IOMMU control register (RANGE, DE, ME), of the base register
            (IBA) and of the Arbiter Enable register read back as written, and are 0 after reset.

        DVMA translation (TranslateDvma), from NetBSD iommureg.h and iommu.c:
          - the DVMA window is the top 16 MB << RANGE of the 32-bit SBus address space (iommu.c:
            dvmabase = 0 - (16 MB << RANGE));
          - the base register holds the table's physical address shifted right by 4 (iommu.c
            writes io_bar = (table PA >> 4) & IBA), so IBA bits 31:10 are PA[35:14];
          - one 4-byte IOPTE per 4 KB page, in order from the window base (iommu.c indexes the
            table with atop(va - dvmabase));
          - IOPTE: PPN bits 31:8 = PA[35:12], C bit 7, W bit 2, V bit 1, WAZ bit 0.
        In the cases no source covers the bridge refuses the access (DvmaRefusal) and the master
        gets an SBus error, the answer SBus Specification B.0 (page 74) has for an access that
        cannot be done. ASSUMPTION for each of these; the machine's log names the case:
          - DMA while ME is 0 (whether the address passes through untranslated is not known);
          - an SBus address below the window, an IOPTE with V = 0, a write through an IOPTE
            with W = 0 (what the bridge answers the master with is not known);
          - a table whose base is not aligned to the table's size (whether the index is added
            to the base or replaces its low bits, as Table 4.19 of the microSPARC guide says for
            that chip's IOMMU, is not known for this one);
          - an IOPTE with C = 1 is translated the same way; no cache is built on these
            machines, so cacheability changes nothing here.
        Every translation reads the table; the IOMMU TLB is only seen through its diagnostic
        registers (MbusSbusBridge.Errors.cs).

        The M-to-S asynchronous fault status register (AFSR, 0x1000) and fault address register
        (AFAR, 0x1004). Their bits come from Sun's SunOS 4.1.3 sys/sun4m/async.h (MTSAFSR_ERR
        31, LE 30, TO 29, BERR 28, SIZ 27:25, S 24, MID 23:20, ME 19, SA 16:12, SSIZ 11:9, PA
        3:0) and NetBSD sbusreg.h (the same, plus RD 18 and FAV 17). What sets and clears them is
        in MbusSbusBridge.Errors.cs. NOT confirmed by a Sun document: after reset the AFSR reads
        0x00800000 (MID field 8) and the AFAR 0; a write stores the other AFSR bits, MID always
        reading 8, and stores the AFAR.

        The slot configuration registers (0x1010 to 0x101C, one for each slot): the PROM's test
        (offset 0xE4F0) stores patterns and compares bits 17:15 and 3:0, so those are kept; the
        other bits read 0 here, which is NOT confirmed. What the bits do is not built.

        The TLB flush registers (NetBSD iommureg.h: io_flashclear at 0x14, "Flush all TLB
        entries", written with 0 by IOMMU_FLUSHALL; io_flushpage at 0x18, "Flush page from TLB",
        written with the DVMA address, bits 31:12). Every translation reads the table, so a flush
        only changes what the diagnostic registers show (MbusSbusBridge.Errors.cs). What a read of either register returns is not known; it
        throws.

        Not built, and every access throws: everything else in the window, among it a store to 0x2000.
    */

    /// <summary>
    /// Why the MBus-to-SBus bridge did not translate a DVMA address.
    /// </summary>
    public enum DvmaRefusal
    {
        /// <summary>
        /// It was translated.
        /// </summary>
        None,

        /// <summary>
        /// The IOMMU is off (ME = 0).
        /// </summary>
        TranslationOff,

        /// <summary>
        /// The address is below the DVMA window.
        /// </summary>
        BelowWindow,

        /// <summary>
        /// The IOMMU table does not start at a multiple of its size.
        /// </summary>
        TableNotAligned,

        /// <summary>
        /// The table entry is not valid (V = 0).
        /// </summary>
        InvalidEntry,

        /// <summary>
        /// A write through an entry with W = 0.
        /// </summary>
        ReadOnlyPage,
    }

    /// <summary>
    /// The register window of the SPARCstation 10 / 20 MBus-to-SBus bridge at PA 0xF_E0000000:
    /// the IOMMU control and base registers, the SBus Arbiter Enable register and the module ID
    /// register. See the file comment for the sources and the assumptions.
    /// </summary>
    public sealed partial class MbusSbusBridge
    {
        // Byte offsets in the window.
        private const uint OffIommuControl = 0x0000;
        private const uint OffIommuBase = 0x0004;
        private const uint OffFlushAll = 0x0014;
        private const uint OffFlushPage = 0x0018;
        private const uint OffAsyncFaultStatus = 0x1000;
        private const uint OffAsyncFaultAddress = 0x1004;
        private const uint OffArbiterEnable = 0x1008;
        private const uint OffSlotConfiguration = 0x1010;
        private const int SlotCount = 4;
        private const uint SlotConfigurationWritable = 0x0003_800Fu;
        private const uint OffModuleId = 0x2000;

        // NetBSD iommureg.h: RANGE 4:2, DE 1, ME 0; IBA 31:10.
        private const uint IommuControlWritable = 0x0000_001Fu;
        private const uint IommuBaseWritable = 0xFFFF_FC00u;

        // AFSR (async.h, sbusreg.h): the bits that say an error happened (ERR, LE, TO, BERR, ME),
        // the MID field (23:20), and its value after reset (not confirmed by a Sun document).
        private const uint AfsrErrorBits = 0xF008_0000u;
        private const uint AfsrMidMask = 0x00F0_0000u;
        private const uint AfsrResetValue = 0x0080_0000u;

        // NetBSD sbusreg.h: CPUs 3:0, SBus slots and on-board devices 20:16, SBW 31.
        private const uint ArbiterWritable = 0x801F_000Fu;

        // NetBSD iommureg.h: ME, RANGE, IOPTE fields.
        private const uint IommuEnable = 0x0000_0001u;
        private const uint IommuRangeMask = 0x0000_001Cu;
        private const int IommuRangeShift = 2;
        private const uint IoptePpnMask = 0xFFFF_FF00u;
        private const uint IopteWritable = 0x0000_0004u;
        private const uint IopteValid = 0x0000_0002u;
        private const int IoPageShift = 12;
        private const uint IoPageOffsetMask = 0x0000_0FFFu;
        private const uint SmallestWindow = 0x0100_0000u;   // 16 MB, RANGE 0

        private readonly uint _iommuIdentity;
        private readonly bool _iommuIdentityKnown;
        private readonly uint _moduleId;
        private uint _iommuControl;
        private uint _iommuBase;
        private uint _arbiterEnable;
        private readonly uint[] _slotConfiguration = new uint[SlotCount];
        private uint _asyncFaultStatus = AfsrResetValue;
        private uint _asyncFaultAddress;

        /// <summary>
        /// Creates the bridge in its reset state.
        /// </summary>
        /// <param name="iommuImplementation">
        /// The IMPL field of the IOMMU control register, or -1 when it is not known for this
        /// machine; a read of the control register then throws.
        /// </param>
        /// <param name="iommuVersion">
        /// The VER field of the IOMMU control register (ignored when the IMPL is -1).
        /// </param>
        /// <param name="moduleId">
        /// The MBus module ID of the one processor built, which the register at 0x2000 returns.
        /// </param>
        public MbusSbusBridge(int iommuImplementation, int iommuVersion, uint moduleId)
        {
            _iommuIdentityKnown = iommuImplementation >= 0;
            _iommuIdentity = _iommuIdentityKnown
                ? ((uint)(iommuImplementation & 0xF) << 28) | ((uint)(iommuVersion & 0xF) << 24)
                : 0u;
            _moduleId = moduleId;
        }

        /// <summary>
        /// Reads a word of physical memory for the IOMMU table walk.
        /// </summary>
        /// <param name="address">
        /// PA[31:0] of the word.
        /// </param>
        /// <param name="space">
        /// PA[35:32].
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        public delegate uint PhysicalWordReader(uint address, int space);

        /// <summary>
        /// The table walk's memory read. Set by the machine before the first DMA.
        /// </summary>
        public PhysicalWordReader? PhysicalRead { get; set; }

        /// <summary>
        /// The size of the register window in bytes: up to and including the module ID register.
        /// </summary>
        public const uint WindowSize = 0x2004;

        /// <summary>
        /// The IOMMU control register as a read returns it.
        /// </summary>
        public uint IommuControl => _iommuIdentity | _iommuControl;

        /// <summary>
        /// The SBus Arbiter Enable register.
        /// </summary>
        public uint ArbiterEnable => _arbiterEnable;

        /// <summary>
        /// Clears the writable bits (an ASSUMPTION: see the file comment), and puts the AFSR and
        /// AFAR in their reset state (not confirmed by a Sun document: see the file comment).
        /// </summary>
        public void Reset()
        {
            _iommuControl = 0;
            _iommuBase = 0;
            _arbiterEnable = 0;
            System.Array.Clear(_slotConfiguration);
            ResetErrors();
        }

        /// <summary>
        /// A word read of the register at <paramref name="offset"/>.
        /// </summary>
        /// <param name="offset">
        /// The byte offset in the window, a multiple of 4.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// A register that is not built, or the IOMMU control register when its IMPL and VER
        /// are not known for this machine.
        /// </exception>
        public uint ReadRegister(uint offset)
        {
            switch (offset)
            {
                case OffIommuControl:
                    if (!_iommuIdentityKnown)
                    {
                        throw new NotSupportedException(
                            "MBus-to-SBus bridge: the IMPL and VER of the IOMMU control register (PA 0xF_E0000000) are not known for this machine; no document or boot log of it has been found.");
                    }
                    return IommuControl;
                case OffIommuBase:
                    return _iommuBase;
                case OffAsyncFaultStatus:
                    return _asyncFaultStatus;
                case OffAsyncFaultAddress:
                    return _asyncFaultAddress;
                case OffArbiterEnable:
                    return _arbiterEnable;
                case OffModuleId:
                    return _moduleId;
                default:
                    if (offset - OffSlotConfiguration < SlotCount * 4)
                    {
                        return _slotConfiguration[(offset - OffSlotConfiguration) >> 2];
                    }
                    if (TryReadTlb(offset, out uint tlb))
                    {
                        return tlb;
                    }
                    throw NotBuilt(offset, "read");
            }
        }

        /// <summary>
        /// A word write of the register at <paramref name="offset"/>.
        /// </summary>
        /// <param name="offset">
        /// The byte offset in the window, a multiple of 4.
        /// </param>
        /// <param name="value">
        /// The value written.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// A register that is not built, or a write to the module ID register.
        /// </exception>
        public void WriteRegister(uint offset, uint value)
        {
            switch (offset)
            {
                case OffIommuControl:
                    _iommuControl = value & IommuControlWritable;
                    return;
                case OffIommuBase:
                    _iommuBase = value & IommuBaseWritable;
                    return;
                case OffFlushAll:
                    FlushTlb(all: true, 0);
                    return;
                case OffFlushPage:
                    FlushTlb(all: false, value);
                    return;
                case OffAsyncFaultStatus:
                    WriteAsyncFaultStatus(value);
                    return;
                case OffAsyncFaultAddress:
                    _asyncFaultAddress = value;
                    return;
                case OffArbiterEnable:
                    _arbiterEnable = value & ArbiterWritable;
                    return;
                default:
                    if (offset - OffSlotConfiguration < SlotCount * 4)
                    {
                        _slotConfiguration[(offset - OffSlotConfiguration) >> 2] = value & SlotConfigurationWritable;
                        return;
                    }
                    if (TryWriteTlb(offset, value))
                    {
                        return;
                    }
                    throw NotBuilt(offset, "write");
            }
        }

        /// <summary>
        /// Translates an SBus DVMA address to the 36-bit physical address it reaches, through the
        /// IOMMU table (see the file comment for the sources).
        /// </summary>
        /// <param name="dvma">
        /// The address the SBus master drives.
        /// </param>
        /// <param name="isWrite">
        /// True for a write by the master.
        /// </param>
        /// <param name="physicalAddress">
        /// PA[31:0].
        /// </param>
        /// <param name="space">
        /// PA[35:32].
        /// </param>
        /// <returns>
        /// <see cref="DvmaRefusal.None"/>, or why the address was not translated.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// <see cref="PhysicalRead"/> is not set.
        /// </exception>
        public DvmaRefusal TranslateDvma(uint dvma, bool isWrite, out uint physicalAddress, out int space)
        {
            physicalAddress = 0;
            space = 0;
            if ((_iommuControl & IommuEnable) == 0)
            {
                return DvmaRefusal.TranslationOff;
            }
            PhysicalWordReader read = PhysicalRead
                ?? throw new InvalidOperationException("MBus-to-SBus bridge: no physical memory reader for the IOMMU table walk.");

            int range = (int)((_iommuControl & IommuRangeMask) >> IommuRangeShift);
            ulong window = (ulong)SmallestWindow << range;
            uint windowBase = (uint)(0x1_0000_0000UL - window);
            if (dvma < windowBase)
            {
                return DvmaRefusal.BelowWindow;
            }

            // Base register = table PA >> 4, so the table starts at PA[35:14] = IBA.
            ulong tableAddress = (ulong)_iommuBase << 4;
            ulong tableSize = window >> (IoPageShift - 2);   // 4 bytes per 4 KB page
            if ((tableAddress & (tableSize - 1)) != 0)
            {
                return DvmaRefusal.TableNotAligned;
            }
            ulong iopteAddress = tableAddress + ((ulong)((dvma - windowBase) >> IoPageShift) << 2);
            uint iopte = read((uint)iopteAddress, (int)(iopteAddress >> 32));
            if ((iopte & IopteValid) == 0)
            {
                return DvmaRefusal.InvalidEntry;
            }
            if (isWrite && (iopte & IopteWritable) == 0)
            {
                return DvmaRefusal.ReadOnlyPage;
            }

            // PPN bits 31:8 = PA[35:12].
            ulong pa = ((ulong)(iopte & IoptePpnMask) << 4) | (dvma & IoPageOffsetMask);
            physicalAddress = (uint)pa;
            space = (int)(pa >> 32);
            return DvmaRefusal.None;
        }

        private static NotSupportedException NotBuilt(uint offset, string what)
        {
            return new NotSupportedException(
                $"MBus-to-SBus bridge: a {what} of PA 0xF_{0xE000_0000u + offset:X8} (offset 0x{offset:X4}); that register is not built, no document for it has been found.");
        }
    }
}
