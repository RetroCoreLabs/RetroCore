//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Hosting;
using RetroCore.Machines.MacIIci;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The Mac IIci ships no embedded ROM: it must be loaded AFTER construction, and the CPU reset
    /// vector re-latched afterwards. retrocore-cli does both in its machine-attach handler. Nothing in
    /// the shared host layer or the Avalonia UI does either.
    ///
    /// <para>That is why the machine that works in the SDL demo shows a black window everywhere
    /// else: it attaches with an empty ROM region, the 68030 resets onto a zeroed bus, and it runs
    /// garbage forever. These tests hold both halves of the comparison so the difference cannot
    /// quietly come back.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MacRomLoadOnAttachTests
    {
        /// <summary>Where the SDL demo looks for the Mac ROMs, and therefore where these tests do.</summary>
        /// <returns>The machine-family ROM root.</returns>
        private static string MacRomRoot()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "Macintosh");
        }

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

        /// <summary>Run a machine through the engine and return the best lit-pixel count seen.</summary>
        /// <param name="machine">The machine to drive.</param>
        /// <param name="milliseconds">How long to watch.</param>
        /// <returns>The highest lit-pixel count observed, or -1 when no frame arrived at all.</returns>
        private static int BestLit(MacIIciMachine machine, int milliseconds)
        {
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                int best = -1;
                Stopwatch clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < milliseconds)
                {
                    if (engine.Frames.TryConsume(out uint[]? buffer, out int w, out int h) && buffer != null)
                    {
                        // SKIP A NOTICE FRAME. The engine paints its own screen when it stops a
                        // machine, and counting that as "the machine drew something" is a category
                        // error: it is the host explaining a failure, not the guest producing video.
                        //
                        // Measured 11 September 2026. A ROM-less Mac IIci is slow enough to trip the
                        // 2000 ms watchdog, which published two notice screens at 640x350 - 80 cols
                        // x 8 px by 25 rows x 14 px - carrying 5069 and 4212 lit pixels. This method
                        // returns on the first lit frame, so it caught whichever it saw and reported
                        // it as the machine drawing, which is why the failure number wandered
                        // between about 4200 and 5100. The IIci framebuffer is 640x480; it was never
                        // Mac video at all.
                        //
                        // The sibling BestLit in MachineFramePublishTests has always had this guard.
                        // This copy did not, and that omission was the whole defect.
                        if (engine.HasNotice)
                        {
                            continue;
                        }

                        int lit = CountLit(buffer, w * h);
                        if (lit > best) best = lit;
                        if (best > 0) break;
                    }
                    else
                    {
                        Thread.Sleep(5);
                    }
                }

                return best;
            }
            finally
            {
                engine.Stop();
            }
        }

        [Test]
        public void ConstructionAloneStillLeavesTheMacWithoutARom()
        {
            // The premise of the whole problem: the ROM cannot come from the constructor, so
            // something else has to supply it. Stated as a test so the next assertion means
            // something — if this ever fails, the deferred-ROM machinery is no longer needed here.
            MacIIciMachine machine = new MacIIciMachine();

            Assert.That(machine.IsRomLoaded, Is.False,
                "A freshly constructed Mac IIci ships no ROM; that is why the shared attach path "
                + "has to load one.");
        }

        [Test]
        public void AttachingThroughTheSharedSessionLoadsTheRom()
        {
            // The fix, at the layer every front end goes through. Before this, only retrocore-cli
            // loaded the ROM — in a hand-written handler that named the Mac IIci by type — so the
            // machine booted there and nowhere else.
            MacIIciMachine machine = new MacIIciMachine();
            MachineSession session = new MachineSession(factory: _ => machine);

            session.Attach(new MachineCatalogueEntry { Id = "maciici", DisplayName = "Mac IIci" });

            Assert.That(machine.IsRomLoaded, Is.True,
                "Attaching through the shared session did not load the ROM, so every host except "
                + "the SDL demo still gets a machine running garbage off a zeroed bus. (If the ROM "
                + "is simply absent from this box, the failure is environmental — check "
                + MacRomRoot() + "\\Roms.)");
        }

        [Test]
        public void AMachineWithNoDeferredRomIsUntouched()
        {
            // The hook must be inert for the overwhelming majority of machines, which resolve their
            // ROMs in the constructor and would be harmed by a second load or an extra reset.
            object plain = new object();
            MachineSession session = new MachineSession(factory: _ => plain);

            Assert.DoesNotThrow(() =>
                session.Attach(new MachineCatalogueEntry { Id = "plain", DisplayName = "Plain" }),
                "A machine that does not declare IDeferredRomMachine must pass straight through.");
            Assert.That(session.Current, Is.SameAs(plain));
        }

        [Test]
        public void WithoutItsRom_TheMacRunsGarbageAndPaintsNothing()
        {
            MacIIciMachine machine = new MacIIciMachine();
            machine.Reset();

            int lit = BestLit(machine, 20000);
            TestContext.Out.WriteLine("no ROM: best lit = " + lit);

            Assert.That(lit, Is.LessThanOrEqualTo(0),
                "Unexpectedly drew something with no ROM loaded — the premise of this comparison is wrong.");
        }

        [Test]
        public void WithItsRomLoadedAndReLatched_TheMacActuallyDraws()
        {
            string root = MacRomRoot();

            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(root))
            {
                Assert.Fail("No Mac IIci ROM found under " + root + "\\Roms. This test needs the "
                    + "same ROM the SDL demo loads; it is not asserting anything without it.");
            }

            // The re-latch matters: the 68030 reset vector only resolves into the ROM mirror once
            // the bytes are installed. retrocore-cli calls Reset() here for exactly this reason.
            machine.Reset();

            int lit = BestLit(machine, 60000);
            TestContext.Out.WriteLine("ROM loaded: best lit = " + lit);

            Assert.That(lit, Is.GreaterThan(0),
                "Even with its ROM loaded and the reset vector re-latched, the Mac painted nothing — "
                + "so the missing ROM load is NOT the whole story and something else is also wrong.");
        }
    }
}
