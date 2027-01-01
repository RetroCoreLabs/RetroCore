//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The CG8, Sun's 24-bit colour card for the P4 connector: 16.7 million colours, with a black and white
    /// overlay, 1152x900.
    /// </summary>
    /// <remarks>
    /// Sources: SunOS 4.1.4 sundev/cg8reg.h (the P4 half, "Ibis"), sundev/p4reg.h, sundev/ramdac.h and
    /// pixrect/pixrect.h. The card is laid out as a CG4, but a pixel is a 32-bit word of an unused byte,
    /// blue, green and red (union fbunit), and there are three RAMDACs, whose registers share each word in
    /// the same way.
    ///
    /// The overlay inputs of the RAMDACs are wired as on the CG4 (assumption: the headers do not say). The
    /// card has a PROM at 0x8000 from its P4 register (cg8reg.h, PROMBASE); no copy of it was found, so those
    /// addresses read 0.
    /// </remarks>
    [Chip(66,
        Name = "CGEIGHT",
        Manufacturer = "Sun Microsystems",
        Description = "Color Frame Buffer, 24-bit, 1152x900, three Bt457 RAMDACs, P4 bus",
        PartNumber = "CG8",
        Year = 1989)]
    [ChipRegisterMap(typeof(SunCgEightDacPort), RegionName = "Colour chips", RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(SunP4Register), BaseOffset = 0x10_0000, RegionName = "P4", RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(SunRamdacRegister), RegionName = "Colour chip registers", ChannelCount = 3)]
    public sealed class SunCgEight : SunP4ColourCard, IIndirectRegisterFile
    {
        private readonly SunBt457 _red = new SunBt457();
        private readonly SunBt457 _green = new SunBt457();
        private readonly SunBt457 _blue = new SunBt457();

        /// <summary>
        /// The card's type in the P4 register, with its size (p4reg.h, P4_ID_COLOR24).
        /// </summary>
        public const byte P4_ID_COLOR24 = 0x45;

        private const int BytesPerPixel = 4;

        /// <summary>
        /// Builds the card. The machine sets the addresses of its four parts.
        /// </summary>
        /// <param name="name">
        /// The chip's name.
        /// </param>
        public SunCgEight(string name = "CGEIGHT")
            : base(name, "CGEIGHT", P4_ID_COLOR24, Width * Height * BytesPerPixel, 24, "Sun CG8 24-bit Color (P4 Bus)",
                "Color 1152x900 @ 66 Hz 24-bit (CG8)")
        {
        }

        /// <summary>
        /// Reads a register inside the colour chip, without going through its address port.
        /// </summary>
        /// <param name="channel">
        /// 0 for the red chip, 1 for the green one, 2 for the blue one.
        /// </param>
        /// <param name="registerIndex">
        /// The register number, a <see cref="SunRamdacRegister"/>.
        /// </param>
        /// <returns>
        /// The byte the register holds.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex) => channel switch
        {
            0 => _red.PeekControl(registerIndex),
            1 => _green.PeekControl(registerIndex),
            2 => _blue.PeekControl(registerIndex),
            _ => 0,
        };

        /// <inheritdoc/>
        private protected override byte ReadDac(uint port, bool sideEffects)
        {
            SunBt457? dac = DacOf(port);
            return dac == null ? (byte)0 : dac.Read((int)(port >> 2), sideEffects);
        }

        /// <inheritdoc/>
        private protected override void WriteDac(uint port, byte value) => DacOf(port)?.Write((int)(port >> 2), value);

        /// <inheritdoc/>
        private protected override void ResetDac()
        {
            _red.ResetAddress();
            _green.ResetAddress();
            _blue.ResetAddress();
        }

        /// <inheritdoc/>
        private protected override void Draw(uint[] picture)
        {
            for (int i = 0; i < picture.Length; i++)
            {
                int overlay = OverlaySelect(i);
                uint at = (uint)i * BytesPerPixel;
                picture[i] = 0xFF00_0000u
                    | (uint)Channel(_red, overlay, at + 3) << 16
                    | (uint)Channel(_green, overlay, at + 2) << 8
                    | Channel(_blue, overlay, at + 1);
            }
        }

        // Bt457/458 data sheet, "Palette and Overlay Select Truth Table".
        private byte Channel(SunBt457 dac, int overlay, uint at)
        {
            overlay &= dac.OverlayMask;
            if (overlay != 0 || !dac.IsPaletteOn) return dac.Overlay[overlay];
            return dac.Palette[ColourMemory.ReadDirect(at) & dac.ReadMask];
        }

        private SunBt457? DacOf(uint port) => (port & 3) switch
        {
            1 => _blue,
            2 => _green,
            3 => _red,
            _ => null,
        };
    }
}
