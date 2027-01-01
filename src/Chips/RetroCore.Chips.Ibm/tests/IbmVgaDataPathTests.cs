//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Ibm.Video.Vga;
using NUnit.Framework;

namespace RetroCore.Chips.Ibm.Tests
{
    /// <summary>
    /// The path of a byte between the CPU and the four maps of a VGA, checked bit by bit against the
    /// words of the manual: the four write modes with every setting around them, and the two read modes.
    /// </summary>
    /// <remarks>
    /// Document of every test here: IBM, VGA and XGA Technical Reference Manual (May 1992), "Memory
    /// Operations" (figures 2-17 and 2-18, pages 2-39 and 2-40) and the Graphics Controller registers
    /// (pages 2-78 to 2-88); the map mask is the Sequencer's.
    /// </remarks>
    [TestFixture]
    public class IbmVgaDataPathTests
    {
        private const uint SeqIndex = 0x3C4;
        private const uint SeqData = 0x3C5;
        private const uint GfxIndex = 0x3CE;
        private const uint GfxData = 0x3CF;
        private const uint Window = 0xA0000;

        // The cell the latches are loaded from, and the one written.
        private const uint LatchCell = 0x10;
        private const uint TargetCell = 0x20;

        /// <summary>
        /// Builds the chip under test. A fixture for a chip built on the VGA class derives from this one.
        /// </summary>
        /// <returns>
        /// The chip.
        /// </returns>
        protected virtual IbmVgaCard CreateCard() => new IbmVgaCard();

        /// <summary>
        /// Every write mode and logic function, with every rotate count, every Enable Set/Reset value
        /// and every bit mask; set/reset, the CPU's byte, the latches and the old contents are random
        /// with a fixed seed.
        /// </summary>
        /// <param name="mode">
        /// The write mode (figure 2-76).
        /// </param>
        /// <param name="function">
        /// The function select field (figure 2-73).
        /// </param>
        [Test]
        public void A_write_leaves_what_the_manual_says([Values(0, 1, 2, 3)] int mode, [Values(0, 1, 2, 3)] int function)
        {
            IbmVgaCard card = CreatePlanarCard();
            var random = new Random(1000 + mode * 10 + function);
            SetGfx(card, VgaGraphicsRegister.Mode, mode);
            for (int rotate = 0; rotate < 8; rotate++)
            {
                SetGfx(card, VgaGraphicsRegister.DataRotate, (function << 3) | rotate);
                for (int enable = 0; enable < 16; enable++)
                {
                    SetGfx(card, VgaGraphicsRegister.EnableSetReset, enable);
                    for (int bitMask = 0; bitMask < 256; bitMask++)
                    {
                        SetGfx(card, VgaGraphicsRegister.BitMask, bitMask);
                        int setReset = random.Next(16);
                        SetGfx(card, VgaGraphicsRegister.SetReset, setReset);
                        byte value = (byte)random.Next(256);
                        uint latch = NextCell(random);
                        LoadLatches(card, latch);
                        card.WriteByte(Window + TargetCell, value);

                        uint expected = ExpectedWrite(mode, function, rotate, enable, setReset, (byte)bitMask, value, latch);
                        uint actual = ReadCell(card, TargetCell);
                        if (actual != expected)
                        {
                            Assert.That(actual, Is.EqualTo(expected),
                                $"mode {mode} function {function} rotate {rotate} enable {enable:X} set/reset {setReset:X} "
                                + $"bit mask {bitMask:X2} byte {value:X2} latches {latch:X8}");
                        }
                    }
                }
            }
            Assert.Pass("32768 settings");
        }

        /// <summary>
        /// Every byte the CPU can write, in every write mode, with the other settings random.
        /// </summary>
        /// <param name="mode">
        /// The write mode (figure 2-76).
        /// </param>
        [Test]
        public void A_write_of_every_byte_leaves_what_the_manual_says([Values(0, 1, 2, 3)] int mode)
        {
            IbmVgaCard card = CreatePlanarCard();
            var random = new Random(2000 + mode);
            SetGfx(card, VgaGraphicsRegister.Mode, mode);
            for (int round = 0; round < 64; round++)
            {
                int function = random.Next(4);
                int rotate = random.Next(8);
                int enable = random.Next(16);
                int setReset = random.Next(16);
                byte bitMask = (byte)random.Next(256);
                SetGfx(card, VgaGraphicsRegister.DataRotate, (function << 3) | rotate);
                SetGfx(card, VgaGraphicsRegister.EnableSetReset, enable);
                SetGfx(card, VgaGraphicsRegister.SetReset, setReset);
                SetGfx(card, VgaGraphicsRegister.BitMask, bitMask);
                uint latch = NextCell(random);
                LoadLatches(card, latch);
                for (int value = 0; value < 256; value++)
                {
                    card.WriteByte(Window + TargetCell, (byte)value);
                    Assert.That(ReadCell(card, TargetCell),
                        Is.EqualTo(ExpectedWrite(mode, function, rotate, enable, setReset, bitMask, (byte)value, latch)),
                        $"mode {mode} function {function} rotate {rotate} enable {enable:X} set/reset {setReset:X} "
                        + $"bit mask {bitMask:X2} byte {value:X2} latches {latch:X8}");
                }
            }
        }

        /// <summary>
        /// A map whose bit in the Map Mask register is 0 keeps its contents, in every write mode.
        /// </summary>
        /// <param name="mode">
        /// The write mode (figure 2-76).
        /// </param>
        [Test]
        public void A_map_outside_the_map_mask_keeps_its_byte([Values(0, 1, 2, 3)] int mode)
        {
            IbmVgaCard card = CreatePlanarCard();
            var random = new Random(3000 + mode);
            SetGfx(card, VgaGraphicsRegister.Mode, mode);
            SetGfx(card, VgaGraphicsRegister.SetReset, 0x0A);
            for (int mapMask = 0; mapMask < 16; mapMask++)
            {
                uint latch = NextCell(random);
                uint old = NextCell(random);
                byte value = (byte)random.Next(256);
                LoadLatches(card, latch);
                WriteCell(card, TargetCell, old);
                SetSeq(card, VgaSequencerRegister.MapMask, mapMask);
                card.WriteByte(Window + TargetCell, value);

                uint written = ExpectedWrite(mode, 0, 0, 0, 0x0A, 0xFF, value, latch);
                for (int map = 0; map < 4; map++)
                {
                    uint source = (mapMask & (1 << map)) != 0 ? written : old;
                    Assert.That(card.PeekPlaneByte(map, TargetCell), Is.EqualTo((byte)(source >> (map * 8))),
                        $"map mask {mapMask:X}, map {map}");
                }
            }
        }

        /// <summary>
        /// Upper bits of the registers the manual gives as "Set to 0, Undefined on Read" take no part.
        /// </summary>
        [Test]
        public void The_unused_register_bits_take_no_part()
        {
            IbmVgaCard card = CreatePlanarCard();
            SetGfx(card, VgaGraphicsRegister.SetReset, 0xF5);
            SetGfx(card, VgaGraphicsRegister.EnableSetReset, 0xF3);
            SetGfx(card, VgaGraphicsRegister.DataRotate, 0xE0 | (3 << 3) | 5);
            LoadLatches(card, 0x12345678u);
            card.WriteByte(Window + TargetCell, 0x9C);
            Assert.That(ReadCell(card, TargetCell),
                Is.EqualTo(ExpectedWrite(0, 3, 5, 0x3, 0x5, 0xFF, 0x9C, 0x12345678u)));

            WriteCell(card, LatchCell, 0x12345678u);
            SetGfx(card, VgaGraphicsRegister.Mode, 0x08);
            SetGfx(card, VgaGraphicsRegister.ColorCompare, 0xF6);
            SetGfx(card, VgaGraphicsRegister.ColorDontCare, 0xF9);
            Assert.That(card.ReadByte(Window + LatchCell), Is.EqualTo(ExpectedCompare(0x6, 0x9, 0x12345678u)));
        }

        /// <summary>
        /// The colour compare for every Color Compare value with every Color Don't Care value.
        /// </summary>
        [Test]
        public void Read_mode_1_gives_a_1_where_the_compared_maps_equal_the_colour()
        {
            IbmVgaCard card = CreatePlanarCard();
            var random = new Random(4000);
            SetGfx(card, VgaGraphicsRegister.Mode, 0x08);
            for (int colour = 0; colour < 16; colour++)
            {
                SetGfx(card, VgaGraphicsRegister.ColorCompare, colour);
                for (int compared = 0; compared < 16; compared++)
                {
                    SetGfx(card, VgaGraphicsRegister.ColorDontCare, compared);
                    for (int round = 0; round < 32; round++)
                    {
                        uint cell = NextCell(random);
                        WriteCell(card, LatchCell, cell);
                        byte expected = ExpectedCompare(colour, compared, cell);
                        string what = $"colour {colour:X} compared {compared:X} cell {cell:X8}";
                        Assert.That(card.PeekByte(Window + LatchCell), Is.EqualTo(expected), what + " (peek)");
                        Assert.That(card.ReadByte(Window + LatchCell), Is.EqualTo(expected), what);
                    }
                }
            }
        }

        /// <summary>
        /// Read mode 0 gives the byte of the map in the Read Map Select register.
        /// </summary>
        [Test]
        public void Read_mode_0_gives_the_byte_of_the_selected_map()
        {
            IbmVgaCard card = CreatePlanarCard();
            var random = new Random(5000);
            SetGfx(card, VgaGraphicsRegister.ColorCompare, 0x0F);
            SetGfx(card, VgaGraphicsRegister.ColorDontCare, 0x0F);
            for (int map = 0; map < 4; map++)
            {
                SetGfx(card, VgaGraphicsRegister.ReadMapSelect, map);
                for (int round = 0; round < 64; round++)
                {
                    uint cell = NextCell(random);
                    WriteCell(card, LatchCell, cell);
                    Assert.That(card.ReadByte(Window + LatchCell), Is.EqualTo((byte)(cell >> (map * 8))), $"map {map} cell {cell:X8}");
                }
            }
        }

        // ── The manual's words, one bit at a time ────────────────────────────────────

        // What a write leaves in the four maps when all of them are enabled.
        private static uint ExpectedWrite(int mode, int function, int rotate, int enable, int setReset, byte bitMask, byte value, uint latch)
        {
            uint result = 0;
            for (int map = 0; map < 4; map++)
            {
                for (int bit = 0; bit < 8; bit++)
                {
                    if (ExpectedBit(mode, function, rotate, enable, setReset, bitMask, value, latch, map, bit))
                    {
                        result |= 1u << (map * 8 + bit);
                    }
                }
            }
            return result;
        }

        private static bool ExpectedBit(int mode, int function, int rotate, int enable, int setReset, byte bitMask, byte value,
            uint latch, int map, int bit)
        {
            bool latched = (latch & (1u << (map * 8 + bit))) != 0;
            if (mode == 1)
            {
                // "Each memory map is written with the contents of the system latches."
                return latched;
            }

            // "the number of positions the system data is rotated to the right": bit b comes from bit b + count.
            bool rotated = (value & (1 << ((bit + rotate) % 8))) != 0;
            bool setResetBit = (setReset & (1 << map)) != 0;
            bool mayChange = (bitMask & (1 << bit)) != 0;
            bool data;
            if (mode == 0)
            {
                // "the system data rotated by the count in the Data Rotate register. If the set/reset
                // function is enabled for a specific map, that map receives the 8-bit value contained in
                // the Set/Reset register."
                data = (enable & (1 << map)) != 0 ? setResetBit : rotated;
            }
            else if (mode == 2)
            {
                // "Memory map n (0 through 3) is filled with 8 bits of the value of data bit n."
                data = (value & (1 << map)) != 0;
            }
            else
            {
                // "Each memory map is written with the 8-bit value contained in the Set/Reset register for
                // that map (the Enable Set/Reset register has no effect). Rotated system data is ANDed with
                // the Bit Mask register to form an 8-bit value that performs the same function as the Bit
                // Mask register in write modes 0 and 2."
                data = setResetBit;
                mayChange = mayChange && rotated;
            }

            // "The logic operation specified by the function select bits is performed on system data for
            // modes 0, 2, and 3." 00 unmodified, 01 AND, 10 OR, 11 XOR with the latched data.
            if (function == 1)
            {
                data = data && latched;
            }
            else if (function == 2)
            {
                data = data || latched;
            }
            else if (function == 3)
            {
                data = data != latched;
            }

            // "When a bit is set to 0, the bit position in the map is masked to prevent change": the
            // latch's bit is written there.
            return mayChange ? data : latched;
        }

        // "a 1 is returned in each position where the bits of all four maps equal their respective color
        // compare values"; a map don't care field of 1: "the bits in that map are compared".
        private static byte ExpectedCompare(int colour, int compared, uint cell)
        {
            int result = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                bool equal = true;
                for (int map = 0; map < 4; map++)
                {
                    if ((compared & (1 << map)) == 0)
                    {
                        continue;
                    }
                    bool dot = (cell & (1u << (map * 8 + bit))) != 0;
                    if (dot != ((colour & (1 << map)) != 0))
                    {
                        equal = false;
                    }
                }
                if (equal)
                {
                    result |= 1 << bit;
                }
            }
            return (byte)result;
        }

        // ── Helpers ──────────────────────────────────────────────────────────────────

        // Graphics mode, window at A0000, one address one cell in all four maps, nothing in the way.
        private IbmVgaCard CreatePlanarCard()
        {
            IbmVgaCard card = CreateCard();
            SetSeq(card, VgaSequencerRegister.MemoryMode, (int)(VgaSequencerMemoryModeBits.ExtendedMemory | VgaSequencerMemoryModeBits.OddEvenDisable));
            SetSeq(card, VgaSequencerRegister.MapMask, 0x0F);
            SetGfx(card, VgaGraphicsRegister.Miscellaneous, 0x05);
            SetGfx(card, VgaGraphicsRegister.Mode, 0x00);
            SetGfx(card, VgaGraphicsRegister.BitMask, 0xFF);
            return card;
        }

        private static uint NextCell(Random random) => (uint)random.NextInt64(0x1_0000_0000L);

        private static void LoadLatches(IbmVgaCard card, uint cell)
        {
            WriteCell(card, LatchCell, cell);
            card.ReadByte(Window + LatchCell);
        }

        private static void WriteCell(IbmVgaCard card, uint offset, uint cell)
        {
            for (int map = 0; map < 4; map++)
            {
                card.WritePlaneByte(map, offset, (byte)(cell >> (map * 8)));
            }
        }

        private static uint ReadCell(IbmVgaCard card, uint offset)
        {
            uint cell = 0;
            for (int map = 0; map < 4; map++)
            {
                cell |= (uint)card.PeekPlaneByte(map, offset) << (map * 8);
            }
            return cell;
        }

        private static void SetSeq(IbmVgaCard card, VgaSequencerRegister register, int value)
        {
            card.WritePort(SeqIndex, (byte)register);
            card.WritePort(SeqData, (byte)value);
        }

        private static void SetGfx(IbmVgaCard card, VgaGraphicsRegister register, int value)
        {
            card.WritePort(GfxIndex, (byte)register);
            card.WritePort(GfxData, (byte)value);
        }
    }
}
