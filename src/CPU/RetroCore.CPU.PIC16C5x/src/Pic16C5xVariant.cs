//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/cpu/pic16c5x/pic16c5x.cpp
//   license:BSD-3-Clause, copyright-holders:Tony La Porta
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// Silicon variant of the PIC16C5x family. One core emulates them all; they
    /// differ only in program-ROM width, data-RAM width, port count, the I/O model
    /// (GI wired-AND vs CMOS tri-state), the system-instruction decode path, and the
    /// clock divider.
    /// </summary>
    /// <remarks>
    /// Mirrors the PIC16C5x device-type table.
    /// The <see cref="Pic1654S"/> is the primary variant for RetroCore: it is the GI
    /// part inside the Apple 342S0440-B ADB transceiver.
    /// </remarks>
    public enum Pic16C5xVariant
    {
        /// <summary>
        /// Microchip PIC16C54 — CMOS, 512×12 ROM, 25 B RAM, ports A+B.
        /// </summary>
        Pic16C54,

        /// <summary>
        /// Microchip PIC16C55 — CMOS, 512×12 ROM, 24 B RAM, ports A+B+C.
        /// </summary>
        Pic16C55,

        /// <summary>
        /// Microchip PIC16C56 — CMOS, 1024×12 ROM, 25 B RAM, ports A+B.
        /// </summary>
        Pic16C56,

        /// <summary>
        /// Microchip PIC16C57 — CMOS, 2048×12 ROM, 72 B RAM (banked), ports A+B+C.
        /// </summary>
        Pic16C57,

        /// <summary>
        /// Microchip PIC16C58 — CMOS, 2048×12 ROM, 73 B RAM (banked), ports A+B.
        /// </summary>
        Pic16C58,

        /// <summary>
        /// General Instrument PIC1650 — NMOS, 512×12 ROM, 23 B RAM, ports A+B+C+D.
        /// </summary>
        Pic1650,

        /// <summary>
        /// General Instrument PIC1654S — NMOS, 512×12 ROM, 25 B RAM, ports A+B, ÷8 clock.
        /// The Apple 342S0440-B ADB transceiver. This is the primary RetroCore variant.
        /// </summary>
        Pic1654S,

        /// <summary>
        /// General Instrument PIC1655 — NMOS, 512×12 ROM, 24 B RAM, ports A(in)+B(out)+C.
        /// </summary>
        Pic1655
    }

    /// <summary>
    /// Immutable per-variant configuration resolved once at construction. Holds the
    /// derived masks and behavioural switches the core branches on, so the hot path
    /// never re-derives them.
    /// </summary>
    /// <remarks>
    /// All numbers come from the PIC16C5x device parameters:
    /// the device table supplies <c>program_width</c>, <c>data_width</c> and
    /// the <c>picmodel</c> id; device-start derives the program/data/
    /// status masks; the GI vs CMOS split is the NMOS-part test. The ÷8
    /// clock divider for the PIC1654S is a part-specific override.
    /// </remarks>
    public readonly struct Pic16C5xVariantProfile
    {
        /// <summary>
        /// The variant this profile describes.
        /// </summary>
        public readonly Pic16C5xVariant Variant;

        /// <summary>
        /// <c>picmodel</c> id (e.g. 0x1654 for the PIC1654S, 0x16C54 for the PIC16C54). Used for the model-specific port and STATUS branches.
        /// </summary>
        public readonly int PicModel;

        /// <summary>
        /// Program-counter width in bits (9, 10, or 11). 1&lt;&lt;width words of 12-bit ROM.
        /// </summary>
        public readonly int ProgramWidth;

        /// <summary>
        /// Data-RAM address width in bits (5 or 7). Drives the file-register mask and whether direct addressing is banked.
        /// </summary>
        public readonly int DataWidth;

        /// <summary>
        /// Number of bidirectional I/O ports (2 = A+B, 3 = A+B+C, 4 = A+B+C+D).
        /// </summary>
        public readonly int PortCount;

        /// <summary>
        /// True for the GI NMOS parts (PIC1650/1654S/1655): wired-AND ports, no real TRIS, STATUS high bits read as 1, and OPTION/SLEEP/CLRWDT/TRIS decode as NOP.
        /// </summary>
        public readonly bool IsGI;

        /// <summary>
        /// Oscillator-to-instruction-cycle divider. 8 for the PIC1654S, 4 for every other variant.
        /// </summary>
        public readonly int ClockDivider;

        /// <summary>
        /// Program address mask, <c>(1&lt;&lt;ProgramWidth)-1</c>. Also the reset vector (PIC resets to the TOP of ROM).
        /// </summary>
        public readonly ushort ProgramMask;

        /// <summary>
        /// Data address mask, <c>(1&lt;&lt;DataWidth)-1</c>. FSR reads OR the unused high bits to 1.
        /// </summary>
        public readonly byte DataMask;

        /// <summary>
        /// STATUS writable mask: 0x07 on GI parts (only C/DC/Z are real bits; high bits forced to 1), 0xFF on CMOS.
        /// </summary>
        public readonly byte StatusMask;

        /// <summary>
        /// First file-register address that is general-purpose RAM: 5 + <see cref="PortCount"/> (PORTA is always at 5). Addresses 0..RamStart-1 are special-function registers.
        /// </summary>
        public readonly int RamStart;

        /// <summary>
        /// Construct a fully-derived profile from the raw device parameters.
        /// </summary>
        /// <param name="variant">
        /// The enum value this profile describes.
        /// </param>
        /// <param name="picModel">
        /// picmodel id.
        /// </param>
        /// <param name="programWidth">
        /// Program-counter width in bits.
        /// </param>
        /// <param name="dataWidth">
        /// Data-RAM address width in bits.
        /// </param>
        /// <param name="portCount">
        /// Number of I/O ports.
        /// </param>
        /// <param name="isGI">
        /// True for the GI NMOS parts.
        /// </param>
        /// <param name="clockDivider">
        /// Oscillator-to-instruction-cycle divider.
        /// </param>
        public Pic16C5xVariantProfile(Pic16C5xVariant variant, int picModel, int programWidth, int dataWidth, int portCount, bool isGI, int clockDivider)
        {
            Variant = variant;
            PicModel = picModel;
            ProgramWidth = programWidth;
            DataWidth = dataWidth;
            PortCount = portCount;
            IsGI = isGI;
            ClockDivider = clockDivider;
            ProgramMask = (ushort)((1 << programWidth) - 1);
            DataMask = (byte)((1 << dataWidth) - 1);
            StatusMask = isGI ? (byte)0x07 : (byte)0xFF; // device-start: NMOS part ? 0x07 : 0xff
            RamStart = 5 + portCount;                    // PORTA@5, PORTB@6, PORTC@7 ..., then RAM
        }

        /// <summary>
        /// Resolve the fully-derived profile for <paramref name="variant"/>. The
        /// tuple is (picmodel, program_width, data_width, port_count, isGI, clockDiv).
        /// </summary>
        /// <param name="variant">
        /// The variant to resolve.
        /// </param>
        /// <returns>
        /// The immutable profile for that variant.
        /// </returns>
        public static Pic16C5xVariantProfile Resolve(Pic16C5xVariant variant)
        {
            switch (variant)
            {
                // CMOS parts — ÷4 clock, real TRIS, full STATUS, 0x00x system-opcode table.
                case Pic16C5xVariant.Pic16C54: return new Pic16C5xVariantProfile(variant, 0x16C54, 9, 5, 2, false, 4);
                case Pic16C5xVariant.Pic16C55: return new Pic16C5xVariantProfile(variant, 0x16C55, 9, 5, 3, false, 4);
                case Pic16C5xVariant.Pic16C56: return new Pic16C5xVariantProfile(variant, 0x16C56, 10, 5, 2, false, 4);
                case Pic16C5xVariant.Pic16C57: return new Pic16C5xVariantProfile(variant, 0x16C57, 11, 7, 3, false, 4);
                case Pic16C5xVariant.Pic16C58: return new Pic16C5xVariantProfile(variant, 0x16C58, 11, 7, 2, false, 4);

                // GI NMOS parts — wired-AND ports, STATUS high bits = 1, OPTION/SLEEP/CLRWDT/TRIS = NOP.
                case Pic16C5xVariant.Pic1650: return new Pic16C5xVariantProfile(variant, 0x1650, 9, 5, 4, true, 4);
                case Pic16C5xVariant.Pic1654S: return new Pic16C5xVariantProfile(variant, 0x1654, 9, 5, 2, true, 8); // ÷8 override
                case Pic16C5xVariant.Pic1655: return new Pic16C5xVariantProfile(variant, 0x1655, 9, 5, 3, true, 4);

                default: return new Pic16C5xVariantProfile(Pic16C5xVariant.Pic1654S, 0x1654, 9, 5, 2, true, 8);
            }
        }
    }
}
