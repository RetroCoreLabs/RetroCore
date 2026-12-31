//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;
using RetroCore.Chips.Ncr.SCSI.Legacy.NCR5380;
using RetroCore.Common;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// Raised when the Sun-3 SI board IRQ output line changes state.
    /// </summary>
    /// <param name="asserted">New host IRQ pin state — true = asserted, false = released.</param>
    public delegate void Sun3SIBoardInterruptChanged(bool asserted);

    /// <summary>
    /// Host DMA read callback — the SI board calls this to fetch one byte from system RAM
    /// at the supplied DVMA physical address during a SCSI write (memory → SCSI) transfer.
    /// </summary>
    /// <param name="physicalAddress">DVMA physical address.</param>
    /// <returns>The byte at the supplied address.</returns>
    public delegate byte Sun3SIBoardDmaRead(uint physicalAddress);

    /// <summary>
    /// Host DMA write callback — the SI board calls this to deposit one byte into system RAM
    /// at the supplied DVMA physical address during a SCSI read (SCSI → memory) transfer.
    /// </summary>
    /// <param name="physicalAddress">DVMA physical address.</param>
    /// <param name="value">Byte to store.</param>
    public delegate void Sun3SIBoardDmaWrite(uint physicalAddress, byte value);

    /// <summary>
    /// SI board registers that both board variants have, for the Cli chip
    /// browser. The NCR 5380 at offsets 0x00-0x07 has its own map
    /// (<see cref="RetroCore.Chips.Ncr.SCSI.NCR5380.Ncr5380Register"/>).
    /// </summary>
    /// <remarks>
    /// The SI board's 16-bit registers are big-endian: the high byte is at
    /// the lower offset.
    /// </remarks>
    public enum Sun3SIRegister
    {
        /// <summary>
        /// Offset 0x16 -- FIFO count, bits 15-8.
        /// </summary>
        [System.ComponentModel.Description("FIFO count, bits 15-8 -- the DMA byte count the driver programs")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoCountHigh = 0x16,

        /// <summary>
        /// Offset 0x17 -- FIFO count, bits 7-0.
        /// </summary>
        [System.ComponentModel.Description("FIFO count, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoCountLow = 0x17,

        /// <summary>
        /// Offset 0x18 -- CSR high byte (status bits 15-8).
        /// </summary>
        [System.ComponentModel.Description("CSR bits 15-8 -- interrupt sources, FIFO state, DMA errors (read-only)")]
        [ChipRegisterBits(typeof(Sun3SICsrHighBits), Access = RegisterAccess.ReadOnly)]
        CsrHigh = 0x18,

        /// <summary>
        /// Offset 0x19 -- CSR low byte (control bits 7-0).
        /// </summary>
        [System.ComponentModel.Description("CSR bits 7-0 -- reset lines, interrupt enable, DMA direction")]
        [ChipRegisterBits(typeof(Sun3SICsrLowBits), Access = RegisterAccess.ReadWrite)]
        CsrLow = 0x19,
    }

    /// <summary>
    /// SI board registers of the on-board variant (Sun-3/50, Sun-3/60) for
    /// the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// On a VME board these offsets read back whatever was last stored there.
    /// </remarks>
    public enum Sun3SIOnboardRegister
    {
        /// <summary>
        /// Offset 0x10 -- AM9516 UDC data, bits 15-8.
        /// </summary>
        [System.ComponentModel.Description("Onboard: AM9516 UDC data latch, bits 15-8 (the UDC register picked by the UDC address)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UdcDataHigh = 0x10,

        /// <summary>
        /// Offset 0x11 -- AM9516 UDC data, bits 7-0.
        /// </summary>
        [System.ComponentModel.Description("Onboard: AM9516 UDC data latch, bits 7-0; a write here commits the UDC register write")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UdcDataLow = 0x11,

        /// <summary>
        /// Offset 0x12 -- AM9516 UDC address, bits 15-8.
        /// </summary>
        [System.ComponentModel.Description("Onboard: AM9516 UDC address (register number), bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UdcAddressHigh = 0x12,

        /// <summary>
        /// Offset 0x13 -- AM9516 UDC address, bits 7-0.
        /// </summary>
        [System.ComponentModel.Description("Onboard: AM9516 UDC address (register number), bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UdcAddressLow = 0x13,

        /// <summary>
        /// Offset 0x14 -- FIFO data, bits 15-8.
        /// </summary>
        [System.ComponentModel.Description("Onboard: FIFO data, bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoDataHigh = 0x14,

        /// <summary>
        /// Offset 0x15 -- FIFO data, bits 7-0.
        /// </summary>
        [System.ComponentModel.Description("Onboard: FIFO data, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoDataLow = 0x15,
    }

    /// <summary>
    /// SI board registers of the VME variant (Sun-3 Carrera) for the Cli
    /// chip browser.
    /// </summary>
    /// <remarks>
    /// On an on-board SI these offsets read back whatever was last stored there.
    /// </remarks>
    public enum Sun3SIVmeRegister
    {
        /// <summary>
        /// Offset 0x08 -- DMA address, bits 31-24.
        /// </summary>
        [System.ComponentModel.Description("VME: DMA address, bits 31-24")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress0 = 0x08,

        /// <summary>
        /// Offset 0x09 -- DMA address, bits 23-16.
        /// </summary>
        [System.ComponentModel.Description("VME: DMA address, bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress1 = 0x09,

        /// <summary>
        /// Offset 0x0A -- DMA address, bits 15-8.
        /// </summary>
        [System.ComponentModel.Description("VME: DMA address, bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress2 = 0x0A,

        /// <summary>
        /// Offset 0x0B -- DMA address, bits 7-0.
        /// </summary>
        [System.ComponentModel.Description("VME: DMA address, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress3 = 0x0B,

        /// <summary>
        /// Offset 0x0C -- DMA count, bits 31-24.
        /// </summary>
        [System.ComponentModel.Description("VME: DMA count, bits 31-24")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCount0 = 0x0C,

        /// <summary>
        /// Offset 0x0D -- DMA count, bits 23-16.
        /// </summary>
        [System.ComponentModel.Description("VME: DMA count, bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCount1 = 0x0D,

        /// <summary>
        /// Offset 0x0E -- DMA count, bits 15-8.
        /// </summary>
        [System.ComponentModel.Description("VME: DMA count, bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCount2 = 0x0E,

        /// <summary>
        /// Offset 0x0F -- DMA count, bits 7-0.
        /// </summary>
        [System.ComponentModel.Description("VME: DMA count, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCount3 = 0x0F,

        /// <summary>
        /// Offset 0x1A -- byte pack register high, first byte.
        /// </summary>
        [System.ComponentModel.Description("VME: BPR high, bits 15-8 (read-only, reads 0)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BprHigh0 = 0x1A,

        /// <summary>
        /// Offset 0x1B -- byte pack register high, second byte.
        /// </summary>
        [System.ComponentModel.Description("VME: BPR high, bits 7-0 (read-only, reads 0)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BprHigh1 = 0x1B,

        /// <summary>
        /// Offset 0x1C -- byte pack register low, first byte.
        /// </summary>
        [System.ComponentModel.Description("VME: BPR low, bits 15-8 (read-only, reads 0)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BprLow0 = 0x1C,

        /// <summary>
        /// Offset 0x1D -- byte pack register low, second byte.
        /// </summary>
        [System.ComponentModel.Description("VME: BPR low, bits 7-0 (read-only, reads 0)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BprLow1 = 0x1D,

        /// <summary>
        /// Offset 0x1E -- interrupt vector / address modifier, bits 15-8.
        /// </summary>
        [System.ComponentModel.Description("VME: interrupt vector / address modifier, bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        IvAmHigh = 0x1E,

        /// <summary>
        /// Offset 0x1F -- interrupt vector / address modifier, bits 7-0.
        /// </summary>
        [System.ComponentModel.Description("VME: interrupt vector / address modifier, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        IvAmLow = 0x1F,

        /// <summary>
        /// Offset 0x20 -- FIFO count, bits 31-24.
        /// </summary>
        [System.ComponentModel.Description("VME: FIFO count, bits 31-24 (read-only)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FifoCountTop0 = 0x20,

        /// <summary>
        /// Offset 0x21 -- FIFO count, bits 23-16.
        /// </summary>
        [System.ComponentModel.Description("VME: FIFO count, bits 23-16 (read-only)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FifoCountTop1 = 0x21,
    }

    /// <summary>
    /// SI board CSR bits 15-8 (the byte at offset 0x18), from the
    /// <c>CSR_*</c> constants in <see cref="Sun3SIBoard"/>.
    /// </summary>
    [Flags]
    public enum Sun3SICsrHighBits : byte
    {
        /// <summary>
        /// CSR bit 8 -- DMA interrupt.
        /// </summary>
        [System.ComponentModel.Description("INT_DMA: DMA interrupt pending")]
        IntDma = 1 << 0,

        /// <summary>
        /// CSR bit 9 -- NCR 5380 interrupt.
        /// </summary>
        [System.ComponentModel.Description("INT_NCR5380: the NCR 5380 is interrupting")]
        IntNcr5380 = 1 << 1,

        /// <summary>
        /// CSR bit 10 -- FIFO empty.
        /// </summary>
        [System.ComponentModel.Description("FIFO_EMPTY: the FIFO is empty")]
        FifoEmpty = 1 << 2,

        /// <summary>
        /// CSR bit 11 -- FIFO full.
        /// </summary>
        [System.ComponentModel.Description("FIFO_FULL: the FIFO is full")]
        FifoFull = 1 << 3,

        /// <summary>
        /// CSR bit 12 -- VME modified board.
        /// </summary>
        [System.ComponentModel.Description("VME_MODIFIED: VME board only, set at reset")]
        VmeModified = 1 << 4,

        /// <summary>
        /// CSR bit 13 -- DMA bus error.
        /// </summary>
        [System.ComponentModel.Description("DMA_BUS_ERROR: a DMA cycle got a bus error")]
        DmaBusError = 1 << 5,

        /// <summary>
        /// CSR bit 14 -- DMA conflict.
        /// </summary>
        [System.ComponentModel.Description("DMA_CONFLICT: DMA conflict")]
        DmaConflict = 1 << 6,

        /// <summary>
        /// CSR bit 15 -- on-board DMA active.
        /// </summary>
        [System.ComponentModel.Description("DMA_ACTIVE: on-board board only, DMA in progress")]
        OnboardDmaActive = 1 << 7,
    }

    /// <summary>
    /// SI board CSR bits 7-0 (the byte at offset 0x19), from the
    /// <c>CSR_*</c> constants in <see cref="Sun3SIBoard"/>.
    /// </summary>
    [Flags]
    public enum Sun3SICsrLowBits : byte
    {
        /// <summary>
        /// CSR bit 0 -- controller reset, active low.
        /// </summary>
        [System.ComponentModel.Description("RESET_CONTROLLER: 0 holds the NCR 5380 in reset (active low)")]
        ResetController = 1 << 0,

        /// <summary>
        /// CSR bit 1 -- FIFO reset.
        /// </summary>
        [System.ComponentModel.Description("RESET_FIFO: a 1 then 0 resets the FIFO")]
        ResetFifo = 1 << 1,

        /// <summary>
        /// CSR bit 2 -- interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("INT_ENABLE: board interrupts enabled")]
        IntEnable = 1 << 2,

        /// <summary>
        /// CSR bit 3 -- DMA direction.
        /// </summary>
        [System.ComponentModel.Description("DMA_SEND: 1 = memory to SCSI, 0 = SCSI to memory")]
        DmaSend = 1 << 3,

        /// <summary>
        /// CSR bit 4 -- DMA enable.
        /// </summary>
        [System.ComponentModel.Description("DMA_ENABLE: DMA enabled (VME board; the Sun-3/60 PROM writes it too)")]
        DmaEnable = 1 << 4,

        /// <summary>
        /// CSR bit 5 -- BPCON.
        /// </summary>
        [System.ComponentModel.Description("BPCON: VME board only")]
        BpCon = 1 << 5,

        /// <summary>
        /// CSR bit 6 -- LOB field, low bit.
        /// </summary>
        [System.ComponentModel.Description("LOB bit 0: VME board only, left-over byte count from the FIFO count")]
        Lob0 = 1 << 6,

        /// <summary>
        /// CSR bit 7 -- LOB field, high bit.
        /// </summary>
        [System.ComponentModel.Description("LOB bit 1: VME board only, left-over byte count from the FIFO count")]
        Lob1 = 1 << 7,
    }

    /// <summary>
    /// Sun SI (SCSI Interface) board for Sun-3 — wraps the NCR 5380 SCSI chip.
    /// </summary>
    /// <remarks>
    /// Emulator context:
    ///   This runs in RetroCore, our emulator. Tape images use CPTP format
    ///   (text headers: "CPTP:BLK NNNNNN\n[data]\n", "CPTP:MRK\n" for filemarks)
    ///   or split-file format (numbered files in a directory).
    ///   NOT another emulator's tape format, NOT raw tape device dumps.
    ///
    /// References:
    ///   - The board uses a DRQ callback model for DMA.
    ///   - SunOS 4.1.3 source (sys/scsi/adapters/udc.h, ncrctl.h, ncrsbc.h, sireg.h):
    ///     Authoritative register definitions and DMA programming sequences.
    ///
    /// DMA architecture (onboard Sun-3/50, Sun-3/60):
    ///   The AM9516 UDC operates in CHAIN MODE. The PROM builds a "chain block"
    ///   in DVMA-mapped memory containing the real DMA parameters, then programs
    ///   the UDC chain address registers to point to this block. On master enable
    ///   (0xA0), the UDC reads the chain block to get the actual DMA address/count.
    ///
    ///   Chain block layout (struct udc_table from SunOS udc.h):
    ///     +0x00: u_short rsel    — register select (0x0182=recv, 0x0282=send)
    ///     +0x02: u_short haddr   — ((dma_addr right-shift 8) AND 0xFF00) OR UDC_ADDR_INFO(0x40)
    ///     +0x04: u_short laddr   — dma_addr AND 0xFFFF
    ///     +0x06: u_short count   — word count (byte_count / 2)
    ///     +0x08: u_short hcmr    — channel mode high (0x0040)
    ///     +0x0A: u_short lcmr    — channel mode low (0x00D2=recv, 0x00C2=send)
    ///
    ///   UDC registers 0x26/0x22 hold the CHAIN BLOCK address, NOT the DMA target.
    ///   UDC register 0x38 = 0x000D (chain block size/2), NOT the data word count.
    ///   The actual byte count comes from the FIFO count register (SI offset 0x16).
    ///
    /// Supports two hardware variants:
    ///
    /// ONBOARD variant (Sun-3/60 at OBIO 0x140000):
    ///   Offset 0x00-0x07: NCR5380 registers (8 bytes, pass-through)
    ///   Offset 0x10-0x11: UDC Data Register (AM9516)
    ///   Offset 0x12-0x13: UDC Address Register (AM9516)
    ///   Offset 0x14-0x15: FIFO Data Register
    ///   Offset 0x16-0x17: FIFO Count Low (16-bit, read-only)
    ///   Offset 0x18-0x19: CSR (16-bit)
    ///   CSR init: RESET_FIFO | RESET_CONTROLLER = 0x0003
    ///   CSR does NOT have DMA_ENABLE (bit 4) or VME_MODIFIED (bit 12)
    ///   Interrupt does NOT require DMA_ENABLE to fire
    ///
    /// VME variant (Sun-3 Carrera at VME 0xFF200000):
    ///   Offset 0x00-0x07: NCR5380 registers (8 bytes, pass-through)
    ///   Offset 0x08-0x0B: DMA Address (32-bit)
    ///   Offset 0x0C-0x0F: DMA Count (32-bit, byte read → bus error for sc detection)
    ///   Offset 0x16-0x17: FIFO Count Low (16-bit, read-only)
    ///   Offset 0x18-0x19: CSR (16-bit)
    ///   Offset 0x1A-0x1B: BPR High (read-only)
    ///   Offset 0x1C-0x1D: BPR Low (read-only)
    ///   Offset 0x1E-0x1F: IV/AM (16-bit)
    ///   Offset 0x20-0x21: FIFO Count High (16-bit, read-only)
    ///   CSR init: VME_MODIFIED | RESET_FIFO | RESET_CONTROLLER = 0x1003
    ///   CSR has DMA_ENABLE (bit 4) and VME_MODIFIED (bit 12)
    ///   Interrupt requires both INT_ENABLE AND DMA_ENABLE
    ///
    /// CSR bits (common):
    ///   Bit 0:  RESET_CONTROLLER (active low — 0 asserts reset)
    ///   Bit 1:  RESET_FIFO (edge triggered on 1→0)
    ///   Bit 2:  INT_ENABLE
    ///   Bit 3:  DMA_SEND (1=memory→SCSI, 0=SCSI→memory)
    ///   Bit 4:  DMA_ENABLE (VME only — not present on onboard)
    ///   Bit 5:  BPCON (VME only)
    ///   Bit 8:  INT_DMA (read-only)
    ///   Bit 9:  INT_NCR5380 (read-only)
    ///   Bit 10: FIFO_EMPTY (read-only)
    ///   Bit 11: FIFO_FULL (read-only)
    ///   Bit 12: VME_MODIFIED (VME only, read-only, set at init)
    ///   Bit 15: DMA_ACTIVE (onboard only, read-only)
    ///
    /// PROM boot timing (Sun-3 PROM v3.0.1):
    ///   The PROM function at 0x0FEF910E (scsi_open_init) performs a full SCSI bus
    ///   reset on the FIRST call, followed by a 5000-tick (~30 second) spin-up delay.
    ///   It checks GLOBRAM variable at VA 0xFFFFE0BA: if 0 (first open) the bus reset
    ///   + delay runs; if greater than 0 (retry) it skips both entirely.
    ///
    ///   The delay loop at 0x0FEF918C-0x9196:
    ///     move.l (0xFFFFE0C2).w, D7    ; read Intersil tick counter
    ///     addi.l #0x1388, D7           ; add 5000 ticks
    ///     cmp.l  (0xFFFFE0C2).w, D7    ; spin until elapsed
    ///     bgt    *-2
    ///
    ///   The guard at 0x0FEF9158:
    ///     tst.l  (0xC, A6)             ; arg2 = value from GLOBRAM 0xFFFFE0BA
    ///     bne    0x9198                 ; if non-zero, SKIP bus reset + delay
    ///
    ///   Since emulated SCSI devices need no physical spin-up, MachineSun3Memory hooks
    ///   entry to 0x0FEF910E and pre-sets 0xFFFFE0BA=1 so the PROM takes the retry path.
    ///
    /// SunOS kernel si driver (sundev/si.c, SunOS 4.1.4):
    ///   The kernel uses two modes: polled (intr=0, during probe) and interrupt-driven
    ///   (intr=1, normal I/O). In interrupt mode, si_cmd sends the CDB via PIO, enables
    ///   CSR_INTR_EN, and returns. The interrupt handler siintr() detects the current bus
    ///   phase at SYNCHRONIZE_PHASE and sets up DMA (si_sbc_dma_setup) for DATA_IN/OUT.
    ///
    ///   The NCR5380 only generates phase-mismatch IRQs when DMA mode (MR.DMA) is active.
    ///   Since DMA isn't set up until siintr runs, the initial phase change (COMMAND to
    ///   DATA_IN) would go unnoticed. Real SCSI targets disconnect/reconnect (triggering
    ///   an IRQ via the SER reselection register), but our synchronous
    ///   targets go directly to DATA_IN. To compensate, NCR5380SCSI.scsi_ctrl_changed()
    ///   generates an IRQ on non-DMA phase changes when SER is programmed (non-zero).
    ///
    ///   For onboard SI, DMA uses the AM9516 UDC chain mode (same as PROM). The kernel
    ///   calls si_ob_dma_setup to program the UDC chain table, then si_sbc_dma_setup to
    ///   issue UDC_CMD_STRT_CHN (0xA0) and enable NCR5380 DMA mode (MR |= SBC_MR_DMA).
    ///   After DMA completes, si_cmdwait polls CSR for SBC_IP, then si_dma_recv waits
    ///   for FIFO_EMPTY before reading residual bytes.
    ///
    ///            SunOS 4.1.4 sys/sundev/si.c, sys/sundev/sireg.h
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 SI Board",
        Description = "Sun-3 SCSI Interface board — wraps NCR5380SCSI with onboard AM9516 UDC chain-mode DMA (Sun-3/50, Sun-3/60) or VME built-in DMA (Sun-3 Carrera)",
        Manufacturer = "Sun Microsystems",
        PartNumber = "SI",
        Year = 1985)]
    // Register maps for the Cli chip browser. The two board variants share
    // the NCR 5380, the FIFO count and the CSR; offsets 0x08-0x15 and
    // 0x1A-0x21 mean different things on each variant, so those rows sit in
    // their own named banks rather than pretending one layout fits both.
    [ChipRegisterMap(typeof(RetroCore.Chips.Ncr.SCSI.NCR5380.Ncr5380Register), RegionName = "NCR 5380")]
    [ChipRegisterMap(typeof(Sun3SIWideRegister), RegionName = "SI board (both variants)", RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(Sun3SIOnboardWideRegister), RegionName = OnboardRegion, RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(Sun3SIVmeWideRegister), RegionName = VmeRegion, RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    // The registers inside the Am9516, which the onboard board reaches through its pointer and data ports.
    [ChipIndirectRegisterMap(typeof(Am9516Register), RegisterWidthBytes = 2, RegionName = UdcRegion)]
    public class Sun3SIBoard : ChipBase, IWakeableDevice, IMemoryDevice, ISCSIHostAdapter, IStorageCallbackReceiver, IIndirectRegisterFile, IRegisterRegionFilter
    {
        // ── Board type ──
        /// <summary>Sun-3 SI board variant — selects register layout and DMA model.</summary>
        public enum SIBoardType
        {
            /// <summary>Sun-3/60 onboard SCSI at OBIO 0x140000 — uses AM9516 UDC for DMA.</summary>
            Onboard,
            /// <summary>Sun-3 Carrera VME SCSI at VME 0xFF200000 — built-in DMA registers.</summary>
            VME,
        }

        // ── Names of the register maps that only one variant has ──
        const string OnboardRegion = "Onboard only (Sun-3/50, Sun-3/60)";
        const string VmeRegion = "VME only (Sun-3 Carrera)";
        const string UdcRegion = "Am9516 (onboard only)";

        // ── CSR bit masks ──
        const ushort CSR_RESET_CONTROLLER = 0x0001;
        const ushort CSR_RESET_FIFO = 0x0002;
        const ushort CSR_INT_ENABLE = 0x0004;
        const ushort CSR_DMA_SEND = 0x0008;
        const ushort CSR_DMA_ENABLE = 0x0010; // VME only
        const ushort CSR_BPCON = 0x0020; // VME only
        const ushort CSR_LOB_MASK = 0x00C0; // VME only
        const ushort CSR_INT_DMA = 0x0100;
        const ushort CSR_INT_NCR5380 = 0x0200;
        const ushort CSR_FIFO_EMPTY = 0x0400;
        const ushort CSR_FIFO_FULL = 0x0800;
        const ushort CSR_VME_MODIFIED = 0x1000; // VME only
        const ushort CSR_DMA_BUS_ERROR = 0x2000;
        const ushort CSR_DMA_CONFLICT = 0x4000;
        const ushort CSR_ONBOARD_DMA_ACTIVE = unchecked((ushort)0x8000); // Onboard only

        // Writable CSR bits: 0-5 for VME, 0-3 for onboard (no DMA_ENABLE or BPCON)
        const ushort CSR_WRITE_MASK_VME = 0x003F;
        // Onboard writable: bits 0-4. Bit 4 (DMA_ENABLE) IS used by the Sun-3/60 PROM
        // even though other sources mark it "VME only".
        const ushort CSR_WRITE_MASK_ONBOARD = 0x001F; // bits 0-4

        // ── Register offsets ──
        // Common:
        const int REG_NCR5380_BASE = 0;
        const int REG_NCR5380_END = 8;
        const int REG_CSR = 24;       // 0x18 — all types except Cobra
        const int REG_FIFO_COUNT_L = 22;       // 0x16 — onboard and VME

        // Onboard only:
        const int REG_ONBOARD_UDC_DATA = 16;  // 0x10
        const int REG_ONBOARD_UDC_ADDR = 18;  // 0x12
        const int REG_ONBOARD_FIFO_DATA = 20;  // 0x14

        // VME only:
        const int REG_DMA_ADDR = 8;        // 0x08
        const int REG_DMA_COUNT = 12;       // 0x0C
        const int REG_VME_BPR_H = 26;       // 0x1A
        const int REG_VME_BPR_L = 28;       // 0x1C
        const int REG_VME_IV_AM = 30;       // 0x1E
        const int REG_VME_FIFO_H = 32;       // 0x20

        const int REG_SIZE = 34;

        // ── State ──
        readonly SCSIBus _scsiBus;
        readonly NCR5380SCSI _ncr;

        // The scheduler's wake: brings the sleeping card up to this moment before outside work
        // (a register access, a reset, a disk added or removed). Null when not scheduled.
        DeviceWake? _wake;
        readonly ScsiTargets _targets;
        readonly int _maxDevices = 7;

        /// <summary>
        /// How many times a second a machine calls <see cref="Tick"/>: the model moves one byte in
        /// two calls, and the NCR 5380 moves at most 1.5 million bytes a second (NCR 5380 SCSI
        /// Interface Chip Design Manual, May 1985, "Maximum Transfer Rate").
        /// </summary>
        /// <remarks>
        /// The calls are steps of the model, not a clock of the chip: "The NCR 5380 is a clockless
        /// device" (the same manual, page 18).
        /// </remarks>
        public const int StepHz = 2 * 1_500_000;
        readonly SIBoardType _boardType;

        // Address mapping for IMemoryDevice surface
        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

        // All 34 bytes are modelled as a flat register array.
        // The PROM writes to all offsets and reads back to verify the controller exists.
        // We use individual fields for registers with logic, and a backing array for
        // passthrough storage (offsets not handled elsewhere).
        readonly byte[] _regBacking = new byte[REG_SIZE];

        ushort _csr;
        ushort _lastLoggedCsr;
        uint _dmaAddress;
        uint _dmaCount;
        uint _fifoCount;
        uint _dmaBytesTransferred; // diagnostic: count bytes actually transferred per DMA op
        ushort _ivam;           // VME: interrupt vector / address modifier
        ushort _udcData;        // Onboard: AM9516 UDC data register
        ushort _udcAddr;        // Onboard: AM9516 UDC address register
        ushort _fifoData;       // Onboard: FIFO data register
        bool _lastResetFifo;
        bool _irqState;

        // ── AM9516 UDC indirect register file (Onboard DMA controller) ──
        // The PROM programs DMA via indirect access: write register address to
        // offset 0x12, then write/read data through offset 0x10.
        // Registers used by PROM: 0x22=addr_lo, 0x26=addr_hi, 0x38=word_count
        readonly ushort[] _udcRegs = new ushort[128]; // by register number: the pointer holds bits 6 to 1, the highest register is 0x5A
        bool _udcMasterEnabled;

        /// <summary>Raised when the board's host-side IRQ output changes state.</summary>
        public event Sun3SIBoardInterruptChanged? OnInterrupt;

        /// <summary>
        /// Diagnostic-only event raised on every register read or write. Off
        /// by default (no subscribers, branch-predicted absent). Subscribe
        /// from a test to capture a runtime trace of every CPU-side access
        /// to the SI board / NCR5380 register window, for diffing against
        /// the legacy emulator running the same boot.
        /// </summary>
        /// <param name="offset">Byte offset into the SI board's MMIO window (0..0x1F).</param>
        /// <param name="value">Byte being read or written.</param>
        /// <param name="isWrite"><c>true</c> for writes, <c>false</c> for reads.</param>
        public delegate void Sun3SIBoardRegisterTrace(int offset, byte value, bool isWrite);

        /// <summary>Subscribe to capture a runtime trace of register accesses.</summary>
        public event Sun3SIBoardRegisterTrace? OnRegisterAccess;

        // ── DMA memory access (wired by machine to read/write system RAM) ──
        /// <summary>Host DMA read callback (system RAM → SCSI). Set by the host machine.</summary>
        public Sun3SIBoardDmaRead? DmaRead;

        /// <summary>Host DMA write callback (SCSI → system RAM). Set by the host machine.</summary>
        public Sun3SIBoardDmaWrite? DmaWrite;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// SCSI bus backing this host adapter — exposed so target devices can
        /// be attached by the machine after construction.
        /// </summary>
        public SCSIBus Bus => _scsiBus;

        /// <summary>Board variant (onboard vs VME).</summary>
        public SIBoardType BoardType => _boardType;

        /// <summary>The NCR 5380 chip embedded in this board.</summary>
        public NCR5380SCSI Ncr => _ncr;

        /// <inheritdoc/>
        public int MaxSCSIDevices => _maxDevices;

        /// <inheritdoc/>
        public int StorageSlotCount => _maxDevices;

        /// <inheritdoc/>
        public void WireStorageCallbacks(
            string controllerId,
            BlockReadDelegate readBlock,
            BlockWriteDelegate writeBlock,
            IsMountedDelegate isMounted,
            DeviceInfoDelegate deviceInfo)
        {
            _targets.WireStorageCallbacks(controllerId, readBlock, writeBlock, isMounted, deviceInfo);
        }

        /// <summary>
        /// Controller ID used when wiring devices for storage callbacks. Defaults to <c>scsi0</c>.
        /// </summary>
        public string ControllerId
        {
            get => _targets.ControllerId;
            set => _targets.ControllerId = value;
        }

        /// <summary>
        /// Construct a Sun-3 SI board at the supplied bus address.
        /// </summary>
        /// <param name="startAddress">First address of the SI board's register window.</param>
        /// <param name="length">Length of the register window (typically 0x40 — SI has a 34-byte register file but is decoded as a power-of-two window).</param>
        /// <param name="name">Instance name for diagnostics (e.g., <c>"si"</c>).</param>
        /// <param name="boardType">Onboard (Sun-3/60) or VME (Sun-3 Carrera).</param>
        public Sun3SIBoard(uint startAddress, uint length, string name,
                           SIBoardType boardType = SIBoardType.Onboard)
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            _boardType = boardType;
            _scsiBus = new SCSIBus();
            _ncr = new NCR5380SCSI(_scsiBus, 7, 0); // controller ID 7 (standard for initiator)
            _ncr.OnInterrupt += Ncr_OnInterrupt;
            _ncr.OnDataRequest += Ncr_OnDataRequest;
            _targets = new ScsiTargets(_scsiBus, _maxDevices);

            // NCR5380 trace verbosity — configurable at runtime via the Trace property.
            // Default = Phases | Interrupts | Errors (no per-byte noise).
            //
            // Categories (NCR5380Trace flags):
            //   Registers  — register reads/writes (very verbose: polling generates thousands of lines)
            //   DmaData    — per-byte DMA data values (extremely verbose: 800K+ lines per 32KB transfer)
            //   BusSignals — PIO data bus values, control line changes (verbose during CDB/handshake)
            //   Phases     — phase transitions, arbitration, selection, bus free (useful, ~10 lines/cmd)
            //   Interrupts — IRQ/DRQ state changes, EOP signals (~2-4 lines/cmd)
            //   Errors     — phase mismatch, arbitration loss, non-DMA IRQ (important, rare)
            //
            // Examples:
            //   _ncr.Trace = NCR5380Trace.None;                              // silent
            //   _ncr.Trace = NCR5380Trace.Default;                           // phases + IRQ + errors
            //   _ncr.Trace = NCR5380Trace.All;                               // full debug
            //   _ncr.Trace = NCR5380Trace.Phases | NCR5380Trace.DmaData;     // custom

            // Initial CSR: VME gets VME_MODIFIED, onboard does not (0x0003 / 0x1003).
            // Do not OR in CSR_FIFO_EMPTY here — traces show mid-transfer CSR 0x0003; FIFO_EMPTY
            // is asserted on completion and after RESET_FIFO edge (see CSR write path).
            _csr = boardType switch
            {
                SIBoardType.VME => CSR_VME_MODIFIED | CSR_RESET_FIFO | CSR_RESET_CONTROLLER,
                _ => (ushort)(CSR_RESET_FIFO | CSR_RESET_CONTROLLER),
            };
        }

        // ══════════════════════════════════════════════════════════════════
        //  Address window configuration
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Reassign the chip's MMIO window after construction. Useful when the
        /// host machine probes the variant at one base address and then
        /// remaps it via MachineBuilder.
        /// </summary>
        /// <param name="startAddress">First address (inclusive).</param>
        /// <param name="endAddress">Last address (inclusive).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        // ══════════════════════════════════════════════════════════════════
        //  ISCSIHostAdapter
        // ══════════════════════════════════════════════════════════════════

        /// <inheritdoc/>
        public SCSIFullDevice? GetSCSIDevice(int scsiId) => _targets.Get(scsiId);

        /// <inheritdoc/>
        public void RemoveSCSIDevice(int scsiId)
        {
            _wake?.Invoke();
            _targets.Remove(scsiId);
        }

        /// <summary>Create a SCSI hard disk at the given SCSI ID using default Sun-3 config.</summary>
        /// <param name="scsiId">SCSI target ID (0..MaxSCSIDevices-1).</param>
        public void CreateSCSIDevice(int scsiId)
        {
            CreateSCSIDevice(scsiId, SCSIDevicePresets.Sun3Disk);
        }

        /// <summary>
        /// Create a SCSI device at the given SCSI ID from a config.
        /// Supports any device type (HDD, CD-ROM, floppy, tape).
        /// </summary>
        /// <param name="scsiId">SCSI target ID (0..MaxSCSIDevices-1).</param>
        /// <param name="config">SCSI device configuration record.</param>
        public void CreateSCSIDevice(int scsiId, SCSIDeviceConfig config)
        {
            _wake?.Invoke();
            _targets.Create(scsiId, config);
        }

        // ══════════════════════════════════════════════════════════════════
        //  IMemoryDevice — register read/write
        // ══════════════════════════════════════════════════════════════════

        /// <inheritdoc/>
        public bool HasRegisterRegion(string? regionName) => regionName switch
        {
            OnboardRegion or UdcRegion => _boardType == SIBoardType.Onboard,
            VmeRegion => _boardType == SIBoardType.VME,
            _ => true,
        };

        /// <inheritdoc/>
        /// <remarks>
        /// The low byte of <see cref="PeekIndirectRegister16"/>.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>
        /// Reads a register of the Am9516 on the onboard board, without going through its pointer.
        /// </summary>
        /// <param name="channel">
        /// Always 0: the register numbers of <see cref="Am9516Register"/> hold the channel.
        /// </param>
        /// <param name="registerIndex">
        /// The register number.
        /// </param>
        /// <returns>
        /// The word last written to the register.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
            => (uint)registerIndex < (uint)_udcRegs.Length ? _udcRegs[registerIndex] : (ushort)0;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            _wake?.Invoke();
            int offset = (int)(address - _startAddress);
            byte val = ReadByteImpl(offset, address, peek: false);
            // Optional runtime trace: capture the resolved offset + actual
            // returned value AFTER all dispatch branches. No allocations
            // when no subscribers are attached.
            OnRegisterAccess?.Invoke(offset, val, isWrite: false);
            return val;
        }

        /// <summary>
        /// Debug-safe read for the chip browser: returns the byte
        /// <see cref="ReadByte"/> would return, but a read of NCR 5380
        /// register 7 does not clear the parity / busy error flags or drop
        /// the interrupt, and the access trace event does not fire.
        /// </summary>
        /// <param name="address">
        /// Bus address inside the SI register window.
        /// </param>
        /// <returns>
        /// The register byte at <paramref name="address"/>.
        /// </returns>
        public byte PeekByte(uint address)
        {
            int offset = (int)(address - _startAddress);
            return ReadByteImpl(offset, address, peek: true);
        }

        // One read path for ReadByte and PeekByte. On a peek every place that
        // changes state is skipped: the NCR 5380 register 7 clear and the
        // CSR log de-duplication field (and with it the CSR and FIFO count
        // log lines). The returned byte is the same.
        private byte ReadByteImpl(int offset, uint address, bool peek)
        {
            // Probe logging
#if DEBUG_DETAIL
            Logger.Log($"SI Read offset=0x{offset:X2} (addr=0x{address:X6}) type={_boardType}", Logger.LogLevel.Device);
#endif

            // NCR5380 registers (0-7)
            if (offset >= REG_NCR5380_BASE && offset < REG_NCR5380_END)
            {
                byte val = _ncr.ReadRegister((byte)offset, peek);
#if DEBUG_DETAIL
                Logger.Log($"  NCR5380[{offset}] = 0x{val:X2}", Logger.LogLevel.Device);
#endif
                return val;
            }

            // CSR (16-bit big-endian at offset 0x18-0x19) — all types
            if (offset == REG_CSR)
            {
                byte val = (byte)(_csr >> 8);
                // Only log CSR reads when value changes to avoid drowning the trace
                if (!peek && _csr != _lastLoggedCsr)
                {
                    Logger.Log($"  SI CSR read: 0x{_csr:X4}", Logger.LogLevel.Device);
                    _lastLoggedCsr = _csr;
                }
                return val;
            }
            if (offset == REG_CSR + 1)
            {
                byte low = (byte)(_csr & 0xFF);
                // VME CSR bits 6–7 (LOB) reflect residual byte alignment from DMA/FIFO count.
                if (_boardType == SIBoardType.VME)
                    low = (byte)((low & 0x3F) | (((byte)(_fifoCount & 3) << 6) & 0xC0));
                return low;
            }

            // FIFO Count Low (16-bit at offset 0x16-0x17) — onboard and VME
            if (offset == REG_FIFO_COUNT_L)
            {
                if (!peek)
                    Logger.Log($"  SI FIFO count read: 0x{_fifoCount:X4} (dmaCount={_dmaCount} udcEnabled={_udcMasterEnabled})", Logger.LogLevel.Device);
                return (byte)(_fifoCount >> 8);
            }
            if (offset == REG_FIFO_COUNT_L + 1) return (byte)(_fifoCount & 0xFF);

            if (_boardType == SIBoardType.Onboard)
            {
                // UDC Data (16-bit at offset 0x10-0x11)
                if (offset == REG_ONBOARD_UDC_DATA) return (byte)(_udcData >> 8);
                if (offset == REG_ONBOARD_UDC_DATA + 1) return (byte)(_udcData & 0xFF);

                // UDC Address (16-bit at offset 0x12-0x13)
                if (offset == REG_ONBOARD_UDC_ADDR) return (byte)(_udcAddr >> 8);
                if (offset == REG_ONBOARD_UDC_ADDR + 1) return (byte)(_udcAddr & 0xFF);

                // FIFO Data (16-bit at offset 0x14-0x15)
                if (offset == REG_ONBOARD_FIFO_DATA) return (byte)(_fifoData >> 8);
                if (offset == REG_ONBOARD_FIFO_DATA + 1) return (byte)(_fifoData & 0xFF);
            }
            else // VME
            {
                // DMA Address (32-bit big-endian at 0x08-0x0B)
                if (offset >= REG_DMA_ADDR && offset < REG_DMA_ADDR + 4)
                {
                    int shift = (3 - (offset - REG_DMA_ADDR)) * 8;
                    return (byte)(_dmaAddress >> shift);
                }

                // DMA Count (32-bit big-endian at 0x0C-0x0F)
                if (offset >= REG_DMA_COUNT && offset < REG_DMA_COUNT + 4)
                {
                    int shift = (3 - (offset - REG_DMA_COUNT)) * 8;
                    return (byte)(_dmaCount >> shift);
                }

                // BPR (read-only, return 0)
                if (offset >= REG_VME_BPR_H && offset < REG_VME_BPR_L + 2)
                    return 0;

                // IV/AM (16-bit at offset 0x1E-0x1F)
                if (offset == REG_VME_IV_AM) return (byte)(_ivam >> 8);
                if (offset == REG_VME_IV_AM + 1) return (byte)(_ivam & 0xFF);

                // FIFO Count High (16-bit at offset 0x20-0x21)
                if (offset == REG_VME_FIFO_H) return (byte)((_fifoCount >> 24) & 0xFF);
                if (offset == REG_VME_FIFO_H + 1) return (byte)((_fifoCount >> 16) & 0xFF);
            }

            // all 34 register bytes are readable. Return from backing store.
            if (offset >= 0 && offset < REG_SIZE)
            {
#if DEBUG_DETAIL
                Logger.Log($"  SI backing read offset=0x{offset:X2} = 0x{_regBacking[offset]:X2}", Logger.LogLevel.Device);
#endif
                return _regBacking[offset];
            }
            return 0xFF;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            int offset = (int)(address - _startAddress);

            // Optional runtime trace (off by default; no allocations when no
            // subscribers are attached -- a null-event invocation is one
            // branch-predicted compare).
            OnRegisterAccess?.Invoke(offset, value, isWrite: true);

            // Log non-NCR5380 writes to diagnose kernel DMA setup
            if (offset >= REG_NCR5380_END)
                Logger.Log($"  SI Write offset=0x{offset:X2} val=0x{value:X2}", Logger.LogLevel.Device);

            // NCR5380 registers (0-7)
            if (offset >= REG_NCR5380_BASE && offset < REG_NCR5380_END)
            {
                _ncr.WriteRegister((byte)offset, value);
                return;
            }

            // CSR (16-bit big-endian at offset 0x18-0x19) — all types
            if (offset == REG_CSR || offset == REG_CSR + 1)
            {
                ushort writeMask = (_boardType == SIBoardType.Onboard)
                    ? CSR_WRITE_MASK_ONBOARD
                    : CSR_WRITE_MASK_VME;

                ushort newCsr;
                if (offset == REG_CSR)
                    newCsr = (ushort)((value << 8) | (_csr & 0xFF));
                else
                    newCsr = (ushort)((_csr & 0xFF00) | value);

                ushort oldCsr = _csr;
                // Only writable bits can change; read-only bits preserved
                _csr = (ushort)((_csr & ~writeMask) | (newCsr & writeMask));

#if DEBUG_DETAIL
                Logger.Log($"  CSR write: old=0x{oldCsr:X4} new=0x{_csr:X4} (written=0x{newCsr:X4} mask=0x{writeMask:X4})", Logger.LogLevel.Device);
#endif

                // CSR DMA_ENABLE → bus DACK to NCR5380 (VME only). Chip uses MR.DMA for protocol; hook for parity.
                if (_boardType == SIBoardType.VME
                    && (oldCsr & CSR_DMA_ENABLE) != (_csr & CSR_DMA_ENABLE))
                    _ncr.NotifyHostDmaAcknowledge((_csr & CSR_DMA_ENABLE) != 0);

                // RESET_FIFO edge detect (1→0 transition) — csr_diff & RESET_FIFO && !(csr_new & RESET_FIFO)
                bool resetFifoNow = (_csr & CSR_RESET_FIFO) == 0;
                if (_lastResetFifo && resetFifoNow)
                {
#if DEBUG_DETAIL
                    Logger.Log("  FIFO reset triggered", Logger.LogLevel.Device);
#endif
                    _dmaAddress = 0;
                    _dmaCount = 0;
                    // Do NOT clear _fifoCount here — it is the same register as SunOS sir->bcr
                    // (offset 0x16). si_ob_dma_setup does: sir->bcr = un->un_dma_curcnt, then
                    // pulses FIFO_RES. Real hardware clears the FIFO, not the programmed byte count.
                    // Zeroing _fifoCount broke UdcMasterEnable (count=0) and caused phase mismatch /
                    // si_dma_recv "fifo never emptied" on kernel INQUIRY/READ.
                    if (_boardType == SIBoardType.Onboard)
                        _fifoData = 0;
                    _udcMasterEnabled = false;
                    // SunOS si_wait(..., SI_CSR_FIFO_EMPTY) after si_dma_recv: hardware shows FIFO
                    // empty after reset; clear stale DMA glue bits and assert FIFO_EMPTY.
                    _csr &= unchecked((ushort)~(CSR_INT_DMA | CSR_FIFO_FULL | CSR_DMA_BUS_ERROR | CSR_DMA_CONFLICT));
                    _csr |= CSR_FIFO_EMPTY;
                }
                _lastResetFifo = !resetFifoNow;

                // RESET_CONTROLLER: active low (bit 0 = 0 means reset asserted)
                // signal = RESET, level = !level (inverted)
                if ((_csr & CSR_RESET_CONTROLLER) == 0)
                    _ncr.DeviceReset();

                EvaluateInterrupt();
                return;
            }

            // FIFO Count Low (16-bit at offset 0x16-0x17) — PROM programs this with
            // the actual DMA transfer byte count. Used as _dmaCount in UdcMasterEnable.
            if (offset == REG_FIFO_COUNT_L)
            { _fifoCount = ((uint)value << 8) | (_fifoCount & 0xFFu); return; }
            if (offset == REG_FIFO_COUNT_L + 1)
            { _fifoCount = (_fifoCount & 0xFF00u) | value; return; }

            if (_boardType == SIBoardType.Onboard)
            {
                // UDC Data (16-bit at offset 0x10-0x11) — indirect register write
                // PROM writes register address to 0x12, then writes data here.
                // When complete word is written (low byte), store to UDC register file.
                if (offset == REG_ONBOARD_UDC_DATA)
                {
                    _udcData = (ushort)((value << 8) | (_udcData & 0xFF));
                    // High byte only — do NOT trigger commands here.
                    // The full 16-bit value is committed on the low byte write.
                    return;
                }
                if (offset == REG_ONBOARD_UDC_DATA + 1)
                {
                    _udcData = (ushort)((_udcData & 0xFF00) | value);
                    // Store to indirect register file.
                    // PROM writes 16-bit value to UDC address port: register number is in LOW byte.
                    // e.g., move.w #0x0026, (0x12,A5) → _udcAddr = 0x0026 → regIdx = 0x26
                    byte regIdx = (byte)(_udcAddr & 0x7F);
                    _udcRegs[regIdx] = _udcData;
                    Logger.Log($"[SI UDC] Write reg 0x{regIdx:X2} = 0x{_udcData:X4} (addr port=0x{_udcAddr:X4})",
                        Logger.LogLevel.Device);
                    // UDC start chain command (0xA0) must ONLY trigger when written
                    // to the COMMAND register (0x2E). Previously we triggered on any
                    // write where the high byte was 0xA0, which corrupted DMA state
                    // when chain address registers contained 0xA0xx values.
                    if (regIdx == 0x2E && (_udcData == 0x00A0 || (_udcData >> 8) == 0xA0))
                        UdcMasterEnable();
                    return;
                }

                // UDC Address (16-bit at offset 0x12-0x13) — selects indirect register
                if (offset == REG_ONBOARD_UDC_ADDR)
                { _udcAddr = (ushort)((value << 8) | (_udcAddr & 0xFF)); return; }
                if (offset == REG_ONBOARD_UDC_ADDR + 1)
                { _udcAddr = (ushort)((_udcAddr & 0xFF00) | value); return; }

                // FIFO Data (16-bit at offset 0x14-0x15) — used for PIO transfers
                if (offset == REG_ONBOARD_FIFO_DATA)
                { _fifoData = (ushort)((value << 8) | (_fifoData & 0xFF)); return; }
                if (offset == REG_ONBOARD_FIFO_DATA + 1)
                { _fifoData = (ushort)((_fifoData & 0xFF00) | value); return; }
            }
            else // VME
            {
                // DMA Address (32-bit big-endian at 0x08-0x0B)
                if (offset >= REG_DMA_ADDR && offset < REG_DMA_ADDR + 4)
                {
                    int shift = (3 - (offset - REG_DMA_ADDR)) * 8;
                    _dmaAddress = (_dmaAddress & ~(0xFFu << shift)) | ((uint)value << shift);
                    return;
                }

                // DMA Count (32-bit big-endian at 0x0C-0x0F)
                if (offset >= REG_DMA_COUNT && offset < REG_DMA_COUNT + 4)
                {
                    int shift = (3 - (offset - REG_DMA_COUNT)) * 8;
                    _dmaCount = (_dmaCount & ~(0xFFu << shift)) | ((uint)value << shift);
                    // 32-bit DMA count write mirrors to FIFO count high (16 bits at 0x20) + low (16 bits at 0x16).
                    MirrorVmeDmaCountToFifo();
                    return;
                }

                // IV/AM (16-bit at offset 0x1E-0x1F)
                if (offset == REG_VME_IV_AM)
                { _ivam = (ushort)((value << 8) | (_ivam & 0xFF)); return; }
                if (offset == REG_VME_IV_AM + 1)
                { _ivam = (ushort)((_ivam & 0xFF00) | value); return; }
            }

            // all 34 register bytes are writable. Store to backing for unhandled offsets.
            // The PROM writes to various offsets and reads back to verify controller presence.
            if (offset >= 0 && offset < REG_SIZE)
                _regBacking[offset] = value;
        }

        // ══════════════════════════════════════════════════════════════════
        //  NCR5380 event handlers
        // ══════════════════════════════════════════════════════════════════

        void Ncr_OnInterrupt(bool state)
        {
            if (state)
            {
                _csr |= CSR_INT_NCR5380;
                Logger.Log($"[SI] NCR5380 IRQ asserted, CSR=0x{_csr:X4}", Logger.LogLevel.Device);
            }
            else
            {
                Logger.Log($"[SI] NCR5380 IRQ deasserted, CSR was 0x{_csr:X4}", Logger.LogLevel.Device);
                _csr &= unchecked((ushort)~CSR_INT_NCR5380);
            }
            EvaluateInterrupt();
        }

        /// <summary>
        /// AM9516 UDC master enable — extract DMA address and count from UDC registers.
        /// Called when PROM writes 0xA0 to UDC data port after programming registers.
        /// PROM sequence: reg 0x26=addr_hi, 0x22=addr_lo, 0x38=word_count, 0x2E=cmd, then 0xA0.
        /// </summary>
        void UdcMasterEnable()
        {
            // The AM9516 UDC uses CHAIN MODE on the Sun-3 SI board.
            // The PROM programs UDC registers 0x26/0x22 with the address of a
            // "chain block" in DVMA-mapped memory — NOT the actual DMA target.
            // The chain block contains the real DMA parameters:
            //
            //   Chain block layout (big-endian, at the address in UDC regs):
            //     Offset 0x00: 16-bit mode/command (0x0182=read, 0x0282=write)
            //     Offset 0x02: 16-bit addr_high | 0x40 (chain enable + bits 23:16 in high byte)
            //     Offset 0x04: 16-bit addr_low (bits 15:0)
            //     Offset 0x06: 16-bit word_count (byte_count / 2)
            //     Offset 0x08: 16-bit reserved (0x0040)
            //     Offset 0x0A: 16-bit channel command (0x00D2=read, 0x00C2=write)
            //
            // Reference: scsi_program_dma at 0x0FEF8DAC in Sun-3 PROM v3.0.1
            //            See DOCS/Sun3_PROM_Tape_Boot.md

            // Step 1: Extract chain block DVMA address from UDC registers
            ushort chainHiRaw = _udcRegs[0x26];
            ushort chainLo = _udcRegs[0x22];
            byte chainHiByte = (byte)(chainHiRaw >> 8);
            uint chainAddr = (uint)(chainHiByte << 16) | chainLo;

            // Step 2: Read the actual DMA address from the chain block via DVMA
            if (DmaRead != null)
            {
                // Chain block offset 0x02: addr_high (high byte has addr bits 23:16, bit 6 = chain flag)
                byte cb02hi = DmaRead(chainAddr + 2);
                byte cb02lo = DmaRead(chainAddr + 3);
                // Chain block offset 0x04: addr_low (16-bit)
                byte cb04hi = DmaRead(chainAddr + 4);
                byte cb04lo = DmaRead(chainAddr + 5);

                // SunOS source (udc.h): haddr = ((addr & 0xff0000) >> 8) | UDC_ADDR_INFO
                // This produces a 16-bit value where the HIGH byte is the address bits 23:16
                // and the LOW byte is UDC_ADDR_INFO (0x40). In big-endian memory:
                //   cb02hi = address high byte (e.g., 0xF0 for addr 0xF00000)
                //   cb02lo = UDC_ADDR_INFO (0x40)
                // Do NOT mask cb02hi — the 0x40 flag is in cb02lo, not cb02hi.
                byte realAddrHi = cb02hi;
                ushort realAddrLo = (ushort)((cb04hi << 8) | cb04lo);
                _dmaAddress = (uint)(realAddrHi << 16) | realAddrLo;

                Logger.Log($"[SI UDC] Chain block at 0x{chainAddr:X6}: real DMA addr=0x{_dmaAddress:X6}",
                    Logger.LogLevel.Device);
            }
            else
            {
                // Fallback: use UDC registers directly (for unit tests without DmaRead)
                byte addrHiByte = (byte)(chainHiRaw >> 8);
                _dmaAddress = (uint)(addrHiByte << 16) | chainLo;
            }

            // The PROM programs the actual byte count in the FIFO count register
            // (SI offset 0x16-0x17) BEFORE calling UDC master enable. The UDC word
            // count (reg 0x38) is a fixed overhead value (always 13 = chain block size / 2).
            _dmaCount = _fifoCount;

            _udcMasterEnabled = true;
            _dmaBytesTransferred = 0;

            // Clear stale DMA status bits from previous transfer.
            _csr &= unchecked((ushort)~(CSR_INT_DMA | CSR_FIFO_EMPTY | CSR_DMA_BUS_ERROR | CSR_DMA_CONFLICT));

            Logger.Log($"[SI UDC] Master enable: DMA addr=0x{_dmaAddress:X6} count={_dmaCount} bytes (fifo count)",
                Logger.LogLevel.Device);
        }

        // SunOS si_disconnect → si_dma_recv polls CSR for SI_CSR_FIFO_EMPTY before reading bcr/udc.
        // We set FIFO_EMPTY whenever DATA IN DMA stops after the last byte (normal or phase mismatch).
        // Normal path: eop_w(1) first (5380 END_OF_DMA / BAS), then host CSR INT_DMA|FIFO_EMPTY.
        void Ncr_OnDataRequest(bool state)
        {
            if (!state) return;
            // SunOS si_sbc_dma_setup sets sir->csr |= SI_CSR_DMA_EN only for VME (IS_VME(c)).
            // Onboard OBIO arms DMA with UDC_CMD_STRT_CHN + SBC MR.DMA; CSR bit 4 stays 0 (si.c ~1496).
            // Require either CSR DMA_EN (VME / PROM), UDC master armed, or — for onboard — NCR MR.DMA.
            bool hostDmaArmed = (_csr & CSR_DMA_ENABLE) != 0
                || _udcMasterEnabled
                || (_boardType == SIBoardType.Onboard && _ncr.IsDmaModeActive);
            if (!hostDmaArmed) return;
            if (_dmaCount == 0) return;

            // Phase mismatch check: verify the SCSI bus is still in a data transfer phase.
            // The DRQ callback fires BEFORE the IRQ callback, so CSR_INT_NCR5380 isn't
            // set yet when we get here. Instead, check the bus control lines directly.
            // (Same data-phase rule as NCR5386 xfer checks.)
            SCSIControl busCtrl = (SCSIControl)_scsiBus.ControlRead();
            bool inDataPhase = (busCtrl & (SCSIControl.S_CTL | SCSIControl.S_MSG)) == 0;
            if (!inDataPhase)
            {
                // Phase mismatch: target left DATA phase (e.g., DATA IN → STATUS).
                // Stop DMA and signal completion via CSR. Do NOT call dma_r()/eop_w()
                // — those cause NCR5380 state machine side effects (timer re-arm,
                // bus signal changes) that cascade through the SCSI device and can
                // falsely trigger BUS FREE → BUSYERROR in BusAndStatus.
                //
                // The PROM polls CSR for INT_DMA, then handles the NCR5380 cleanup
                // (clear DMA mode, read status/message) via its own register writes.
                Logger.Log($"[SI DMA] phase mismatch termination: {_dmaBytesTransferred} bytes transferred to 0x{(_dmaAddress - _dmaBytesTransferred):X6}", Logger.LogLevel.Device);
                _dmaCount = 0;
                _fifoCount = 0;
                _udcMasterEnabled = false;
                // Onboard SI: do NOT set INT_DMA on normal completion. The SunOS si driver
                // (si_cmdwait) treats DMA_IP as an abnormal condition and re-polls for SBC_IP.
                // The NCR5380 phase mismatch IRQ → SBC_IP is the correct completion signal.
                // VME SI: set INT_DMA as the primary completion signal (no UDC).
                if (_boardType == SIBoardType.VME)
                    _csr |= CSR_INT_DMA;
                _csr |= CSR_FIFO_EMPTY;
                EvaluateInterrupt();
                return;
            }

            // Transfer one byte per DRQ
            if ((_csr & CSR_DMA_SEND) != 0)
            {
                byte data = DmaRead?.Invoke(_dmaAddress) ?? 0;
                _ncr.dma_w(data);
            }
            else
            {
                byte data = _ncr.dma_r();
                if (_dmaBytesTransferred < 4)
                    Logger.Log($"[SI DMA] recv byte #{_dmaBytesTransferred}: addr=0x{_dmaAddress:X6} val=0x{data:X2} DmaWrite={DmaWrite != null}", Logger.LogLevel.Device);
                DmaWrite?.Invoke(_dmaAddress, data);
            }

            _dmaBytesTransferred++;
            _dmaAddress++;
            _dmaCount--;
            if (_fifoCount > 0) _fifoCount--;

            if (_dmaCount == 0)
            {
                Logger.Log($"[SI DMA] transfer complete: {_dmaBytesTransferred} bytes transferred to 0x{(_dmaAddress - _dmaBytesTransferred):X6}", Logger.LogLevel.Device);
                // Signal end-of-process to NCR5380 so it sets END_OF_DMA in BusAndStatus.
                // The PROM's SCSI transfer function checks BAS bit 7 (END_OF_DMA) to confirm
                // the DMA completed — without this, the PROM retries and never does bcopy.
                _ncr.eop_w(1);
                // Onboard SI: only FIFO_EMPTY, not INT_DMA. The SunOS si driver treats
                // DMA_IP as abnormal (si_cmdwait re-polls). SBC_IP from NCR5380 phase
                // mismatch is the correct completion signal for onboard.
                if (_boardType == SIBoardType.VME)
                    _csr |= CSR_INT_DMA;
                _csr |= CSR_FIFO_EMPTY;
                EvaluateInterrupt();
            }
        }

        /// <summary>After DMA count update, mirror full 32-bit count to FIFO high (0x20) and low (0x16).</summary>
        void MirrorVmeDmaCountToFifo()
        {
            _fifoCount = _dmaCount;
        }

        /// <summary>DVMA translation fault or out-of-range PA — set CSR_DMA_BUS_ERROR.</summary>
        public void NotifyDmaBusError()
        {
            _wake?.Invoke();
            _csr |= CSR_DMA_BUS_ERROR;
            EvaluateInterrupt();
        }

        /// <summary>VME only: byte read/write to the DMA count is rejected (EINVAL); word/long access is allowed (si vs sc probe).</summary>
        /// <param name="physicalAddress">Physical address being probed.</param>
        /// <param name="sizedBusAccessDepth">Access width hint — 0 = byte, greater than 0 = word/long.</param>
        /// <returns>True when the access should fault per the si-vs-sc probe contract.</returns>
        public bool IsVmeByteFaultDmaCountAccess(uint physicalAddress, int sizedBusAccessDepth)
        {
            if (_boardType != SIBoardType.VME) return false;
            if (sizedBusAccessDepth > 0) return false;
            int off = (int)(physicalAddress - _startAddress);
            return off >= REG_DMA_COUNT && off < REG_DMA_COUNT + 4;
        }

        void EvaluateInterrupt()
        {
            // Onboard doesn't require DMA_ENABLE for interrupts
            bool asserted;
            if (_boardType == SIBoardType.Onboard)
            {
                asserted = (_csr & CSR_INT_ENABLE) != 0
                    && ((_csr & (CSR_DMA_CONFLICT | CSR_DMA_BUS_ERROR | CSR_INT_NCR5380 | CSR_INT_DMA)) != 0);
            }
            else
            {
                // VME: both INT_ENABLE and DMA_ENABLE must be set
                asserted = (_csr & CSR_INT_ENABLE) != 0
                    && (_csr & CSR_DMA_ENABLE) != 0
                    && ((_csr & (CSR_INT_NCR5380 | CSR_INT_DMA | CSR_DMA_BUS_ERROR | CSR_DMA_CONFLICT)) != 0);
            }

            if (asserted != _irqState)
            {
                _irqState = asserted;
                OnInterrupt?.Invoke(asserted);
            }
        }

        // ══════════════════════════════════════════════════════════════════
        //  Scheduler-driven tick + Reset
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// One card clock: one SCSI bus clock.
        /// </summary>
        /// <remarks>
        /// The NCR 5380 is itself a device on the bus, added first because it is built before any
        /// target, so one bus clock steps it and then every target, in that order (5380 before the
        /// targets, as the DRQ/DMA and CSR/FIFO_EMPTY order in Ncr_OnDataRequest needs). The card
        /// used to step the 5380 directly as well, which stepped it twice per clock; the house
        /// rule for a device shared by a bus and the scheduler is one step per clock (the same
        /// fault was fixed on the Mac SCSI card and the Sun ESP board).
        /// </remarks>
        public override void Tick()
        {
            if (!IsEnabled) return;
            _scsiBus.Clock();
        }

        /// <summary>
        /// Runs the SCSI bus for the scheduler tick's whole clock count.
        /// </summary>
        /// <remarks>
        /// Every device on the bus (the 5380 and the targets) works from one countdown timer, so a
        /// clock before the next timer runs out only counts down, and the card sleeps through such
        /// clocks (<see cref="ClocksUntilWork"/>). A card or 5380 register access, a reset, or a
        /// disk added or removed wakes it first.
        /// </remarks>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many card clocks have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            if (!IsEnabled) return;
            _scsiBus.Run(tick.Clocks);
        }

        /// <summary>
        /// Takes the scheduler's wake, for the card and for its 5380 (whose register accesses wake
        /// the card).
        /// </summary>
        /// <param name="wake">
        /// The call that brings the card up to this moment.
        /// </param>
        /// <param name="clockHz">
        /// The card's clock rate; not used.
        /// </param>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _ncr.HostWake = wake;
        }

        /// <summary>
        /// The clocks before the next one on which a device on the bus steps.
        /// </summary>
        /// <returns>
        /// The clocks to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> when no timer runs.
        /// A disabled card answers 0: it may be enabled again with nothing to wake it.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (!IsEnabled) return 0;
            long idle = _scsiBus.ClocksUntilWork();
            return idle == long.MaxValue ? IWakeableDevice.NoWorkUntilWoken : idle;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            _csr = _boardType switch
            {
                SIBoardType.VME => CSR_VME_MODIFIED | CSR_RESET_FIFO | CSR_RESET_CONTROLLER,
                _ => (ushort)(CSR_RESET_FIFO | CSR_RESET_CONTROLLER),
            };
            _dmaAddress = 0;
            _dmaCount = 0;
            _fifoCount = 0;
            _ivam = 0;
            _udcData = 0;
            _udcAddr = 0;
            _fifoData = 0;
            _lastResetFifo = true;
            _irqState = false;
            _udcMasterEnabled = false;
            Array.Clear(_udcRegs, 0, _udcRegs.Length);
            _ncr.DeviceReset();
        }
    }
}

// ─────────────────────────────────────────────────────────────────────────
// Known limitations / legacy preservation notes
// ─────────────────────────────────────────────────────────────────────────
//
// 1. Inherits ChipBase + IMemoryDevice + ISCSIHostAdapter — the legacy
//    base classes IOMemoryBase / DeviceControllerBase / IStorageCallback-
//    Receiver from Emulated.HW.Common don't have NuGet equivalents and
//    the new ChipBase + IMemoryDevice surface fully replaces them.
//
// 2. DMA model is the legacy callback delegate pattern (DmaRead /
//    DmaWrite), NOT a secondary IMemoryDevice "DVMA buffer" window.
//    Sun-3 SI DMA reaches into system RAM by physical address via the
//    AM9516 UDC chain block — there is no on-board DMA buffer to expose
//    as a separate memory window. The host machine wires the delegates
//    to its bus.ReadPhysical / WritePhysical entry points; nothing to
//    expose to the SystemBus as memory-mapped storage.
//
// 3. Storage wiring moves from four BlockRead/BlockWrite/IsMounted/
//    DeviceInfo callbacks to a single ISCSIStorageBackend property
//    (matches Buses.SCSI Phase 1's SCSIFullDevice contract). Setting
//    the property propagates to all currently-attached devices and to
//    every subsequent CreateSCSIDevice call.
//
// 4. The legacy InterruptAck override (which directly invoked
//    OnInterrupt(false) and toggled _irqState) is dropped — the new
//    consumer pattern is for the host IRQ source to track its own
//    acknowledge state. OnInterrupt is the only host-side signal.
//
// 5. Tick() is scheduler-driven (ISchedulableDevice / ChipBase). The
//    machine registers the board via MachineBuilder.RegisterScheduled-
//    Chip or by enabling the device scheduler. No manual ticking from
//    the machine class is required, and a Cpu_OnClockOut hook is not
//    needed.
//
// 6. The board exposes Bus (the SCSIBus) so the host machine can attach
//    target devices via the standard Buses.SCSI / Devices.SCSI factory
//    pattern in addition to (or instead of) the convenience
//    CreateSCSIDevice helpers.
//
// 7. RETROCORE_SCSI_TRACE environment-variable hook present in the
//    dirty working tree is NOT carried into the new package — the
//    legacy file at HEAD does not contain it (it was added in
//    uncommitted edits by the user). Host can flip _ncr.Trace
//    directly via the Ncr property if it wants the same effect.
//
// 8. ScsiPhaseHelpers.IsDataInformationPhase referenced in the legacy
//    XML doc comment was a cross-reference to the NCR5386 helper; the
//    inline check on (S_CTL | S_MSG) is preserved verbatim and the
//    cross-reference is reduced to plain prose.
