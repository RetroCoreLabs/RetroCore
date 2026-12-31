//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/z80sio.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, Joakim Larsson Edstrom
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/*
 * 
 *  This is a port of the Z80SIO code from MAME
 *  https://github.com/mamedev/mame/blob/master/src/devices/machine/z80sio.cpp
 *  
 ***************************************************************************
 * license:BSD-3-Clause
 * copyright-holders:Curt Coder, Joakim Larsson Edstrom
 ***************************************************************************
 * 
 * Ported to C# by Ronny Hansen, January 2023.
 * I claim ownership to all bugs
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Channels;
using System.Threading.Tasks;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Zilog.SIO
{
    /// <summary>
    /// Z80 SIO logical READ registers (RR0..RR2), selected indirectly via the
    /// WR0 register pointer — same scheme as the Z8530 SCC. Used by
    /// <see cref="ChipIndirectRegisterMapAttribute"/> so the Cli chip browser
    /// can read each by name per channel.
    /// </summary>
    public enum Z80SioReadRegister : byte
    {
        /// <summary>RR0 — buffer/external status.</summary>
        [System.ComponentModel.Description("RR0 — Rx/Tx buffer + external status (RxCharAvail, TxBufferEmpty, DCD, CTS, ...).")]
        [ChipRegisterBits(typeof(RR0), Access = RegisterAccess.ReadOnly)]
        RR0 = 0,

        /// <summary>RR1 — special receive condition status.</summary>
        [System.ComponentModel.Description("RR1 — special receive condition (parity/overrun/framing error, end-of-frame, residue code, all-sent).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        RR1 = 1,

        /// <summary>RR2 — interrupt vector (channel B reflects status-modified vector).</summary>
        [System.ComponentModel.Description("RR2 — interrupt vector (channel A: as written to WR2; channel B: vector modified with status).")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        RR2 = 2
    }

    /// <summary>Variant of the Z80 SIO/DART/MPSC family.</summary>
    public enum DeviceType
    {
        /// <summary>
        /// Z80 SIO
        /// </summary>
        Z80SIO,

        /// <summary>
        /// Z80 DART
        /// </summary>
        Z80Dart,

        /// <summary>
        /// Intel 8274 MPSC
        /// </summary>
        I8274,

        /// <summary>
        /// NEC uPD7201 MPSC
        /// </summary>
        UPD7201,

        /// <summary>
        /// Mostek MK68564 SIO
        /// </summary>
        MK68564
    }

    /// <summary>SIO channel selector — A (index 0) or B (index 1). Per Z8440 pin 27/25 (TxDA/TxDB).</summary>
    public enum CHANNEL
    {
        /// <summary>Channel A — primary serial port.</summary>
        A = 0,
        /// <summary>Channel B — secondary serial port.</summary>
        B = 1
    };

    internal enum Registers
    {
        Channel_A_Data,
        Channel_A_Command,
        Channel_B_Data,
        Channel_B_Command,
    }


    /// <summary>
    /// I/O line states
    /// "mame\src\emu\diexec.h"
    /// </summary>
    /// <summary>MAME-compatible signal line state for interrupt / handshake lines.</summary>
    public enum line_state
    {
        /// <summary>Clear (deassert) the line.</summary>
        CLEAR_LINE = 0,
        /// <summary>Assert the line immediately.</summary>
        ASSERT_LINE,
        /// <summary>Assert and hold until acknowledged.</summary>
        HOLD_LINE
    };

    internal enum Interrupts
    {
        INT_TRANSMIT = 0,
        INT_EXTERNAL,
        INT_RECEIVE
    };

    internal enum PRI_LVL
    {
        INT_RCV_SPC_PRI_LVL = 0,
        INT_TRANSMIT_PRI_LVL = 1,
        INT_EXTERNAL_PRI_LVL = 2
    };
    /// <summary>Read Register 0 — Tx/Rx buffer and external/status bits.</summary>
    [Flags]
    public enum RR0 : byte
    {
        /// <summary>Bit 0: receive character available.</summary>
        [System.ComponentModel.Description("Rx character available")]
        RR0_RX_CHAR_AVAILABLE = 0x01,
        /// <summary>Bit 1: interrupt pending (channel A only).</summary>
        [System.ComponentModel.Description("Interrupt pending")]
        RR0_INTERRUPT_PENDING = 0x02,
        /// <summary>Bit 2: transmit buffer empty.</summary>
        [System.ComponentModel.Description("Tx buffer empty")]
        RR0_TX_BUFFER_EMPTY = 0x04,
        /// <summary>Bit 3: data carrier detect input.</summary>
        [System.ComponentModel.Description("DCD input")]
        RR0_DCD = 0x08,
        /// <summary>Bit 4: sync/hunt (RI on DART).</summary>
        [System.ComponentModel.Description("Sync/hunt (RI on DART)")]
        RR0_SYNC_HUNT = 0x10, // RI on DART
        /// <summary>Bit 5: clear to send input.</summary>
        [System.ComponentModel.Description("CTS input")]
        RR0_CTS = 0x20,
        /// <summary>Bit 6: transmitter underrun / EOM.</summary>
        [System.ComponentModel.Description("Tx underrun / EOM")]
        RR0_TX_UNDERRUN = 0x40,
        /// <summary>Bit 7: break / abort detected.</summary>
        [System.ComponentModel.Description("Break / abort")]
        RR0_BREAK_ABORT = 0x80
    };
    [Flags]
    internal enum RR1 : byte
    {
        RR1_ALL_SENT = 0x01,
        RR1_HIDDEN_1ST_MARKER = 0x01,
        RR1_RESIDUE_CODE_MASK = 0x0e,
        RR1_PARITY_ERROR = 0x10,
        RR1_RX_OVERRUN_ERROR = 0x20,
        RR1_CRC_FRAMING_ERROR = 0x40,
        RR1_END_OF_FRAME = 0x80
    };
    [Flags]
    internal enum RR2 : byte
    {
        RR2_INT_VECTOR_MASK = 0xff,
        RR2_INT_VECTOR_V1 = 0x02,
        RR2_INT_VECTOR_V2 = 0x04,
        RR2_INT_VECTOR_V3 = 0x08
    };

    [Flags]
    internal enum WR0 : byte
    {
        WR0_REGISTER_MASK = 0x07,
        WR0_COMMAND_MASK = 0x38,
        WR0_NULL = 0x00,
        WR0_SEND_ABORT = 0x08,
        WR0_RESET_EXT_STATUS = 0x10,
        WR0_CHANNEL_RESET = 0x18,
        WR0_ENABLE_INT_NEXT_RX = 0x20,
        WR0_RESET_TX_INT = 0x28,
        WR0_ERROR_RESET = 0x30,
        WR0_RETURN_FROM_INT = 0x38,
        WR0_CRC_RESET_CODE_MASK = 0xc0,
        WR0_CRC_RESET_NULL = 0x00,
        WR0_CRC_RESET_RX = 0x40,
        WR0_CRC_RESET_TX = 0x80,
        WR0_CRC_RESET_TX_UNDERRUN = 0xc0
    };

    [Flags]
    internal enum WR1 : byte
    {
        WR1_EXT_INT_ENABLE = 0x01,
        WR1_TX_INT_ENABLE = 0x02,
        WR1_STATUS_VECTOR = 0x04,
        WR1_RX_INT_MODE_MASK = 0x18,
        WR1_RX_INT_DISABLE = 0x00,
        WR1_RX_INT_FIRST = 0x08,
        WR1_RX_INT_ALL_PARITY = 0x10,
        WR1_RX_INT_ALL = 0x18,
        WR1_WRDY_ON_RX_TX = 0x20,
        WR1_WRDY_FUNCTION = 0x40, // WAIT not supported
        WR1_WRDY_ENABLE = 0x80
    };

    [Flags]
    internal enum WR2 : byte
    {
        WR2_DATA_XFER_INT = 0x00, // not supported
        WR2_DATA_XFER_DMA_INT = 0x01, // not supported
        WR2_DATA_XFER_DMA = 0x02, // not supported
        WR2_DATA_XFER_ILLEGAL = 0x03, // not supported
        WR2_DATA_XFER_MASK = 0x03, // not supported
        WR2_PRIORITY = 0x04,
        WR2_MODE_8085_1 = 0x00, // not supported
        WR2_MODE_8085_2 = 0x08, // not supported
        WR2_MODE_8086_8088 = 0x10, // not supported
        WR2_MODE_ILLEGAL = 0x18, // not supported
        WR2_MODE_MASK = 0x18, // not supported
        WR2_VECTORED_INT = 0x20, // partially supported
        WR2_PIN10_SYNDETB_RTSB = 0x80,  // not supported		
    };

    [Flags]
    internal enum WR3 : byte
    {
        WR3_RX_ENABLE = 0x01,
        WR3_SYNC_CHAR_LOAD_INHIBIT = 0x02,
        WR3_ADDRESS_SEARCH_MODE = 0x04,
        WR3_RX_CRC_ENABLE = 0x08,
        WR3_ENTER_HUNT_PHASE = 0x10,
        WR3_AUTO_ENABLES = 0x20,
        WR3_RX_WORD_LENGTH_MASK = 0xc0,
        WR3_RX_WORD_LENGTH_5 = 0x00,
        WR3_RX_WORD_LENGTH_7 = 0x40,
        WR3_RX_WORD_LENGTH_6 = 0x80,
        WR3_RX_WORD_LENGTH_8 = 0xc0
    };

    [Flags]
    internal enum WR4 : byte
    {
        WR4_PARITY_ENABLE = 0x01,
        WR4_PARITY_EVEN = 0x02,
        WR4_STOP_BITS_MASK = 0x0c,
        WR4_STOP_BITS_SYNC = 0x00,
        WR4_STOP_BITS_1 = 0x04,
        WR4_STOP_BITS_1_5 = 0x08,
        WR4_STOP_BITS_2 = 0x0c,
        WR4_SYNC_MODE_MASK = 0x30,
        WR4_SYNC_MODE_8_BIT = 0x00,
        WR4_SYNC_MODE_16_BIT = 0x10,
        WR4_SYNC_MODE_SDLC = 0x20,
        WR4_SYNC_MODE_EXT = 0x30, // partially supported
        WR4_CLOCK_RATE_MASK = 0xc0,
        WR4_CLOCK_RATE_X1 = 0x00,
        WR4_CLOCK_RATE_X16 = 0x40,
        WR4_CLOCK_RATE_X32 = 0x80,
        WR4_CLOCK_RATE_X64 = 0xc0
    };

    [Flags]
    internal enum WR5 : byte
    {
        WR5_TX_CRC_ENABLE = 0x01,
        WR5_RTS = 0x02,
        WR5_CRC16 = 0x04,
        WR5_TX_ENABLE = 0x08,
        WR5_SEND_BREAK = 0x10,
        WR5_TX_WORD_LENGTH_MASK = 0x60,
        WR5_TX_WORD_LENGTH_5 = 0x00,
        WR5_TX_WORD_LENGTH_6 = 0x40,
        WR5_TX_WORD_LENGTH_7 = 0x20,
        WR5_TX_WORD_LENGTH_8 = 0x60,
        WR5_DTR = 0x80
    };
}

