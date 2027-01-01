//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// The ULA's single multiplexed I/O port, $FE.
    /// </summary>
    /// <remarks>
    /// The ULA decodes any port with A0 = 0 (every even port); $FE is the
    /// canonical one and the offset used by the Cli chip browser (StartPort is 0,
    /// so offset 0x00FE addresses port $FE). The port's read and write meanings
    /// differ completely — see <see cref="UlaReadBits"/> (read) and
    /// <see cref="UlaWriteBits"/> (write).
    /// Source of the bits: comp.sys.sinclair FAQ, "Port 0xfe",
    /// https://worldofspectrum.org/faq/reference/48kreference.htm.
    /// </remarks>
    public enum UlaRegister
    {
        /// <summary>
        /// Port $FE — the ULA's keyboard / border / beeper multiplexer.
        /// </summary>
        [Description("Port $FE — read: keyboard columns (0-4) + EAR-in (6); write: border (0-2) + MIC (3) + EAR/speaker (4). Reading scans the keyboard (advances the paste queue).")]
        [ChipRegisterBits(typeof(UlaReadBits), Access = RegisterAccess.ReadHasSideEffects)]
        PortFE = 0x00FE,
    }

    /// <summary>
    /// Bit meanings when port $FE is READ (keyboard / tape).
    /// </summary>
    [Flags]
    public enum UlaReadBits : byte
    {
        /// <summary>
        /// Keyboard column 0 for the selected row (active low: 0 = key down).
        /// </summary>
        [Description("Keyboard column 0 of the selected row(s) — active low (0 = key pressed)")]
        KeyColumn0 = 1 << 0,

        /// <summary>
        /// Keyboard column 1 (active low).
        /// </summary>
        [Description("Keyboard column 1 — active low")]
        KeyColumn1 = 1 << 1,

        /// <summary>
        /// Keyboard column 2 (active low).
        /// </summary>
        [Description("Keyboard column 2 — active low")]
        KeyColumn2 = 1 << 2,

        /// <summary>
        /// Keyboard column 3 (active low).
        /// </summary>
        [Description("Keyboard column 3 — active low")]
        KeyColumn3 = 1 << 3,

        /// <summary>
        /// Keyboard column 4 (active low).
        /// </summary>
        [Description("Keyboard column 4 — active low")]
        KeyColumn4 = 1 << 4,

        /// <summary>
        /// Unused — reads as 1.
        /// </summary>
        [Description("Unused (reads 1)")]
        Unused5 = 1 << 5,

        /// <summary>
        /// EAR input from the tape — the bit the ROM samples during LOAD. Without a tape it follows the loudspeaker bit last written.
        /// </summary>
        [Description("EAR-in: tape input level sampled during LOAD; without a tape the EAR / speaker bit last written")]
        EarIn = 1 << 6,

        /// <summary>
        /// Unused — reads as 1.
        /// </summary>
        [Description("Unused (reads 1)")]
        Unused7 = 1 << 7,
    }

    /// <summary>
    /// Bit meanings when port $FE is WRITTEN (border / tape / beeper).
    /// </summary>
    [Flags]
    public enum UlaWriteBits : byte
    {
        /// <summary>
        /// Border colour bit 0.
        /// </summary>
        [Description("Border colour bit 0")]
        Border0 = 1 << 0,

        /// <summary>
        /// Border colour bit 1.
        /// </summary>
        [Description("Border colour bit 1")]
        Border1 = 1 << 1,

        /// <summary>
        /// Border colour bit 2.
        /// </summary>
        [Description("Border colour bit 2")]
        Border2 = 1 << 2,

        /// <summary>
        /// MIC output (tape save) bit.
        /// </summary>
        [Description("MIC — tape output bit")]
        Mic = 1 << 3,

        /// <summary>
        /// EAR / speaker bit — drives the beeper.
        /// </summary>
        [Description("EAR / speaker — drives the 1-bit beeper")]
        Ear = 1 << 4,
    }
}
