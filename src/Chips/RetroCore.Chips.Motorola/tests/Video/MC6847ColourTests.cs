//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using NUnit.Framework;
using RetroCore.Chips.Motorola.Video.MC6847;

namespace RetroCore.Chips.Motorola.Tests.Video
{
    /// <summary>
    /// The eight colours of the MC6847 and the MC6847T1, and the colour strength that turns them down.
    /// </summary>
    /// <remarks>
    /// Every expected colour is worked out here, in whole numbers, from the voltages of the data sheets and the
    /// levels of the television standard. Nothing is copied from the chip's own table.
    /// <para>
    /// Sources: Motorola MC6847/MC6847Y data sheet, 1984: table "DC (static) characteristics" on page 3, figure 10
    /// on page 9, page 15. Motorola MC6847T1 data sheet, ADI-1048, 1985: pages 3 and 4, figure 13 on page 10.
    /// 47 CFR 73.682(a)(17) and (a)(20) and 73.699, figures 6 and 8 (edition of 1 October 2001, pages 218, 219,
    /// 242 and 244).
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("VDG")]
    public class MC6847ColourTests
    {
        private const uint Rgb = 0x00FFFFFF;
        private const int Width = 256;

        // The Y pin in millivolts, typical values; a lower voltage is brighter (MC6847 page 3, MC6847T1 page 4).
        private const int YBlack = 720;
        private const int YWhiteLow = 650;
        private const int YWhiteMedium = 540;
        private const int YWhiteHigh = 420;

        // The phase A and phase B pins in millivolts, typical values (MC6847 page 3, MC6847T1 page 3).
        private const int Low = 1000;
        private const int Middle = 1500;
        private const int High = 2000;
        private const int Burst = 1250;

        private const byte Css = 0x01;
        private const byte Graphics = 0x10;
        private const byte Gm2 = 0x08;

        // Green, yellow, blue, red, buff, cyan, magenta, orange: the order of the colour bits of semigraphics 4
        // (MC6847 data sheet, figure 21). The levels of each are read from figure 10 (MC6847) and figure 13
        // (MC6847T1), which agree.
        private static readonly string[] s_names = { "green", "yellow", "blue", "red", "buff", "cyan", "magenta", "orange" };
        private static readonly int[] s_y = { YWhiteMedium, YWhiteHigh, YWhiteLow, YWhiteLow, YWhiteHigh, YWhiteMedium, YWhiteMedium, YWhiteMedium };
        private static readonly int[] s_phaseA = { Low, Middle, Middle, High, Middle, Low, High, High };
        private static readonly int[] s_phaseB = { Low, Low, High, Middle, Middle, Middle, High, Low };

        // What the calculation gives, written out so that a reader sees the colours.
        private static readonly uint[] s_calculated = { 0x1BFF00, 0xFFFF1F, 0x3C12FF, 0xB9003C, 0xFFFFFF, 0x1BD999, 0xFF2FFF, 0xFF8300 };
        private static readonly uint[] s_soft = { 0x5ACE29, 0xFFFF8F, 0x3C27AB, 0x7A1C3C, 0xFFFFFF, 0x5AB999, 0xD864FF, 0xD88E29 };
        private static readonly uint[] s_grey = { 0x999999, 0xFFFFFF, 0x3C3C3C, 0x3C3C3C, 0xFFFFFF, 0x999999, 0x999999, 0x999999 };

        private readonly byte[] _memory = new byte[0x10000];
        private int _pictures;

        /// <summary>
        /// Clears the display memory.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            Array.Clear(_memory);
            _pictures = 0;
        }

        // ── The calculation, in whole numbers ──

        /// <summary>
        /// Rounds a fraction of full light to one of 256 steps, as a picture tube that gives no light below black
        /// and no more above full drive.
        /// </summary>
        /// <param name="numerator">
        /// The level times <paramref name="denominator"/>; 1 is full light.
        /// </param>
        /// <param name="denominator">
        /// The denominator, above 0.
        /// </param>
        /// <returns>
        /// 0 to 255; a level exactly between two steps goes to the upper one.
        /// </returns>
        private static uint Step(BigInteger numerator, BigInteger denominator)
        {
            if (numerator.Sign < 0) return 0;
            if (numerator > denominator) return 255;
            return (uint)(((numerator * 255 * 2) + denominator) / (denominator * 2));
        }

        /// <summary>
        /// Works a colour out from the voltages on the three video pins.
        /// </summary>
        /// <remarks>
        /// Brightness: black is 0 and white high is 1.
        /// <para>
        /// The burst in the standard (73.699, figure 6), in parts of the peak carrier: blanking is at 0.75 and
        /// reference white at 0.125, so blanking to white is 625 thousandths and the sync pulse, from blanking to
        /// the peak, 250. The burst is as high from peak to peak as the sync pulse, so 125 to each side. Black is
        /// 0.075 of blanking to white above blanking (73.682(a)(17)), so black to white is 625 times 925 / 1000.
        /// </para>
        /// <para>
        /// The chip's burst is the middle level less the burst level, on phase B. A television sets its colour by
        /// the burst, so a colour signal of so many millivolts is that many times the burst of the standard.
        /// </para>
        /// <para>
        /// The signal carries (R-Y) / 1.14 on phase A and (B-Y) / 2.03 on phase B (73.699, figure 8), and
        /// Y = 0.30 R + 0.59 G + 0.11 B (73.682(a)(20)), which gives G-Y from the other two.
        /// </para>
        /// </remarks>
        /// <param name="y">
        /// Millivolts on Y.
        /// </param>
        /// <param name="phaseA">
        /// Millivolts on phase A.
        /// </param>
        /// <param name="phaseB">
        /// Millivolts on phase B.
        /// </param>
        /// <param name="strength">
        /// The colour strength times <paramref name="strengthParts"/>.
        /// </param>
        /// <param name="strengthParts">
        /// What <paramref name="strength"/> is counted in.
        /// </param>
        /// <returns>
        /// The colour as 0xRRGGBB.
        /// </returns>
        private static uint Worked(int y, int phaseA, int phaseB, int strength, int strengthParts)
        {
            // Brightness as a fraction.
            BigInteger brightness = YBlack - y;
            BigInteger brightnessParts = YBlack - YWhiteHigh;

            // The burst of the standard as a fraction of black to white: 125 / (625 * 925 / 1000).
            BigInteger burst = 125 * 1000;
            BigInteger burstParts = 625 * 925;

            // One millivolt of colour signal as a fraction of black to white, at the strength asked for.
            BigInteger unit = burst * strength;
            BigInteger unitParts = burstParts * (Middle - Burst) * strengthParts;

            // R-Y and B-Y, in units, times 100; G-Y, in units, times 100 * 100 and over 59 * 100.
            BigInteger red = (phaseA - Middle) * (BigInteger)114;
            BigInteger blue = (phaseB - Middle) * (BigInteger)203;
            BigInteger green = -((30 * red) + (11 * blue));

            // Each part over one denominator: brightnessParts * unitParts * 100 * 59.
            BigInteger all = brightnessParts * unitParts * 100 * 59;
            BigInteger light = brightness * unitParts * 100 * 59;
            BigInteger r = light + (red * unit * brightnessParts * 59);
            BigInteger g = light + (green * unit * brightnessParts);
            BigInteger b = light + (blue * unit * brightnessParts * 59);

            return (Step(r, all) << 16) | (Step(g, all) << 8) | Step(b, all);
        }

        private static uint Worked(int colour, int strength, int strengthParts) =>
            Worked(s_y[colour], s_phaseA[colour], s_phaseB[colour], strength, strengthParts);

        // ── Drawing ──

        private MC6847VDG Chip(VdgPart part)
        {
            MC6847VDG chip = new MC6847VDG(part: part);
            chip.OnReadMemory += Read;
            chip.PictureDone += CountPicture;
            chip.UpdateFromSam(0, 2);
            chip.UpdateFromPia(0);
            return chip;
        }

        private void Read(ushort address, ref byte value) => value = _memory[address];

        private void CountPicture() => _pictures++;

        // The first eight cells of each of the 16 text rows hold a full block of each colour (semigraphics 4).
        private void ShowEightColours()
        {
            for (int row = 0; row < 16; row++)
            {
                for (int colour = 0; colour < 8; colour++)
                {
                    _memory[0x400 + (row * 32) + colour] = (byte)(0x8F | (colour << 4));
                }
            }
        }

        private void DrawPictures(MC6847VDG chip, int count)
        {
            int until = _pictures + count;
            int cycles = 0;
            while (_pictures < until)
            {
                chip.Tick(1);
                cycles++;
                Assert.That(cycles, Is.LessThan(200_000), "no picture came");
            }
        }

        private static uint Block(MC6847VDG chip, int colour, int line = 0) =>
            chip.DisplayMemory[(line * Width) + (colour * 8)] & Rgb;

        private void CheckEightColours(MC6847VDG chip, uint[] expected, int line, string what)
        {
            for (int colour = 0; colour < 8; colour++)
            {
                Assert.That(Block(chip, colour, line), Is.EqualTo(expected[colour]),
                    $"{what}: {s_names[colour]} on line {line} is {Block(chip, colour, line):X6}, should be {expected[colour]:X6}");
            }
        }

        // ── Tests ──

        /// <summary>
        /// The figures the calculation stands on, so that a changed constant here is seen.
        /// </summary>
        [Test]
        public void TheCalculation_GivesTheLevelsOfTheStandard()
        {
            // White, black and the greys between: only the Y pin counts when both colour pins are at the middle.
            Assert.That(Worked(YWhiteHigh, Middle, Middle, 1, 1), Is.EqualTo(0xFFFFFFu));
            Assert.That(Worked(YBlack, Middle, Middle, 1, 1), Is.EqualTo(0x000000u));
            // White medium is 180 of 300 millivolts: 0.6 of 255 is 153. White low is 70 of 300: 59.5, which goes up.
            Assert.That(Worked(YWhiteMedium, Middle, Middle, 1, 1), Is.EqualTo(0x999999u));
            Assert.That(Worked(YWhiteLow, Middle, Middle, 1, 1), Is.EqualTo(0x3C3C3Cu));
        }

        /// <summary>
        /// Each of the eight colours is the one its voltages give, on both chips, and the written-out table says
        /// the same.
        /// </summary>
        /// <param name="part">
        /// The chip.
        /// </param>
        [Test]
        public void EveryColour_IsWorkedOutFromTheVoltages([Values] VdgPart part)
        {
            MC6847VDG chip = Chip(part);
            ShowEightColours();
            DrawPictures(chip, 1);

            Assert.That(chip.ColourStrength, Is.EqualTo(1.0));
            for (int colour = 0; colour < 8; colour++)
            {
                uint worked = Worked(colour, 1, 1);
                Assert.That(worked, Is.EqualTo(s_calculated[colour]), $"{s_names[colour]} in the table of this test is {s_calculated[colour]:X6}, the voltages give {worked:X6}");
                Assert.That(Block(chip, colour), Is.EqualTo(worked), $"{part}: {s_names[colour]} is {Block(chip, colour):X6}, the voltages give {worked:X6}");
            }
        }

        /// <summary>
        /// The colours of the graphics modes, of the text and of the border are the same eight.
        /// </summary>
        /// <param name="part">
        /// The chip.
        /// </param>
        [Test]
        public void GraphicsTextAndBorder_UseTheSameColours([Values] VdgPart part)
        {
            MC6847VDG chip = Chip(part);

            // Four colours, 128 by 192: the byte 1B is one dot of each colour of the set.
            for (int i = 0; i < 0x1800; i++) _memory[0x400 + i] = 0x1B;
            chip.UpdateFromSam(6, 2);
            for (int css = 0; css < 2; css++)
            {
                chip.UpdateFromPia((byte)(Graphics | 0x0C | css));
                DrawPictures(chip, 1);
                for (int dot = 0; dot < 4; dot++)
                {
                    Assert.That(chip.DisplayMemory[dot * 2] & Rgb, Is.EqualTo(Worked((css * 4) + dot, 1, 1)), $"set {css}, dot {dot}");
                }
                Assert.That(chip.BorderColor & Rgb, Is.EqualTo(Worked(css * 4, 1, 1)), $"border of set {css}");
            }

            // Text: an inverse space is a cell in the colour of the text.
            chip.UpdateFromSam(0, 2);
            _memory[0x400] = 0x60;
            chip.UpdateFromPia(0);
            DrawPictures(chip, 1);
            Assert.That(chip.DisplayMemory[0] & Rgb, Is.EqualTo(Worked(0, 1, 1)), "green text");
        }

        /// <summary>
        /// With the colour turned off every colour is a grey of its own brightness: the two colour signals are
        /// gone and the Y pin is left.
        /// </summary>
        /// <param name="part">
        /// The chip.
        /// </param>
        [Test]
        public void StrengthZero_GivesGreysOfTheSameBrightness([Values] VdgPart part)
        {
            MC6847VDG chip = Chip(part);
            chip.ColourStrength = 0.0;
            ShowEightColours();
            DrawPictures(chip, 1);

            for (int colour = 0; colour < 8; colour++)
            {
                uint grey = Worked(s_y[colour], Middle, Middle, 1, 1);
                Assert.That(grey, Is.EqualTo(s_grey[colour]), s_names[colour]);
                Assert.That(Worked(colour, 0, 1), Is.EqualTo(grey), s_names[colour]);
                Assert.That(Block(chip, colour), Is.EqualTo(grey), $"{s_names[colour]} is {Block(chip, colour):X6}, should be the grey {grey:X6}");
            }
        }

        /// <summary>
        /// The soft step is half the colour signal: the colours it gives, stated and worked out.
        /// </summary>
        /// <param name="part">
        /// The chip.
        /// </param>
        [Test]
        public void TheSoftStep_GivesTheStatedColours([Values] VdgPart part)
        {
            Assert.That(VdgColour.Strength(VdgColour.Soft), Is.EqualTo(0.5));

            MC6847VDG chip = Chip(part);
            chip.ColourStrength = VdgColour.SoftStrength;
            ShowEightColours();
            DrawPictures(chip, 1);

            for (int colour = 0; colour < 8; colour++)
            {
                uint worked = Worked(colour, 1, 2);
                Assert.That(worked, Is.EqualTo(s_soft[colour]), $"{s_names[colour]} in the table of this test is {s_soft[colour]:X6}, half the colour signal gives {worked:X6}");
                Assert.That(Block(chip, colour), Is.EqualTo(worked), $"{s_names[colour]} is {Block(chip, colour):X6}, should be {worked:X6}");
            }
        }

        /// <summary>
        /// Other strengths follow the same calculation.
        /// </summary>
        /// <param name="strength">
        /// The strength in hundredths.
        /// </param>
        [Test]
        public void AnyStrength_ScalesTheTwoColourSignals([Values(25, 75, 100, 150, 300)] int strength)
        {
            MC6847VDG chip = Chip(VdgPart.MC6847);
            chip.ColourStrength = strength / 100.0;
            ShowEightColours();
            DrawPictures(chip, 1);

            for (int colour = 0; colour < 8; colour++)
            {
                uint worked = Worked(colour, strength, 100);
                Assert.That(Block(chip, colour), Is.EqualTo(worked), $"{s_names[colour]} at {strength} hundredths is {Block(chip, colour):X6}, should be {worked:X6}");
            }
        }

        /// <summary>
        /// A strength set while a picture is being drawn leaves that picture alone and is used for the whole of
        /// the next one.
        /// </summary>
        [Test]
        public void AChangeWhileRunning_TakesEffectAtTheNextPicture()
        {
            MC6847VDG chip = Chip(VdgPart.MC6847);
            ShowEightColours();
            DrawPictures(chip, 1);
            CheckEightColours(chip, s_calculated, 0, "first picture");

            // 100 lines into the second picture (a line is 56.875 CPU cycles), the colour is turned off.
            chip.Tick((int)((70 + 100) * 56.875));
            chip.ColourStrength = 0.0;
            Assert.That(chip.ColourStrength, Is.EqualTo(0.0), "the chip says what was asked for at once");

            DrawPictures(chip, 1);
            CheckEightColours(chip, s_calculated, 10, "the picture the change came in, above the change");
            CheckEightColours(chip, s_calculated, 180, "the picture the change came in, below the change");

            DrawPictures(chip, 1);
            CheckEightColours(chip, s_grey, 10, "the next picture");
            CheckEightColours(chip, s_grey, 180, "the next picture");

            // And back, also for the border (graphics border: green).
            chip.UpdateFromPia(Graphics);
            chip.ColourStrength = 1.0;
            DrawPictures(chip, 2);
            Assert.That(chip.BorderColor & Rgb, Is.EqualTo(s_calculated[0]));
        }

        /// <summary>
        /// The border has the strength of the picture: green becomes its grey.
        /// </summary>
        /// <param name="part">
        /// The chip.
        /// </param>
        [Test]
        public void TheBorder_FollowsTheStrength([Values] VdgPart part)
        {
            MC6847VDG chip = Chip(part);
            chip.UpdateFromPia(Graphics);
            chip.ColourStrength = 0.0;
            DrawPictures(chip, 1);
            Assert.That(chip.BorderColor & Rgb, Is.EqualTo(s_grey[0]));

            chip.UpdateFromPia(Graphics | Css);
            Assert.That(chip.BorderColor & Rgb, Is.EqualTo(s_grey[4]));

            if (part == VdgPart.MC6847T1)
            {
                // The orange text border of the MC6847T1 (its data sheet, table 3 on page 16).
                chip.UpdateFromPia(Gm2 | Css);
                Assert.That(chip.BorderColor & Rgb, Is.EqualTo(s_grey[7]));
            }
        }

        /// <summary>
        /// The strength belongs to the television: a reset of the chip keeps it, and the first picture after the
        /// reset has it.
        /// </summary>
        [Test]
        public void AReset_KeepsTheStrength()
        {
            MC6847VDG chip = Chip(VdgPart.MC6847);
            chip.ColourStrength = VdgColour.SoftStrength;
            chip.Reset();
            chip.UpdateFromSam(0, 2);
            chip.UpdateFromPia(0);
            Assert.That(chip.ColourStrength, Is.EqualTo(VdgColour.SoftStrength));

            ShowEightColours();
            DrawPictures(chip, 1);
            CheckEightColours(chip, s_soft, 0, "after the reset");
        }

        /// <summary>
        /// A strength below 0 or one that is no number is refused, and the chip keeps what it had.
        /// </summary>
        /// <param name="strength">
        /// The value.
        /// </param>
        [TestCase(-0.01)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void ABadStrength_IsRefused(double strength)
        {
            MC6847VDG chip = Chip(VdgPart.MC6847);
            chip.ColourStrength = 0.25;

            Assert.That(() => chip.ColourStrength = strength, Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(chip.ColourStrength, Is.EqualTo(0.25));
        }

        /// <summary>
        /// Drawing pictures takes no memory from the host, also when the strength changes between them: the
        /// table is worked out in place, once for each change.
        /// </summary>
        [Test]
        public void DrawingAndChangingTheStrength_AllocatesNothing()
        {
            State state = new State();
            state.OnReadMemory += Read;
            ShowEightColours();
            DrawWithEachStrength(state, 2);

            long before = GC.GetAllocatedBytesForCurrentThread();
            DrawWithEachStrength(state, 50);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }

        private static void DrawWithEachStrength(State state, int rounds)
        {
            for (int round = 0; round < rounds; round++)
            {
                state.ColourStrength = (round % 3) * 0.5;
                state.BeginFrame();
                for (int line = 0; line < 192; line++) state.RenderScanline(line);
            }
        }

        /// <summary>
        /// The choices of the machine setting and their strengths.
        /// </summary>
        [Test]
        public void TheSetting_HasThreeChoices()
        {
            Assert.That(VdgColour.Values.Split('|'), Is.EqualTo(new[] { "full", "soft", "none" }));
            Assert.That(VdgColour.Strength("full"), Is.EqualTo(1.0));
            Assert.That(VdgColour.Strength("Soft"), Is.EqualTo(0.5));
            Assert.That(VdgColour.Strength("NONE"), Is.EqualTo(0.0));
            Assert.That(() => VdgColour.Strength("pale"), Throws.ArgumentException.With.Message.Contains("full, soft or none"));
        }

        /// <summary>
        /// The setting reaches the chip from a machine's options: the last one counts, options of other names
        /// are passed over, and without the option the chip keeps its strength.
        /// </summary>
        [Test]
        public void TheSetting_IsReadFromTheOptions()
        {
            MC6847VDG chip = Chip(VdgPart.MC6847);

            VdgColour.Apply(chip, new[] { "--quick-load=true", "--colour=none", "--COLOUR=Soft" });
            Assert.That(chip.ColourStrength, Is.EqualTo(0.5));

            VdgColour.Apply(chip, new[] { "--quick-load=true", "--colourful=none" });
            VdgColour.Apply(chip, Array.Empty<string>());
            VdgColour.Apply(chip, null);
            Assert.That(chip.ColourStrength, Is.EqualTo(0.5), "no colour option: unchanged");

            Assert.That(() => VdgColour.Apply(chip, new[] { "--colour=full", "--colour=pale" }), Throws.ArgumentException);
            Assert.That(chip.ColourStrength, Is.EqualTo(0.5), "a bad choice leaves the chip as it was");

            VdgColour.Apply(chip, new[] { "--colour=full" });
            Assert.That(chip.ColourStrength, Is.EqualTo(1.0));
        }
    }
}
