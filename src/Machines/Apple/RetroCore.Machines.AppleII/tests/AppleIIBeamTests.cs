//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The picture is made as the beam goes over the screen: 65 cycles to a line, the first 25 of them blank,
    /// and 262 lines (Apple IIe Technical Reference Manual, pages 174 and 175).
    /// </summary>
    [TestFixture]
    public sealed class AppleIIBeamTests
    {
        private const uint Black = 0xFF000000;
        private const int CyclesPerLine = 65;
        private const int CyclesPerPicture = CyclesPerLine * 262;

        private static uint Dot(AppleIIMachine machine, int x, int y)
            => machine.Video.GetDisplayBuffer()![(y * machine.Video.Capabilities.Width) + x];

        // A machine at the start of a picture that shows low resolution, every block magenta.
        private static AppleIIMachine Magenta(AppleIIModel model)
        {
            AppleIIMachine machine = AppleIIBasic.Create(model);
            for (uint a = 0x0400; a < 0x0800; a++) machine.Bus.WriteMemory(a, 0x11);
            machine.Bus.ReadMemory(0xC050);
            machine.Bus.ReadMemory(0xC056);
            GoTo(machine, 0, 0);
            return machine;
        }

        // Lets time go by to a cycle of a line, in the present picture or else in the next one.
        private static void GoTo(AppleIIMachine machine, int line, int cycle)
        {
            long now = machine.DeviceScheduler!.CurrentTick % CyclesPerPicture;
            int wait = (int)(((line * CyclesPerLine) + cycle - now + CyclesPerPicture) % CyclesPerPicture);
            machine.DeviceScheduler.ProcessTicks(wait == 0 ? CyclesPerPicture : wait);
        }

        /// <summary>A program can show two modes, one above the other and side by side.</summary>
        [Test]
        public void ASwitchInTheMiddleOfAPicture_ChangesTheRestOfItOnly()
        {
            AppleIIMachine machine = Magenta(AppleIIModel.AppleIIPlus);
            uint magenta = Dot(machine, 0, 0);
            Assert.That(magenta, Is.Not.EqualTo(Black));

            GoTo(machine, 100, 25 + 19);            // the display reads column 19 in this cycle
            machine.Bus.ReadMemory(0xC057);         // high resolution, which is empty
            GoTo(machine, 0, 0);

            Assert.That(Dot(machine, 0, 99), Is.EqualTo(magenta), "the line above");
            Assert.That(Dot(machine, (20 * 14) - 1, 100), Is.EqualTo(magenta), "column 19");
            Assert.That(Dot(machine, 20 * 14, 100), Is.EqualTo(Black), "column 20");
            Assert.That(Dot(machine, 0, 101), Is.EqualTo(Black), "the line below");
        }

        /// <summary>A byte that is written after the beam has passed it is seen in the next picture.</summary>
        [Test]
        public void AByteWrittenBehindTheBeam_IsSeenInTheNextPicture()
        {
            AppleIIMachine machine = Magenta(AppleIIModel.AppleIIPlus);
            uint magenta = Dot(machine, 0, 0);

            GoTo(machine, 2, 25 + 10);
            machine.Bus.WriteMemory(0x0400 + 10, 0x00);
            machine.Bus.WriteMemory(0x0400 + 11, 0x00);
            GoTo(machine, 0, 0);

            Assert.That(Dot(machine, 10 * 14, 2), Is.EqualTo(magenta), "read in this cycle, before the CPU");
            Assert.That(Dot(machine, 11 * 14, 2), Is.EqualTo(Black), "read in the next cycle");
            Assert.That(Dot(machine, 11 * 14, 1), Is.EqualTo(magenta), "read a line before");
            GoTo(machine, 0, 0);
            Assert.That(Dot(machine, 10 * 14, 0), Is.EqualTo(Black));
        }

        /// <summary>
        /// A colour monitor shows the text under graphics violet, green and white, and the text of text mode
        /// white: only in text mode the board leaves the colour burst out of the signal (J. Sather,
        /// "Understanding the Apple II", page 8-5, and "Understanding the Apple IIe", chapter 8).
        /// </summary>
        [TestCase(AppleIIModel.AppleII)]
        [TestCase(AppleIIModel.AppleIIPlus)]
        [TestCase(AppleIIModel.AppleIIe)]
        public void TextUnderGraphics_HasColoredEdges_AndTextModeHasNot(AppleIIModel model)
        {
            AppleIIMachine machine = AppleIIBasic.Create(model);
            for (uint a = 0x0400; a < 0x0800; a++) machine.Bus.WriteMemory(a, 0xC9);     // I
            machine.Bus.ReadMemory(0xC053);

            machine.Bus.ReadMemory(0xC050);
            GoTo(machine, 0, 0);
            GoTo(machine, 0, 0);
            Assert.That(ColorsOfTheLastTextRow(machine), Does.Contain(0xFFDD22DDu), "purple");
            Assert.That(ColorsOfTheLastTextRow(machine), Does.Contain(0xFF11DD00u), "green");

            machine.Bus.ReadMemory(0xC051);
            GoTo(machine, 0, 0);
            Assert.That(ColorsOfTheLastTextRow(machine), Is.EquivalentTo(new[] { Black, 0xFFFFFFFF }));
        }

        /// <summary>
        /// "Apples with Revision 0 boards can generate only four colors in the High-Resolution Graphics mode: black,
        /// white, violet, and green. The high bit of each byte ... is ignored", and "text characters ... appear
        /// tinted or with colored fringes" (Apple II Reference Manual, page 26).
        /// </summary>
        [Test]
        public void Revision0_HasFourColors_AndColoredEdgesOnAllText()
        {
            AppleIIOriginalMachine machine = new AppleIIOriginalMachine();
            for (uint a = 0x0400; a < 0x0800; a++) machine.Bus.WriteMemory(a, 0xC9);     // I
            machine.Memory.MainRam[0x2000] = 0x81;
            machine.Bus.ReadMemory(0xC057);
            machine.Bus.ReadMemory(0xC050);
            machine.Video.RenderFrame();
            Assert.That(Dot(machine, 1, 0), Is.EqualTo(0xFF2222FFu), "blue on the later boards");

            machine.ConfigureFromArgs(new[] { "--board=0" });
            machine.Video.RenderFrame();
            Assert.That(Dot(machine, 1, 0), Is.EqualTo(0xFFDD22DDu), "violet");
            machine.Bus.ReadMemory(0xC051);
            machine.Video.RenderFrame();
            Assert.That(ColorsOfTheLastTextRow(machine), Does.Contain(0xFFDD22DDu));

            machine.ConfigureFromArgs(new[] { "--board=1" });
            machine.Video.RenderFrame();
            Assert.That(ColorsOfTheLastTextRow(machine), Does.Not.Contain(0xFFDD22DDu));
            Assert.That(() => machine.ConfigureFromArgs(new[] { "--board=2" }), Throws.ArgumentException);
        }

        /// <summary>
        /// A read that nothing answers gives the byte the display reads in that cycle, also in the blank cycles
        /// (Sather, "Understanding the Apple II", chapter 5: "Reading Video Data From a Program" and the maps of
        /// the scanned memory; "Understanding the Apple IIe", appendix, "Differences": the //e reads the shown page
        /// in the blank cycles, a ][ $1000 above it).
        /// </summary>
        [TestCase(AppleIIModel.AppleIIPlus, 0, 25, 0x0400)]
        [TestCase(AppleIIModel.AppleIIPlus, 0, 64, 0x0427)]
        [TestCase(AppleIIModel.AppleIIPlus, 8, 25, 0x0480)]
        [TestCase(AppleIIModel.AppleIIPlus, 64, 30, 0x042D)]
        [TestCase(AppleIIModel.AppleIIPlus, 0, 24, 0x147F)]
        [TestCase(AppleIIModel.AppleIIPlus, 0, 0, 0x1468)]
        [TestCase(AppleIIModel.AppleIIPlus, 0, 1, 0x1468)]
        [TestCase(AppleIIModel.AppleIIPlus, 192, 25, 0x0478)]
        [TestCase(AppleIIModel.AppleIIPlus, 256, 25, 0x07F8)]
        [TestCase(AppleIIModel.AppleIIe, 0, 25, 0x0400)]
        [TestCase(AppleIIModel.AppleIIe, 0, 24, 0x047F)]
        public void AnAddressThatNothingAnswers_ReadsTheByteOfTheDisplay(AppleIIModel model, int line, int cycle, int address)
        {
            AppleIIMachine machine = AppleIIBasic.Create(model);
            machine.Memory.MainRam[address] = 0x5A;
            GoTo(machine, line, cycle);

            Assert.That(machine.Bus.ReadMemory(0xC051), Is.EqualTo(0x5A), "a switch of the display");
            Assert.That(machine.Bus.ReadMemory(0xC0D0), Is.EqualTo(0x5A), "an empty slot");
            Assert.That(machine.Bus.ReadMemory(0xC061), Is.EqualTo(0x5A), "a button that is not pressed: bit 7 is 0");
        }

        /// <summary>The same in high resolution: page 1, line 1, and the text rows of mixed mode.</summary>
        [TestCase(1, 25, 0x2400)]
        [TestCase(159, 64, 0x3DF7)]
        [TestCase(160, 25, 0x0650)]
        public void InHighResolution_TheByteOfTheDisplayIsOfThatPage(int line, int cycle, int address)
        {
            AppleIIMachine machine = AppleIIBasic.Create(AppleIIModel.AppleIIPlus);
            machine.Bus.ReadMemory(0xC050);
            machine.Bus.ReadMemory(0xC053);
            machine.Bus.ReadMemory(0xC057);
            machine.Memory.MainRam[address] = 0x5A;
            GoTo(machine, line, cycle);

            Assert.That(machine.Bus.ReadMemory(0xC058), Is.EqualTo(0x5A));
        }

        /// <summary>On a //e the character of the keyboard is in the low bits of $C010-$C01F.</summary>
        [Test]
        public void StatusOfTheIIe_HasTheKeyboardCharacterInTheLowBits()
        {
            AppleIIMachine machine = AppleIIBasic.Create(AppleIIModel.AppleIIe);
            machine.Keyboard.SetKeyboardInput((byte)'Q');

            Assert.That(machine.Bus.ReadMemory(0xC01A), Is.EqualTo(0x80 | 'Q'), "text is on");
            Assert.That(machine.Bus.ReadMemory(0xC01B), Is.EqualTo('Q'), "mixed is off");
        }

        private static System.Collections.Generic.HashSet<uint> ColorsOfTheLastTextRow(AppleIIMachine machine)
        {
            var colors = new System.Collections.Generic.HashSet<uint>();
            for (int y = 184; y < 192; y++)
            {
                for (int x = 0; x < 560; x++) colors.Add(Dot(machine, x, y));
            }
            return colors;
        }
    }
}
