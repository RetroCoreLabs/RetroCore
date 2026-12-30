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
            AppleIIMachine machine = new AppleIIMachine(model);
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
            AppleIIMachine machine = new AppleIIMachine(model);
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
