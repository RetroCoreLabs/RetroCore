//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.ADLC.MC6854
{
    /// <summary>
    /// The four control registers of the MC6854, which cannot be read.
    /// </summary>
    public enum MC6854WrittenRegister
    {
        /// <summary>
        /// Control 1. Write only; shows the value last written.
        /// </summary>
        [Description("Control 1. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(MC6854Control1Bits))]
        Control1 = 0x00,

        /// <summary>
        /// Control 2. Write only; shows the value last written.
        /// </summary>
        [Description("Control 2. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(MC6854Control2Bits))]
        Control2 = 0x01,

        /// <summary>
        /// Control 3. Write only; shows the value last written.
        /// </summary>
        [Description("Control 3. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(MC6854Control3Bits))]
        Control3 = 0x02,

        /// <summary>
        /// Control 4. Write only; shows the value last written.
        /// </summary>
        [Description("Control 4. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(MC6854Control4Bits))]
        Control4 = 0x03,
    }

    /// <summary>
    /// Control register 3.
    /// </summary>
    [Flags]
    public enum MC6854Control3Bits : byte
    {
        /// <summary>
        /// A logical control field is used.
        /// </summary>
        [Description("A logical control field is used")]
        Lcf = 1 << 0,

        /// <summary>
        /// The control field is 16 bits (0 = 8).
        /// </summary>
        [Description("The control field is 16 bits (0 = 8)")]
        Cex = 1 << 1,

        /// <summary>
        /// The address field can be longer than 8 bits.
        /// </summary>
        [Description("The address field can be longer than 8 bits")]
        Aex = 1 << 2,

        /// <summary>
        /// Idle pattern in loop mode: 1 = 11, 0 = 01.
        /// </summary>
        [Description("Idle pattern in loop mode: 1 = 11, 0 = 01")]
        IdleOnes = 1 << 3,

        /// <summary>
        /// Flag detect sets a status bit.
        /// </summary>
        [Description("Flag detect sets a status bit")]
        Fdse = 1 << 4,

        /// <summary>
        /// Loop mode.
        /// </summary>
        [Description("Loop mode")]
        Loop = 1 << 5,

        /// <summary>
        /// Go active on poll, or the self test when not in loop mode.
        /// </summary>
        [Description("Go active on poll, or the self test when not in loop mode")]
        GapTst = 1 << 6,

        /// <summary>
        /// Loop on line, or the DTR output when not in loop mode.
        /// </summary>
        [Description("Loop on line, or the DTR output when not in loop mode")]
        LocDtr = 1 << 7,
    }

    /// <summary>
    /// Control register 4.
    /// </summary>
    [Flags]
    public enum MC6854Control4Bits : byte
    {
        /// <summary>
        /// Flags between frames: 1 = two, 0 = one.
        /// </summary>
        [Description("Flags between frames: 1 = two, 0 = one")]
        TwoFlags = 1 << 0,

        /// <summary>
        /// Word length sent: 0 = 5, 1 = 6, 2 = 7, 3 = 8 bits.
        /// </summary>
        [Description("Word length sent: 0 = 5, 1 = 6, 2 = 7, 3 = 8 bits")]
        TransmitLength = 0x06,

        /// <summary>
        /// Word length received: 0 = 5, 1 = 6, 2 = 7, 3 = 8 bits.
        /// </summary>
        [Description("Word length received: 0 = 5, 1 = 6, 2 = 7, 3 = 8 bits")]
        ReceiveLength = 0x18,

        /// <summary>
        /// Sends an abort.
        /// </summary>
        [Description("Sends an abort")]
        Abort = 1 << 5,

        /// <summary>
        /// The abort is at least 16 ones.
        /// </summary>
        [Description("The abort is at least 16 ones")]
        LongAbort = 1 << 6,

        /// <summary>
        /// 1 = NRZI, 0 = NRZ.
        /// </summary>
        [Description("1 = NRZI, 0 = NRZ")]
        Nrzi = 1 << 7,
    }
}
