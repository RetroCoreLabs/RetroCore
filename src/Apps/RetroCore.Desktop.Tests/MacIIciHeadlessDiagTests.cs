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
using RetroCore.Abstractions.Chips;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Machines.MacIIci;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Runs the Mac IIci with NO window and NO audio device, to explain two symptoms Ronny saw in
    /// the SDL demo: a horrible noise, and no display.
    ///
    /// <para>Headless is the right instrument here. The noise is almost certainly the ASC startup
    /// chord being over-produced — a guest that spins waiting for the chord emulates faster than
    /// real time, generates far more than 44 100 samples per wall-clock second, and the surplus is
    /// dropped on a full ring and decimated into a buzz. That ratio is measurable without ever
    /// opening an audio device, and measuring it costs Ronny no noise.</para>
    /// </summary>
    [TestFixture]
    [Category("Diagnostic")]
    [NonParallelizable]
    public class MacIIciHeadlessDiagTests
    {
        /// <summary>Nominal host sample rate the SDL demo opens.</summary>
        private const double HostSampleRate = 44100.0;

        /// <summary>Count pixels with any colour in them.</summary>
        /// <param name="frame">ARGB frame.</param>
        /// <returns>Number of lit pixels, or -1 when there is no frame.</returns>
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
        public void MeasureDisplayAndAudioProductionWithNoDeviceOpen()
        {
            MacIIciMachine machine = new MacIIciMachine();

            // Through the shared session, so the deferred ROM load happens exactly as in a host.
            MachineSession session = new MachineSession(factory: _ => machine);
            session.Attach(new MachineCatalogueEntry { Id = "macIIci", DisplayName = "Mac IIci" });
            TestContext.Out.WriteLine("IsRomLoaded after session attach: " + machine.IsRomLoaded);

            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);

            TestContext.Out.WriteLine("ActiveDisplay: "
                + (engine.ActiveDisplay == null ? "NULL" : engine.ActiveDisplay.Name)
                + "   HasNotice=" + engine.HasNotice);
            if (engine.HasNotice) TestContext.Out.WriteLine("notice: " + engine.NoticeText);

            IAudioStatistics? audio = (machine as IAudioMachine)?.Mixer as IAudioStatistics;
            TestContext.Out.WriteLine("audio statistics: " + (audio == null ? "NOT AVAILABLE" : "available"));

            engine.Start();
            try
            {
                Stopwatch clock = Stopwatch.StartNew();
                long previousSamples = 0;

                for (int step = 0; step < 10; step++)
                {
                    Thread.Sleep(2000);

                    double wall = clock.Elapsed.TotalSeconds;

                    // Read BOTH: the chip directly, and the exchange a host actually consumes.
                    // These disagreed once already today, and the exchange is what the user sees.
                    int litChip = CountLit(machine.Display?.GetDisplayBuffer());
                    int litExchange = engine.Frames.TryConsume(out uint[]? published, out _, out _)
                        ? CountLit(published)
                        : -1;
                    string lit = "chip=" + litChip + " exchange=" + litExchange;

                    string audioText;
                    if (audio == null)
                    {
                        audioText = "n/a";
                    }
                    else
                    {
                        long generated = audio.SamplesGenerated;
                        double emulatedSeconds = generated / HostSampleRate;
                        double ratio = wall > 0 ? emulatedSeconds / wall : 0;

                        audioText = "generated=" + generated
                            + "  emulatedAudioSec=" + emulatedSeconds.ToString("F1")
                            + "  ratio=" + ratio.ToString("F2") + "x real time"
                            + "  buffered=" + audio.BufferedSamples
                            + "  overruns=" + audio.OverrunCount;
                        previousSamples = generated;
                    }

                    TestContext.Out.WriteLine("t=" + wall.ToString("F1") + "s  lit=" + lit
                        + "  " + audioText);
                }

                TestContext.Out.WriteLine("final samples: " + previousSamples);
            }
            finally
            {
                engine.Stop();
            }

            Assert.Pass("Report written to the test output.");
        }
    }
}
