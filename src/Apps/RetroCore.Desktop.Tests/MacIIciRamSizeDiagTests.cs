//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Text;
using System.Threading;

using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Hosting;
using RetroCore.Machines.MacIIci;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Diagnostic: which RAM sizes still let the Mac IIci paint its desktop.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this is being asked</b></para>
    /// The machine defaults to 2 MB and its configuration file says larger sizes stall. The real
    /// Mac IIci takes up to 128 MB — MAME's own driver offers 4M/8M/16M/32M/48M/64M/128M — so the
    /// question is what this emulator can actually carry.
    ///
    /// <para><b>Why not the milestone harness</b></para>
    /// The milestone diagnostic single-steps and stops at the same place for 2 MB as for 8 MB, so
    /// it cannot tell the two apart and cannot answer this. Painting the desktop is the criterion
    /// that matters and the one already used to say the machine works, so it is the one used here.
    ///
    /// <para>Sizes that are not a power of two are deliberately not asked about: real IIci banks
    /// are filled with matched SIMMs, and 3 / 5 / 6 MB are configurations the hardware cannot
    /// have.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class MacIIciRamSizeDiagTests
    {
        /// <summary>How long to wait for a lit frame at each size.</summary>
        private const int WaitMilliseconds = 40_000;

        /// <summary>
        /// Counts non-black pixels in a frame.
        /// </summary>
        /// <param name="buffer">The frame.</param>
        /// <param name="count">Pixels to inspect.</param>
        /// <returns>How many pixels are not black.</returns>
        private static int CountLit(uint[] buffer, int count)
        {
            int lit = 0;
            for (int i = 0; i < count && i < buffer.Length; i++)
            {
                if ((buffer[i] & 0x00FFFFFFu) != 0u) lit++;
            }
            return lit;
        }

        /// <summary>
        /// Runs one machine and reports the brightest frame it managed.
        /// </summary>
        /// <param name="megabytes">RAM size to configure.</param>
        /// <param name="notice">Set when the engine painted a failure notice rather than video.</param>
        /// <returns>The highest lit-pixel count seen, or -1 when nothing was published.</returns>
        private static int BestLitAt(uint megabytes, out bool notice)
        {
            MacIIciMachine machine = new MacIIciMachine(
                new MacIIciMachineConfig { RamBytes = megabytes * 1024u * 1024u });

            // THROUGH THE SESSION, always. The session is what loads a deferred ROM and re-latches
            // the reset vector; attaching straight to the engine leaves the machine running on a
            // zeroed bus. The first version of this diagnostic skipped it and reported a crash
            // notice for EVERY size including 2 MB - which is known to paint, and is how the
            // mistake was caught.
            MachineSession session = new MachineSession(factory: _ => machine);
            session.Attach(new MachineCatalogueEntry
            {
                Id = "MacIIci",
                DisplayName = "MacIIci",
            });

            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                int best = -1;
                Stopwatch clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < WaitMilliseconds)
                {
                    if (engine.Frames.TryConsume(out uint[]? buffer, out int w, out int h) && buffer != null)
                    {
                        int lit = CountLit(buffer, w * h);
                        if (lit > best) best = lit;
                        if (best > 0) break;
                    }
                    else
                    {
                        Thread.Sleep(5);
                    }
                }

                notice = engine.HasNotice;
                return best;
            }
            finally
            {
                engine.Stop();
            }
        }

        /// <summary>
        /// The machine's default RAM size still paints the desktop.
        /// </summary>
        /// <remarks>
        /// The default was raised from 2 MB to 8 MB on 10 September 2026 because 8 MB was measured
        /// to work and the file recommending 2 MB was out of date. This is what stops that rotting
        /// back: if a future change breaks the larger size, the failure should say so here rather
        /// than wait for somebody to notice a machine that will not start.
        /// </remarks>
        [Test]
        public void TheDefaultRamSize_StillPaintsTheDesktop()
        {
            uint defaultMegabytes = new MacIIciMachineConfig().RamBytes / (1024u * 1024u);

            Assert.That(defaultMegabytes, Is.EqualTo(8u),
                "the Mac IIci default RAM size is expected to be 8 MB, the largest measured to "
                + "paint; 16 MB and above paint nothing (the 24-bit addressing limit).");

            int lit = BestLitAt(defaultMegabytes, out bool notice);

            Assert.That(notice, Is.False,
                "the engine raised a notice, so what was painted is the host reporting a failure "
                + "rather than the machine drawing.");
            Assert.That(lit, Is.GreaterThan(0),
                "the Mac IIci painted nothing at its default " + defaultMegabytes + " MB.");
        }

        /// <summary>
        /// Reports whether each supported RAM size still paints.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — reports which Mac IIci RAM sizes still paint the desktop.")]
        public void EachSupportedRamSize_ReportsWhetherItStillPaints()
        {
            uint[] sizesMb = { 2u, 4u, 8u, 16u, 32u, 64u, 128u };

            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine).Append("Mac IIci — desktop paint by RAM size")
                  .Append(Environment.NewLine);

            for (int i = 0; i < sizesMb.Length; i++)
            {
                int lit;
                bool notice;
                string outcome;
                try
                {
                    lit = BestLitAt(sizesMb[i], out notice);
                    outcome = lit > 0
                        ? (notice ? "notice frame (host reporting a failure), lit=" + lit
                                  : "PAINTS, lit=" + lit)
                        : "nothing painted";
                }
                catch (Exception ex)
                {
                    outcome = "threw " + ex.GetType().Name + ": " + ex.Message;
                }

                report.Append("  ").Append(sizesMb[i].ToString().PadLeft(4)).Append(" MB : ")
                      .Append(outcome).Append(Environment.NewLine);
                TestContext.Progress.WriteLine(sizesMb[i] + " MB -> " + outcome);
            }

            TestContext.Out.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }
    }
}
