//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Measures how long the 8563 takes for one frame of an 80 by 25 text screen. Run by hand, in
    /// Release; it prints numbers and has no limit to pass.
    /// </summary>
    [TestFixture]
    public class Vdc8563SpeedTests
    {
        private const int Frames = 300;

        /// <summary>
        /// A full text screen, drawn frame after frame.
        /// </summary>
        [Test, Explicit("Timing, run by hand in Release")]
        public void TextFrame([Values] bool useAttributes)
        {
            Vdc8563Bench bench = new Vdc8563Bench(65536);
            bench.ProgramScreen(80, 25, 8, useAttributes, 0xF0);
            bench.OpenMemory(Vdc8563Bench.ScreenBase);
            for (int i = 0; i < 2000; i++)
            {
                bench.WriteNext(i);
            }

            bench.OpenMemory(Vdc8563Bench.AttributeBase);
            for (int i = 0; i < 2000; i++)
            {
                bench.WriteNext(i * 7);
            }

            bench.OpenMemory(Vdc8563Bench.CharacterBase);
            for (int i = 0; i < 8192; i++)
            {
                bench.WriteNext(i * 31);
            }

            uint sum = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                Stopwatch time = Stopwatch.StartNew();
                for (int frame = 0; frame < Frames; frame++)
                {
                    bench.Poke(Vdc8563Bench.ScreenBase, frame);
                    bench.RunFrame();
                    sum += bench.Chip.GetDisplayBuffer()![frame];
                }

                time.Stop();
                if (pass == 1)
                {
                    TestContext.Out.WriteLine("VDC text frame, attributes " + useAttributes + ": "
                        + (time.Elapsed.TotalMicroseconds / Frames).ToString("F1") + " us each (sum " + sum + ")");
                }
            }

            Assert.That(bench.Chip.GetDisplayBuffer(), Is.Not.Null);
        }
    }
}
