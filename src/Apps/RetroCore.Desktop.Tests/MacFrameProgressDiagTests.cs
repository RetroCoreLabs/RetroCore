//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Watches a machine's published frames over a long run and reports when pixels first light.
    ///
    /// <para>The first measurement showed MacIIci publishing a 640x480 frame with ZERO lit pixels
    /// after 14.7 s. That is consistent with two very different stories: the machine is stuck and
    /// will never draw, or it is simply mid-POST and a black screen is correct at that moment. Only
    /// watching for longer separates them, so this reports the progression instead of sampling
    /// once.</para>
    /// </summary>
    /// <remarks>
    /// Diagnostic, deliberately slow — excluded from the normal suite by the <c>Diagnostic</c>
    /// category so it never adds a minute to every run. Run it explicitly with
    /// <c>--filter "TestCategory=Diagnostic"</c>.
    /// </remarks>
    [TestFixture]
    [Category("Diagnostic")]
    [Explicit("Long-running boot observation; run on demand, not in the normal suite.")]
    [NonParallelizable]
    public class MacFrameProgressDiagTests
    {
        /// <summary>Total wall-clock budget for one observation.</summary>
        private const int RunMilliseconds = 90000;

        /// <summary>Count pixels with any colour in them.</summary>
        /// <param name="frame">ARGB frame.</param>
        /// <param name="count">How many pixels of the frame are meaningful.</param>
        /// <returns>Number of lit pixels.</returns>
        private static int CountLit(uint[] frame, int count)
        {
            int n = 0;
            for (int i = 0; i < count && i < frame.Length; i++)
            {
                if ((frame[i] & 0x00FFFFFFu) != 0) n++;
            }
            return n;
        }

        /// <summary>Drive a machine and log every change in its lit-pixel count.</summary>
        /// <param name="name">Machine label.</param>
        /// <param name="machine">The machine to run.</param>
        private static void Watch(string name, MachineBase machine)
        {
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            machine.Reset();
            engine.Start();

            try
            {
                Stopwatch clock = Stopwatch.StartNew();
                int frames = 0;
                int lastLit = -1;

                while (clock.ElapsedMilliseconds < RunMilliseconds)
                {
                    if (engine.Frames.TryConsume(out uint[]? buffer, out int width, out int height)
                        && buffer != null)
                    {
                        frames++;
                        int lit = CountLit(buffer, width * height);

                        // Only log transitions — a per-frame log would bury the one moment that
                        // matters under thousands of identical lines.
                        if (lit != lastLit)
                        {
                            TestContext.Out.WriteLine(name + "  t=" + clock.ElapsedMilliseconds
                                + "ms  frame#" + frames + "  " + width + "x" + height
                                + "  lit=" + lit);
                            lastLit = lit;
                        }
                    }
                    else
                    {
                        Thread.Sleep(5);
                    }
                }

                TestContext.Out.WriteLine(name + "  TOTAL frames published in "
                    + RunMilliseconds + "ms: " + frames + "  final lit=" + lastLit);
            }
            finally
            {
                engine.Stop();
            }
        }

        [Test]
        public void WatchMacIIci()
        {
            Watch("MacIIci", new RetroCore.Machines.MacIIci.MacIIciMachine());
            Assert.Pass("Progression written to the test output.");
        }

        [Test]
        public void WatchMacClassic()
        {
            Watch("MacClassic", new RetroCore.Machines.MacClassic.MacClassicMachine());
            Assert.Pass("Progression written to the test output.");
        }

        [Test]
        public void WatchSun2()
        {
            // The Sun-2 holds no PROM bytes of its own: say plainly which file is missing before the
            // machine is built with an empty PROM.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Sun2.Sun2Machine));
            Watch("Sun2", new RetroCore.Machines.Sun2.Sun2Machine());
            Assert.Pass("Progression written to the test output.");
        }
    }
}
