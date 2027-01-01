//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Measures how long the uPD7002 takes for a tick, converting without a stop, and for a read of its
    /// status. Run by hand, in Release; it prints numbers and has no limit to pass.
    /// </summary>
    [TestFixture]
    public class Upd7002AdcSpeedTests
    {
        private const int Rounds = 50_000_000;

        /// <summary>
        /// Ticks with a new 8-bit conversion started at each end.
        /// </summary>
        [Test, Explicit("Timing, run by hand in Release")]
        public void Tick()
        {
            Upd7002Adc adc = Upd7002Adc.ForModelB();
            int ends = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                Stopwatch time = Stopwatch.StartNew();
                for (int i = 0; i < Rounds; i++)
                {
                    if (!adc.Converting)
                    {
                        adc.WriteByte(0xFEC0, (byte)(ends & 3));
                        ends++;
                    }

                    adc.Tick();
                }

                time.Stop();
                if (pass == 1)
                {
                    TestContext.Out.WriteLine("ADC tick: " + (time.Elapsed.TotalNanoseconds / Rounds).ToString("F2") + " ns each");
                }
            }

            Assert.That(ends, Is.EqualTo(2 * Rounds / 4_000));
        }

        /// <summary>
        /// Reads of the status register.
        /// </summary>
        [Test, Explicit("Timing, run by hand in Release")]
        public void ReadStatus()
        {
            Upd7002Adc adc = Upd7002Adc.ForModelB();
            long sum = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                Stopwatch time = Stopwatch.StartNew();
                for (int i = 0; i < Rounds; i++)
                {
                    sum += adc.ReadByte(0xFEC0);
                }

                time.Stop();
                if (pass == 1)
                {
                    TestContext.Out.WriteLine("ADC status read: " + (time.Elapsed.TotalNanoseconds / Rounds).ToString("F2") + " ns each");
                }
            }

            Assert.That(sum, Is.EqualTo(2L * Rounds * 0x40));
        }
    }
}
