//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The TCX of the SPARCstation 4, checked with what the driver in its PROM does and expects
    /// (ss4.bin; places are given as "PROM 0x...").
    /// </summary>
    [TestFixture]
    public class SunTcxTests
    {
        private const uint Slot = 0x5000_0000u;
        private const uint DacRead = Slot + 0x0020_0000u;
        private const uint DacWrite = Slot + 0x0024_0000u;
        private const uint Clock = Slot + 0x0028_0000u;
        private const uint Thc = Slot + 0x0030_0000u;
        private const uint Tec = Slot + 0x0070_0000u;
        private const uint Vram = Slot + 0x0080_0000u;
        private const uint Stip = Slot + 0x0400_0000u;
        private const uint BlitBase = Slot + 0x0600_0000u;
        private const uint TecMisc = Tec + 0x98u;
        private const uint ThcMisc = Thc + 0x818u;
        private const uint VideoEnable = 0x400u;
        private const uint InterruptEnable = 0x20u;
        private const uint Interrupt = 0x10u;

        private SunTcx _tcx = null!;

        [SetUp]
        public void SetUp()
        {
            _tcx = new SunTcx(Slot);
            _tcx.Reset();
        }

        // PROM 0x173B0 to 0x1770F: each register is written with a range of values in the TEC; the
        // bits in "kept" must read back, and none outside "allowed" may be set.
        [TestCase(0x00u, 0x0000_0000u, 0xF0F0_8000u)]
        [TestCase(0x40u, 0x8C0F_DFFFu, 0xBC0F_DFFFu)]
        [TestCase(0x98u, 0x2F00_0480u, 0x3F00_07F0u)]
        [TestCase(0x9Cu, 0x0000_0000u, 0x0000_07FFu)]
        [TestCase(0xA0u, 0x0000_01FFu, 0x0000_01FFu)]
        [TestCase(0xACu, 0x0000_01FFu, 0x0000_01FFu)]
        [TestCase(0xB0u, 0x0000_01FFu, 0x0000_01FFu)]
        [TestCase(0xC0u, 0x0000_07FFu, 0x0000_07FFu)]
        [TestCase(0xCCu, 0x0000_07FFu, 0x0000_07FFu)]
        public void ARegister_KeepsTheBitsTheRomChecks(uint offset, uint kept, uint allowed)
        {
            WriteWord(Tec + offset, 0xFFFF_FFFFu);
            uint value = ReadWord(Tec + offset);
            Assert.That(value & kept, Is.EqualTo(kept));
            Assert.That(value & ~allowed, Is.Zero);

            WriteWord(Tec + offset, 0);
            Assert.That(ReadWord(Tec + offset) & kept, Is.Zero);
        }

        // The PROM writes in the TEC and reads in the THC (hss! at 0x1638A, hss@ at 0x162AE).
        [Test]
        public void TheThcReadsWhatTheTecWasGiven()
        {
            WriteWord(Tec + 0xA0u, 0x123u);
            Assert.That(ReadWord(Thc + 0xA0u), Is.EqualTo(0x123u));

            WriteWord(TecMisc, VideoEnable);
            Assert.That(ReadWord(ThcMisc), Is.EqualTo(VideoEnable));
            WriteWord(ThcMisc, 0);
            Assert.That(ReadWord(TecMisc), Is.Zero);
        }

        [Test]
        public void TheMonitorSense_IsTheOneOfThe1152x900Picture()
        {
            Assert.That((ReadWord(Thc + 0x80u) >> 28) & 7u, Is.EqualTo(3u), "pick-resolution, PROM 0x19418");
        }

        // clut! writes through the second window and the first, clut@ reads the first (PROM 0x184CB).
        [Test]
        public void AColour_IsWrittenAndReadInThreeSteps()
        {
            WriteWord(DacWrite, 0x4100_0000u);
            WriteWord(DacRead + 4, 0x1200_0000u);
            WriteWord(DacRead + 4, 0x3400_0000u);
            WriteWord(DacRead + 4, 0x5600_0000u);
            Assert.That(ReadWord(DacRead) >> 24, Is.EqualTo(0x42u), "blue steps the address");

            WriteWord(DacWrite, 0x4100_0000u);
            Assert.That(ReadWord(DacRead + 4) >> 24, Is.EqualTo(0x12u));
            Assert.That(ReadWord(DacRead + 4) >> 24, Is.EqualTo(0x34u));
            Assert.That(ReadWord(DacRead + 4) >> 24, Is.EqualTo(0x56u));

            Write(Vram, 0x41);
            WriteWord(TecMisc, VideoEnable);
            Assert.That(_tcx.GetDisplayBuffer()![0], Is.EqualTo(0xFF12_3456u));
        }

        [Test]
        public void AnOverlayColour_IsKeptApartFromThePalette()
        {
            WriteWord(DacWrite, 0x0100_0000u);
            WriteWord(DacRead + 0xC, 0x1200_0000u);
            WriteWord(DacRead + 0xC, 0x3400_0000u);
            WriteWord(DacRead + 0xC, 0x5600_0000u);

            WriteWord(DacWrite, 0x0100_0000u);
            Assert.That(ReadWord(DacRead + 0xC) >> 24, Is.EqualTo(0x12u));
            WriteWord(DacWrite, 0x0100_0000u);
            Assert.That(ReadWord(DacRead + 4) >> 24, Is.EqualTo(1u), "the grey palette of the reset");
        }

        [Test]
        public void TheReadMask_HidesPixelBits()
        {
            Write(Vram, 0xF7);
            WriteWord(TecMisc, VideoEnable);
            WriteWord(DacWrite, 0x0400_0000u);
            WriteWord(DacWrite + 8, 0x0F00_0000u);
            Assert.That(_tcx.GetDisplayBuffer()![0], Is.EqualTo(0xFF07_0707u));
        }

        [Test]
        public void TheScreenIsBlack_UntilTheVideoIsOn()
        {
            Write(Vram, 0xFF);
            Assert.That(_tcx.GetDisplayBuffer()![0], Is.EqualTo(0xFF00_0000u));
            WriteWord(TecMisc, VideoEnable);
            Assert.That(_tcx.GetDisplayBuffer()![0], Is.EqualTo(0xFFFF_FFFFu));
        }

        // The PROM's sizing (0x17A1F): 0x55 in the first megabyte and 0xAA in the second. With the
        // second fitted it would choose a larger picture.
        [Test]
        public void OnlyTheFirstMegabyteIsThere()
        {
            Write(Vram, 0x55);
            Write(Vram + 0x0010_0000u, 0xAA);
            Assert.That(Read(Vram), Is.EqualTo(0x55));
            Assert.That(Read(Vram + 0x0010_0000u), Is.Not.EqualTo(0xAA));
        }

        // writ-ics2572 and read-ics2572 (PROM 0x17E7E to 0x17F8E), with the values of 1152x900 at
        // 108 MHz (location 0xC: 3 0 6F).
        [Test]
        public void TheClockChip_GivesBackWhatItWasGiven_AndMakesTheClock()
        {
            SendToClock(read: false, 0xC, 0x6F, 0, 3);
            SendToClock(read: false, 0xD, 0x8E, 0, 3);
            SendToClock(read: true, 0xC, 0, 0, 0);
            Assert.That(ReadClockBits(8), Is.EqualTo(0x6Fu));
            Assert.That(ReadClockBits(1), Is.EqualTo(0u));
            Assert.That(ReadClockBits(2), Is.EqualTo(3u));

            SunIcs2572 clock = new SunIcs2572();
            Program(clock, 0xF, 0xCB, 3);
            clock.Write(0xF);
            Assert.That(clock.FrequencyHz, Is.EqualTo(135_000_000).Within(10_000));
        }

        [Test]
        public void AStipple_DrawsThePixelsOfItsBits_FromAMultipleOf32()
        {
            WriteLong(Stip + (1152 + 37) * 8, 0x3000_0042_8000_0003ul);

            Assert.That(Read(Vram + 1152 + 31), Is.Zero);
            Assert.That(Read(Vram + 1152 + 32), Is.EqualTo(0x42), "the highest bit is the leftmost pixel");
            Assert.That(Read(Vram + 1152 + 33), Is.Zero);
            Assert.That(Read(Vram + 1152 + 62), Is.EqualTo(0x42));
            Assert.That(Read(Vram + 1152 + 63), Is.EqualTo(0x42));
        }

        [TestCase(1, 0x0C & 0x0A)]
        [TestCase(3, 0x0C)]
        [TestCase(5, 0x0A)]
        [TestCase(6, 0x0C ^ 0x0A)]
        [TestCase(7, 0x0C | 0x0A)]
        [TestCase(10, 0xF5)]
        public void ARasterOperation_CombinesTheColourWithThePixel(int operation, int expected)
        {
            Write(Vram, 0x0A);
            WriteLong(Stip, ((ulong)operation << 60) | 0x0C_8000_0000ul);
            Assert.That(Read(Vram), Is.EqualTo(expected));
        }

        [Test]
        public void ABlit_CopiesItsPixels_AlsoOverItself()
        {
            for (uint i = 0; i < 40; i++)
            {
                Write(Vram + 100 + i, (byte)(i + 1));
            }
            // 32 pixels from 100 to 104.
            WriteLong(BlitBase + 104 * 8, 0x3000_0000_1F00_0064ul);

            Assert.That(Read(Vram + 103), Is.EqualTo(4));
            Assert.That(Read(Vram + 104), Is.EqualTo(1));
            Assert.That(Read(Vram + 135), Is.EqualTo(32));
            Assert.That(Read(Vram + 136), Is.EqualTo(37), "past the 32 pixels nothing changed");
        }

        [Test]
        public void TheInterrupt_ComesEachFrameWhenItIsOn_AndGoesWhenItsBitIsWritten()
        {
            bool line = false;
            _tcx.OnInterrupt += asserted => line = asserted;
            _tcx.Tick();
            Assert.That(line, Is.False, "not switched on");

            WriteWord(ThcMisc, InterruptEnable);
            _tcx.Tick();
            Assert.That(line, Is.True);
            Assert.That(ReadWord(ThcMisc) & Interrupt, Is.EqualTo(Interrupt));

            WriteWord(ThcMisc, InterruptEnable | Interrupt);
            Assert.That(line, Is.False);
            _tcx.Tick();
            Assert.That(line, Is.True);
            WriteWord(ThcMisc, 0);
            Assert.That(line, Is.False, "switched off");
        }

        // r1152x900x92 (PROM 0x190B4): 1504 pixels a line, 937 lines, location 9 of the clock (N 3C, D 3).
        [Test]
        public void TheLineCounter_FollowsTheTimingAndTheMachinesTime()
        {
            long now = 0;
            _tcx.TimeSource = () => now;
            SendToClock(read: false, 9, 0x3C, 0, 3);
            WriteWord(Clock, 0x0900_0000u);
            WriteWord(Tec + 0xB0u, 1504 / 4 - 1);
            WriteWord(Tec + 0xCCu, 937 - 1);

            Assert.That(ReadWord(Thc + 0x9Cu), Is.Zero);
            now = 161_700;    // ten lines of 1504 / 93.03 MHz = 16.17 us
            Assert.That(ReadWord(Thc + 0x9Cu), Is.EqualTo(10u));
            now = 15_148_600; // one frame, 937 lines
            Assert.That(ReadWord(Thc + 0x9Cu), Is.LessThan(2u));
        }

        private static void Program(SunIcs2572 clock, uint location, uint n, uint d)
        {
            clock.Write(4);
            clock.Write(0);
            clock.Write(8);
            uint message = (location << 1) | (n << 6) | (d << 15);
            for (int i = 0; i < 17; i++)
            {
                byte data = (byte)(((message >> i) & 1) << 2);
                clock.Write(data);
                clock.Write((byte)(data | 8));
            }
        }

        // w91e, PROM 0x17EB7.
        private void SendToClock(bool read, uint location, uint n, uint e, uint d)
        {
            WriteClock(0);
            WriteClock(4);
            WriteClock(0);
            WriteClock(8);
            uint message = (read ? 1u : 0u) | (location << 1) | (n << 6) | (e << 14) | (d << 15);
            for (int i = 0; i < 17; i++)
            {
                uint data = ((message >> i) & 1) << 2;
                WriteClock(data);
                WriteClock(data | 8);
            }
            WriteClock(4);
            WriteClock(0xC);
            WriteClock(4);
            WriteClock(0xC);
            WriteClock(0);
        }

        // w91c, PROM 0x17E7E.
        private uint ReadClockBits(int count)
        {
            uint value = 0;
            for (int i = 0; i < count; i++)
            {
                WriteClock(0);
                value |= ((ReadWord(Clock) >> 24) & 1u) << i;
                WriteClock(8);
            }
            return value;
        }

        private void WriteClock(uint pins) => WriteWord(Clock, pins << 24);

        private IMemoryDevice DeviceAt(uint address)
        {
            IMemoryDevice[] devices = { _tcx, _tcx.VideoMemory, _tcx.StippleSpace, _tcx.BlitSpace };
            for (int i = 0; i < devices.Length; i++)
            {
                if (devices[i].IsMappedAddress(address))
                {
                    return devices[i];
                }
            }
            throw new AssertionException($"nothing answers at 0x{address:X8}");
        }

        private byte Read(uint address) => DeviceAt(address).ReadByte(address);

        private void Write(uint address, byte value) => DeviceAt(address).WriteByte(address, value);

        private uint ReadWord(uint address)
        {
            uint value = 0;
            for (uint i = 0; i < 4; i++)
            {
                value = (value << 8) | Read(address + i);
            }
            return value;
        }

        private void WriteWord(uint address, uint value)
        {
            for (int i = 0; i < 4; i++)
            {
                Write(address + (uint)i, (byte)(value >> (24 - 8 * i)));
            }
        }

        private void WriteLong(uint address, ulong value)
        {
            WriteWord(address, (uint)(value >> 32));
            WriteWord(address + 4, (uint)value);
        }
    }
}
