//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Nec.Floppy.UPD765
{
    /// <summary>
    /// Raised when the FDC's IRQ6 output line changes level. The machine wires this
    /// to the PIC's IRQ6 input.
    /// </summary>
    /// <param name="asserted">True when the interrupt line is asserted, false when it is released.</param>
    public delegate void FdcInterruptHandler(bool asserted);

    /// <summary>
    /// Raised when the FDC's DMA request (DRQ) line changes level. The machine wires
    /// this to the DMA controller's channel-2 DREQ input.
    /// </summary>
    /// <param name="requesting">True when the FDC is requesting a DMA byte transfer, false when it is not.</param>
    public delegate void FdcDataRequestHandler(bool requesting);

    /// <summary>
    /// The eight I/O ports of the uPD765A / 8272A FDC, as offsets from its base address
    /// (0x3F0 on the IBM PC).
    /// </summary>
    /// <remarks>
    /// The DATA register (0x3F5) read advances the result/execution FIFO so it has a
    /// side effect; the Main Status Register (0x3F4) read is a pure status poll. The DATA
    /// byte is a command, parameter, result or sector byte, not bit fields, so it carries no
    /// bit decode. On the PC/AT, offset 6 (0x3F6) is answered by the IDE controller, not the
    /// floppy controller, so a live machine never routes that port here.
    /// </remarks>
    public enum Upd765Register
    {
        /// <summary>Status Register A — diagnostic, read-only (PS/2-era, not driven here).</summary>
        [Description("Status register A; found on later controllers, reads 0 here")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        StatusRegisterA = 0,

        /// <summary>Status Register B — diagnostic, read-only (PS/2-era, not driven here).</summary>
        [Description("Status register B; found on later controllers, reads 0 here")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        StatusRegisterB = 1,

        /// <summary>Digital Output Register — drive select, motor enables, controller reset, DMA/IRQ enable.</summary>
        [Description("Digital output register: drive select, motors, reset, DMA and interrupt on")]
        [ChipRegisterBits(typeof(DigitalOutputRegister), Access = RegisterAccess.ReadWrite)]
        DigitalOutput = 2,

        /// <summary>Reserved (tape drive control on some systems).</summary>
        [Description("Not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Reserved = 3,

        /// <summary>Main Status Register — controller phase and data-direction flags (read-only, side-effect-free).</summary>
        [Description("Main status register: ready, direction, busy")]
        [ChipRegisterBits(typeof(MainStatusRegister), Access = RegisterAccess.ReadOnly)]
        MainStatus = 4,

        /// <summary>Data FIFO — commands/parameters (write) and results/sector data (read). Read advances the FIFO.</summary>
        [Description("Data register: command, data and result bytes; a read takes the byte out")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 5,

        /// <summary>Data Rate Select Register (write) — 250/300/500/1000 kbps select.</summary>
        [Description("Data rate: 0 = 500, 1 = 300, 2 = 250 kbit/s, 3 = 1 Mbit/s; the last value written is in the internal register list")]
        [ChipRegisterBits(typeof(FdcDataRateBits), Access = RegisterAccess.WriteOnly)]
        DataRateSelect = 6,

        /// <summary>Digital Input Register (read) / Configuration Control Register (write) — disk change, data rate.</summary>
        [Description("Digital input register when read, disk change in bit 7; data rate in bits 1 and 0 when written")]
        [ChipRegisterBits(typeof(DigitalInputRegister), Access = RegisterAccess.ReadWrite)]
        DigitalInput = 7,
    }

    /// <summary>
    /// Main Status Register (MSR) bit layout — port 0x3F4 (read-only). Software polls
    /// this before each DATA-port access to learn whether the FDC is ready and which
    /// direction the next byte flows.
    /// </summary>
    [Flags]
    public enum MainStatusRegister : byte
    {
        /// <summary>Drive 0 busy (bit 0) — set while drive 0 is seeking.</summary>
        [Description("Drive 0 busy (seeking)")]
        DRIVE0_BUSY = 0x01,

        /// <summary>Drive 1 busy (bit 1) — set while drive 1 is seeking.</summary>
        [Description("Drive 1 busy (seeking)")]
        DRIVE1_BUSY = 0x02,

        /// <summary>Drive 2 busy (bit 2) — set while drive 2 is seeking.</summary>
        [Description("Drive 2 busy (seeking)")]
        DRIVE2_BUSY = 0x04,

        /// <summary>Drive 3 busy (bit 3) — set while drive 3 is seeking.</summary>
        [Description("Drive 3 busy (seeking)")]
        DRIVE3_BUSY = 0x08,

        /// <summary>Controller busy / CB (bit 4) — set while a command is executing or in result phase.</summary>
        [Description("CB — Controller busy (command in progress)")]
        CB = 0x10,

        /// <summary>Non-DMA / execution mode / NDM (bit 5) — set during a PIO (non-DMA) data-transfer execution phase.</summary>
        [Description("NDM/EXM — Non-DMA execution mode")]
        NDMA = 0x20,

        /// <summary>Data direction / DIO (bit 6) — 1 = FDC→CPU (read/result), 0 = CPU→FDC (write/command).</summary>
        [Description("DIO — Data direction (1=read from FDC, 0=write to FDC)")]
        DIO = 0x40,

        /// <summary>Request for master / RQM (bit 7) — set when the FDC is ready for the next DATA-port byte.</summary>
        [Description("RQM — Request for master (ready for next byte)")]
        RQM = 0x80,
    }

    /// <summary>
    /// Status Register 0 (ST0) — first result byte / SENSE INTERRUPT STATUS. Carries the
    /// 2-bit interrupt code, seek-end, not-ready and the unit/head that generated the result.
    /// </summary>
    [Flags]
    public enum StatusRegister0 : byte
    {
        /// <summary>Unit select bit 0 (bit 0) — low bit of the drive number.</summary>
        [Description("US0 — unit select bit 0")]
        US0 = 0x01,

        /// <summary>Unit select bit 1 (bit 1) — high bit of the drive number.</summary>
        [Description("US1 — unit select bit 1")]
        US1 = 0x02,

        /// <summary>Head address (bit 2) — head active during the operation (0 or 1).</summary>
        [Description("HD — head address")]
        HD = 0x04,

        /// <summary>Not ready (bit 3) — drive was not ready when the command was issued.</summary>
        [Description("NR — not ready")]
        NR = 0x08,

        /// <summary>Unit check (bit 4) — drive-fault signal active.</summary>
        [Description("UC — unit check (drive fault)")]
        UC = 0x10,

        /// <summary>Seek end (bit 5) — set when SEEK / RECALIBRATE completed.</summary>
        [Description("SE — seek end")]
        SE = 0x20,

        /// <summary>Interrupt code bit 0 (bit 6) — low bit of the 2-bit IC.</summary>
        [Description("IC0 — interrupt code bit 0")]
        IC0 = 0x40,

        /// <summary>Interrupt code bit 1 (bit 7) — high bit of the 2-bit IC.</summary>
        [Description("IC1 — interrupt code bit 1")]
        IC1 = 0x80,
    }

    /// <summary>
    /// Status Register 1 (ST1) — second result byte after READ/WRITE. Detailed transfer
    /// error flags (missing address mark, write-protect, no-data, overrun, CRC, end-of-track).
    /// </summary>
    [Flags]
    public enum StatusRegister1 : byte
    {
        /// <summary>Missing address mark (bit 0) — ID address mark not found (unformatted/corrupt track).</summary>
        [Description("MAM — missing address mark")]
        MAM = 0x01,

        /// <summary>Not writable (bit 1) — write attempted to a write-protected disk.</summary>
        [Description("NW — not writable (write-protected)")]
        NW = 0x02,

        /// <summary>No data (bit 2) — requested sector ID not found on the track.</summary>
        [Description("ND — no data (sector not found)")]
        ND = 0x04,

        /// <summary>Overrun/underrun (bit 4) — CPU/DMA too slow to keep up with the data stream.</summary>
        [Description("OR — overrun/underrun")]
        OR = 0x10,

        /// <summary>Data error (bit 5) — CRC mismatch in the ID or data field.</summary>
        [Description("DE — data error (CRC mismatch)")]
        DE = 0x20,

        /// <summary>End of track (bit 7) — multi-sector operation reached the last sector before completing.</summary>
        [Description("EN — end of track")]
        EN = 0x80,
    }

    /// <summary>
    /// Status Register 2 (ST2) — third result byte after READ/WRITE. Cylinder-header and
    /// scan-command error flags.
    /// </summary>
    [Flags]
    public enum StatusRegister2 : byte
    {
        /// <summary>Missing data address mark (bit 0) — header found but data field marker missing.</summary>
        [Description("MD — missing data address mark")]
        MD = 0x01,

        /// <summary>Bad cylinder (bit 1) — header cylinder does not match and equals 0xFF.</summary>
        [Description("BC — bad cylinder")]
        BC = 0x02,

        /// <summary>Scan not satisfied (bit 2) — SCAN comparison condition not met.</summary>
        [Description("SN — scan not satisfied")]
        SN = 0x04,

        /// <summary>Scan equal hit (bit 3) — SCAN EQUAL comparison matched.</summary>
        [Description("SH — scan equal hit")]
        SH = 0x08,

        /// <summary>Wrong cylinder (bit 4) — header cylinder differs from the programmed cylinder.</summary>
        [Description("WC — wrong cylinder")]
        WC = 0x10,

        /// <summary>Data error in data field (bit 5) — CRC error located in the sector data.</summary>
        [Description("DD — data error in data field")]
        DD = 0x20,

        /// <summary>Control mark (bit 6) — sector is marked as deleted data.</summary>
        [Description("CM — control mark (deleted data)")]
        CM = 0x40,
    }

    /// <summary>
    /// Status Register 3 (ST3) — result of SENSE DRIVE STATUS. Reflects the physical drive
    /// signals: ready, write-protect, track 0, two-sided, and the echoed unit/head.
    /// </summary>
    [Flags]
    public enum StatusRegister3 : byte
    {
        /// <summary>Unit select bit 0 (bit 0) — echoed drive number low bit.</summary>
        [Description("US0 — unit select bit 0")]
        US0 = 0x01,

        /// <summary>Unit select bit 1 (bit 1) — echoed drive number high bit.</summary>
        [Description("US1 — unit select bit 1")]
        US1 = 0x02,

        /// <summary>Head address (bit 2) — echoed head number.</summary>
        [Description("HD — head address")]
        HD = 0x04,

        /// <summary>Two-sided (bit 3) — drive configured for double-sided media.</summary>
        [Description("TS — two-sided drive")]
        TS = 0x08,

        /// <summary>Track 0 (bit 4) — head positioned at track 0.</summary>
        [Description("T0 — track 0 sensor")]
        T0 = 0x10,

        /// <summary>Ready (bit 5) — drive ready for data transfer.</summary>
        [Description("RY — drive ready")]
        RY = 0x20,

        /// <summary>Write protected (bit 6) — write-protect tab set.</summary>
        [Description("WP — write protected")]
        WP = 0x40,

        /// <summary>Fault (bit 7) — drive hardware-fault signal active.</summary>
        [Description("FT — drive fault")]
        FT = 0x80,
    }

    /// <summary>
    /// Digital Output Register (DOR) bit layout — port 0x3F2 (read/write). Controls drive
    /// select, per-drive motor enables, controller reset and the DMA/IRQ enable.
    /// </summary>
    [Flags]
    public enum DigitalOutputRegister : byte
    {
        /// <summary>Drive select bit 0 (bit 0) — low bit of the selected drive number.</summary>
        [Description("DSEL0 — drive select bit 0")]
        DSEL0 = 0x01,

        /// <summary>Drive select bit 1 (bit 1) — high bit of the selected drive number.</summary>
        [Description("DSEL1 — drive select bit 1")]
        DSEL1 = 0x02,

        /// <summary>Not reset (bit 2) — 0 holds the FDC in reset, 1 is normal operation.</summary>
        [Description("NRESET — 0 resets the controller, 1 normal")]
        NRESET = 0x04,

        /// <summary>DMA and IRQ enable (bit 3) — must be set for DRQ/IRQ to propagate.</summary>
        [Description("DMA_IRQ_EN — DMA and interrupt enable")]
        DMA_IRQ_EN = 0x08,

        /// <summary>Motor enable drive 0 (bit 4).</summary>
        [Description("MOTOR0 — motor enable drive 0")]
        MOTOR0 = 0x10,

        /// <summary>Motor enable drive 1 (bit 5).</summary>
        [Description("MOTOR1 — motor enable drive 1")]
        MOTOR1 = 0x20,

        /// <summary>Motor enable drive 2 (bit 6).</summary>
        [Description("MOTOR2 — motor enable drive 2")]
        MOTOR2 = 0x40,

        /// <summary>Motor enable drive 3 (bit 7).</summary>
        [Description("MOTOR3 — motor enable drive 3")]
        MOTOR3 = 0x80,
    }

    /// <summary>
    /// Digital Input Register (DIR) bit layout — port 0x3F7 (read-only). Carries the
    /// disk-change signal from the drive.
    /// </summary>
    [Flags]
    public enum DigitalInputRegister : byte
    {
        /// <summary>Reserved bits (bits 0-6) — unused in the standard IBM PC implementation.</summary>
        [Description("Reserved (bits 0-6)")]
        RESERVED = 0x7F,

        /// <summary>Disk change (bit 7) — set when media has changed since the last SEEK/RECALIBRATE.</summary>
        [Description("DSKCHG — disk change")]
        DSKCHG = 0x80,
    }

    /// <summary>
    /// FDC command codes (low five bits of the first command byte). The top three bits of
    /// the command byte carry the MT (multi-track), MFM and SK (skip) modifiers.
    /// </summary>
    public enum FdcCommand : byte
    {
        /// <summary>READ TRACK (0x02) — read the whole track sequentially.</summary>
        [Description("READ TRACK")]
        READ_TRACK = 0x02,

        /// <summary>SPECIFY (0x03) — set step-rate, head load/unload times and DMA/non-DMA mode. No result phase.</summary>
        [Description("SPECIFY")]
        SPECIFY = 0x03,

        /// <summary>SENSE DRIVE STATUS (0x04) — return ST3 for the addressed drive.</summary>
        [Description("SENSE DRIVE STATUS")]
        SENSE_DRIVE_STATUS = 0x04,

        /// <summary>WRITE DATA (0x05) — write one or more sectors.</summary>
        [Description("WRITE DATA")]
        WRITE_DATA = 0x05,

        /// <summary>READ DATA (0x06) — read one or more sectors.</summary>
        [Description("READ DATA")]
        READ_DATA = 0x06,

        /// <summary>RECALIBRATE (0x07) — step the head to track 0. Generates IRQ, no result phase.</summary>
        [Description("RECALIBRATE")]
        RECALIBRATE = 0x07,

        /// <summary>SENSE INTERRUPT STATUS (0x08) — read and clear a pending seek/reset interrupt (ST0 + PCN).</summary>
        [Description("SENSE INTERRUPT STATUS")]
        SENSE_INTERRUPT = 0x08,

        /// <summary>WRITE DELETED DATA (0x09) — write sectors with the deleted-data control mark.</summary>
        [Description("WRITE DELETED DATA")]
        WRITE_DELETED_DATA = 0x09,

        /// <summary>READ ID (0x0A) — read the first sector ID encountered on the current track.</summary>
        [Description("READ ID")]
        READ_ID = 0x0A,

        /// <summary>READ DELETED DATA (0x0C) — read sectors marked as deleted data.</summary>
        [Description("READ DELETED DATA")]
        READ_DELETED_DATA = 0x0C,

        /// <summary>FORMAT TRACK (0x0D) — write sector headers and data fields for an entire track.</summary>
        [Description("FORMAT TRACK")]
        FORMAT_TRACK = 0x0D,

        /// <summary>SEEK (0x0F) — position the head to a cylinder. Generates IRQ, no result phase.</summary>
        [Description("SEEK")]
        SEEK = 0x0F,

        /// <summary>SCAN EQUAL (0x11) — compare disk data against memory for equality.</summary>
        [Description("SCAN EQUAL")]
        SCAN_EQUAL = 0x11,

        /// <summary>SCAN LOW OR EQUAL (0x19) — scan for data less than or equal to the reference.</summary>
        [Description("SCAN LOW OR EQUAL")]
        SCAN_LOW_OR_EQUAL = 0x19,

        /// <summary>SCAN HIGH OR EQUAL (0x1D) — scan for data greater than or equal to the reference.</summary>
        [Description("SCAN HIGH OR EQUAL")]
        SCAN_HIGH_OR_EQUAL = 0x1D,

        /// <summary>Invalid-command marker (0xFF) — used internally for unrecognised command codes.</summary>
        [Description("INVALID")]
        INVALID = 0xFF,
    }

    /// <summary>
    /// Controller phase state machine. The MSR's CB / DIO / RQM bits reflect the active phase.
    /// </summary>
    public enum FdcPhase
    {
        /// <summary>Idle — waiting for a new command byte (RQM=1, DIO=0, CB=0).</summary>
        Idle,

        /// <summary>Command — accepting command parameters (RQM=1, DIO=0, CB=1).</summary>
        Command,

        /// <summary>Execution — running the command / transferring data (CB=1).</summary>
        Execution,

        /// <summary>Result — returning result bytes (RQM=1, DIO=1, CB=1).</summary>
        Result,
    }

    /// <summary>
    /// Interrupt code (ST0 bits 7-6) — why a command completed or was aborted.
    /// </summary>
    public enum InterruptCode : byte
    {
        /// <summary>Normal termination (IC=00) — command succeeded.</summary>
        Normal = 0x00,

        /// <summary>Abnormal termination (IC=01) — command failed; check ST1/ST2.</summary>
        Abnormal = 0x40,

        /// <summary>Invalid command (IC=10) — command code not recognised.</summary>
        Invalid = 0x80,

        /// <summary>Polling/ready-change termination (IC=11) — aborted because the ready line changed.</summary>
        PollingTermination = 0xC0,
    }
}
