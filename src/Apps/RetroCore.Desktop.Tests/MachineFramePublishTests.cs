//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Does a machine actually paint something, driven the way a front end drives it?
    ///
    /// <para>Attaches through the shared <see cref="MachineSession"/> — NOT straight to the engine —
    /// because the session is what loads a deferred ROM, and skipping it was itself the bug that
    /// made these machines look broken. Then runs the real engine and reads its frame exchange, the
    /// same hand-off the Avalonia control consumes.</para>
    ///
    /// <para>The bar is LIT PIXELS, not merely a frame. A frame arriving proves very little: a
    /// machine running garbage still publishes black rectangles at sixty hertz, and since the engine
    /// learned to paint an on-screen notice, a machine that crashes on its first instruction also
    /// publishes a frame — the notice explaining that it crashed. Both would sail through an
    /// any-frame check while the user still sees nothing they wanted.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineFramePublishTests
    {
        /// <summary>
        /// How long to wait for a lit frame.
        /// </summary>
        /// <remarks>
        /// Generous on purpose. The Mac IIci genuinely boots System 7 to its desktop before it
        /// draws anything, which has been measured between 9 and 17 seconds on an idle box and
        /// over 30 under load - a tighter budget makes this test fail for machine speed rather
        /// than for the thing it is checking. It costs nothing when a machine passes, and the one
        /// machine that fails here (Sun2) fails in milliseconds.
        /// </remarks>
        private const int WaitMilliseconds = 90000;

        /// <summary>Count pixels with any colour in them.</summary>
        /// <param name="frame">ARGB frame.</param>
        /// <param name="count">Meaningful pixel count.</param>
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

        /// <summary>Attach through the shared session, run, and watch for a lit frame.</summary>
        /// <param name="name">Machine label for the report.</param>
        /// <param name="machine">The machine to drive.</param>
        /// <returns>Highest lit-pixel count seen; 0 if frames arrived but all were black; -1 if none arrived.</returns>
        private static int BestLit(string name, MachineBase machine, out bool notice)
        {
            // Through the session: this is what loads a deferred ROM and re-latches the reset
            // vector. Attaching straight to the engine skips it and the machine runs on a zeroed
            // bus — which is exactly how this whole investigation started.
            MachineSession session = new MachineSession(factory: _ => machine);
            session.Attach(new MachineCatalogueEntry { Id = name, DisplayName = name });

            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                int best = -1;
                int frames = 0;
                Stopwatch clock = Stopwatch.StartNew();

                while (clock.ElapsedMilliseconds < WaitMilliseconds)
                {
                    if (engine.Frames.TryConsume(out uint[]? buffer, out int w, out int h) && buffer != null)
                    {
                        frames++;
                        int lit = CountLit(buffer, w * h);
                        if (lit > best) best = lit;
                        if (best > 0)
                        {
                            notice = engine.HasNotice;
                            TestContext.Out.WriteLine(name + ": lit after " + clock.ElapsedMilliseconds
                                + " ms, frame #" + frames + ", " + w + "x" + h + ", lit=" + lit);
                            return best;
                        }
                    }
                    else
                    {
                        Thread.Sleep(5);
                    }
                }

                notice = engine.HasNotice;
                TestContext.Out.WriteLine(name + ": " + frames + " frames in " + WaitMilliseconds
                    + " ms, best lit = " + best
                    + (engine.HasNotice ? "   (engine raised a notice: "
                        + engine.NoticeText.Replace(Environment.NewLine, " | ") + ")" : string.Empty));
                return best;
            }
            finally
            {
                engine.Stop();
            }
        }

        [Test]
        public void MacIIci_PaintsItsDesktop()
        {
            int lit = BestLit("MacIIci", new RetroCore.Machines.MacIIci.MacIIciMachine(), out bool notice);

            Assert.That(notice, Is.False,
                "The engine raised a notice, so what was painted is the host explaining a failure, "
                + "not the machine drawing.");
            Assert.That(lit, Is.GreaterThan(0),
                "The Mac IIci painted nothing. It is expected to reach its dithered grey desktop "
                + "(about half of 640x480 lit) once the shared session has loaded its ROM.");
        }

        [Test]
        public void MacClassic_PaintsSomething()
        {
            // NO LONGER FAILING, and the note that said it was has been removed rather than left to
            // mislead. Measured 11 September 2026: MacClassic paints its 512x342 framebuffer with
            // 58 368 lit pixels inside about a second, with the ROM loaded through the session and
            // no notice raised. Its own package is 71/71 green.
            //
            // The old note read "executes its full instruction budget without throwing and simply
            // never brings its video up, cause still unknown". Whatever that was, it is fixed - it
            // was still being quoted as a known defect months later, which is the cost of leaving a
            // stale comment in place.
            int lit = BestLit("MacClassic", new RetroCore.Machines.MacClassic.MacClassicMachine(), out bool notice);

            Assert.That(notice, Is.False, "A notice frame is the host talking, not the machine.");
            Assert.That(lit, Is.GreaterThan(0),
                "MacClassic painted nothing. Known-broken and unexplained: it runs without faulting "
                + "but never publishes a lit frame.");
        }

        [Test]
        public void Sun2_PaintsSomething()
        {
            // ALSO NO LONGER FAILING. The old note said Sun-2 published only the engine's crash
            // notice at 640x350 rather than real video, and warned that counting it would turn "the
            // host correctly reported a failure" into "the machine works". That warning was right
            // and is worth keeping in mind - it is exactly the trap the Mac IIci ROM test fell into.
            //
            // But it no longer applies here: measured 11 September 2026, Sun-2 publishes its real
            // bwtwo framebuffer at 1152x900 with 1 036 800 lit pixels and no notice. The distinction
            // is the frame GEOMETRY - 640x350 is the notice screen, 1152x900 is the machine.
            // The Sun-2 holds no PROM bytes of its own: say plainly which file is missing before the
            // machine is built with an empty PROM.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Sun2.Sun2Machine));
            int lit = BestLit("Sun2", new RetroCore.Machines.Sun2.Sun2Machine(), out bool notice);

            Assert.That(notice, Is.False,
                "What was painted is the engine's crash notice, not Sun-2 video.");
            Assert.That(lit, Is.GreaterThan(0),
                "Sun2 painted nothing. Tracked in PORT-STATUS.md as Boot blocked: the Sun2MMU "
                + "BootMode toggle is missing, so the boot PROM is never mapped at address 0.");
        }
    }
}
