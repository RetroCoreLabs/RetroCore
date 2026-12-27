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
    /// Measures what a colour clock costs on this PC, silent and with four channels playing. Run by hand.
    /// </summary>
    [TestFixture]
    [Explicit("A measurement for people to read, not a check.")]
    public class PaulaSoundSpeedTests
    {
        private const int Clocks = 35_468_950;

        [TestCase(0, 0)]
        [TestCase(4, 428)]
        [TestCase(4, 124)]
        [TestCase(4, 1)]
        public void CostOfOneColourClock(int channels, int period)
        {
            ChipSet set = new ChipSet();
            for (int i = 0; i < channels; i++)
            {
                int at = AmigaRegister.AUD0LCH + (i * 0x10);
                set.SetPointer(at, 0x1000);
                set.Set(at + 4, 0x100);
                set.Set(at + 6, period);
                set.Set(at + 8, 64);
            }
            set.Set(AmigaRegister.DMACON, 0x8200 | ((1 << channels) - 1));
            set.Clock(100_000);
            double paula = double.MaxValue;
            double all = double.MaxValue;
            for (int run = 0; run < 5; run++)
            {
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < Clocks / 10; i++) set.Paula.Tick();
                paula = System.Math.Min(paula, Stopwatch.GetElapsedTime(start).TotalNanoseconds / (Clocks / 10));
                start = Stopwatch.GetTimestamp();
                set.Clock(Clocks / 10);
                all = System.Math.Min(all, Stopwatch.GetElapsedTime(start).TotalNanoseconds / (Clocks / 10));
            }
            TestContext.Out.WriteLine($"{channels} channels, period {period}: Paula {paula:F2} ns, three chips {all:F2} ns a colour clock (281.9 ns in the machine)");
        }
    }
}
