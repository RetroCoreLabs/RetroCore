//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Shows how long one colour clock of Denise takes on this computer. It has no limit to pass: the
    /// numbers are for comparing two builds, run after each other.
    /// </summary>
    [TestFixture]
    [Explicit("Speed numbers for comparing two builds.")]
    public class DeniseSpriteSpeedTests
    {
        private const int Clocks = 313 * 227 * 60;

        [TestCase(0x0200, false, TestName = "Speed_EmptyScreen")]
        [TestCase(0x4200, false, TestName = "Speed_LowResolution4Planes")]
        [TestCase(0xC200, false, TestName = "Speed_HighResolution4Planes")]
        [TestCase(0xC200, true, TestName = "Speed_HighResolution4Planes_8SpritesOnEveryLine")]
        public void OneColourClock(int control, bool sprites)
        {
            ChipSet set = new ChipSet();
            for (int i = 0x10000; i < 0x70000; i++) set.Ram[i] = (byte)(i * 37);
            for (int i = 0; i < 6; i++) set.SetPointer(AmigaRegister.BPL1PTH + (i * 4), 0x10000);
            bool high = (control & 0x8000) != 0;
            set.Set(AmigaRegister.BPLCON0, control);
            set.Set(AmigaRegister.BPLCON2, 0x24);
            set.Set(AmigaRegister.DIWSTRT, 0x2C81);
            set.Set(AmigaRegister.DIWSTOP, 0x2CC1);
            set.Set(AmigaRegister.DDFSTRT, high ? 0x3C : 0x38);
            set.Set(AmigaRegister.DDFSTOP, high ? 0xD4 : 0xD0);
            set.Set(AmigaRegister.DMACON, 0x8300);
            for (int i = 0; sprites && i < 8; i++)
            {
                set.Set(AmigaRegister.SPR0POS + (i * 8), 0x50 + (i * 16));
                set.Set(AmigaRegister.SPR0POS + (i * 8) + 6, 0x5555);
                set.Set(AmigaRegister.SPR0POS + (i * 8) + 4, 0xAAAA);
            }

            Run(set, Clocks, withDenise: true);
            double best = double.MaxValue;
            for (int round = 0; round < 7; round++)
            {
                double both = Run(set, Clocks, withDenise: true);
                double agnus = Run(set, Clocks, withDenise: false);
                if (both - agnus < best) best = both - agnus;
            }
            TestContext.Out.WriteLine($"Denise: {best:F2} ns for one colour clock, {best * 3.546895 / 10:F2} % of real time");
        }

        private static double Run(ChipSet set, int clocks, bool withDenise)
        {
            Stopwatch watch = Stopwatch.StartNew();
            for (int i = 0; i < clocks; i++)
            {
                set.Agnus.Tick();
                if (withDenise) set.Denise.Tick();
            }
            return watch.Elapsed.TotalMilliseconds * 1_000_000 / clocks;
        }
    }
}
