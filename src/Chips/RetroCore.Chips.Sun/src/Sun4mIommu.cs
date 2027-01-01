//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from QEMU:
//   https://gitlab.com/qemu-project/qemu/-/blob/master/hw/sparc/sun4m_iommu.c
//   (c) 2003-2005 Fabrice Bellard, MIT licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.Chips.Sun
{
    /*
        Sun-4m IOMMU — SBus DMA virtual-to-physical translator.

        Sits between every SBus device (ESP SCSI, LANCE Ethernet, framebuffer
        DMA) and main memory. When enabled, an SBus master generates a 32-bit
        "DVMA" virtual address; the IOMMU walks a single-level IOPTE table to
        get a physical address. When disabled (control register bit 0 = 0),
        DVMA addresses pass straight through.

        Reference: Texas Instruments TMS390S10 microSPARC Reference Guide,
        Revision 02 of 15 December 1992 (SPARCclassic Engine OEM Technical
        Manual, Part Two, 801-3137-10):
          4.0.2.5  IO Page Table Entry (Figure 4.7)
          4.0.6    IOMMU registers (Table 4.18 control space map)
          4.0.6.1  IO MMU Control Register (Figure 4.16, Table 4.19)
          4.0.6.2  IO MMU Base Address Register (Figure 4.17)
          4.0.6.5  Asynchronous Fault Status Register
          4.0.9    the one-level IO table walk
        That manual is for the microSPARC-I (SPARCclassic, LX). The SS5's
        microSPARC-II has not been checked against a document: only a 6-page
        datasheet with no IOMMU detail was found.

        Single-level walk (vs the SRMMU's three levels):

            limit = 16 MB << RANGE; X = 23 + RANGE (highest translated VA bit)
            VA bits 31:X+1 must all be 1, otherwise the DVMA master gets an
            SBus error acknowledge (4.0.6.1, 4.0.9).
            iopte_pa = (IBAR[26:10+RANGE] << 4) | (VA[X:12] << 2)   (Table 4.19)

            IOPTE (Figure 4.7):
              bits 31:27   reserved, read as zero
              bits 26:8    PPN = PA[30:12]
              bits 7:3     reserved
              bit  2       W   writes allowed (reads always allowed)
              bit  1       V   valid
              bit  0       WAZ written as zero by software

            physical address = (PPN << 12) | VA[11:0]

        A translation failure is not written to the AFSR: 4.0.6.5 says the
        AFSR "is used only for PIO operations". The failure goes back to the
        DMA master, which reports it itself (the NCR89C100 DMA2 sets
        D_ERR_PEND / E_ERR_PEND), so Translate only returns false.

        Not modelled:
          - The per-slot IOMMU bypass (4.0.7): the SSCR bits are kept
            (Figure 4.21), but BY and SA30 do not change a translation. Every
            DMA master on this machine is the SCSI/Ethernet master (SBAE[4]),
            which has no SSCR; no slot 0-3 master exists.
          - Parity errors, so the memory fault registers (0x10001020/24,
            4.0.6.8, 4.0.6.9) never hold an error and never lock. They are
            "loaded on every request to memory unless locked", so a read
            returns the last memory request, which the machine supplies through
            LastMemoryRequest; the machine throws when it cannot know that
            request, and so does a read with no machine wired.
          - An IOPTE TLB: every translation reads the table, so the flush
            registers have nothing to flush.
    */

    /// <summary>
    /// Sun-4m I/O MMU. Translates SBus DMA addresses through a single-level
    /// IOPTE table to physical addresses. Used by ESP SCSI, LANCE Ethernet
    /// and any other SBus DMA master.
    /// </summary>
    /// <remarks>
    /// Like <see cref="Srmmu"/>, the IOMMU walks tables that live in main
    /// RAM, so the host machine wires the <see cref="PhysicalReadUInt32"/>
    /// callback at construction.
    /// </remarks>
    public sealed class Sun4mIommu
    {
        // ── IOPTE bits (Figure 4.7) ─────────────────────────────────────
        private const uint IopteValid = 0x00000002u;        // V, bit 1
        private const uint IopteWrite = 0x00000004u;        // W, bit 2
        private const uint IoptePageMask = 0x07FFFF00u;     // PPN, bits 26:8 = PA[30:12]

        // ── Control register identity (Figure 4.16) ─────────────────────
        // "IMPL ... hardwired to 0x4 and read only", "VER ... hardwired to 0x1".
        private const uint CtrlImplVer = 0x41000000u;

        // ── Page size (4 KB) ────────────────────────────────────────────
        private const int IommuPageShift = 12;
        private const uint IommuPageSize = 1u << IommuPageShift;
        private const uint IommuPageMask = ~(IommuPageSize - 1u);   // 0xFFFFF000

        // ── Control register fields ─────────────────────────────────────
        private const uint CtrlEnable = 0x00000001u;
        private const uint CtrlRangeMask = 0x0000001Cu;

        // RNGE field → DVMA window base (iostart) lookup. Index = (ctrl >> 2) & 7.
        private static readonly uint[] s_rangeIostart = new uint[]
        {
            0xFF000000u,   // 0 = 16 MB
            0xFE000000u,   // 1 = 32 MB
            0xFC000000u,   // 2 = 64 MB
            0xF8000000u,   // 3 = 128 MB
            0xF0000000u,   // 4 = 256 MB
            0xE0000000u,   // 5 = 512 MB
            0xC0000000u,   // 6 = 1 GB
            0x80000000u,   // 7 = 2 GB
        };

        /// <summary>
        /// Control register, writable bits only: bit 0 = ME (enable), bits 4:2 = RANGE.
        /// </summary>
        /// <remarks>
        /// IMPL and VER (bits 31:24) are hardwired; <see cref="ReadRegister"/> adds them on a read.
        /// </remarks>
        public uint ControlRegister;

        /// <summary>Base register. IOPTE table physical address, shifted right by 4.</summary>
        public uint BaseRegister;

        /// <summary>Asynchronous fault status register.</summary>
        public uint AsyncFaultStatus;

        /// <summary>Asynchronous fault address register.</summary>
        public uint AsyncFaultAddress;

        /// <summary>Arbiter enable register (per-master enables — accepted but unused in emulation).</summary>
        public uint ArbiterEnable;

        /// <summary>
        /// SBus slot configuration registers SSCR0 to SSCR3 (Figure 4.21), the implemented bits only.
        /// </summary>
        public readonly uint[] SlotConfiguration = new uint[4];

        /// <summary>
        /// The SBAE field of the MID register (Figure 4.24), in its register position, bits 20:16.
        /// </summary>
        public uint ArbitrationEnable;

        /// <summary>Physical-memory reader callback. Set by the host machine after construction.</summary>
        public Func<uint, uint>? PhysicalReadUInt32;

        /// <summary>
        /// Describes the last memory request, for a read of the MFSR or MFAR. Set by the host machine.
        /// </summary>
        public LastMemoryRequestSource? LastMemoryRequest;

        /// <summary>
        /// Told about every write to the MFSR or MFAR. Set by the host machine.
        /// </summary>
        public MemoryFaultRegisterWritten? MemoryFaultWritten;

        /// <summary>
        /// Returns the last memory request before the access now being made.
        /// </summary>
        /// <returns>
        /// The request; the source throws <see cref="NotSupportedException"/> when it cannot know it.
        /// </returns>
        public delegate MemoryRequest LastMemoryRequestSource();

        /// <summary>
        /// Reports a write to the MFSR or MFAR.
        /// </summary>
        /// <param name="offset">
        /// The byte offset in the register window: 0x1020 for the MFSR, 0x1024 for the MFAR.
        /// </param>
        /// <param name="value">
        /// The value written.
        /// </param>
        public delegate void MemoryFaultRegisterWritten(uint offset, uint value);

        /// <summary>
        /// The CPU's module error output (the level 15 request for an asynchronous fault) changed.
        /// </summary>
        /// <param name="asserted">
        /// True while the AFSR holds an error.
        /// </param>
        public delegate void ModuleErrorChanged(bool asserted);

        /// <summary>
        /// Raised when an asynchronous fault is recorded in an empty AFSR, and when a read of the
        /// AFSR clears a recorded fault.
        /// </summary>
        /// <remarks>
        /// Table 10.1 says a CPU write that gets an SBus error acknowledge or times out causes "L15
        /// interrupt using CP_STAT", and 4.0.11 that "an external interrupt is driven for
        /// asynchronous faults". ASSUMPTION: the guide does not say how long the output stays
        /// driven; it is modelled as held while the AFSR holds the fault, and dropped by the read
        /// that clears the AFSR (4.0.6.5). Listed in the Sun-4m BUGS.md.
        /// </remarks>
        public event ModuleErrorChanged? OnModuleErrorChanged;

        /// <summary>Human-readable name for trace / debugger UIs.</summary>
        public string Name { get; set; } = "Sun4mIommu";

        /// <summary>True when the enable bit (CTRL bit 0) is set — DVMA addresses are translated.</summary>
        public bool IsEnabled => (ControlRegister & CtrlEnable) != 0;

        /// <summary>Computed DVMA window base from the RNGE field. Defaults to 0xFF000000 (16 MB range).</summary>
        public uint IoStart => s_rangeIostart[(ControlRegister & CtrlRangeMask) >> 2];

        /// <summary>Construct a fresh IOMMU. Caller wires <see cref="PhysicalReadUInt32"/> before the first translation.</summary>
        public Sun4mIommu()
        {
            Reset();
        }

        /// <summary>Hardware reset — clears every control register and the fault state.</summary>
        public void Reset()
        {
            ControlRegister = 0;
            BaseRegister = 0;
            bool hadFault = (AsyncFaultStatus & AfsrError) != 0;
            AsyncFaultStatus = 0;
            AsyncFaultAddress = 0;
            ArbiterEnable = 0;
            Array.Clear(SlotConfiguration, 0, SlotConfiguration.Length);
            ArbitrationEnable = 0;
            if (hadFault)
            {
                OnModuleErrorChanged?.Invoke(false);
            }
        }

        /// <summary>
        /// Translate a DVMA address into a physical address.
        /// </summary>
        /// <param name="dvmaAddress">
        /// Virtual DMA address from an SBus master.
        /// </param>
        /// <param name="isWrite">
        /// True for an SBus write transaction.
        /// </param>
        /// <param name="physicalAddress">
        /// Translated physical address on success; 0 on failure.
        /// </param>
        /// <returns>
        /// <c>true</c> when translation succeeded; <c>false</c> when the DVMA master gets an error acknowledge.
        /// </returns>
        /// <remarks>
        /// When <see cref="IsEnabled"/> is false, the input is returned unchanged.
        /// Failure cases, from the microSPARC Reference Guide:
        ///  - VA bits above the RANGE limit not all 1 (4.0.6.1, 4.0.9).
        ///  - IOPTE V bit clear (Figure 4.7).
        ///  - A write to an IOPTE with W clear (Figure 4.7: "When this bit is zero only reads are allowed").
        /// A failure leaves the fault registers alone; the AFSR is for PIO only (4.0.6.5).
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(uint dvmaAddress, bool isWrite, out uint physicalAddress)
        {
            physicalAddress = 0;
            if (!IsEnabled)
            {
                physicalAddress = dvmaAddress;
                return true;
            }

            uint ioStart = IoStart;
            if ((dvmaAddress & ioStart) != ioStart || PhysicalReadUInt32 == null)
            {
                return false;
            }

            // Table 4.19: PA[30:0] = IBAR[26:10+RANGE], VA[X:12], b'00'. The base
            // register keeps PA[30:14] in bits 26:10, so shifting it left 4 gives the
            // table address; the low IBAR bits that the index replaces are dropped.
            int range = (int)((ControlRegister & CtrlRangeMask) >> 2);
            uint tableBase = (BaseRegister << 4) & ~((0x4000u << range) - 1u);
            uint index = (dvmaAddress & ~ioStart) >> IommuPageShift;
            uint iopte = PhysicalReadUInt32(tableBase | (index << 2));

            if ((iopte & IopteValid) == 0 || (isWrite && (iopte & IopteWrite) == 0))
            {
                return false;
            }

            physicalAddress = ((iopte & IoptePageMask) << 4) | (dvmaAddress & ~IommuPageMask);
            return true;
        }

        /// <summary>
        /// Record a CPU write that failed on the SBus in the AFSR and AFAR (Table 10.1).
        /// </summary>
        /// <remarks>
        /// The first fault sets ERR, TO or BE, SIZE, S, FAV and the forced 1000 in bits 23:20
        /// (Figure 4.19), and the physical address in the AFAR, bit 31 zero (Figure 4.20). A fault
        /// while the AFSR holds one sets ME only: "Multiple errors set the ME bit, but do not change
        /// any other states", and the AFAR "is only held when an error is reflected in the AFSR".
        /// RD stays 0: a failed CPU read takes a data access error trap instead (Table 10.1).
        /// </remarks>
        /// <param name="physicalAddress">
        /// The physical address of the write.
        /// </param>
        /// <param name="timeout">
        /// True for a time-out (TO), false for an error acknowledge (BE).
        /// </param>
        /// <param name="widthBytes">
        /// The width of the write: 1, 2 or 4, put in SIZE as the SBus transfer size (word 000,
        /// byte 001, half-word 010; SBSIZE pin table of the guide).
        /// </param>
        /// <param name="supervisor">
        /// True when the CPU was in supervisor mode.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// A width other than 1, 2 or 4.
        /// </exception>
        public void RecordAsyncWriteFault(uint physicalAddress, bool timeout, int widthBytes, bool supervisor)
        {
            uint size = widthBytes switch
            {
                4 => 0u,
                1 => 1u,
                2 => 2u,
                _ => throw new ArgumentOutOfRangeException(nameof(widthBytes), widthBytes, "an SBus CPU write is 1, 2 or 4 bytes"),
            };
            if ((AsyncFaultStatus & AfsrError) != 0)
            {
                AsyncFaultStatus |= AfsrMultipleError;
                return;
            }
            AsyncFaultStatus = AfsrError
                | (timeout ? AfsrTimeout : AfsrBusError)
                | (size << AfsrSizeShift)
                | (supervisor ? AfsrSupervisor : 0u)
                | AfsrForced
                | AfsrFaultAddressValid;
            AsyncFaultAddress = physicalAddress & AfarMask;
            OnModuleErrorChanged?.Invoke(true);
        }

        /// <summary>Reset a TLB the chip would have if we modeled one. Today a no-op — every translation walks the IOPTE table fresh.</summary>
        public void FlushTlb()
        {
            // No software TLB yet.
        }

        // ── Register-level access for the machine-side dispatcher ────────
        //
        // The Sun-4m machine maps the IOMMU register window at 0x10000000.
        // Byte offsets in the window, from the SBus and IO MMU control space
        // map (microSPARC Reference Guide, Table 4.18):
        //   0x0000  IO MMU Control Register
        //   0x0004  IO MMU Base Address Register
        //   0x0014  Flush All TLB Entries (write)
        //   0x0018  Address Flush Register (write)
        //   0x1000  Asynchronous Fault Status Register
        //   0x1004  Asynchronous Fault Address Register
        //   0x1008  "arbiter enable": NOT in Table 4.18. Kept as a plain
        //           read/write register; no document for it has been found.

        private const int IdxControl = 0x0000;
        private const int IdxBase = 0x0001;
        private const int IdxTlbFlush = 0x0005;
        private const int IdxPageFlush = 0x0006;
        private const int IdxAfsr = 0x0400;
        private const int IdxAfar = 0x0401;
        private const int IdxAer = 0x0402;
        private const int IdxSlotConfig0 = 0x0404;           // 0x1010, SSCR0 (4.0.6.7)
        private const int IdxSlotConfig3 = 0x0407;           // 0x101C, SSCR3
        private const int IdxMemoryFaultStatus = 0x0408;     // 0x1020, MFSR (4.0.6.8)
        private const int IdxMemoryFaultAddress = 0x0409;    // 0x1024, MFAR (4.0.6.9)
        private const int IdxMid = 0x0800;                   // 0x2000, MID (4.0.6.10)

        private const uint SscrMask = 0x0001_0007u;          // Figure 4.21: SA30 16, BA16 2, BA8 1, BY 0
        private const uint MidSbaeMask = 0x001F_0000u;       // Figure 4.24: SBAE[4:0] in bits 20:16
        private const uint MidConstant = 0x8u;               // Figure 4.24: MID, read only

        // Figure 4.22, Memory Fault Status Register.
        private const uint MfsrErrorBits = 0x8008_6000u;     // ERR 31, ME 19, PERR[1:0] 14:13
        private const int MfsrSupervisorShift = 24;          // S
        private const int MfsrCpuShift = 23;                 // CP
        private const int MfsrBootModeShift = 12;            // BM
        private const int MfsrCacheableShift = 11;           // C
        private const int MfsrTypeShift = 4;                 // Type[3:0], Table 4.20
        private const uint MfarMask = 0x7FFF_FFFFu;          // Figure 4.23: bit 31 reads as zero

        // AFSR fields (Figure 4.19 and the TMS390S10 data sheet's bit list).
        private const uint AfsrError = 1u << 31;             // ERR: one of LE, TO, BE
        private const uint AfsrTimeout = 1u << 29;           // TO
        private const uint AfsrBusError = 1u << 28;          // BE: an error acknowledge
        private const int AfsrSizeShift = 25;                // SIZE, bits 27:25
        private const uint AfsrSupervisor = 1u << 24;        // S
        private const uint AfsrForced = 0x8u << 20;          // bits 23:20 forced to 1000
        private const uint AfsrMultipleError = 1u << 19;     // ME
        private const uint AfsrFaultAddressValid = 1u << 17; // FAV
        private const uint AfarMask = 0x7FFF_FFFFu;          // Figure 4.20: bit 31 reads as zero

        /// <summary>
        /// Read one of the IOMMU registers by byte offset within the register window.
        /// </summary>
        /// <param name="offset">
        /// Byte offset from the start of the IOMMU register window.
        /// </param>
        /// <param name="peek">
        /// True for a debugger read: the AFSR is not cleared, and the MFSR and MFAR throw.
        /// </param>
        /// <returns>
        /// The register value; 0 for an offset that is not modelled.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// A peek of the MFSR or MFAR: their value is the last memory request before a CPU load,
        /// worked out by the machine during that load, and a debugger read is not one.
        /// </exception>
        /// <remarks>
        /// The control register reads IMPL = 4 and VER = 1 in bits 31:24 (Figure 4.16).
        /// Reading the AFSR clears it (4.0.6.5: "Reading this register clears it"), except bits 23:20,
        /// which Figure 4.19 gives as forced to 1000: they are added on every read, so a cleared AFSR
        /// reads 0x00800000.
        /// </remarks>
        public uint ReadRegister(uint offset, bool peek = false)
        {
            int idx = (int)(offset >> 2);
            switch (idx)
            {
                case IdxControl: return CtrlImplVer | (ControlRegister & 0x0000001Du);
                case IdxBase: return BaseRegister;
                case IdxAfsr:
                {
                    // Bits 23:20 are forced to 1000 (Figure 4.19), whatever is stored.
                    uint afsr = AsyncFaultStatus | AfsrForced;
                    if (!peek)
                    {
                        AsyncFaultStatus = 0;
                        if ((afsr & AfsrError) != 0)
                        {
                            OnModuleErrorChanged?.Invoke(false);
                        }
                    }
                    return afsr;
                }
                case IdxAfar: return AsyncFaultAddress;
                case IdxAer: return ArbiterEnable;
                case IdxMid: return ArbitrationEnable | MidConstant;
                case IdxMemoryFaultStatus:
                {
                    if (peek)
                    {
                        throw MemoryFaultRegisterNotPeekable(offset);
                    }
                    // 4.0.6.8: loaded on every request to memory unless locked. No parity error is
                    // modelled, so ERR, ME and PERR are zero and the register is never locked; the
                    // other fields describe the last request. Reading unlocks, which changes nothing here.
                    MemoryRequest last = LastRequestOrThrow(offset);
                    return (last.Supervisor ? 1u << MfsrSupervisorShift : 0u)
                         | (last.FromCpu ? 1u << MfsrCpuShift : 0u)
                         | (last.BootMode ? 1u << MfsrBootModeShift : 0u)
                         | (last.Cacheable ? 1u << MfsrCacheableShift : 0u)
                         | ((uint)last.Type << MfsrTypeShift);
                }
                case IdxMemoryFaultAddress:
                    if (peek)
                    {
                        throw MemoryFaultRegisterNotPeekable(offset);
                    }
                    // 4.0.6.9: the physical address, loaded on every request unless locked.
                    return LastRequestOrThrow(offset).PhysicalAddress & MfarMask;
                default:
                    if (idx >= IdxSlotConfig0 && idx <= IdxSlotConfig3)
                    {
                        return SlotConfiguration[idx - IdxSlotConfig0];
                    }
                    return 0;
            }
        }

        /// <summary>
        /// Write one of the IOMMU registers by byte offset.
        /// </summary>
        /// <param name="offset">
        /// Byte offset from the start of the IOMMU register window.
        /// </param>
        /// <param name="value">
        /// The value written.
        /// </param>
        public void WriteRegister(uint offset, uint value)
        {
            int idx = (int)(offset >> 2);
            switch (idx)
            {
                case IdxControl:
                    // Figure 4.16: only RANGE (bits 4:2) and ME (bit 0) are writable;
                    // bits 23:5 and 1 are not implemented and read as zero.
                    ControlRegister = value & 0x0000001Du;
                    break;
                case IdxBase:
                    // Figure 4.17: IBA in bits 26:10; bits 31:27 and 9:0 read as zero.
                    BaseRegister = value & 0x07FFFC00u;
                    break;
                case IdxTlbFlush:
                case IdxPageFlush:
                    FlushTlb();
                    break;
                case IdxAfsr:
                    // Not from the document: the write mask below came with the
                    // original port. 4.0.6.5/4.0.6.6 say bits 23:20 are forced to
                    // 1000, bits 16:0 read as zero, and writing the AFSR unlocks the AFAR.
                    AsyncFaultStatus = value & 0xFF0FFFFFu;
                    break;
                case IdxAfar:
                    AsyncFaultAddress = value;
                    break;
                case IdxAer:
                    ArbiterEnable = value;
                    break;
                case IdxMid:
                    // Figure 4.24: SBAE is read/write; the MID field ignores writes.
                    ArbitrationEnable = value & MidSbaeMask;
                    break;
                case IdxMemoryFaultStatus:
                case IdxMemoryFaultAddress:
                    // Table 4.18 lists both as R/W, and the guide does not say what a write does.
                    // A write that sets an error bit could lock the register, which the guide does
                    // not cover, so it throws. Any other written value lasts only until the next
                    // memory request reloads the register; the machine is told, so a read that
                    // could still see the written value fails instead of guessing.
                    if (idx == IdxMemoryFaultStatus && (value & MfsrErrorBits) != 0)
                    {
                        throw new NotSupportedException(
                            $"Sun4mIommu: write of 0x{value:X8} to the MFSR sets ERR, ME or PERR. " +
                            "The microSPARC guide (4.0.6.8) does not say what writing an error bit does.");
                    }
                    if (MemoryFaultWritten == null)
                    {
                        throw MemoryFaultRegistersNotModelled(offset);
                    }
                    MemoryFaultWritten(offset, value);
                    break;
                default:
                    if (idx >= IdxSlotConfig0 && idx <= IdxSlotConfig3)
                    {
                        SlotConfiguration[idx - IdxSlotConfig0] = value & SscrMask;
                    }
                    break;                                       // not modelled — dropped
            }
        }

        private MemoryRequest LastRequestOrThrow(uint offset)
        {
            if (LastMemoryRequest == null)
            {
                throw MemoryFaultRegistersNotModelled(offset);
            }
            return LastMemoryRequest();
        }

        private static NotSupportedException MemoryFaultRegistersNotModelled(uint offset)
        {
            return new NotSupportedException(
                $"Sun4mIommu: memory fault register at control space offset 0x{offset:X4} (MFSR 0x1020 / MFAR 0x1024). " +
                "The microSPARC guide (4.0.6.8, 4.0.6.9) loads them on every memory request, and no machine supplies that request.");
        }

        private static NotSupportedException MemoryFaultRegisterNotPeekable(uint offset)
        {
            return new NotSupportedException(
                $"Sun4mIommu: debugger read of the memory fault register at control space offset 0x{offset:X4}. " +
                "It holds the last memory request before a CPU load (4.0.6.8, 4.0.6.9), which the machine works out " +
                "during that load; outside one there is no value to show.");
        }

        /// <summary>
        /// Memory request types, as the MFSR Type field records them (Table 4.20).
        /// </summary>
        public enum MemoryRequestType
        {
            /// <summary>No memory operation.</summary>
            Nop = 0x0,
            /// <summary>Read of 64 bits (2 words).</summary>
            Read64 = 0x1,
            /// <summary>Read of 128 bits (4 words).</summary>
            Read128 = 0x2,
            /// <summary>Read of 256 bits (8 words).</summary>
            Read256 = 0x4,
            /// <summary>Write of 8 bits (1 byte).</summary>
            Write8 = 0x9,
            /// <summary>Write of 16 bits (2 bytes).</summary>
            Write16 = 0xA,
            /// <summary>Write of 32 bits (1 word).</summary>
            Write32 = 0xB,
            /// <summary>Write of 64 bits (2 words).</summary>
            Write64 = 0xC,
        }

        /// <summary>
        /// One request to memory, with the fields the MFSR and MFAR record (Figures 4.22, 4.23).
        /// </summary>
        public readonly struct MemoryRequest
        {
            /// <summary>
            /// The request type.
            /// </summary>
            public readonly MemoryRequestType Type;

            /// <summary>
            /// S: the CPU was in supervisor mode.
            /// </summary>
            public readonly bool Supervisor;

            /// <summary>
            /// CP: the CPU made the request.
            /// </summary>
            public readonly bool FromCpu;

            /// <summary>
            /// BM: the PCR showed boot mode.
            /// </summary>
            public readonly bool BootMode;

            /// <summary>
            /// C: for a CPU request, the C bit of the PTE; otherwise false.
            /// </summary>
            public readonly bool Cacheable;

            /// <summary>
            /// The physical address of the request.
            /// </summary>
            public readonly uint PhysicalAddress;

            /// <summary>
            /// Creates a request description.
            /// </summary>
            /// <param name="type">
            /// The request type.
            /// </param>
            /// <param name="supervisor">
            /// The S field.
            /// </param>
            /// <param name="fromCpu">
            /// The CP field.
            /// </param>
            /// <param name="bootMode">
            /// The BM field.
            /// </param>
            /// <param name="cacheable">
            /// The C field.
            /// </param>
            /// <param name="physicalAddress">
            /// The physical address.
            /// </param>
            public MemoryRequest(MemoryRequestType type, bool supervisor, bool fromCpu, bool bootMode,
                bool cacheable, uint physicalAddress)
            {
                Type = type;
                Supervisor = supervisor;
                FromCpu = fromCpu;
                BootMode = bootMode;
                Cacheable = cacheable;
                PhysicalAddress = physicalAddress;
            }
        }
    }
}
