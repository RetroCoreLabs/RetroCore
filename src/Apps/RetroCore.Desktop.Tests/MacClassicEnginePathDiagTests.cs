//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Threading;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Hosting;
using RetroCore.Machines.MacClassic;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Two runs of the same machine disagreed and I never explained why.
    ///
    /// <para><c>MachineFramePublishTests</c> reports MacClassic publishing ZERO frames in thirty
    /// seconds. <c>MacClassicRomDiagTests</c> attached the same machine to the same engine and saw
    /// frames within three. A measurement that contradicts itself is worth less than no
    /// measurement, so this walks the exact failing path with instrumentation at each step.</para>
    ///
    /// <para>Key question: is the engine RUNNING the machine at all? The machine lights pixels
    /// after about two million instructions when driven directly — well under a second of engine
    /// time — so a blank buffer after several seconds means the run loop is not executing it,
    /// rather than the video being slow.</para>
    /// </summary>
    [TestFixture]
    [Category("Diagnostic")]
    [NonParallelizable]
    public class MacClassicEnginePathDiagTests
    {
        /// <summary>Count pixels with any colour in them.</summary>
        /// <param name="frame">ARGB frame.</param>
        /// <returns>Number of lit pixels.</returns>
        private static int CountLit(uint[]? frame)
        {
            if (frame == null) return -1;
            int n = 0;
            for (int i = 0; i < frame.Length; i++)
            {
                if ((frame[i] & 0x00FFFFFFu) != 0) n++;
            }
            return n;
        }

        [Test]
        public void PollTightlyWithoutTouchingTheMachineBuffer()
        {
            // Same setup as WalkTheExactPublishTestPath, but polling the exchange the way
            // MachineFramePublishTests does - every 5 ms, and WITHOUT reading the machine own
            // buffer in between. That read is the only difference between the run that works and
            // the run that reports nothing.
            MacClassicMachine machine = new MacClassicMachine();
            MachineSession session = new MachineSession(factory: _ => machine);
            session.Attach(new MachineCatalogueEntry { Id = "macclassic", DisplayName = "MacClassic" });

            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            engine.Start();
            try
            {
                int frames = 0;
                Stopwatch clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 8000)
                {
                    if (engine.Frames.TryConsume(out uint[]? buffer, out int w, out int h) && buffer != null)
                    {
                        frames++;
                        if (frames == 1)
                        {
                            TestContext.Out.WriteLine("tight poll: first frame at " + clock.ElapsedMilliseconds
                                + "ms  " + w + "x" + h + "  lit=" + CountLit(buffer));
                        }
                    }
                    else
                    {
                        Thread.Sleep(5);
                    }
                }

                TestContext.Out.WriteLine("tight poll: " + frames + " frames in 8000ms; RunState=" + machine.RunState);
            }
            finally
            {
                engine.Stop();
            }

            Assert.Pass("Report written to the test output.");
        }

        [Test]
        public void WalkTheExactPublishTestPath()
        {
            MacClassicMachine machine = new MacClassicMachine();

            TestContext.Out.WriteLine("--- before session attach");
            TestContext.Out.WriteLine("  IsRomLoaded = " + machine.IsRomLoaded);
            TestContext.Out.WriteLine("  RunState    = " + machine.RunState);

            MachineSession session = new MachineSession(factory: _ => machine);
            session.Attach(new MachineCatalogueEntry { Id = "macclassic", DisplayName = "MacClassic" });

            TestContext.Out.WriteLine("--- after session attach (this is where the ROM load happens)");
            TestContext.Out.WriteLine("  IsRomLoaded = " + machine.IsRomLoaded);
            TestContext.Out.WriteLine("  RunState    = " + machine.RunState);

            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);

            TestContext.Out.WriteLine("--- after engine attach");
            TestContext.Out.WriteLine("  ActiveDisplay = " + (engine.ActiveDisplay == null ? "NULL" : engine.ActiveDisplay.Name));
            TestContext.Out.WriteLine("  HasNotice     = " + engine.HasNotice);
            if (engine.HasNotice) TestContext.Out.WriteLine("  notice: " + engine.NoticeText);

            engine.Start();
            try
            {
                // Watch the machine's OWN buffer, not the exchange. If this lights, the engine is
                // executing the machine and the fault is in publication. If it stays dark, the run
                // loop is not executing it at all.
                Stopwatch clock = Stopwatch.StartNew();
                for (int i = 0; i < 10; i++)
                {
                    Thread.Sleep(500);

                    uint[]? own = machine.Video.GetDisplayBuffer();
                    bool consumed = engine.Frames.TryConsume(out uint[]? published, out int w, out int h);

                    TestContext.Out.WriteLine("t=" + clock.ElapsedMilliseconds + "ms"
                        + "  RunState=" + machine.RunState
                        + "  machineBufferLit=" + CountLit(own)
                        + "  exchangeGaveFrame=" + consumed
                        + (consumed ? " (" + w + "x" + h + " lit=" + CountLit(published) + ")" : string.Empty));
                }
            }
            finally
            {
                engine.Stop();
            }

            Assert.Pass("Report written to the test output.");
        }
    }
}
