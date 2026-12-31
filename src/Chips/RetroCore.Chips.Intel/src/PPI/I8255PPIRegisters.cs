//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 8255A/8255A-5 Programmable Peripheral Interface, data sheet 231308 (Microprocessor and Peripheral Handbook Vol. 2, 1989, page 6-63 and on): figure 6 mode definition, figure 7 bit set/reset, figures 17 and 18 status word formats
//   Intel 82C55A data sheet, same handbook, page 6-87 and on: the control word can be read back
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.PPI
{
    /// <summary>
    /// Lines of port C, with the meaning of each in modes 1 and 2.
    /// </summary>
    [Flags]
    public enum PpiPortCBits : byte
    {
        /// <summary>
        /// Line PC0.
        /// </summary>
        [Description("Line PC0; group B in mode 1: interrupt request B")]
        Pc0 = 1 << 0,

        /// <summary>
        /// Line PC1.
        /// </summary>
        [Description("Line PC1; group B in mode 1: input buffer B full, or output buffer B full (active low)")]
        Pc1 = 1 << 1,

        /// <summary>
        /// Line PC2.
        /// </summary>
        [Description("Line PC2; group B in mode 1: interrupt enable B")]
        Pc2 = 1 << 2,

        /// <summary>
        /// Line PC3.
        /// </summary>
        [Description("Line PC3; group A in modes 1 and 2: interrupt request A")]
        Pc3 = 1 << 3,

        /// <summary>
        /// Line PC4.
        /// </summary>
        [Description("Line PC4; mode 1 input: interrupt enable A; mode 2: interrupt enable 2 (input)")]
        Pc4 = 1 << 4,

        /// <summary>
        /// Line PC5.
        /// </summary>
        [Description("Line PC5; mode 1 input and mode 2: input buffer A full")]
        Pc5 = 1 << 5,

        /// <summary>
        /// Line PC6.
        /// </summary>
        [Description("Line PC6; mode 1 output: interrupt enable A; mode 2: interrupt enable 1 (output)")]
        Pc6 = 1 << 6,

        /// <summary>
        /// Line PC7.
        /// </summary>
        [Description("Line PC7; mode 1 output and mode 2: output buffer A full (active low)")]
        Pc7 = 1 << 7,
    }

    /// <summary>
    /// State inside the 8255A, for the register list of the tools.
    /// </summary>
    public enum I8255InternalRegister
    {
        /// <summary>
        /// Output latch of port A.
        /// </summary>
        [Description("Output latch of port A")]
        PortAOutput = 0x00,

        /// <summary>
        /// Output latch of port B.
        /// </summary>
        [Description("Output latch of port B")]
        PortBOutput = 0x01,

        /// <summary>
        /// Output latch of port C.
        /// </summary>
        [Description("Output latch of port C")]
        PortCOutput = 0x02,

        /// <summary>
        /// Port A input.
        /// </summary>
        [Description("Port A input: the levels on the pins, or the byte strobed in")]
        PortAInput = 0x03,

        /// <summary>
        /// Port B input.
        /// </summary>
        [Description("Port B input: the levels on the pins, or the byte strobed in")]
        PortBInput = 0x04,

        /// <summary>
        /// Port C input.
        /// </summary>
        [Description("Port C input: the levels on the pins")]
        PortCInput = 0x05,

        /// <summary>
        /// Handshake flags of group A.
        /// </summary>
        [Description("Handshake flags of group A")]
        [ChipRegisterBits(typeof(PpiGroupFlags))]
        GroupAFlags = 0x06,

        /// <summary>
        /// Handshake flags of group B.
        /// </summary>
        [Description("Handshake flags of group B")]
        [ChipRegisterBits(typeof(PpiGroupFlags))]
        GroupBFlags = 0x07,
    }

    /// <summary>
    /// Handshake flags of one group of the 8255A in the strobed modes.
    /// </summary>
    [Flags]
    public enum PpiGroupFlags : byte
    {
        /// <summary>
        /// Input buffer full.
        /// </summary>
        [Description("Input buffer full: a byte waits for the processor")]
        InputBufferFull = 1 << 0,

        /// <summary>
        /// Output buffer full.
        /// </summary>
        [Description("Output buffer full: a byte waits for the device")]
        OutputBufferFull = 1 << 1,

        /// <summary>
        /// Interrupt request.
        /// </summary>
        [Description("Interrupt request")]
        InterruptRequest = 1 << 2,

        /// <summary>
        /// Interrupt enable.
        /// </summary>
        [Description("Interrupt enable")]
        InterruptEnable = 1 << 3,
    }
}
