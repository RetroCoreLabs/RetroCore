//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5380.cpp
//   license:BSD-3-Clause, copyright-holders:Patrick Mackinlay
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5380.h
//   license:BSD-3-Clause, copyright-holders:Patrick Mackinlay
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// Unified NCR 5380 register map (8 registers, R0..R7). Read and write
    /// access the same offset but expose different functions on this chip;
    /// each description gives both. See <see cref="RegistersRead5380"/> and
    /// <see cref="RegistersWrite5380"/> for the per-direction names.
    /// </summary>
    public enum Ncr5380Register : byte
    {
        /// <summary>R0 — Current SCSI Data (read) / Output Data (write).</summary>
        [System.ComponentModel.Description("R0 — Current SCSI Data bus (read) / Output Data latch (write).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data = 0,

        /// <summary>R1 — Initiator Command Register.</summary>
        [System.ComponentModel.Description("R1 — Initiator Command Register (assert RST/ACK/BSY/SEL/ATN/data bus; read AIP/LA).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        InitiatorCommand = 1,

        /// <summary>R2 — Mode Register.</summary>
        [System.ComponentModel.Description("R2 — Mode Register (DMA, arbitrate, target, parity/EOP/BSY IRQ enables).")]
        [ChipRegisterBits(typeof(mode_mask), Access = RegisterAccess.ReadWrite)]
        Mode = 2,

        /// <summary>R3 — Target Command Register.</summary>
        [System.ComponentModel.Description("R3 — Target Command Register (asserts REQ/MSG/CD/IO phase lines in target mode).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TargetCommand = 3,

        /// <summary>R4 — Current SCSI Bus Status (read) / Select Enable (write).</summary>
        [System.ComponentModel.Description("R4 — Current SCSI Bus Status (read: RST/BSY/REQ/MSG/CD/IO/SEL) / Select Enable (write).")]
        [ChipRegisterBits(typeof(csstat_mask), Access = RegisterAccess.ReadWrite)]
        CurrentStatus_SelectEnable = 4,

        /// <summary>R5 — Bus and Status (read) / Start DMA Send (write).</summary>
        [System.ComponentModel.Description("R5 — Bus and Status (read: end-of-DMA, DRQ, parity err, IRQ, phase-match, ATN, ACK) / Start DMA Send (write).")]
        [ChipRegisterBits(typeof(bas_mask), Access = RegisterAccess.ReadWrite)]
        BusAndStatus_StartDmaSend = 5,

        /// <summary>R6 — Input Data (read) / Start DMA Target Receive (write).</summary>
        [System.ComponentModel.Description("R6 — Input Data latch (read) / Start DMA Target Receive (write).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        InputData_StartDmaTargetReceive = 6,

        /// <summary>R7 — Reset Parity/Interrupts (read) / Start DMA Initiator Receive (write).</summary>
        [System.ComponentModel.Description("R7 — Reset Parity/Interrupts (read CLEARS parity/busy error and de-asserts IRQ) / Start DMA Initiator Receive (write).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ResetParityIrq_StartDmaInitiatorReceive = 7,
    }

    /// <summary>
    /// NCR 5380 register offsets as seen on a WRITE cycle (R0..R7).
    /// On this chip read and write share each offset but expose different functions;
    /// these are the write-side names. Registers 5-7 are write-strobes that arm a
    /// DMA transfer rather than holding a value.
    /// </summary>
    public enum RegistersWrite5380 : byte
    {
        /// <summary>
        /// Offset <c>0x00</c> — Output Data latch. The written byte is held in
        /// <c>odata</c> and driven onto the SCSI data bus only while the Initiator
        /// Command register's assert-data-bus bit (IC_DBUS) is set.
        /// </summary>
        OutputData = 0,

        /// <summary>
        /// Offset <c>0x01</c> — Initiator Command Register. Writing asserts/deasserts
        /// the initiator-driven bus lines (RST, ACK, BSY, SEL, ATN, data-bus enable);
        /// see <see cref="icmd_mask"/>.
        /// </summary>
        InitiatorCommand = 1,

        /// <summary>
        /// Offset <c>0x02</c> — Mode Register. Selects DMA / arbitrate / target role
        /// and the parity, EOP and BSY interrupt enables; see <see cref="mode_mask"/>.
        /// </summary>
        Mode = 2,

        /// <summary>
        /// Offset <c>0x03</c> — Target Command Register. In target mode the written
        /// bits drive the phase lines (REQ, MSG, C/D, I/O); see <see cref="tcmd_mask"/>.
        /// </summary>
        TargetCommand = 3,

        /// <summary>
        /// Offset <c>0x04</c> — Select Enable Register. Holds the bit-significant ID
        /// mask the chip watches for reselection while disconnected (stored in <c>ser</c>).
        /// </summary>
        SelectEnable = 4,

        /// <summary>
        /// Offset <c>0x05</c> — Start DMA Send strobe. With Mode DMA set, arms an
        /// initiator/target send transfer (enters the DMA-out handshake state).
        /// </summary>
        StartDMASend = 5,

        /// <summary>
        /// Offset <c>0x06</c> — Start DMA Target Receive strobe. Arms a DMA receive
        /// while acting as a target.
        /// </summary>
        StartDMATargetReceive = 6,

        /// <summary>
        /// Offset <c>0x07</c> — Start DMA Initiator Receive strobe. With Mode DMA set
        /// and target mode clear, arms an initiator receive (enters the DMA-in handshake state).
        /// </summary>
        StartDMAInitiatorReceive = 7
    }

    /// <summary>
    /// NCR 5380 register offsets as seen on a READ cycle (R0..R7).
    /// On this chip read and write share each offset but expose different functions;
    /// these are the read-side names. Offsets 1-3 read back the same registers that
    /// are written; offset 7 is a read-strobe with side effects.
    /// </summary>
    public enum RegistersRead5380 : byte
    {
        /// <summary>
        /// Offset <c>0x00</c> — Current SCSI Data. Returns the byte currently latched
        /// from the SCSI data bus.
        /// </summary>
        CurrentData = 0,

        /// <summary>
        /// Offset <c>0x01</c> — Initiator Command Register read-back. Returns the
        /// asserted initiator lines plus the arbitration-in-progress / lost-arbitration
        /// status bits; see <see cref="icmd_mask"/>.
        /// </summary>
        InitiatorCommand = 1,

        /// <summary>
        /// Offset <c>0x02</c> — Mode Register read-back; see <see cref="mode_mask"/>.
        /// </summary>
        Mode = 2,

        /// <summary>
        /// Offset <c>0x03</c> — Target Command Register read-back; see <see cref="tcmd_mask"/>.
        /// </summary>
        TargetCommand = 3,

        /// <summary>
        /// Offset <c>0x04</c> — Current SCSI Bus Status. Live snapshot of the bus
        /// control lines (RST, BSY, REQ, MSG, C/D, I/O, SEL, parity); see <see cref="csstat_mask"/>.
        /// </summary>
        CurrentSCSIBusStatus = 4,

        /// <summary>
        /// Offset <c>0x05</c> — Bus And Status. Reports end-of-DMA, DRQ, parity/busy
        /// error, IRQ-active, phase-match and the ATN/ACK lines; see <see cref="bas_mask"/>.
        /// </summary>
        BusAndStatus = 5,

        /// <summary>
        /// Offset <c>0x06</c> — Input Data latch. Returns the byte captured into
        /// <c>idata</c> during a DMA/PIO receive.
        /// </summary>
        InputData = 6,

        /// <summary>
        /// Offset <c>0x07</c> — Reset Parity/Interrupts. Reading clears the parity-error
        /// and busy-error status bits and de-asserts the IRQ line; the returned value is 0.
        /// </summary>
        ResetParityInterrupts = 7
    }

    /// <summary>
    /// Internal state-machine state for the NCR 5380 chip.
    /// Tracks arbitration progress and DMA REQ/ACK handshake position.
    /// </summary>
    public enum State
    {
        /// <summary>Bus idle / not engaged in arbitration or DMA.</summary>
        IDLE,

        // arbitration
        /// <summary>Arbitration: waiting for the SCSI bus to become free.</summary>
        ARB_BUS_FREE,
        /// <summary>Arbitration: bus free seen, BSY about to be asserted.</summary>
        ARB_START,
        /// <summary>Arbitration: BSY asserted, evaluating contenders.</summary>
        ARB_EVALUATE,

        // dma transfer
        /// <summary>DMA-in: waiting for target to assert REQ for next byte.</summary>
        DMA_IN_REQ,
        /// <summary>DMA-in: ACK asserted, waiting for target to drop REQ.</summary>
        DMA_IN_ACK,
        /// <summary>DMA-out: target asserted REQ, ready to send data byte.</summary>
        DMA_OUT_REQ,
        /// <summary>DMA-out: waiting for DRQ acknowledgement from host.</summary>
        DMA_OUT_DRQ,
        /// <summary>DMA-out: data on bus, ACK asserted, waiting for REQ drop.</summary>
        DMA_OUT_ACK,
    }

    /// <summary>
    /// Initiator Command Register (R1, offset <c>0x01</c>) bit masks for the NCR 5380.
    /// On write these bits assert the initiator-driven SCSI control lines; on read,
    /// two positions are reused as read-only arbitration status (AIP / LA).
    /// </summary>
    [Flags]
    internal enum icmd_mask : byte
    {
        /// <summary>
        /// Bit 7 — assert /RST (drive SCSI bus reset).
        /// </summary>
        IC_RST = 0x80,

        /// <summary>
        /// Bit 6 (write) — test mode (write-only diagnostic bit).
        /// </summary>
        IC_TEST = 0x40,

        /// <summary>
        /// Bit 6 (read) — Arbitration In Progress (read-only): set while the chip is
        /// arbitrating for the bus.
        /// </summary>
        IC_AIP = 0x40,

        /// <summary>
        /// Bit 5 (read) — Lost Arbitration (read-only): set when arbitration was lost
        /// to a higher-priority device.
        /// </summary>
        IC_LA = 0x20,

        /// <summary>
        /// Bit 4 — assert /ACK (acknowledge a target REQ during information transfer).
        /// </summary>
        IC_ACK = 0x10,

        /// <summary>
        /// Bit 3 — assert /BSY (hold the bus busy, e.g. after winning arbitration).
        /// </summary>
        IC_BSY = 0x08,

        /// <summary>
        /// Bit 2 — assert /SEL (drive the select line to select/reselect a device).
        /// </summary>
        IC_SEL = 0x04,

        /// <summary>
        /// Bit 1 — assert /ATN (raise attention to request a message-out phase).
        /// </summary>
        IC_ATN = 0x02,

        /// <summary>
        /// Bit 0 — assert data bus (enable the Output Data latch onto the SCSI data lines).
        /// </summary>
        IC_DBUS = 0x01,

        /// <summary>
        /// Composite mask of the bus-line assert bits (RST, ACK, BSY, SEL, ATN — <c>0x9E</c>),
        /// excluding the data-bus enable. Used to compare which control lines changed on a write.
        /// </summary>
        IC_PHASE = 0x9e,

        /// <summary>
        /// Mask of the writable bits stored back into the register (the phase bits plus
        /// IC_DBUS — <c>0x9F</c>); the read-only AIP/LA positions are not retained.
        /// </summary>
        IC_WRITE = 0x9f,
    }

    /// <summary>
    /// Mode register (R2) bit masks.
    /// </summary>
    [Flags]
    public enum mode_mask : byte
    {
        /// <summary>Bit 7: block-mode DMA.</summary>
        [System.ComponentModel.Description("Block-mode DMA")]
        MODE_BLOCKDMA = 0x80,
        /// <summary>Bit 6: target role (vs initiator).</summary>
        [System.ComponentModel.Description("Target mode (vs initiator)")]
        MODE_TARGET = 0x40,
        /// <summary>Bit 5: enable parity checking.</summary>
        [System.ComponentModel.Description("Enable parity checking")]
        MODE_PARITYCHK = 0x20,
        /// <summary>Bit 4: interrupt on parity error.</summary>
        [System.ComponentModel.Description("Interrupt on parity error")]
        MODE_PARITYIRQ = 0x10,
        /// <summary>Bit 3: interrupt on end-of-process (EOP).</summary>
        [System.ComponentModel.Description("Interrupt on EOP (end of process)")]
        MODE_EOPIRQ = 0x08,
        /// <summary>Bit 2: interrupt on loss of BSY.</summary>
        [System.ComponentModel.Description("Interrupt on loss of BSY")]
        MODE_BSYIRQ = 0x04,
        /// <summary>Bit 1: enable DMA mode.</summary>
        [System.ComponentModel.Description("Enable DMA mode")]
        MODE_DMA = 0x02,
        /// <summary>Bit 0: enable arbitration.</summary>
        [System.ComponentModel.Description("Enable arbitration")]
        MODE_ARBITRATE = 0x01,
    }

    /// <summary>
    /// Target Command Register (R3, offset <c>0x03</c>) bit masks for the NCR 5380.
    /// In target mode these bits drive the phase-defining SCSI lines (REQ, MSG, C/D, I/O);
    /// in initiator mode the phase bits are compared against the live bus to detect phase match.
    /// </summary>
    [Flags]
    internal enum tcmd_mask : byte
    {
        /// <summary>
        /// Bit 7 — Last Byte Sent. Set by the chip to mark the final byte of a transfer
        /// (preserved across Target Command writes when last-byte-sent support is enabled).
        /// </summary>
        TC_LBS = 0x80,

        /// <summary>
        /// Bit 3 — assert /REQ (target requests an information transfer).
        /// </summary>
        TC_REQ = 0x08,

        /// <summary>
        /// Bit 2 — assert /MSG (message phase line).
        /// </summary>
        TC_MSG = 0x04,

        /// <summary>
        /// Bit 1 — assert C/D (command-vs-data phase line).
        /// </summary>
        TC_CD = 0x02,

        /// <summary>
        /// Bit 0 — assert I/O (transfer-direction phase line).
        /// </summary>
        TC_IO = 0x01,

        /// <summary>
        /// Composite mask of the three phase bits MSG | C/D | I/O (<c>0x07</c>). Compared
        /// against the live bus phase to evaluate the Bus-And-Status phase-match flag.
        /// </summary>
        TC_PHASE = 0x07,
    }

    /// <summary>
    /// Current SCSI Bus Status (R4) bit masks.
    /// </summary>
    [Flags]
    public enum csstat_mask : byte
    {
        /// <summary>Bit 7: /RST asserted.</summary>
        [System.ComponentModel.Description("RST — bus reset asserted")]
        ST_RST = 0x80,
        /// <summary>Bit 6: /BSY asserted.</summary>
        [System.ComponentModel.Description("BSY — bus busy")]
        ST_BSY = 0x40,
        /// <summary>Bit 5: /REQ asserted.</summary>
        [System.ComponentModel.Description("REQ — target request")]
        ST_REQ = 0x20,
        /// <summary>Bit 4: /MSG asserted.</summary>
        [System.ComponentModel.Description("MSG — message phase")]
        ST_MSG = 0x10,
        /// <summary>Bit 3: C/D asserted.</summary>
        [System.ComponentModel.Description("C/D — command vs data")]
        ST_CD = 0x08,
        /// <summary>Bit 2: I/O asserted.</summary>
        [System.ComponentModel.Description("I/O — transfer direction")]
        ST_IO = 0x04,
        /// <summary>Bit 1: /SEL asserted.</summary>
        [System.ComponentModel.Description("SEL — select")]
        ST_SEL = 0x02,
        /// <summary>Bit 0: data bus parity.</summary>
        [System.ComponentModel.Description("DBP — data bus parity")]
        ST_DBP = 0x01,
    }

    /// <summary>
    /// Bus And Status register (R5) bit masks.
    /// </summary>
    [Flags]
    public enum bas_mask : byte
    {
        /// <summary>Bit 7: end of DMA transfer.</summary>
        [System.ComponentModel.Description("End of DMA transfer")]
        BAS_ENDOFDMA = 0x80,
        /// <summary>Bit 6: DMA request (DRQ).</summary>
        [System.ComponentModel.Description("DMA request (DRQ)")]
        BAS_DMAREQUEST = 0x40,
        /// <summary>Bit 5: parity error.</summary>
        [System.ComponentModel.Description("Parity error")]
        BAS_PARITYERROR = 0x20,
        /// <summary>Bit 4: interrupt request active.</summary>
        [System.ComponentModel.Description("IRQ active")]
        BAS_IRQACTIVE = 0x10,
        /// <summary>Bit 3: phase match (TCR phase == bus phase).</summary>
        [System.ComponentModel.Description("Phase match (TCR vs bus)")]
        BAS_PHASEMATCH = 0x08,
        /// <summary>Bit 2: busy error (lost BSY).</summary>
        [System.ComponentModel.Description("Busy error (BSY lost)")]
        BAS_BUSYERROR = 0x04,
        /// <summary>Bit 1: /ATN asserted.</summary>
        [System.ComponentModel.Description("ATN asserted")]
        BAS_ATN = 0x02,
        /// <summary>Bit 0: /ACK asserted.</summary>
        [System.ComponentModel.Description("ACK asserted")]
        BAS_ACK = 0x01,
    }

    /// <summary>
    /// SCSI bus control signals (subset reused by the in-chip mini bus).
    /// Mirrors the legacy SCSIControl enum used by the original RetroCore SCSI bus.
    /// </summary>
    [Flags]
    public enum SCSIControl : uint
    {
        /// <summary>
        /// I/O (INPUT=1 OR OUTPUT=0): Driven by the Target to indicate the Bus Phase.
        /// "True/Asserted" indicates the direction is from the Target to the Initiator
        /// </summary>
        S_INP = 0x0001,

        /// <summary>
        /// C/D (COMMAND OR DATA): Driven by the Target to indicate the Bus Phase.
        /// "True/Asserted" indicates other information (command/status/message) is being transferred.
        /// </summary>
        S_CTL = 0x0002,

        /// <summary>
        /// MSG (MESSAGE PHASE): Driven by the Target to indicate the Bus Phase.
        /// </summary>
        S_MSG = 0x0004,

        /// <summary>
        /// BSY (BUS BUSY): Indicates that the SCSI Bus is in use.
        /// </summary>
        S_BSY = 0x0008,

        /// <summary>
        /// SEL (SELECT DEVICE): Driven by an Initiator to select a Target,
        /// or by a Target to reselect an Initiator.
        /// </summary>
        S_SEL = 0x0010,

        /// <summary>
        /// REQ (REQUEST): Driven by the Target to request an Information Transfer.
        /// </summary>
        S_REQ = 0x0020,

        /// <summary>
        /// ACK (ACKNOWLEDGE): Driven by the Initiator to acknowledge an Information Transfer.
        /// </summary>
        S_ACK = 0x0040,

        /// <summary>
        /// ATN (ATTENTION): Driven by the Initiator when connected to get the Target's attention.
        /// </summary>
        S_ATN = 0x0080,

        /// <summary>
        /// RST (BUS RESET): Driven by any device to clear all devices from the bus.
        /// </summary>
        S_RST = 0x0100,

        /// <summary>Mask for all bus signals.</summary>
        S_ALL = 0x01ff,

        /// <summary>DATA OUT phase: I/O=0, C/D=0, MSG=0.</summary>
        S_PHASE_DATA_OUT = 0,
        /// <summary>DATA IN phase: I/O=1, C/D=0, MSG=0.</summary>
        S_PHASE_DATA_IN = S_INP,
        /// <summary>COMMAND phase: C/D=1, I/O=0, MSG=0.</summary>
        S_PHASE_COMMAND = S_CTL,
        /// <summary>STATUS phase: C/D=1, I/O=1, MSG=0.</summary>
        S_PHASE_STATUS = S_CTL | S_INP,
        /// <summary>MESSAGE OUT phase: MSG=1, C/D=1, I/O=0.</summary>
        S_PHASE_MSG_OUT = S_MSG | S_CTL,
        /// <summary>MESSAGE IN phase: MSG=1, C/D=1, I/O=1.</summary>
        S_PHASE_MSG_IN = S_MSG | S_CTL | S_INP,
        /// <summary>Mask covering MSG/CD/IO — the three phase-defining signals.</summary>
        S_PHASE_MASK = S_MSG | S_CTL | S_INP
    }

    /// <summary>
    /// Controls which NCR5380 log categories are active. Set via <c>NCR5380.Trace</c>.
    /// </summary>
    [Flags]
    public enum NCR5380Trace
    {
        /// <summary>Disable all NCR5380 trace output.</summary>
        None = 0,
        /// <summary>Register reads and writes (very verbose during polling).</summary>
        Registers = 1 << 0,
        /// <summary>DMA data bytes (extremely verbose during transfers).</summary>
        DmaData = 1 << 1,
        /// <summary>PIO data bus values and control line changes.</summary>
        BusSignals = 1 << 2,
        /// <summary>Phase transitions, arbitration, selection, bus free.</summary>
        Phases = 1 << 3,
        /// <summary>IRQ and DRQ state changes.</summary>
        Interrupts = 1 << 4,
        /// <summary>Phase mismatch, EOP, errors.</summary>
        Errors = 1 << 5,

        /// <summary>Default: phases + interrupts + errors (no per-byte noise).</summary>
        Default = Phases | Interrupts | Errors,
        /// <summary>Everything.</summary>
        All = Registers | DmaData | BusSignals | Phases | Interrupts | Errors,
    }
}
