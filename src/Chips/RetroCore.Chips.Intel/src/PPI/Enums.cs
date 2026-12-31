//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.PPI
{
    /// <summary>
    /// Raised when a PPI port's output latch changes.
    /// </summary>
    /// <param name="value">The new 8-bit value driven on the port.</param>
    public delegate void PpiPortChangedHandler(byte value);

    /// <summary>
    /// Raised when the PPI requests an interrupt in a handshaking mode.
    /// </summary>
    /// <param name="portA">True when the request originates from port A, false for port B.</param>
    public delegate void PpiInterruptHandler(bool portA);

    /// <summary>
    /// The four I/O registers of the Intel 8255 PPI, as offsets from the base port.
    /// </summary>
    public enum I8255Register
    {
        /// <summary>Port A data register.</summary>
        [Description("Port A; in the strobed modes a read takes the byte and clears the buffer-full flag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        PortA = 0,

        /// <summary>Port B data register.</summary>
        [Description("Port B; in the strobed mode a read takes the byte and clears the buffer-full flag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        PortB = 1,

        /// <summary>Port C data register (upper / lower nibbles + handshake lines).</summary>
        [Description("Port C; in modes 1 and 2 some of its lines are the handshake and interrupt signals")]
        [ChipRegisterBits(typeof(PpiPortCBits), Access = RegisterAccess.ReadWrite)]
        PortC = 2,

        /// <summary>Control-word register — mode definition (D7=1) or bit set/reset (D7=0).</summary>
        [Description("Control word: mode of the ports, or with bit 7 = 0 set or reset of one port C line; only the 82C55A can read it back")]
        [ChipRegisterBits(typeof(PpiControlBits), Access = RegisterAccess.ReadWrite)]
        ControlWord = 3,
    }

    /// <summary>
    /// Bit layout of the 8255 mode-definition control word (written with D7 = 1).
    /// </summary>
    [Flags]
    public enum PpiControlBits : byte
    {
        /// <summary>Bit 0 — Port C lower nibble direction: 1 = input, 0 = output.</summary>
        [Description("Port C lower direction (1=input)")]
        PortCLowerInput = 1 << 0,

        /// <summary>Bit 1 — Port B direction: 1 = input, 0 = output.</summary>
        [Description("Port B direction (1=input)")]
        PortBInput = 1 << 1,

        /// <summary>Bit 2 — Group B mode: 0 = Mode 0, 1 = Mode 1.</summary>
        [Description("Group B mode (0=Mode0, 1=Mode1)")]
        GroupBMode1 = 1 << 2,

        /// <summary>Bit 3 — Port C upper nibble direction: 1 = input, 0 = output.</summary>
        [Description("Port C upper direction (1=input)")]
        PortCUpperInput = 1 << 3,

        /// <summary>Bit 4 — Port A direction: 1 = input, 0 = output.</summary>
        [Description("Port A direction (1=input)")]
        PortAInput = 1 << 4,

        /// <summary>Bits 5-6 — Group A mode: 00 = Mode 0, 01 = Mode 1, 1x = Mode 2.</summary>
        [Description("Group A mode (bits 5-6): 00=Mode0, 01=Mode1, 1x=Mode2")]
        GroupAModeMask = 0x60,

        /// <summary>Bit 7 — mode-set flag: 1 = mode definition, 0 = Port C bit set/reset.</summary>
        [Description("Mode-set flag (1=mode definition, 0=bit set/reset)")]
        ModeSetFlag = 1 << 7,
    }
}
