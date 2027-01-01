//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The black and white screen as Sun's papers tell it: the Sun-2/120 Video Board Engineering Manual
    /// (800-1187-01, September 1984) and the P4 Bus Specification 1.0, appendix B (July 1987).
    /// </summary>
    [TestFixture]
    public class SunBwTwoBoardManualTests
    {
        private const uint Register = 0x78_1800;
        private const ushort VideoOn = 0x8000;
        private const ushort CopyOn = 0x4000;
        private const ushort InterruptOn = 0x2000;
        private const ushort InterruptWaits = 0x1000;
        private const uint White = 0xFFFF_FFFF;
        private const uint Black = 0xFF00_0000;

        /// <summary>
        /// Table 2-1: bits 15 to 13 and 6 to 1 keep what is written; bit 12 and the jumpers in bits 11 to
        /// 8 cannot be written, bits 7 and 0 read 0.
        /// </summary>
        [Test]
        public void Sun2Register_KeepsItsWritableBits()
        {
            SunBwTwo screen = Sun2Board();
            screen.WriteByte(Register, 0xFF);
            screen.WriteByte(Register + 1, 0xFF);
            Assert.That(ReadWord(screen), Is.EqualTo(0xE07E));
            screen.WriteByte(Register, 0x00);
            Assert.That(ReadWord(screen), Is.EqualTo(0x007E), "the high byte alone");
            screen.Reset();
            Assert.That(ReadWord(screen), Is.Zero);
        }

        /// <summary>
        /// Figure 2-1: the register answers from 781800 to 781FFF.
        /// </summary>
        [Test]
        public void Sun2Register_FillsItsPartOfTheMap()
        {
            SunBwTwo screen = Sun2Board();
            screen.WriteByte(Register + 0x7FE, 0x80);
            Assert.That(screen.VideoEnabled, Is.True);
            Assert.That(screen.ReadByte(Register + 0x400), Is.EqualTo((byte)0x80));
            Assert.That(screen.IsMappedAddress(Register + 0x7FF), Is.True);
            Assert.That(screen.IsMappedAddress(Register + 0x800), Is.False);
            Assert.That(screen.IsMappedAddress(Register - 1), Is.False);
        }

        /// <summary>
        /// Section 4.3: the flip-flop is set at the start of the retrace while bit 13 is 1, and only bit
        /// 13 turned off clears it. Reads change nothing.
        /// </summary>
        [Test]
        public void Sun2Interrupt_StaysUntilItsEnableIsTurnedOff()
        {
            SunBwTwo screen = Sun2Board();
            int raised = 0;
            bool line = false;
            screen.OnIRQ += state =>
            {
                line = state;
                if (state) raised++;
            };
            screen.Tick();
            Assert.That(ReadWord(screen), Is.Zero, "not enabled, so not stored");
            WriteWord(screen, VideoOn | InterruptOn);
            Assert.That(line, Is.False, "the retrace before does not count");
            for (int i = 0; i < 100; i++) ReadWord(screen);
            Assert.That(ReadWord(screen), Is.EqualTo(VideoOn | InterruptOn), "reads are no retrace");

            screen.Tick();
            Assert.That(line, Is.True);
            Assert.That(ReadWord(screen), Is.EqualTo(VideoOn | InterruptOn | InterruptWaits));
            screen.Tick();
            WriteWord(screen, VideoOn | InterruptOn);
            Assert.That(screen.InterruptAck(), Is.True);
            Assert.That(line, Is.True);
            Assert.That(raised, Is.EqualTo(1));

            WriteWord(screen, VideoOn);
            Assert.That(line, Is.False);
            WriteWord(screen, VideoOn | InterruptOn);
            Assert.That(line, Is.False, "cleared, not hidden");
            Assert.That(ReadWord(screen), Is.EqualTo(VideoOn | InterruptOn));
        }

        /// <summary>
        /// Table 2-1: bits 6 to 1 are address bits 22 to 17 of the copied block. The machine hears of it
        /// only when something changed.
        /// </summary>
        [Test]
        public void CopyMode_TellsItsBlock()
        {
            SunBwTwo screen = Sun2Board();
            List<(bool On, uint Base)> heard = new List<(bool On, uint Base)>();
            screen.CopyModeChanged += (enabled, copyBase) => heard.Add((enabled, copyBase));
            WriteWord(screen, VideoOn | 0x7E);
            Assert.That(heard, Is.Empty, "the address alone");
            Assert.That(screen.CopyBase, Is.EqualTo(0x7E_0000u));
            WriteWord(screen, VideoOn | CopyOn | 0x38);
            WriteWord(screen, CopyOn | 0x38);
            WriteWord(screen, CopyOn | 0x02);
            WriteWord(screen, 0);
            Assert.That(heard, Is.EqualTo(new[] { (true, 0x38_0000u), (true, 0x02_0000u), (false, 0u) }));
        }

        /// <summary>
        /// A write to the block reaches the video memory while copy mode is on, and not otherwise.
        /// </summary>
        [Test]
        public void CopyMode_CopiesOnlyWhileItIsOn()
        {
            SunBwTwo screen = Sun2Board();
            screen.CopyWrite(5, 0x11);
            Assert.That(screen.ReadVramDirect(5), Is.Zero);
            WriteWord(screen, CopyOn);
            screen.CopyWrite(5, 0x22);
            screen.CopyWrite(0x1_FFFF, 0x33);
            screen.CopyWrite(0x2_0000, 0x44);
            Assert.That(screen.ReadVramDirect(5), Is.EqualTo((byte)0x22));
            Assert.That(screen.ReadVramDirect(0x1_FFFF), Is.EqualTo((byte)0x33));
            Assert.That(screen.CountNonZeroVramBytes(), Is.EqualTo(2));
        }

        /// <summary>
        /// Figure 2-4: every bit of the 129600 shown bytes is one pixel, the high bit to the left and 1
        /// black; the 1472 bytes after them are not shown.
        /// </summary>
        [Test]
        public void Picture_ShowsEveryBitInItsPlace()
        {
            SunBwTwo screen = Sun2Board();
            WriteWord(screen, VideoOn);
            uint seed = 12345;
            for (uint i = 0; i < 0x2_0000; i++)
            {
                seed = seed * 1103515245 + 12345;
                screen.Vram.WriteByte(i, (byte)(seed >> 16));
            }

            uint[] picture = screen.GetDisplayBuffer();
            Assert.That(picture, Has.Length.EqualTo(1152 * 900));
            int wrong = 0;
            for (int i = 0; i < picture.Length; i++)
            {
                bool bit = (screen.Vram.ReadByte((uint)i >> 3) >> (7 - (i & 7)) & 1) != 0;
                if (picture[i] != (bit ? Black : White)) wrong++;
            }

            Assert.That(wrong, Is.Zero);
            Assert.That(screen.FbWriteCount, Is.EqualTo(0x2_0000));
        }

        /// <summary>
        /// Table 2-1, bit 15: with the video off the screen is completely black, and the memory stays.
        /// </summary>
        [Test]
        public void VideoOff_IsBlack_AndKeepsTheMemory()
        {
            SunBwTwo screen = Sun2Board();
            WriteWord(screen, VideoOn);
            Assert.That(screen.GetDisplayBuffer()[77], Is.EqualTo(White));
            screen.Vram.WriteByte(0, 0x5A);
            WriteWord(screen, 0);
            Assert.That(screen.GetDisplayBuffer().AsSpan().IndexOfAnyExcept(Black), Is.EqualTo(-1));
            Assert.That(screen.Vram.ReadByte(0), Is.EqualTo((byte)0x5A));
        }

        /// <summary>
        /// P4 specification, appendix B: byte 0 is the type and the size, bytes 1 and 2 read FF, and a
        /// write reaches the last byte only.
        /// </summary>
        [Test]
        public void P4Register_HasTheBytesOfTheSpecification()
        {
            SunBwTwo screen = new SunBwTwo(SunBwTwo.BwTwoType.P4);
            for (uint i = 0; i < 4; i++) screen.WriteByte(i, 0x20);
            byte[] bytes = { screen.ReadByte(0), screen.ReadByte(1), screen.ReadByte(2), screen.ReadByte(3) };
            Assert.That(bytes, Is.EqualTo(new byte[] { 0x01, 0xFF, 0xFF, 0x20 }));
        }

        /// <summary>
        /// P4 specification, appendix B: bit 2 says that a retrace came, also when bit 1 does not let it
        /// interrupt, and a 1 written to it clears it.
        /// </summary>
        [Test]
        public void P4Interrupt_IsClearedByWritingAOne()
        {
            SunBwTwo screen = new SunBwTwo(SunBwTwo.BwTwoType.P4);
            bool line = false;
            screen.OnIRQ += state => line = state;
            screen.Tick();
            Assert.That(screen.ReadByte(3), Is.EqualTo((byte)0x24));
            Assert.That(line, Is.False);
            screen.WriteByte(3, 0x22);
            Assert.That(line, Is.True, "the one that waited");
            Assert.That(screen.ReadByte(3), Is.EqualTo((byte)0x26));
            screen.WriteByte(3, 0x26);
            Assert.That(line, Is.False);
            Assert.That(screen.ReadByte(3), Is.EqualTo((byte)0x22));
            screen.Tick();
            Assert.That(line, Is.True);
            screen.WriteByte(3, 0x20);
            Assert.That(line, Is.False, "not enabled");
            Assert.That(screen.ReadByte(3), Is.EqualTo((byte)0x24), "but still there");
        }

        /// <summary>
        /// A 16-bit write with the low byte first puts each byte in the same place as two byte writes do.
        /// </summary>
        [Test]
        public void WordWrite_IsTheTwoByteWrites_AtOnce()
        {
            SunBwTwo screen = Sun2Board();
            int heard = 0;
            screen.CopyModeChanged += (_, _) => heard++;
            ((IMemoryDevice)screen).Write16(Register, 0x3840, bigEndian: false);
            Assert.That(ReadWord(screen), Is.EqualTo(0x4038));
            Assert.That(heard, Is.EqualTo(1));
        }

        private static SunBwTwo Sun2Board()
        {
            SunBwTwo screen = new SunBwTwo(SunBwTwo.BwTwoType.Multibus);
            screen.SetRegisterBaseAddress(Register);
            return screen;
        }

        private static int ReadWord(SunBwTwo screen) => screen.ReadByte(Register) << 8 | screen.ReadByte(Register + 1);

        private static void WriteWord(SunBwTwo screen, int value) => ((IMemoryDevice)screen).Write16(Register, (ushort)value, bigEndian: true);
    }
}
