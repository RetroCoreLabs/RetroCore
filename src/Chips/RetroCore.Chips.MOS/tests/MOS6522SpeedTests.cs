//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Measures how long a 6522 takes for port accesses and for its clock. Run by hand, in Release; it
    /// prints numbers and has no limit to pass.
    /// </summary>
    [TestFixture]
    public class MOS6522SpeedTests
    {
        private const int Rounds = 20_000_000;

        private static MOS6522VIA NewChip()
        {
            MOS6522VIA via = new MOS6522VIA("via-speed");
            via.SetAddressRange(0x0000, 0x000F);
            via.Reset();
            via.WriteByte(0x2, 0xFF);
            via.WriteByte(0x3, 0xF0);
            return via;
        }

        private static void Report(string what, long accesses, Stopwatch time, int sum)
        {
            TestContext.Out.WriteLine(what + ": " + (time.Elapsed.TotalNanoseconds / accesses).ToString("F2") + " ns each (sum " + sum + ")");
            Assert.That(time.ElapsedTicks, Is.GreaterThan(0));
        }

        /// <summary>
        /// One write and one read of each port in a round, in the given control mode.
        /// </summary>
        /// <param name="peripheralControl">
        /// The byte for the Peripheral Control Register.
        /// </param>
        [Test, Explicit("Timing, run by hand in Release")]
        public void PortAccess([Values(0x00, 0x88, 0xAA)] int peripheralControl)
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(0xC, (byte)peripheralControl);
            int sum = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                Stopwatch time = Stopwatch.StartNew();
                for (int i = 0; i < Rounds; i++)
                {
                    via.WriteByte(0x0, (byte)i);
                    via.WriteByte(0x1, (byte)(i >> 3));
                    sum += via.ReadByte(0x0);
                    sum += via.ReadByte(0x1);
                }

                time.Stop();
                if (pass == 1)
                {
                    Report("VIA port access, PCR $" + peripheralControl.ToString("X2"), 4L * Rounds, time, sum);
                }
            }
        }

        /// <summary>
        /// The clock with timer 1 running free.
        /// </summary>
        [Test, Explicit("Timing, run by hand in Release")]
        public void Clock()
        {
            MOS6522VIA via = NewChip();
            via.WriteByte(0xB, 0x40);
            via.WriteByte(0x4, 0x00);
            via.WriteByte(0x5, 0x10);
            for (int pass = 0; pass < 2; pass++)
            {
                Stopwatch time = Stopwatch.StartNew();
                for (int i = 0; i < Rounds; i++)
                {
                    via.Tick();
                }

                time.Stop();
                if (pass == 1)
                {
                    Report("VIA clock", Rounds, time, via.ReadByte(0x4));
                }
            }
        }
    }
}
