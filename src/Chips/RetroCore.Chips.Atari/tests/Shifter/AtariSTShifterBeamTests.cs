//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Atari.Shifter;

namespace RetroCore.Chips.Atari.Tests.Shifter
{
    /// <summary>
    /// The beam of the Atari ST: the video address counter at $FF8205/07/09, the length of lines and
    /// pictures, the bytes a line fetches when the frequency changes within it, and changes of colour
    /// and address in the middle of a picture.
    /// </summary>
    /// <remarks>
    /// The numbers are those of Alien (ST Connexion), "Overscan Techniques", ST Magazine 51 and 52,
    /// 1991 (alive.atari.org/alive9/ovrscn1.php, alive11/oscan2a.php). The register list is in Atari's
    /// Engineering Hardware Specification of the ST, 7 January 1986, section 3.1.
    /// </remarks>
    [TestFixture]
    public class AtariSTShifterBeamTests
    {
        private const uint Base = 0x012300;
        private const byte Hz50 = 0x02;
        private const byte Hz60 = 0x00;

        private byte[] _ram = null!;
        private AtariSTShifter _shifter = null!;
        private long _now;
        private int _lines;
        private int _pictures;
        private int _linesWithData;

        [SetUp]
        public void SetUp()
        {
            _ram = new byte[0x40000];
            _shifter = new AtariSTShifter(ReadWord, null, 0xFF8200, 0x70, "Shifter");
            _shifter.OnHsync += CountLine;
            _shifter.OnVsync += CountPicture;
            _shifter.DisplayEnableChanged += CountLineWithData;
            _shifter.Reset();
        }

        private ushort ReadWord(uint address) => (ushort)((_ram[address] << 8) | _ram[address + 1]);

        private void CountLine(bool active)
        {
            if (active) _lines++;
        }

        private void CountPicture(bool active)
        {
            if (active) _pictures++;
        }

        private void CountLineWithData(bool active)
        {
            if (!active) _linesWithData++;
        }

        private void Run(long clocks)
        {
            _now += clocks;
            _shifter.Clock(new SchedulerTick(0, _now, clocks));
        }

        // A picture of the given frequency that has just begun. The first one ends as the chip was
        // after the reset: 60 Hz, 263 lines.
        private void StartPicture(byte frequency, byte resolution = 0)
        {
            _shifter.WriteByte(0xFF8201, (byte)(Base >> 16));
            _shifter.WriteByte(0xFF8203, (byte)((Base >> 8) & 0xFF));
            _shifter.WriteByte(0xFF820A, frequency);
            _shifter.WriteByte(0xFF8260, resolution);
            int before = _pictures;
            while (_pictures == before) Run(1);
            _lines = 0;
            _pictures = 0;
            _linesWithData = 0;
        }

        private uint Counter() => (uint)((_shifter.ReadByte(0xFF8205) << 16) | (_shifter.ReadByte(0xFF8207) << 8) | _shifter.ReadByte(0xFF8209));

        [TestCase(Hz50, 63, 56)]
        [TestCase(Hz60, 34, 52)]
        public void Counter_CountsTheBytesOfALine(byte frequency, int line, int start)
        {
            StartPicture(frequency);
            int lineClocks = frequency == Hz50 ? 512 : 508;
            Run((line * lineClocks) + start + 4);   // the first word is fetched 4 clocks after the start
            Assert.That(Counter(), Is.EqualTo(Base), "at the start of the data");
            Run(4);
            Assert.That(Counter(), Is.EqualTo(Base + 2), "one word later");
            Run(100);
            Assert.That(Counter(), Is.EqualTo(Base + 52));
            Run(216);
            Assert.That(Counter(), Is.EqualTo(Base + 160), "320 clocks later");
            Run(lineClocks - 320);
            Assert.That(Counter(), Is.EqualTo(Base + 160), "it stands still between the lines");
            Run(8);
            Assert.That(Counter(), Is.EqualTo(Base + 164));
        }

        [Test]
        public void Counter_StandsAtTheEndOfThePicture_UntilTheNextPicture()
        {
            StartPicture(Hz50);
            Run(300 * 512);
            Assert.That(Counter(), Is.EqualTo(Base + 32000));
            _shifter.WriteByte(0xFF8203, 0x80);
            Assert.That(Counter(), Is.EqualTo(Base + 32000), "the base is taken at the start of a picture");
            Run(13 * 512);
            Assert.That(Counter(), Is.EqualTo(0x018000u));
        }

        [Test]
        public void Counter_CannotBeWritten()
        {
            StartPicture(Hz50);
            _shifter.WriteByte(0xFF8205, 0x55);
            _shifter.WriteByte(0xFF8207, 0x55);
            _shifter.WriteByte(0xFF8209, 0x55);
            Assert.That(Counter(), Is.EqualTo(Base));
        }

        [Test]
        public void SyncMode_CanBeReadBack()
        {
            _shifter.WriteByte(0xFF820A, 0x02);
            Assert.That(_shifter.ReadByte(0xFF820A), Is.EqualTo(0x02));
        }

        [TestCase(Hz50, 0, 512, 313, 200)]
        [TestCase(Hz60, 0, 508, 263, 200)]
        [TestCase(Hz50, 2, 224, 501, 400)]
        public void Picture_HasItsLines(byte frequency, byte resolution, int lineClocks, int lines, int shown)
        {
            StartPicture(frequency, resolution);
            Run((lineClocks * lines) - 1);
            Assert.That(_pictures, Is.Zero);
            Run(1);
            Assert.That(_pictures, Is.EqualTo(1));
            Assert.That(_lines, Is.EqualTo(lines));
            Assert.That(_linesWithData, Is.EqualTo(shown), "counts for Timer B");
        }

        // One change of frequency or resolution at a clock of the line, and the next one that puts it
        // back. The number of bytes is what the article prints for each kind of line.
        [TestCase(0xFF820A, 370, 0, 380, 2, 158, TestName = "Line of 158 bytes: 60 Hz at its stop")]
        [TestCase(0xFF820A, 374, 0, 380, 2, 204, TestName = "Line of 204 bytes: the right border open")]
        [TestCase(0xFF8260, 2, 2, 8, 0, 186, TestName = "Line of 186 bytes: the left border open")]
        [TestCase(0xFF820A, 54, 0, 60, 2, 0, TestName = "Line of 0 bytes: no start")]
        public void Line_FetchesTheBytesThatTheFrequencyGives(int register, int first, byte value, int second, byte back, int bytes)
        {
            StartPicture(Hz50);
            Run(64 * 512);
            uint before = Counter();
            Run(first);
            _shifter.WriteByte((uint)register, value);
            Run(second - first);
            _shifter.WriteByte((uint)register, back);
            Run(512 - second);
            Assert.That(Counter() - before, Is.EqualTo((uint)bytes));
            Run(512);
            Assert.That(Counter() - before, Is.EqualTo((uint)bytes + 160), "the next line is a normal one");
        }

        // "If you now open the right border additionally, the ST displays 230 instead of 160 bytes per
        // line" (Delta Force, "How to code a fullscreen", 1992). The clocks are those of the main menu
        // of The Cuddly Demos.
        [Test]
        public void Line_WithBothBordersOpen_Fetches230Bytes()
        {
            StartPicture(Hz50);
            Run(100 * 512);
            uint before = Counter();
            Run(2);
            _shifter.WriteByte(0xFF8260, 2);
            Run(8);
            _shifter.WriteByte(0xFF8260, 0);
            Run(364);
            _shifter.WriteByte(0xFF820A, Hz60);
            Run(8);
            _shifter.WriteByte(0xFF820A, Hz50);
            Run(60);
            _shifter.WriteByte(0xFF8260, 2);
            Run(12);
            _shifter.WriteByte(0xFF8260, 0);
            Run(512 - 454);
            Assert.That(Counter() - before, Is.EqualTo(230u));
        }

        [Test]
        public void TheUpperBorder_OpensWith60HzAtLine34()
        {
            StartPicture(Hz50);
            Run(33 * 512);
            _shifter.WriteByte(0xFF820A, Hz60);
            Run(600);
            _shifter.WriteByte(0xFF820A, Hz50);
            Run(512 * 200);
            Assert.That(Counter(), Is.GreaterThan(Base + (190 * 160)));
        }

        [Test]
        public void AColourChange_ShowsFromTheDotWhereItIsMade()
        {
            StartPicture(Hz50);
            Run(((63 + 100) * 512) + 56 + 4 + 16 + 40);   // row 100, dot 40
            _shifter.WriteByte(0xFF8240, 0x07);
            FinishPicture();

            uint[] picture = _shifter.GetDisplayBuffer()!;
            Assert.That(picture, Has.Length.EqualTo(320 * 200));
            uint black = AtariSTShifter.PaletteToArgb(0);
            uint red = AtariSTShifter.PaletteToArgb(0x700);
            Assert.That(picture[(100 * 320) + 39], Is.EqualTo(black));
            Assert.That(picture[(100 * 320) + 40], Is.EqualTo(red));
            Assert.That(picture[(99 * 320) + 319], Is.EqualTo(black));
            Assert.That(picture[(199 * 320) + 319], Is.EqualTo(red));
        }

        [Test]
        public void MediumResolutionBelowLow_ShowsBoth()
        {
            _shifter.WriteByte(0xFF8242, 0x07);   // colour 1
            for (uint i = 0; i < 32000; i += 8) _ram[Base + i] = 0x80;   // plane 0, first pixel of each group
            StartPicture(Hz50);
            Run((63 + 100) * 512);
            _shifter.WriteByte(0xFF8260, 1);
            FinishPicture();

            uint[] picture = _shifter.GetDisplayBuffer()!;
            Assert.That(picture, Has.Length.EqualTo(640 * 200));
            uint red = AtariSTShifter.PaletteToArgb(0x700);
            Assert.That(picture[(99 * 640) + 1], Is.EqualTo(red), "a low-resolution pixel is two dots wide");
            Assert.That(picture[(101 * 640)], Is.EqualTo(red));
            Assert.That(picture[(101 * 640) + 1], Is.Not.EqualTo(red), "a medium one is one");
        }

        // What the chip tells the scheduler must never step over something it does.
        [Test]
        public void SleepingToTheNextWork_GivesTheSameEventsAsEveryClock()
        {
            StartPicture(Hz50);
            List<long> each = new List<long>();
            Record(each, true);
            SetUp();
            _now = 0;
            StartPicture(Hz50);
            List<long> slept = new List<long>();
            Record(slept, false);
            Assert.That(slept, Is.EqualTo(each));
            Assert.That(each, Has.Count.GreaterThan(313));
        }

        private void Record(List<long> times, bool everyClock)
        {
            long start = _now;
            _shifter.OnHsync += active =>
            {
                if (active) times.Add(_now - start);
            };
            _shifter.DisplayEnableChanged += active => times.Add(_now - start);
            while (_now - start < 320 * 512)
            {
                Run(everyClock ? 1 : 1 + _shifter.ClocksUntilWork());
            }
        }

        private void FinishPicture()
        {
            while (_pictures == 0) Run(1);
        }
    }
}
