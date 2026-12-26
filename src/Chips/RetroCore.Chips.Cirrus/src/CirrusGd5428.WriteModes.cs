//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Source: Cirrus Logic, CL-GD542X Technical Reference Manual, January 1994: GRB (9-32, 9-33),
// SR2 (5-7), GR0/GR1 (7-4, 7-5), GR5 (7-10, 7-11), GR10/GR11 (9-37, 9-38) and appendix D6
// (colour expansion and the extended write modes).
//

namespace RetroCore.Chips.Cirrus
{
    /// <summary>
    /// The CL-GD5428's extended CPU write path: BY8 and BY16 addressing, extended write modes 4
    /// and 5 (colour expansion from the CPU), and write mode 1 through the eight-byte latches.
    /// </summary>
    /// <remarks>
    /// <para><b>Addressing.</b> BY8 (GRB bit 1) shifts the CPU address left three bits between
    /// the host and display memory, so each CPU byte address is an eight-pixel, eight-byte block
    /// in a 256-colour mode; BY16 (GRB bit 4, which needs GRB bit 2) shifts it four bits, a
    /// block of eight 16-bit pixels (TRM 9-32, 9-33). The shift is applied to the display
    /// memory address after the bank offset is added: the TRM gives XMA as the sum of the CPU
    /// address and the offset register (9-29), and puts the shift "between the host and display
    /// memory" (D6-3); the order is an inference (Nuget/BUGS.md row).</para>
    /// <para><b>Write modes 4 and 5</b> (GR5 bits 2:0 = 100 and 101, reachable only with GRB
    /// bit 2 set). Each of the eight CPU data bits stands for one pixel of the block, the most
    /// significant bit for the first (lowest-addressed) pixel, as the TRM gives for colour
    /// expansion (D8-7, GR30 bit 7). A 1 writes the foreground colour, GR1 (and GR11 as the high
    /// byte of a 16-bit pixel). A 0 writes the background colour GR0 (GR10) in mode 5 and leaves
    /// the pixel alone in mode 4 (7-11, D6-3, D6-4). SR2 is eight bits wide here and enables
    /// each pixel (5-7); with BY16 each SR2 bit covers the two bytes of one pixel (9-32).</para>
    /// <para>Which SR2 bit is which pixel the TRM does not draw ("Enable Writing Pixel [7:0]",
    /// 5-7). SR2 is taken in the order of the data bits: bit 7 enables the first
    /// (lowest-addressed) pixel of the block, bit 0 the last, as the data's bit 7 is the first
    /// pixel. Measured 2026-11-19 on Windows 95's Cirrus driver drawing icon labels at 800 x 600
    /// with write mode 4: of its 260 writes with a partial mask, 204 have every set data bit
    /// inside the mask read this way and 153 read the other way, and with the other order (bit n
    /// = pixel n, used until then) the right-hand columns of letters that start a block were
    /// lost ("Recycle Bin" drawn as "Fecycle Bir"). Still an inference from a driver, not a
    /// statement of the TRM (Nuget/BUGS.md row).</para>
    /// <para><b>Write mode 1 with the eight-byte latches</b> (GRB bit 3) and BY8: a CPU read
    /// loads the eight bytes of the block into the latches, and a CPU write puts them back at
    /// the block it addresses, pixel by pixel under SR2 (5-7). What byte the read itself returns
    /// in BY8/BY16 the TRM does not say; it is taken as the first byte of the block.</para>
    /// <para>Every combination the TRM does not describe stops with a
    /// <see cref="CirrusNotModeledException"/>: these write paths in a planar (not packed)
    /// mode, write modes 0, 2 and 3 with BY8/BY16, write mode 1 with BY16 or with the four-byte
    /// latches under BY8, modes 4 and 5 without BY8/BY16, and the eight-byte latches without
    /// BY8/BY16.</para>
    /// </remarks>
    public partial class CirrusGd5428
    {
        // ── Constants ──

        // GRB bits that change the CPU path.
        private const byte CpuPathBits = (byte)(CirrusModeExtensionBits.By8Addressing | CirrusModeExtensionBits.ExtendedWriteModes
            | CirrusModeExtensionBits.EightByteLatches | CirrusModeExtensionBits.EnhancedWrites16);

        // GR0, GR1 and GR5 of the VGA's graphics controller; SR2.
        private const int SetResetIndex = 0x00;
        private const int EnableSetResetIndex = 0x01;
        private const int GraphicsModeIndex = 0x05;
        private const int MapMaskIndex = 0x02;

        // ── Fields ──

        // The eight-byte data latches (GRB bit 3).
        private readonly byte[] _latches8 = new byte[8];

        // ── Protected methods ──

        /// <inheritdoc/>
        protected override bool TryExtendedWrite(uint windowOffset, byte value)
        {
            if (FeedBlt(value))
            {
                // A BitBLT takes its source from the CPU (CirrusGd5428.Blt.cs).
                return true;
            }
            byte grb = _gfxExt[(int)CirrusGraphicsRegister.ModeExtensions];
            if ((grb & CpuPathBits) == 0)
            {
                return false;
            }
            bool extendedModes = (grb & (byte)CirrusModeExtensionBits.ExtendedWriteModes) != 0;
            bool by16 = extendedModes && (grb & (byte)CirrusModeExtensionBits.EnhancedWrites16) != 0;
            bool by8 = !by16 && (grb & (byte)CirrusModeExtensionBits.By8Addressing) != 0;
            bool latches8 = (grb & (byte)CirrusModeExtensionBits.EightByteLatches) != 0;
            // GR5 bit 2 counts only with GRB bit 2 set (7-10).
            int mode = GetGraphicsRegister(GraphicsModeIndex) & (extendedModes ? 0x07 : 0x03);

            if (!by8 && !by16)
            {
                if (mode <= 3 && !latches8)
                {
                    // GRB bit 2 alone: the VGA write modes, GR0/GR1/SR2 widened but unused.
                    return false;
                }
                throw new CirrusNotModeledException("write mode " + mode + " with GRB = " + grb.ToString("X2")
                    + "h and neither BY8 nor BY16 addressing: the TRM does not describe it.");
            }
            if (!IsChain4)
            {
                throw new CirrusNotModeledException("BY8/BY16 addressing (GRB = " + grb.ToString("X2")
                    + "h) in a planar mode: the TRM describes it for packed-pixel modes only (D6-2).");
            }

            uint block = ToDisplayAddress(windowOffset) << (by16 ? 4 : 3);
            byte pixelEnable = GetSequencerRegister(MapMaskIndex);
            switch (mode)
            {
                case 4:
                case 5:
                    ExpandCpuByte(block, value, mode == 5, by16, pixelEnable);
                    return true;
                case 1:
                    if (by8 && latches8)
                    {
                        for (int i = 0; i < 8; i++)
                        {
                            if ((pixelEnable & (0x80 >> i)) != 0)
                            {
                                WriteDisplayMemory(block + (uint)i, _latches8[i]);
                            }
                        }
                        return true;
                    }
                    throw new CirrusNotModeledException("write mode 1 with GRB = " + grb.ToString("X2")
                        + "h: the TRM describes it with BY8 and the eight-byte latches only.");
                default:
                    throw new CirrusNotModeledException("write mode " + mode + " with BY8/BY16 addressing (GRB = "
                        + grb.ToString("X2") + "h): the TRM does not describe it.");
            }
        }

        /// <inheritdoc/>
        protected override bool TryExtendedRead(uint windowOffset, bool peek, out byte value)
        {
            if (DrainBlt(peek, out value))
            {
                // A BitBLT puts its results out to the CPU (CirrusGd5428.Blt.cs).
                return true;
            }
            byte grb = _gfxExt[(int)CirrusGraphicsRegister.ModeExtensions];
            if ((grb & CpuPathBits) == 0)
            {
                return false;
            }
            bool extendedModes = (grb & (byte)CirrusModeExtensionBits.ExtendedWriteModes) != 0;
            bool by16 = extendedModes && (grb & (byte)CirrusModeExtensionBits.EnhancedWrites16) != 0;
            bool by8 = !by16 && (grb & (byte)CirrusModeExtensionBits.By8Addressing) != 0;
            bool latches8 = (grb & (byte)CirrusModeExtensionBits.EightByteLatches) != 0;
            if (!by8 && !by16)
            {
                if (!latches8)
                {
                    return false;
                }
                if (peek)
                {
                    return false;
                }
                throw new CirrusNotModeledException("a read with the eight-byte latches (GRB = " + grb.ToString("X2")
                    + "h) and neither BY8 nor BY16 addressing: the TRM does not describe it.");
            }
            if (!IsChain4)
            {
                if (peek)
                {
                    return false;
                }
                throw new CirrusNotModeledException("BY8/BY16 addressing (GRB = " + grb.ToString("X2")
                    + "h) in a planar mode: the TRM describes it for packed-pixel modes only (D6-2).");
            }

            uint block = ToDisplayAddress(windowOffset) << (by16 ? 4 : 3);
            if (!peek)
            {
                for (int i = 0; i < 8; i++)
                {
                    _latches8[i] = ReadDisplayMemory(block + (uint)i);
                }
            }
            value = ReadDisplayMemory(block);
            return true;
        }

        // ── Private methods ──

        // Write modes 4 and 5: one CPU byte, eight pixels of one or two bytes each.
        private void ExpandCpuByte(uint block, byte data, bool writeBackground, bool sixteenBit, byte pixelEnable)
        {
            byte foregroundLow = GetGraphicsRegister(EnableSetResetIndex);
            byte backgroundLow = GetGraphicsRegister(SetResetIndex);
            byte foregroundHigh = _gfxExt[(int)CirrusGraphicsRegister.ForegroundHigh];
            byte backgroundHigh = _gfxExt[(int)CirrusGraphicsRegister.BackgroundHigh];
            for (int pixel = 0; pixel < 8; pixel++)
            {
                if ((pixelEnable & (0x80 >> pixel)) == 0)
                {
                    continue;
                }
                bool set = (data & (0x80 >> pixel)) != 0;
                if (!set && !writeBackground)
                {
                    continue;
                }
                if (sixteenBit)
                {
                    uint a = block + (uint)(pixel * 2);
                    WriteDisplayMemory(a, set ? foregroundLow : backgroundLow);
                    WriteDisplayMemory(a + 1, set ? foregroundHigh : backgroundHigh);
                }
                else
                {
                    WriteDisplayMemory(block + (uint)pixel, set ? foregroundLow : backgroundLow);
                }
            }
        }
    }
}
