//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VICII;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>The <c>video-chip</c> option of the C64Machine: the 6569 or the 8565 of the C64C.</summary>
    [TestFixture]
    public class C64VideoChipOptionTests
    {
        private const uint BorderColour = 0xD020;
        private const uint RasterHigh = 0xD011;
        private const uint RasterLine = 0xD012;
        private const int Green = 5;
        private const int LightGrey = 15;

        /// <summary>
        /// The 8565 shows a light grey dot where a colour is written, the 6569 does not, and the choice can
        /// be taken back while the machine runs.
        /// </summary>
        [Test]
        public void Choice_DecidesWhetherAWriteShowsAGreyDot()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            Assert.That(GreyDotsOfOneWrite(c64), Is.Zero, "a new machine has the 6569");
            c64.ConfigureFromArgs(new[] { "--video-chip=8565" });
            Assert.That(GreyDotsOfOneWrite(c64), Is.EqualTo(1));
            c64.Reset();
            Assert.That(GreyDotsOfOneWrite(c64), Is.EqualTo(1), "a reset does not change the chip");
            c64.ConfigureFromArgs(new[] { "--video-chip=6569" });
            Assert.That(GreyDotsOfOneWrite(c64), Is.Zero);
        }

        /// <summary>Any other name is refused with a message that lists the two.</summary>
        [Test]
        public void UnknownName_IsRefused()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            ArgumentException? refused = Assert.Throws<ArgumentException>(() => c64.ConfigureFromArgs(new[] { "--video-chip=8580" }));
            Assert.That(refused!.Message, Does.Contain("6569").And.Contain("8565"));
        }

        // Writes the border colour once in the middle of a frame, and counts the grey dots in that frame.
        private static int GreyDotsOfOneWrite(C64Machine c64)
        {
            const int Clocks = 63;
            const int Lines = 312;
            c64.Poke(BorderColour, Green);
            RunFor(c64, 2 * Clocks * Lines);        // two whole pictures without a write
            while (IsInLine40(c64))
            {
                c64.Cpu.ExecuteOne();
            }
            while (!IsInLine40(c64))        // in the upper border
            {
                c64.Cpu.ExecuteOne();
            }
            RunFor(c64, 30);                        // about the middle of the line
            c64.Poke(BorderColour, Green);
            RunFor(c64, 10 * Clocks);

            uint[] picture = c64.Framebuffer!;
            int grey = 0;
            for (int i = 0; i < picture.Length; i++)
            {
                grey += (picture[i] & 0xFFFFFF) == (Vic2Palette.Colors[LightGrey] & 0xFFFFFF) ? 1 : 0;
            }
            return grey;
        }

        // Line 296 has the same low 8 bits; bit 7 of $D011 is the ninth.
        private static bool IsInLine40(C64Machine c64) => c64.Peek(RasterLine) == 40 && (c64.Peek(RasterHigh) & 0x80) == 0;

        private static void RunFor(C64Machine c64, long clocks)
        {
            long tick = c64.DeviceScheduler!.CurrentTick + clocks;
            while (c64.DeviceScheduler!.CurrentTick < tick)
            {
                c64.Cpu.ExecuteOne();
            }
        }
    }
}
