//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported in part, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/z80scc.cpp
//   license:BSD-3-Clause, copyright-holders:Joakim Larsson Edstrom
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Zilog.SCC.Z8530
{
    /// <summary>
    /// Channel A/Channel B (input)
    ///
    /// This signal selects the channel in which the read or write operation occurs
    /// A High indicates channel A; a Low indicates channel B
    /// </summary>
    internal enum ChannelSelector : byte
    {
        ChannelB = 0,
        ChannelA = 1
    };

    /// <summary>
    ///  Data/Control Select (input pin)
    ///
    ///  This signal defines the type of information transferred to or from the SCC.
    ///  A High indicates a data transfer; a Low indicates a command.
    /// </summary>
    internal enum DataControlSelector : byte
    {
        Control = 0,
        Data = 1
    }


    /// <summary>
    /// Z8530 logical READ registers (RR0..RR15), selected indirectly via the
    /// WR0 register pointer. Used by <see cref="ChipIndirectRegisterMapAttribute"/>
    /// so the Cli <c>chip.ireg</c> browser can read each by name per channel.
    /// </summary>
    public enum ReadRegister : byte
    {
        /// <summary>RR0 — Transmit/Receive buffer + external status.</summary>
        [System.ComponentModel.Description("RR0 — Tx/Rx buffer status + external/status (RxCharAvail, TxBufferEmpty, DCD, CTS, ...).")]
        [ChipRegisterBits(typeof(RR0Flags), Access = RegisterAccess.ReadOnly)]
        RR0_STATUS = 0,

        /// <summary>RR1 — Special receive condition status.</summary>
        [System.ComponentModel.Description("RR1 — special receive condition (parity/overrun/framing error, end-of-frame, residue codes).")]
        [ChipRegisterBits(typeof(RR1Flags), Access = RegisterAccess.ReadOnly)]
        RR1_SPEC_RCV_COND = 1,

        /// <summary>RR2 — Interrupt vector (channel B includes status).</summary>
        [System.ComponentModel.Description("RR2 — interrupt vector (channel A: as written to WR2; channel B: modified with status).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        RR2_INTERRUPT_VECT = 2,

        /// <summary>RR3 — Interrupt pending (channel A only).</summary>
        [System.ComponentModel.Description("RR3 — interrupt pending bits (channel A only; B reads 0).")]
        [ChipRegisterBits(typeof(RR3Flags), Access = RegisterAccess.ReadOnly)]
        RR3_INTERUPPT_PEND = 3,

        /// <summary>RR4 — mirrors WR4 (or RR0 when SDLC FIFO disabled).</summary>
        [System.ComponentModel.Description("RR4 — readback of WR4 (Tx/Rx modes); mirrors RR0 when SDLC FIFO not enabled.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        REG_RR4_WR4_OR_RR0 = 4,

        /// <summary>RR5 — mirrors WR5 (or RR1).</summary>
        [System.ComponentModel.Description("RR5 — readback of WR5 (Tx control); mirrors RR1 when SDLC FIFO not enabled.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        REG_RR5_WR5_OR_RR1 = 5,

        /// <summary>RR6 — SDLC frame LSB (or RR2).</summary>
        [System.ComponentModel.Description("RR6 — SDLC frame byte-count LSB; mirrors RR2 when SDLC FIFO not enabled.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        REG_RR6_LSB_OR_RR2 = 6,

        /// <summary>RR7 — SDLC frame MSB (or RR3).</summary>
        [System.ComponentModel.Description("RR7 — SDLC frame byte-count MSB; mirrors RR3 when SDLC FIFO not enabled.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        REG_RR7_MSB_OR_RR3 = 7,

        /// <summary>RR8 — Receive data (FIFO head).</summary>
        [System.ComponentModel.Description("RR8 — Receive Data register (FIFO head). Live read advances the FIFO.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        RR8_RECEIVE_DATA = 8,

        /// <summary>RR9 — readback of WR3 (or RR13).</summary>
        [System.ComponentModel.Description("RR9 — readback of WR3 (Rx control); mirrors RR13 when SDLC FIFO not enabled.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        REG_RR9_WR3_OR_RR13 = 9,

        /// <summary>RR10 — miscellaneous status.</summary>
        [System.ComponentModel.Description("RR10 — miscellaneous status (SDLC/loop, clock-missing, on-loop).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        RR10_MISC_STATUS = 10,

        /// <summary>RR11 — readback of WR10 (or RR15).</summary>
        [System.ComponentModel.Description("RR11 — readback of WR10; mirrors RR15 when SDLC FIFO not enabled.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        REG_RR11_WR10_OR_RR15 = 11,

        /// <summary>RR12 — baud-rate generator time-constant low.</summary>
        [System.ComponentModel.Description("RR12 — baud-rate generator time constant, low byte (readback of WR12).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        REG_RR12_LO_TIME_CONST = 12,

        /// <summary>RR13 — baud-rate generator time-constant high.</summary>
        [System.ComponentModel.Description("RR13 — baud-rate generator time constant, high byte (readback of WR13).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        REG_RR13_HI_TIME_CONST = 13,

        /// <summary>RR14 — readback of WR7 (or RR10).</summary>
        [System.ComponentModel.Description("RR14 — readback of WR7 (SDLC flag); mirrors RR10 when SDLC FIFO not enabled.")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        REG_RR14_WR7_OR_R10 = 14,

        /// <summary>RR15 — external/status interrupt enable.</summary>
        [System.ComponentModel.Description("RR15 — external/status interrupt enable bits (readback of WR15).")]
        [ChipRegisterBits(typeof(R15Flags), Access = RegisterAccess.ReadOnly)]
        RR15_EXTERNALSTATUS_IRQCONTROL = 15
    };

    internal enum WriteRegister : byte
    {
        WR0_COMMAND_REGPT = 0,
        REG_WR1_INT_DMA_ENABLE = 1,
        WR2_INTERRUPT_VECTOR = 2,
        REG_WR3_RX_CONTROL = 3,
        REG_WR4_RX_TX_MODES = 4,
        REG_WR5_TX_CONTROL = 5,
        REG_WR6_SYNC_OR_SDLC_A = 6,
        REG_WR7_SYNC_OR_SDLC_F = 7,
        REG_WR8_TRANSMIT_DATA = 8,
        REG_WR9_MASTER_INT_CTRL = 9,
        REG_WR10_MSC_RX_TX_CTRL = 10,
        REG_WR11_CLOCK_MODES = 11,
        REG_WR12_LO_BAUD_GEN = 12,
        REG_WR13_HI_BAUD_GEN = 13,
        REG_WR14_MISC_CTRL = 14,
        WR15_EXTERNALSTATUS_IRQCONTROL = 15
    };



    /// <summary>
    /// Read Register 3
    /// Interrupt Pending
    /// </summary>
    [Flags]
    public enum RR3Flags : byte
    {
        /// <summary>No interrupts pending.</summary>
        NONE = 0,
        /// <summary>Bit 0: channel B external/status interrupt pending.</summary>
        [System.ComponentModel.Description("Channel B external/status IP")]
        ChannelB_Ext = 1 << 0,
        /// <summary>Bit 1: channel B transmit interrupt pending.</summary>
        [System.ComponentModel.Description("Channel B transmit IP")]
        ChannelB_Tx = 1 << 1,
        /// <summary>Bit 2: channel B receive interrupt pending.</summary>
        [System.ComponentModel.Description("Channel B receive IP")]
        ChannelB_Rx = 1 << 2,

        /// <summary>Bit 3: channel A external/status interrupt pending.</summary>
        [System.ComponentModel.Description("Channel A external/status IP")]
        ChannelA_Ext = 1 << 3,
        /// <summary>Bit 4: channel A transmit interrupt pending.</summary>
        [System.ComponentModel.Description("Channel A transmit IP")]
        ChannelA_Tx = 1 << 4,
        /// <summary>Bit 5: channel A receive interrupt pending.</summary>
        [System.ComponentModel.Description("Channel A receive IP")]
        ChannelA_Rx = 1 << 5,

    }

    /// <summary>
    /// Read Register 1
    /// </summary>
    [Flags]
    public enum RR1Flags : byte
    {
        /// <summary>Bit 0: all characters sent (Tx empty).</summary>
        [System.ComponentModel.Description("All Sent — transmitter empty")]
        AllSent = 1 << 0,
        /// <summary>Bit 1: residue code 2 (SDLC).</summary>
        [System.ComponentModel.Description("Residue code bit 2")]
        ResidueCode2 = 1 << 1,
        /// <summary>Bit 2: residue code 1 (SDLC).</summary>
        [System.ComponentModel.Description("Residue code bit 1")]
        ResidueCode1 = 1 << 2,
        /// <summary>Bit 3: residue code 0 (SDLC).</summary>
        [System.ComponentModel.Description("Residue code bit 0")]
        ResidueCode0 = 1 << 3,
        /// <summary>Bit 4: parity error.</summary>
        [System.ComponentModel.Description("Parity error")]
        ParityError = 1 << 4,
        /// <summary>Bit 5: receiver overrun error.</summary>
        [System.ComponentModel.Description("Rx overrun error")]
        RxOverrunError = 1 << 5,
        /// <summary>Bit 6: CRC / framing error.</summary>
        [System.ComponentModel.Description("CRC / framing error")]
        CrcFramingError = 1 << 6,
        /// <summary>Bit 7: end of SDLC frame.</summary>
        [System.ComponentModel.Description("End of frame (SDLC)")]
        EndOfFrame = 1 << 7 // SDLC
    }

    /// <summary>
    /// Write Register 1
    /// </summary>
    [Flags]
    internal enum WR1Flags : byte
    {
        /// <summary>
        /// External Interrupt Enable
        /// </summary>
        ExtIntEnable = 1 << 0,

        /// <summary>
        /// Transmit Interrupt Enable
        /// </summary>
        TxIntEnable = 1 << 1,

        /// <summary>
        /// Parity is Special Condition
        /// </summary>
        ParityIntEnable = 1 << 2,

        /// <summary>
        /// Interrupt on Receive bit 0
        /// </summary>
        RxIntBit0 = 1 << 3,
        /// <summary>
        /// Interrupt on receive Bit 1
        /// </summary>
        RxIntBit1 = 1 << 4,
        /// <summary>
        /// WAIT/DMA Request on Receive/Transmit (Receive=1, Transmit=0)
        /// </summary>
        WAIT_DMA = 1 << 5,

        /// <summary>
        /// Wait / DMA Request Function (1=Request, 0=Wait)
        /// </summary>
        WAIT_DMA_REQUEST_FUNCTION = 1 << 6,

        /// <summary>
        /// Wait / DMA Request (1=Enable)
        /// </summary>
        WAIT_DMA_REQUEST_ENABLE = 1 << 7,

        /// <summary>
        /// MASK for bit D3 and D4 for Rx Int function
        /// </summary>
        MASK_INTERRUPT_RX = RxIntBit0 | RxIntBit1,

        /// <summary>
        /// Rx Int Disable
        /// </summary>
        FUNC_RX_INT_DISABLE = 0, // 00

        /// <summary>
        /// Rx Int on First Character or Special Condition
        /// </summary>
        FUNC_RX_INT_ON_FIRST_CHARACTER = RxIntBit0, // 01

        /// <summary>
        /// Rx Int on all Rx Characters or Special Condition
        /// </summary>
        FUNC_RX_INT_ON_ALL_CHARACTER = RxIntBit1, // 10

        /// <summary>
        /// Rx int on Special Condition Only
        /// </summary>
        FUNC_RX_INT_ON_SPECIAL = RxIntBit1 | RxIntBit0, // 10

    }


    /// <summary>
    /// Read Register 0 — transmit/receive buffer status and external/status bits.
    /// </summary>
    [Flags]
    public enum RR0Flags : short
    {
        /// <summary>Bit 0: receive character available.</summary>
        [System.ComponentModel.Description("Rx character available")]
        RxCharAvail = 1 << 0,
        /// <summary>Bit 1: zero count (baud-rate generator).</summary>
        [System.ComponentModel.Description("Zero count (BRG)")]
        ZeroCount = 1 << 1,
        /// <summary>Bit 2: transmit buffer empty.</summary>
        [System.ComponentModel.Description("Tx buffer empty")]
        TxBufferEmpty = 1 << 2,
        /// <summary>Bit 3: data carrier detect (DCD pin).</summary>
        [System.ComponentModel.Description("DCD input")]
        DCD = 1 << 3,
        /// <summary>Bit 4: sync/hunt status.</summary>
        [System.ComponentModel.Description("Sync / hunt")]
        SyncHunt = 1 << 4,
        /// <summary>Bit 5: clear to send (CTS pin).</summary>
        [System.ComponentModel.Description("CTS input")]
        CTS = 1 << 5,
        /// <summary>Bit 6: transmitter underrun / EOM.</summary>
        [System.ComponentModel.Description("Tx underrun / EOM")]
        TxUnderrun = 1 << 6,
        /// <summary>Bit 7: break / abort detected.</summary>
        [System.ComponentModel.Description("Break / abort")]
        BreakAbort = 1 << 7,
    }


    /// <summary>
    /// Write Register 2
    /// (Interrupt Vector)
    /// </summary>
    [Flags]
    internal enum Reg2Flags : byte
    {
        NONE = 0,
        V0 = 1 << 0,
        V1 = 1 << 1,
        V2 = 1 << 2,
        V3 = 1 << 3,
        V4 = 1 << 4,
        V5 = 1 << 5,
        V6 = 1 << 6,
        V7 = 1 << 7
    }

    [Flags]
    internal enum WR3Flags : byte
    {
        RX_ENABLE = 1 << 0,
        SYNC_CHAR_LOAD_INHIBIT = 1 << 1,
        ADDRESS_SEARCH_MODE = 1 << 2, //SDLC
        RX_CRC_ENABLE = 1 << 3,
        ENTER_HUNT_MODE = 1 << 4,
        AUTO_ENABLE = 1 << 5,


        // Top 2 bits are the bits per character defintion
        BITS_BIT0 = 1 << 6,
        BITS_BIT1 = 1 << 7,
        MASK_BITS = BITS_BIT0 | BITS_BIT1,

        /// <summary>
        /// Rx 5 Bits/Character
        /// </summary>
        FUNC_BITS_5 = 0, // 00
        /// <summary>
        /// Rx 6 Bits/Character
        /// </summary>

        FUNC_BITS_6 = BITS_BIT0, // 01

        /// <summary>
        /// Rx 6 Bits/Character
        /// </summary>
        FUNC_BITS_7 = BITS_BIT1, // 10

        /// <summary>
        /// Rx 7 Bits/Character
        /// </summary>
        FUNC_BITS_8 = BITS_BIT0 | BITS_BIT1, // 11
    }

    [Flags]
    internal enum WR4Flags : byte
    {

    }

    [Flags]
    internal enum WR5Flags : byte
    {

    }
    [Flags]
    internal enum WR6Flags : byte
    {

    }
    [Flags]
    internal enum WR7Flags : byte
    {

    }

    [Flags]
    internal enum WR10Flags : byte
    {

    }
    [Flags]
    internal enum WR11Flags : byte
    {

    }
    [Flags]
    internal enum WR12Flags : byte
    {

    }
    [Flags]
    internal enum WR13Flags : byte
    {

    }
    [Flags]
    internal enum WR14Flags : byte
    {
        /// <summary>Bit 0: Baud rate generator enable.</summary>
        BRGEnable = 1 << 0,
        /// <summary>Bit 1: Baud rate generator source (0=RTxC, 1=PCLK).</summary>
        BRGSource = 1 << 1,
        /// <summary>Bit 2: DTR/Request function.</summary>
        DTRRequest = 1 << 2,
        /// <summary>Bit 3: Auto echo mode (TxD follows RxD).</summary>
        AutoEcho = 1 << 3,
        /// <summary>Bit 4: Local loopback mode (TxD internally connected to RxD).</summary>
        LocalLoopback = 1 << 4,
    }


    [Flags]
    internal enum WR9Flags : byte
    {
        /// <summary>
        /// Bit 0: "Vector Includes Status" control bit
        /// </summary>
        VIS = 1 << 0,

        /// <summary>
        /// Bit 1:  No Vector select bit
        /// </summary>
        NV = 1 << 1,

        /// <summary>
        /// Bit 2: Disable Lower Chain control bit
        /// </summary>
        DLC = 1 << 2,

        /// <summary>
        /// Bit 3: Master Interrupt Enable
        /// </summary>
        MIE = 1 << 3,

        /// <summary>
        /// Bit 4: Status High//Status Low control bit
        /// </summary>
        StatusHigh = 1 << 4,

        /// <summary>
        /// Bit 5: Software Interrupt Acknowledge control bit
        /// </summary>
        SoftwareIntAck = 1 << 5,


        #region Bits 6 and 7
        /// <summary>
        /// Bit 7 and 6: Reset Command Bits
        /// </summary>
        D6 = 1 << 6,

        /// <summary>
        /// Bit 7 and 6: Reset Command Bits
        /// </summary>
        D7 = 1 << 7,


        FUNC_NO_RESET = 0,
        FUNC_CHANNEL_RESET_B = D6,
        FUNC_CHANNEL_RESET_A = D7,
        FUNC_FORCE_HARDWARE_RESET = D6 | D7,

        FUNC_MASK = 1 << 6 | 1 << 7

        #endregion Bits 6 and 7
    }

    /// <summary>
    /// Interrupt Enable
    /// Read/Write Register 15
    /// </summary>
    [Flags]
    public enum R15Flags : short
    {
        /// <summary>Bit 0: always 0.</summary>
        Zero0 = 1 << 0,
        /// <summary>Bit 1: zero-count interrupt enable.</summary>
        [System.ComponentModel.Description("Zero-count IE")]
        ZeroCount_IE = 1 << 1,
        /// <summary>Bit 2: SDLC FIFO enable (also remaps RR4-RR14).</summary>
        [System.ComponentModel.Description("SDLC FIFO enable")]
        SDLC_FIFO_ENABLE = 1 << 2,
        /// <summary>Bit 3: DCD interrupt enable.</summary>
        [System.ComponentModel.Description("DCD IE")]
        DCD_IE = 1 << 3,
        /// <summary>Bit 4: sync/hunt interrupt enable.</summary>
        [System.ComponentModel.Description("Sync/hunt IE")]
        Sync_HuntIE = 1 << 4,
        /// <summary>Bit 5: CTS interrupt enable.</summary>
        [System.ComponentModel.Description("CTS IE")]
        CTS_IE = 1 << 5,
        /// <summary>Bit 6: Tx underrun/EOM interrupt enable.</summary>
        [System.ComponentModel.Description("Tx underrun/EOM IE")]
        TxUnderrun_IE = 1 << 6,
        /// <summary>Bit 7: break/abort interrupt enable.</summary>
        [System.ComponentModel.Description("Break/abort IE")]
        Break_Abort_IE = 1 << 7,

        /// <summary>Mask excluding the always-zero bit 0.</summary>
        ZERO_MASK = ~(Zero0)
    }

    [Flags]
    internal enum WR15Flags : byte
    {

    }

    internal enum Register : byte
    {

    }
}
