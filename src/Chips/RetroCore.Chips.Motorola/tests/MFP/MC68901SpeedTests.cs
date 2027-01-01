//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using NUnit.Framework;
using RetroCore.Chips.Motorola.MFP.MC68901;

namespace RetroCore.Chips.Motorola.Tests.MFP
{
    /// <summary>
    /// Measures how long the MC68901 takes for an edge on a port pin and for an edge on timer B's
    /// input. Run by hand, in Release; it prints numbers and has no limit to pass.
    /// </summary>
    [TestFixture]
    public class MC68901SpeedTests
    {
        private const uint BaseAddress = 0xFFFA00;
        private const int Rounds = 20_000_000;

        private static void Report(string what, long edges, Stopwatch time, int sum)
        {
            TestContext.Out.WriteLine(what + ": " + (time.Elapsed.TotalNanoseconds / edges).ToString("F2") + " ns each (sum " + sum + ")");
            Assert.That(time.ElapsedTicks, Is.GreaterThan(0));
        }

        /// <summary>
        /// A falling and a rising edge on pin 4, with its interrupt off, or on with the pending bit
        /// cleared each time.
        /// </summary>
        [Test, Explicit("Timing, run by hand in Release")]
        public void PinEdge([Values] bool isInterruptOn)
        {
            MC68901MFP mfp = new MC68901MFP(BaseAddress, 0x40, "TestMFP");
            if (isInterruptOn)
            {
                mfp.WriteByte(BaseAddress + 0x09, 0x40);
                mfp.WriteByte(BaseAddress + 0x15, 0x40);
            }

            for (int pass = 0; pass < 2; pass++)
            {
                Stopwatch time = Stopwatch.StartNew();
                for (int i = 0; i < Rounds; i++)
                {
                    mfp.SetPortLineInput(4, true);
                    mfp.SetPortLineInput(4, false);
                    if (isInterruptOn)
                    {
                        mfp.WriteByte(BaseAddress + 0x0D, 0xBF);
                    }
                }

                time.Stop();
                if (pass == 1)
                {
                    Report("MFP pin edge, interrupt " + isInterruptOn, 2L * Rounds, time, mfp.ReadByte(BaseAddress + 0x0D));
                }
            }
        }

        /// <summary>
        /// Edges on timer B's input in event count mode, from a count of 200.
        /// </summary>
        [Test, Explicit("Timing, run by hand in Release")]
        public void TimerBEdge()
        {
            MC68901MFP mfp = new MC68901MFP(BaseAddress, 0x40, "TestMFP");
            mfp.WriteByte(BaseAddress + 0x21, 200);
            mfp.WriteByte(BaseAddress + 0x1B, 0x08);
            for (int pass = 0; pass < 2; pass++)
            {
                Stopwatch time = Stopwatch.StartNew();
                for (int i = 0; i < Rounds; i++)
                {
                    mfp.TimerInputB(true);
                    mfp.TimerInputB(false);
                }

                time.Stop();
                if (pass == 1)
                {
                    Report("MFP timer B edge", 2L * Rounds, time, mfp.ReadByte(BaseAddress + 0x21));
                }
            }
        }
    }
}
