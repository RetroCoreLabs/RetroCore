//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Blitter: Amiga Hardware Reference Manual, chapter 6. The expected words are worked out by hand
    /// or taken from the manual's examples.
    /// </summary>
    [TestFixture]
    public class BlitterTests
    {
        private const uint A = 0x1000;
        private const uint B = 0x2000;
        private const uint C = 0x3000;
        private const uint D = 0x4000;
        private const int BlitterOn = 0x8240;

        private static ChipSet Ready(int control0, int control1)
        {
            ChipSet set = new ChipSet();
            set.Set(AmigaRegister.DMACON, BlitterOn);
            set.Set(AmigaRegister.BLTCON0, control0);
            set.Set(AmigaRegister.BLTCON1, control1);
            set.Set(AmigaRegister.BLTAFWM, 0xFFFF);
            set.Set(AmigaRegister.BLTALWM, 0xFFFF);
            for (int modulo = AmigaRegister.BLTCMOD; modulo <= AmigaRegister.BLTDMOD; modulo += 2) set.Set(modulo, 0);
            set.SetPointer(AmigaRegister.BLTAPTH, A);
            set.SetPointer(AmigaRegister.BLTBPTH, B);
            set.SetPointer(AmigaRegister.BLTCPTH, C);
            set.SetPointer(AmigaRegister.BLTDPTH, D);
            return set;
        }

        private static int Go(ChipSet set, int width, int height)
        {
            set.RunTo(50, 20);
            set.Set(AmigaRegister.BLTSIZE, (height << 6) | width);
            int clocks = 0;
            while ((set.Get(AmigaRegister.DMACONR) & 0x4000) != 0)
            {
                set.Clock();
                clocks++;
                Assert.That(clocks, Is.LessThan(100000), "the blit never ended");
            }
            set.Clock(4);
            return clocks;
        }

        [Test]
        public void Copy_WithModulo_MovesOnlyTheBlock()
        {
            ChipSet set = Ready(0x09F0, 0);
            set.Set(AmigaRegister.BLTAMOD, 4);
            set.Set(AmigaRegister.BLTDMOD, 2);
            set.Poke(A, 1, 2, 3, 4, 5, 6, 7, 8);
            Go(set, 2, 2);
            Assert.That(new[] { set.Peek(D), set.Peek(D + 2), set.Peek(D + 4), set.Peek(D + 6), set.Peek(D + 8), set.Peek(D + 10) },
                Is.EqualTo(new[] { 1, 2, 0, 5, 6, 0 }));
            Assert.That(set.Get(AmigaRegister.INTREQR) & 0x40, Is.EqualTo(0x40), "interrupt asked for");
            Assert.That(set.Get(AmigaRegister.DMACONR) & 0x2000, Is.Zero, "not all bits were zero");
        }

        [Test]
        public void EveryLogicFunction_CombinesABC()
        {
            const int a = 0xF0F0, b = 0xCCCC, c = 0xAAAA;
            for (int function = 0; function < 256; function++)
            {
                ChipSet set = Ready(0x0F00 | function, 0);
                set.Poke(A, a);
                set.Poke(B, b);
                set.Poke(C, c);
                Go(set, 1, 1);
                int expected = 0;
                for (int bit = 0; bit < 16; bit++)
                {
                    int index = (((a >> bit) & 1) << 2) | (((b >> bit) & 1) << 1) | ((c >> bit) & 1);
                    expected |= ((function >> index) & 1) << bit;
                }
                Assert.That(set.Peek(D), Is.EqualTo(expected), $"function {function:X2}");
                Assert.That((set.Get(AmigaRegister.DMACONR) & 0x2000) != 0, Is.EqualTo(expected == 0), "zero flag");
            }
        }

        [Test]
        public void Masks_CutFirstAndLastWordOfARow()
        {
            ChipSet set = Ready(0x09F0, 0);
            set.Set(AmigaRegister.BLTAFWM, 0x00FF);
            set.Set(AmigaRegister.BLTALWM, 0xF000);
            set.Poke(A, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF);
            Go(set, 3, 1);
            Assert.That(new[] { set.Peek(D), set.Peek(D + 2), set.Peek(D + 4) }, Is.EqualTo(new[] { 0x00FF, 0xFFFF, 0xF000 }));
        }

        [Test]
        public void Shift_CarriesIntoTheNextWord()
        {
            ChipSet set = Ready(0x49F0, 0);
            set.Poke(A, 0x1234, 0x5678);
            Go(set, 2, 1);
            Assert.That(new[] { set.Peek(D), set.Peek(D + 2) }, Is.EqualTo(new[] { 0x0123, 0x4567 }));
        }

        [Test]
        public void Descending_ShiftsLeftAndGoesDown()
        {
            ChipSet set = Ready(0x49F0, 2);
            set.SetPointer(AmigaRegister.BLTAPTH, A + 2);
            set.SetPointer(AmigaRegister.BLTDPTH, D + 2);
            set.Poke(A, 0x1234, 0x5678);
            Go(set, 2, 1);
            Assert.That(new[] { set.Peek(D), set.Peek(D + 2) }, Is.EqualTo(new[] { 0x2345, 0x6780 }));
        }

        // The four examples of the manual, "Area Fill Mode".
        [TestCase(0x0A, 0x3C18)]
        [TestCase(0x0E, 0xE7FF)]
        [TestCase(0x12, 0x1C08)]
        [TestCase(0x16, 0xE3F7)]
        public void Fill_GivesTheManualsExamples(int control1, int expected)
        {
            ChipSet set = Ready(0x09F0, control1);
            set.Poke(A, 0x2418);
            Go(set, 1, 1);
            Assert.That(set.Peek(D), Is.EqualTo(expected));
        }

        // Manual, "Blitter Speed": 2 memory cycles for a word with A and D, 4 with all channels; two
        // cycles go by at the start.
        [TestCase(0x09F0, 2)]
        [TestCase(0x0DF0, 3)]
        [TestCase(0x0BF0, 3)]
        [TestCase(0x0FF0, 4)]
        public void Words_TakeTheCyclesOfTheirChannels(int control0, int cycles)
        {
            ChipSet set = Ready(control0, 0);
            int clocks = Go(set, 10, 4);
            Assert.That(clocks, Is.EqualTo(2 + (40 * cycles)));
        }

        // Directions as in the manual's table of octants: how far x and y go, and the code of
        // BLTCON1 bits 4-2.
        [TestCase(9, -4, 6)]
        [TestCase(4, -9, 1)]
        [TestCase(-4, -9, 3)]
        [TestCase(-9, -4, 7)]
        [TestCase(-9, 4, 5)]
        [TestCase(-4, 9, 2)]
        [TestCase(4, 9, 0)]
        [TestCase(9, 4, 4)]
        public void Line_TouchesTheRightDots_InEachOctant(int dx, int dy, int octant)
        {
            const int rowBytes = 8;
            const int x1 = 30, y1 = 20;
            int longWay = Math.Max(Math.Abs(dx), Math.Abs(dy));
            int shortWay = Math.Min(Math.Abs(dx), Math.Abs(dy));
            int error = (4 * shortWay) - (2 * longWay);
            ChipSet set = Ready(((x1 & 15) << 12) | 0x0BCA, (octant << 2) | 1 | (error < 0 ? 0x40 : 0));
            uint first = D + (uint)((y1 * rowBytes) + ((x1 >> 4) * 2));
            set.Set(AmigaRegister.BLTADAT, 0x8000);
            set.Set(AmigaRegister.BLTBDAT, 0xFFFF);
            set.Set(AmigaRegister.BLTAMOD, 4 * (shortWay - longWay));
            set.Set(AmigaRegister.BLTBMOD, 4 * shortWay);
            set.Set(AmigaRegister.BLTCMOD, rowBytes);
            set.Set(AmigaRegister.BLTDMOD, rowBytes);
            set.Set(AmigaRegister.BLTAPTL, error & 0xFFFF);
            set.SetPointer(AmigaRegister.BLTCPTH, first);
            set.SetPointer(AmigaRegister.BLTDPTH, first);
            int clocks = Go(set, 2, longWay + 1);

            int dots = 0;
            for (int y = 0; y < 48; y++)
            {
                for (int x = 0; x < rowBytes * 8; x++)
                {
                    if ((set.Ram[D + (y * rowBytes) + (x >> 3)] & (0x80 >> (x & 7))) == 0) continue;
                    dots++;
                    // Every dot lies within half a dot of the true line.
                    double along = Math.Abs(dx) > Math.Abs(dy) ? (double)(x - x1) / dx : (double)(y - y1) / dy;
                    Assert.That(along, Is.InRange(0.0, 1.0), $"dot {x},{y}");
                    double off = Math.Abs(dx) > Math.Abs(dy) ? y - y1 - (along * dy) : x - x1 - (along * dx);
                    Assert.That(Math.Abs(off), Is.LessThanOrEqualTo(0.5001), $"dot {x},{y}");
                }
            }
            Assert.That(dots, Is.EqualTo(longWay + 1));
            Assert.That(clocks, Is.EqualTo(2 + (4 * (longWay + 1))), "8 ticks, four memory cycles, for a dot");
        }

        [Test]
        public void Processor_GetsASlotAfterThreeLost_UnlessTheBlitterComesFirst()
        {
            Assert.That(LongestWait(0), Is.EqualTo(3));
            Assert.That(LongestWait(0x8400), Is.GreaterThan(50));
        }

        private static int LongestWait(int extraDma)
        {
            ChipSet set = Ready(0x0FF0, 0);
            if (extraDma != 0) set.Set(AmigaRegister.DMACON, extraDma);
            set.RunTo(50, 20);
            set.Set(AmigaRegister.BLTSIZE, (10 << 6) | 10);
            set.Clock(8);
            int longest = 0;
            int waiting = 0;
            for (int i = 0; i < 150; i++)
            {
                set.Clock();
                if (set.Agnus.TryTakeSlot()) waiting = 0;
                else waiting++;
                longest = Math.Max(longest, waiting);
            }
            return longest;
        }
    }
}
