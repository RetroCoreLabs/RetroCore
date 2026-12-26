//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Power cycle (<see cref="Sun3Machine.ColdReset"/>) and reset
    /// (<see cref="Sun3Machine.Reset"/>) after the PROM has booted once. The
    /// console is on ttya so the PROM's text can be read directly.
    /// </summary>
    [TestFixture]
    public sealed class Sun3_60ResetTests
    {
        /// <summary>Instructions allowed for the PROM to get from reset to its banner.</summary>
        private const long BannerBudget = 150_000_000L;

        /// <summary>The banner line every Sun-3/60 power-on prints.</summary>
        private const string Banner = "Sun Workstation, Model Sun-3/60";

        /// <summary>
        /// A power cycle after a full PROM boot must run the PROM from the start
        /// again and print its banner a second time.
        /// </summary>
        [Test]
        public void ColdReset_AfterPromBoot_PrintsBannerAgain()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            Assert.That(machine.TryApplyDisplayMode("serial-a"), Is.True);
            StringBuilder ttya = Capture(machine);

            Assert.That(RunUntilCount(machine, ttya, Banner, 1), Is.True,
                "first boot never printed the banner. ttya:\n" + ttya);

            machine.ColdReset();

            Assert.That(RunUntilCount(machine, ttya, Banner, 2), Is.True,
                "after a power cycle the PROM did not print its banner again. PC=0x"
                + machine.M68K.State.PC.ToString("X8") + " ttya:\n" + ttya);
        }

        /// <summary>
        /// A reset after a full PROM boot must run the PROM again. Records the
        /// ttya text after the reset in the test output.
        /// </summary>
        [Test]
        public void Reset_AfterPromBoot_PrintsBannerAgain()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            Assert.That(machine.TryApplyDisplayMode("serial-a"), Is.True);
            StringBuilder ttya = Capture(machine);

            Assert.That(RunUntilCount(machine, ttya, Banner, 1), Is.True,
                "first boot never printed the banner. ttya:\n" + ttya);
            int before = ttya.Length;

            machine.Reset();

            bool again = RunUntilCount(machine, ttya, Banner, 2);
            TestContext.Out.WriteLine("ttya after Reset:\n" + ttya.ToString(before, ttya.Length - before));
            Assert.That(again, Is.True,
                "after Reset the PROM did not print its banner again. PC=0x"
                + machine.M68K.State.PC.ToString("X8"));
        }

        /// <summary>
        /// The PROM image must survive a power cycle: the bytes the CPU fetches
        /// at the PROM's own address are the PROM image, not cleared memory.
        /// </summary>
        [Test]
        public void ColdReset_KeepsThePromImage()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            byte[] prom = Sun3TestFixtureFactory.PromBytes;
            uint promBase = machine.Config.PromBase;

            machine.ColdReset();

            RetroCore.SystemBus.SystemBus bus = machine.M68K.State.PhysicalBus!;
            for (int i = 0; i < 64; i++)
            {
                Assert.That(bus.ReadPhysical(promBase + (uint)i, Sun3Machine.SpaceObmem), Is.EqualTo(prom[i]),
                    "PROM byte " + i + " after a power cycle");
            }
        }

        /// <summary>Count non-overlapping occurrences of <paramref name="what"/> in <paramref name="sb"/>.</summary>
        private static int CountOf(StringBuilder sb, string what)
        {
            string s = sb.ToString();
            int n = 0;
            int at = s.IndexOf(what, System.StringComparison.Ordinal);
            while (at >= 0)
            {
                n++;
                at = s.IndexOf(what, at + what.Length, System.StringComparison.Ordinal);
            }
            return n;
        }

        private static StringBuilder Capture(Sun3Machine machine)
        {
            StringBuilder ttya = new StringBuilder(8192);
            machine.SccConsole.OnChannelATransmit += raw =>
            {
                byte b = (byte)(raw & 0x7F);
                if (b == (byte)'\n' || (b >= 0x20 && b < 0x7F)) ttya.Append((char)b);
            };
            return ttya;
        }

        private static bool RunUntilCount(Sun3Machine machine, StringBuilder ttya, string what, int count)
        {
            long retired = 0;
            while (retired < BannerBudget)
            {
                long n = machine.Run(65536);
                retired += n;
                if (n == 0 || machine.M68K.State.HaltedFlag != 0) return false;
                if (CountOf(ttya, what) >= count) return true;
            }
            return false;
        }
    }
}
