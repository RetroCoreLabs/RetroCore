//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The acceptance test for the standing goal: every machine with a display must put a picture
    /// on the screen <b>through the Avalonia host</b>.
    ///
    /// <para>It began as the Macintoshes plus Sun-2 and Sun-3, and was widened on 2026-09-05 to
    /// every machine in the catalogue that declares a display. Machines with no display — the
    /// console-only and bare-CPU harnesses — are deliberately absent, because a black frame is
    /// their correct output.</para>
    ///
    /// <para>Not through the engine in isolation, and not through retrocore-cli — through
    /// <see cref="RetroCoreHost"/>, which is what the Avalonia UI actually builds: the shared
    /// command stack, <c>MachineSession</c> (deferred ROM load), console auto-attach, and
    /// <c>EmulationEngine</c>. Those are a different code path from the SDL demo's own run loop,
    /// and every "works in one host, not the other" bug so far has lived in that gap.</para>
    ///
    /// <para>The bar is a PICTURE reaching the frame exchange: either enough pixels differing
    /// from the frame's dominant colour, or a picture that moves. A machine that raises a host
    /// notice fails regardless, because a notice means the host is explaining a failure rather
    /// than the machine drawing.</para>
    ///
    /// <para>What this gate does NOT prove is that a machine BOOTED. It stops at the first frame
    /// that qualifies, which for a slow machine is the start of its boot and not the end: the
    /// Atari ST passes at about 1 second on a white screen and only reaches the GEM desktop at
    /// 26 seconds.</para>
    ///
    /// <para>Machines that cannot yet boot are left FAILING on purpose rather than skipped, so the
    /// gap stays visible. Each failure message says what is known about why.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class AvaloniaHostMachineBootTests
    {
        /// <summary>Wall-clock budget per machine. The Mac IIci genuinely needs ~16 s to draw.</summary>
        private const int BudgetMilliseconds = 90000;

        // A machine slower than the real one on this PC gets the same patience in its own time: the
        // watch goes on past the budget until the machine has lived this long. The OpenBIOS Sun-4m
        // draws its first pixel at 6.9 s of its time, after 587 million instructions.
        private const long MachineMilliseconds = 10000;

        // The machine's time must move on; when it stands still this long, the machine hangs.
        private const long StandstillMilliseconds = 30000;

        /// <summary>How long a machine must have been running before a frame is allowed to count.</summary>
        /// <remarks>
        /// The very first published frame can be power-on RAM garbage, which is structured enough
        /// to look like a picture while proving only that the framebuffer exists. Measured
        /// 2026-09-05: every Apple II variant publishes 19 200 non-modal pixels at 0 ms and then
        /// settles within half a second to its real screen — a blinking cursor, 114 to 127 pixels.
        /// Ignoring the opening moment means a machine whose CPU never ran cannot pass on the
        /// contents of uninitialised memory.
        /// </remarks>
        private const int SettleMilliseconds = 1000;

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

        /// <summary>Largest number of distinct colours tracked when looking for the modal colour.</summary>
        /// <remarks>
        /// A frame carrying more distinct colours than this is self-evidently not a uniform field,
        /// so the scan stops early and reports content rather than growing a table.
        /// </remarks>
        private const int MaxTrackedColours = 48;

        /// <summary>
        /// Pixels that must differ from the frame's most common colour before it counts as content.
        /// </summary>
        /// <remarks>
        /// One 8x8 character cell. Chosen from measurement, not taste: a booted Apple IIe sitting
        /// at its prompt shows a blinking cursor and NOTHING else, which is 114 to 127 pixels. Any
        /// floor above that throws a working machine away.
        /// </remarks>
        private const int MinNonModalPixels = 64;

        /// <summary>
        /// Counts pixels whose colour differs from the frame's most common colour.
        /// </summary>
        /// <param name="frame">ARGB frame.</param>
        /// <param name="count">Meaningful pixel count.</param>
        /// <returns>
        /// Number of pixels not sharing the modal colour. Zero for a uniform field of any colour.
        /// </returns>
        /// <remarks>
        /// <para><b>Why the modal colour and not lit-versus-dark</b></para>
        /// The earlier check required 500 pixels lit AND 500 dark, where "lit" meant any non-black
        /// pixel. That silently assumed every machine draws light on black, which is true of the
        /// Macs, the Suns and the TDV-2215 — the only machines this gate covered — and false in
        /// both directions elsewhere. Measured 2026-09-05:
        ///  - a booted C64 fills all 106 624 pixels with non-black colour, because its background
        ///    is blue. It read as a uniform field and would have been rejected.
        ///  - a booted Apple IIe shows 127 lit pixels, a blinking cursor. Under the 500 floor it
        ///    would have been rejected too.
        /// Counting pixels that differ from whatever colour dominates the frame needs no
        /// assumption about palette or polarity. A uniform field scores zero whatever colour it
        /// is, which is the property the gate actually wants.
        /// </remarks>
        private static int CountNonModal(uint[] frame, int count)
        {
            if (count <= 0) return 0;
            if (count > frame.Length) count = frame.Length;

            Span<uint> colours = stackalloc uint[MaxTrackedColours];
            Span<int> tally = stackalloc int[MaxTrackedColours];
            int distinct = 0;

            // Framebuffers are long runs of one colour, so remembering the last match makes the
            // common pixel a single comparison instead of a scan.
            int lastHit = -1;

            for (int i = 0; i < count; i++)
            {
                uint c = frame[i] & 0x00FFFFFFu;

                if (lastHit >= 0 && colours[lastHit] == c)
                {
                    tally[lastHit]++;
                    continue;
                }

                int found = -1;
                for (int k = 0; k < distinct; k++)
                {
                    if (colours[k] == c) { found = k; break; }
                }

                if (found < 0)
                {
                    // More colours than the table holds means a rich picture. Nothing uniform can
                    // reach this point, so report content without finishing the count.
                    if (distinct >= MaxTrackedColours) return count;
                    found = distinct++;
                    colours[found] = c;
                    tally[found] = 0;
                }

                tally[found]++;
                lastHit = found;
            }

            int best = 0;
            for (int k = 0; k < distinct; k++)
            {
                if (tally[k] > best) best = tally[k];
            }

            return count - best;
        }

        /// <summary>
        /// Does this frame carry real content, rather than being a uniform field?
        /// </summary>
        /// <param name="nonModal">Pixels differing from the frame's most common colour.</param>
        /// <param name="pixels">Total pixels in the frame.</param>
        /// <returns>
        /// True when enough pixels differ from the dominant colour to be a picture.
        /// </returns>
        /// <remarks>
        /// <para><b>Four versions of this check, three of them wrong. Keep the history.</b></para>
        /// Each wrong version looked reasonable and quietly threw away a working machine:
        ///  - <c>lit greater than 0</c> passed mac128, mac512, macse and sun3 on a solid WHITE
        ///    screen, which is as meaningless as a solid black one.
        ///  - a 2 to 98 percent lit RATIO then failed the Sun-3, which had genuinely booted: its
        ///    PROM banner is dark text on a white ground, so only 1 percent of the screen is dark.
        ///  - counting 500 pixels of BOTH polarities was symmetric but still assumed a black
        ///    background, because "lit" meant non-black. It rejected a booted C64 (background
        ///    blue, so 89 percent of pixels are "lit" and it reads as uniform), a booted Apple IIe
        ///    (127 lit pixels, a cursor) and a booted Commodore LCD (100 percent lit).
        /// <para>The rule now is the modal colour: pixels that differ from whatever colour
        /// dominates the frame. It assumes nothing about palette or polarity, and a uniform field
        /// scores zero whatever colour it is.</para>
        /// <para>The caller ALSO accepts a picture that moves, which covers the one case this
        /// count cannot reach: a correct screen too sparse to clear the bar, such as the TDV-2215
        /// sitting at an 8-pixel blinking cursor.</para>
        /// </remarks>
        private static bool HasContent(int nonModal, int pixels)
        {
            if (pixels <= 0 || nonModal < 0) return false;
            return nonModal >= MinNonModalPixels;
        }

        /// <summary>What driving a machine through the Avalonia host produced.</summary>
        private struct Outcome
        {
            /// <summary>Highest lit-pixel count seen, 0 if only black frames, -1 if no frame at all.</summary>
            public int Lit;

            /// <summary>Total pixels in the frame, for judging the lit RATIO.</summary>
            public int Pixels;

            /// <summary>Pixels differing from the frame's most common colour, in the best frame seen.</summary>
            public int NonModal;

            /// <summary>Whether the picture CHANGED between frames after the settle window.</summary>
            public bool Changed;

            /// <summary>Instructions the CPU retired while the machine was watched.</summary>
            public long Instructions;

            /// <summary>Whether the machine answered when it was asked for that number.</summary>
            public bool Answered;

            /// <summary>Whether a frame carrying real content arrived, or the picture moved.</summary>
            public bool Content;

            /// <summary>Whether the host put a notice up instead of machine output.</summary>
            public bool Notice;

            /// <summary>The notice text, when there was one.</summary>
            public string NoticeText;

            /// <summary>Lines the command surface emitted, joined.</summary>
            public string Output;

            /// <summary>Milliseconds until the first lit frame.</summary>
            public long Milliseconds;
        }

        // How long the machine has lived in its own time; 0 for one without a scheduler. Read while it
        // runs: a value of a moment ago will do.
        private static long MachineTimeMilliseconds(RetroCoreHost host)
        {
            RetroCore.Machines.Base.Scheduler.DeviceScheduler? scheduler = host.Engine.CurrentMachine?.DeviceScheduler;
            return scheduler == null ? 0 : scheduler.CurrentTime.Nanoseconds / 1_000_000;
        }

        /// <summary>Start a machine through the Avalonia host and watch for a lit frame.</summary>
        /// <param name="machineId">Catalogue id, e.g. <c>macclassic</c>.</param>
        /// <returns>What happened.</returns>
        private static Outcome Drive(string machineId)
        {
            return Drive(machineId, BudgetMilliseconds);
        }

        /// <summary>Start a machine through the Avalonia host and watch for a lit frame.</summary>
        /// <param name="machineId">Catalogue id, e.g. <c>macclassic</c>.</param>
        /// <param name="budgetMilliseconds">
        /// Wall-clock budget to wait for content. The survey below uses a shorter one: it is
        /// triaging many machines, not judging any single one.
        /// </param>
        /// <returns>What happened.</returns>
        private static Outcome Drive(string machineId, int budgetMilliseconds)
        {
            // No MCP listener, no background services — a test must not bind a port.
            RetroCoreHost.SuppressBackgroundServices = true;

            Outcome result = default;
            result.Lit = -1;
            result.NoticeText = string.Empty;

            List<string> lines = new List<string>();
            RetroCoreHost host = new RetroCoreHost();
            void Capture(string line, bool isError) => lines.Add(line);
            host.Output.LineEmitted += Capture;

            try
            {
                host.RunCommand("machine.start " + machineId);

                Stopwatch clock = Stopwatch.StartNew();

                // Previous frame's fingerprint, for spotting a picture that MOVES. -1 = none yet.
                int previousNonModal = -1;

                long machineMs = 0;
                long movedAt = 0;

                while (clock.ElapsedMilliseconds < budgetMilliseconds
                    || (machineMs < MachineMilliseconds && clock.ElapsedMilliseconds - movedAt < StandstillMilliseconds))
                {
                    long nowMs = MachineTimeMilliseconds(host);
                    if (nowMs != machineMs)
                    {
                        machineMs = nowMs;
                        movedAt = clock.ElapsedMilliseconds;
                    }

                    if (host.Engine.Frames.TryConsume(out uint[]? buffer, out int w, out int h)
                        && buffer != null)
                    {
                        // Frames still arrive during the settle window and are still consumed —
                        // they simply cannot be what proves the machine drew. See
                        // SettleMilliseconds.
                        if (clock.ElapsedMilliseconds < SettleMilliseconds) continue;

                        int pixels = w * h;
                        int lit = CountLit(buffer, pixels);
                        int nonModal = CountNonModal(buffer, pixels);
                        result.Pixels = pixels;

                        // Track the BEST frame by content, not by raw lit count. Reporting the
                        // maximum was misleading: a machine that briefly drew something real and
                        // then went all-white would be reported at 100%, hiding the good frame.
                        if (result.Lit < 0 || nonModal > result.NonModal)
                        {
                            result.Lit = lit;
                            result.NonModal = nonModal;
                        }

                        // A picture that CHANGES proves more than any pixel count can: the guest
                        // is running and its output is reaching the host. This clause exists for
                        // machines whose correct screen is too sparse to clear the pixel bar. The
                        // TDV-2215 powers on to a black screen carrying one blinking cursor, all
                        // of EIGHT pixels, alternating on and off for as long as you watch
                        // (measured 2026-09-05). Judged on size that working terminal fails;
                        // judged on movement it passes, which is the right answer.
                        // Movement is something that comes or goes ON the background. A whole screen
                        // that turns from black to one other colour is not: the Sun-4m does that some
                        // seconds before its first letter (measured 2026-12-31).
                        if (previousNonModal >= 0 && nonModal != previousNonModal)
                        {
                            result.Changed = true;
                        }
                        previousNonModal = nonModal;

                        // A screen that is entirely lit is exactly as meaningless as one that is
                        // entirely dark - both are "the video circuit is painting something",
                        // neither is a machine that booted. Stop once there is real CONTENT, or
                        // once the picture has moved.
                        if (HasContent(nonModal, pixels) || result.Changed)
                        {
                            result.Milliseconds = clock.ElapsedMilliseconds;
                            result.Content = true;
                            break;
                        }
                    }
                    else
                    {
                        Thread.Sleep(10);
                    }
                }

                // How much did the CPU actually DO? A frozen power-on pattern can carry plenty of
                // pixels, so pixel content alone cannot tell a booting machine from one that
                // never executed a single instruction. The machine answers between two slices of its
                // work, and on a busy PC one slice of a slow machine takes longer than half a second;
                // no answer is not the same as no instructions, so it is kept apart.
                result.Answered = host.Engine.TryInvoke(() =>
                {
                    RetroCore.Machines.Base.MachineBase? m = host.Engine.CurrentMachine;
                    if (m != null && m.Cpu != null) result.Instructions = m.Cpu.TotalInstructionsExecuted;
                }, (int)StandstillMilliseconds);

                result.Notice = host.Engine.HasNotice;
                result.NoticeText = host.Engine.NoticeText;
                result.Output = string.Join(" | ", lines);
                return result;
            }
            finally
            {
                host.Output.LineEmitted -= Capture;
                host.Shutdown();
            }
        }

        /// <summary>Run one machine and assert it drew something of its own.</summary>
        /// <param name="machineId">Catalogue id.</param>
        /// <param name="known">What is known about this machine's state, shown on failure.</param>
        private static void AssertDraws(string machineId, string? known)
        {
            Outcome o = Drive(machineId);

            string ratio = o.Pixels > 0
                ? ((double)o.Lit / o.Pixels).ToString("P1")
                : "n/a";

            TestContext.Out.WriteLine(machineId + ": lit=" + o.Lit + "/" + o.Pixels
                + " (" + ratio + ")  nonModal=" + o.NonModal + "  changed=" + o.Changed
                + "  instr=" + o.Instructions + "  content=" + o.Content
                + " after " + o.Milliseconds + " ms  notice=" + o.Notice);
            if (o.Notice) TestContext.Out.WriteLine("  notice: " + o.NoticeText.Replace(Environment.NewLine, " | "));
            TestContext.Out.WriteLine("  output: " + o.Output);

            Assert.That(o.Notice, Is.False,
                machineId + " raised a host notice, so what is on screen is the host reporting a "
                + "failure rather than the machine drawing. Notice: " + o.NoticeText
                + Environment.NewLine + "Known: " + known);

            Assert.That(o.Lit, Is.GreaterThan(-1),
                machineId + " published NO frame at all through the Avalonia host in "
                + BudgetMilliseconds + " ms and " + MachineMilliseconds + " ms of its own time." + Environment.NewLine + "Known: " + known
                + Environment.NewLine + "Host output: " + o.Output);

            // A picture is not enough on its own: the machine has to have RUN.
            //
            // Measured 2026-09-06: the Macintosh SE retires ZERO instructions through the host and
            // still passed this gate, on 29 184 pixels of unchanging power-on pattern. Content
            // plus a settle window cannot separate that from a boot, because the pattern is real
            // and simply never changes.
            //
            // The bar is RETIRED INSTRUCTIONS, and nothing else will do.
            //
            // A first version accepted "the picture moved" as an alternative, for CPUs that do not
            // account for instructions. That was too generous and it let the SE straight back
            // through: measured over two runs, macse retires 0 instructions and its `changed` flag
            // came out False once and True the next time, so the gate's verdict on a machine that
            // never executes was decided by a coin toss. An escape hatch that a dead machine can
            // take at random is worse than no check.
            Assert.That(o.Answered, Is.True,
                machineId + " did not answer within " + StandstillMilliseconds + " ms when asked how many instructions it ran.");
            Assert.That(o.Instructions, Is.GreaterThan(0),
                machineId + " published a picture but never executed a single instruction. What is "
                + "on screen is power-on state, not a machine running."
                + Environment.NewLine + "Known: " + known);

            Assert.That(o.Content, Is.True,
                machineId + " never produced a frame with real content through the Avalonia host in "
                + BudgetMilliseconds + " ms and " + MachineMilliseconds + " ms of its own time. The picture never moved, and the best frame had "
                + o.NonModal + " pixels differing from its dominant colour "
                + "(lit " + o.Lit + "/" + o.Pixels + ", " + ratio + ") — fewer than the "
                + MinNonModalPixels + " required, so the screen is a uniform field: the video "
                + "circuit is painting but the machine has not drawn anything." + Environment.NewLine + "Known: " + known
                + Environment.NewLine + "Host output: " + o.Output);
        }

        [Test]
        public void MacPlus_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("macclassic",
                "Boots to the Finder in its own tests (RealRom_MacPlus_BootsToFinderDesktop, 9 s) "
                + "with the patched 128 KB ROM now in Machines\\Macintosh\\ROMs.");
        }

        [Test]
        public void MacIIci_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("macIIci",
                "Renders 640x480 with 153,600 lit at t~16 s when driven through the engine "
                + "directly. Runs at 1-7% of real time during boot, so it is slow, not stuck.");
        }

        [Test]
        public void MacSE_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("macse",
                "Needs a 256 KB Mac SE ROM (B2E362A8), which IS present in Machines\\Macintosh\\ROMs.");
        }

        [Test]
        public void Mac128_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("mac128",
                "KNOWN BLOCKED: needs a 64 KB Macintosh 128K ROM (28BA61CE). No such image exists "
                + "in the repo, in the legacy embedded arrays, or on disk. Legacy used the Plus ROM "
                + "for this config; reproducing that (Plus ROM + SCSI forced on) still produced "
                + "raw-RAM stripes, so the ROM substitution alone is not enough.");
        }

        [Test]
        public void Mac512_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("mac512",
                "KNOWN BLOCKED: same missing 64 KB ROM as the Macintosh 128K.");
        }

        [Test]
        public void Sun2_DrawsThroughTheAvaloniaHost()
        {
            // Boots as of 2026-09-02, so no "known blocked" note here any more. If this goes red
            // again, the four faults that had to be fixed are written up in Machines.Sun2/TODO.md.
            // The Sun-2 holds no PROM bytes of its own: say plainly which file is missing before
            // the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Sun2.Sun2Machine));
            AssertDraws("sun2", null);
        }

        [Test]
        public void Sun3_DrawsThroughTheAvaloniaHost()
        {
            // The Sun-3 holds no PROM bytes of its own: say plainly which file is missing before
            // the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Sun3.Sun3Machine));
            AssertDraws("sun3",
                "Reported working (SunOS multi-user) but not previously verified through the "
                + "Avalonia host path.");
        }

        [Test]
        public void Tdv2215_DrawsThroughTheAvaloniaHost()
        {
            // The terminal's power-on screen is black with one blinking cursor cell, so "content"
            // here is a few lit dots against a dark field: the firmware has passed its ROM checksum,
            // left the frame-wait loop on RST 7.5 and is drawing the cursor through the TMS9927.
            // The TDV 2215 holds no ROM bytes of its own: say plainly which file is missing before
            // the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            AssertDraws("tdv2215",
                "Boots in retrocore-cli (2026-09-02: machine.start tdv2215, kb.queue echoed on screen). "
                + "The firmware is read from the machine's ROMs folder. Steady state measured "
                + "2026-09-05: an 8-pixel cursor alternating on and off, which is why this "
                + "machine needs the moving-picture clause and cannot pass on pixel count.");
        }

        [Test]
        public void Tdv2200_DrawsThroughTheAvaloniaHost()
        {
            // The TDV 2200/9 S main board on the same family board as the TDV 2215: black screen and
            // a blinking cursor once the 9 S firmware has passed its self test (machine tests in
            // RetroCore.Machines.TDV2200 prove the self test and the set-up screen).
            // The TDV 2200/9 S holds no ROM bytes of its own: say plainly which file is missing
            // before the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.TDV2200.TDV2200Machine));
            AssertDraws("tdv2200",
                "Main board only (graphics board not joined yet). The firmware is read from the "
                + "machine's ROMs folder. Like the TDV 2215 the steady picture is a blinking cursor.");
        }

        [Test]
        public void Coco3_DrawsThroughTheAvaloniaHost()
        {
            // Regression for "the coco3 doesnt boot to a display" (2026-09-04).
            //
            // The machine was never at fault: headlessly its GimeVideo framebuffer held 47690 of
            // 49152 pixels non-black. The picture just never left it, because GimeVideo is a
            // WRAPPER around the MC6847 VDG — the VDG set its own new-frame latch and GimeVideo's
            // was never set at all, so PublishFrame's !RendersOnBufferRead && !HasNewFrame gate
            // returned early on every single frame.
            //
            // This machine was absent from this gate, which is precisely why that went unnoticed:
            // pulling a chip's buffer directly proves the chip renders, and proves nothing about
            // whether the host ever receives it. Only driving the real host path can.
            AssertDraws("coco3", null);
        }

        // ------------------------------------------------------------------------------------
        // Coverage added 2026-09-05. Until now this gate held nine machines, all of them
        // monochrome — the Macs, the Suns, the TDV-2215 and the CoCo 3. Every note below is a
        // measurement taken through the real host, not an expectation.
        //
        // Machines deliberately NOT here: accp, cpm80, cpmz80, the generic CPU harnesses and
        // tinybasic68k. Those have no display to publish, so a black frame is their correct
        // output and asserting a picture would be asserting something false. CPM80's console
        // substitution is reported by Report_Cpm80_WhatTheHostShows instead.
        // ------------------------------------------------------------------------------------

        [Test]
        public void AppleIIClone_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("appleii-clone",
                "Settles to a blinking cursor on a dark screen: 114 to 191 pixels differing from "
                + "the background, measured 2026-09-05. The 19 200-pixel frame it publishes at 0 ms "
                + "is power-on RAM garbage, which is why this gate ignores the first second.");
        }

        [Test]
        public void AppleIIJPlus_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("appleii-jplus",
                "Settles to a blinking cursor on a dark screen: 114 to 191 pixels differing from "
                + "the background, measured 2026-09-05. The 19 200-pixel frame it publishes at 0 ms "
                + "is power-on RAM garbage, which is why this gate ignores the first second.");
        }

        [Test]
        public void AppleIIe_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("appleiie",
                "Settles to a blinking cursor on a dark screen: 114 to 191 pixels differing from "
                + "the background, measured 2026-09-05. The 19 200-pixel frame it publishes at 0 ms "
                + "is power-on RAM garbage, which is why this gate ignores the first second.");
        }

        [Test]
        public void AppleIIeEnhanced_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("appleiie-enhanced",
                "Settles to a blinking cursor on a dark screen: 114 to 191 pixels differing from "
                + "the background, measured 2026-09-05. The 19 200-pixel frame it publishes at 0 ms "
                + "is power-on RAM garbage, which is why this gate ignores the first second.");
        }

        [Test]
        public void AppleIIPlus_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("appleiiplus",
                "Settles to a blinking cursor on a dark screen: 114 to 191 pixels differing from "
                + "the background, measured 2026-09-05. The 19 200-pixel frame it publishes at 0 ms "
                + "is power-on RAM garbage, which is why this gate ignores the first second.");
        }

        [Test]
        public void AppleIIOriginal_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("appleii-original",
                "KNOWN BLOCKED: the host raises a missing-ROM notice. The machine wants Integer "
                + "BASIC + Monitor in slot 'system' and finds none of apple2o.rom, apple2.rom, "
                + "appleII.rom or intbasic.rom in the AppleII ROMs folder. Nothing is wrong with the "
                + "emulation; the image is simply absent. Drop the ROM in, or point at it with: "
                + "machine.rom system <path>");
        }

        [Test]
        public void AppleI_DrawsThroughTheAvaloniaHost()
        {
            // Passes on MOVEMENT, not on size: 23 pixels, blinking. Written up as blocked when
            // the gate still judged by pixel count alone, which was the gate's fault and not the
            // machine's — the Apple I is a terminal, and a cursor is all it has to show.
            //
            // The Apple I holds no ROM bytes of its own: say plainly which file is missing before
            // the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.AppleI.AppleIMachine));
            AssertDraws("applei",
                "Draws a blinking cursor and nothing else: 23 pixels, alternating. Far under the "
                + "64-pixel content bar, so it qualifies through the moving-picture clause "
                + "instead. Measured 2026-09-05.");
        }

        [Test]
        public void AtariST_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("atarist",
                "Reaches the GEM desktop, confirmed by Ronny and then measured: solid white (255 "
                + "408 lit) until 18 s, stepping down to 134 296 lit at 26 s and holding there. This "
                + "gate passes much earlier, at about 1 s, on the white boot screen - it proves the "
                + "picture reaches the window, which is its job, and does NOT prove the desktop "
                + "appeared.");
        }

        [Test]
        public void MegaST_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("megast",
                "Same boot as the Atari ST but faster: reaches the stable 134 288-lit desktop at "
                + "about 8 s.");
        }

        [Test]
        public void BbcMicroB_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("bbcmicro",
                "Draws 1 920 pixels of content within a second of the settle window, measured "
                + "2026-09-05.");
        }

        [Test]
        public void BbcMicroA_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("bbcmicroa",
                "Draws 140 000 pixels of content within a second of the settle window, measured "
                + "2026-09-05.");
        }

        [Test]
        public void BbcMicroBPlus64_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("bbcmicrobplus64",
                "Draws 1 646 pixels of content within a second of the settle window, measured "
                + "2026-09-05.");
        }

        [Test]
        public void BbcMicroBPlus128_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("bbcmicrobplus128",
                "Draws 1 710 pixels of content within a second of the settle window, measured "
                + "2026-09-05.");
        }

        [Test]
        public void BbcMaster128_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("bbcmaster128",
                "Draws 1 524 pixels of content within a second of the settle window, measured "
                + "2026-09-05.");
        }

        [Test]
        public void C64_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("c64",
                "Draws at about 2.8 s. Note the shape of this one: a booted C64 lights 89% of its "
                + "pixels because the background is blue, so the old lit-versus-dark content check "
                + "read it as a uniform field. It is 54 396 pixels of real content against that blue.");
        }

        [Test]
        public void C128_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("c128",
                "Draws 64 000 pixels of content at about 1.2 s, measured 2026-09-05.");
        }

        [Test]
        public void CommodoreLCD_DrawsThroughTheAvaloniaHost()
        {
            // The Commodore LCD holds no ROM bytes of its own: say plainly which file is missing
            // before the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.CommodoreLCD.CommodoreLcdMachine));
            AssertDraws("commodorelcd",
                "An LCD panel: every pixel is lit, and the content is 2 780 pixels darker than the "
                + "background. The old lit-versus-dark check scored this a 100% uniform field and "
                + "rejected a working machine.");
        }

        [Test]
        public void Coco1_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("coco1",
                "Draws 1 153 pixels of content on the VDG's coloured field, measured 2026-09-05.");
        }

        [Test]
        public void Coco2_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("coco2",
                "Draws 1 153 pixels of content on the VDG's coloured field, measured 2026-09-05.");
        }

        [Test]
        public void Dragon32_DrawsThroughTheAvaloniaHost()
        {
            // The Dragon 32 holds no ROM bytes of its own: say plainly which file is missing before
            // the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Dragon.Dragon32Machine));
            AssertDraws("dragon32",
                "Draws 989 pixels of content on the VDG's coloured field, measured 2026-09-05.");
        }

        [Test]
        public void Dragon64_DrawsThroughTheAvaloniaHost()
        {
            // The Dragon 64 holds no ROM bytes of its own: say plainly which files are missing
            // before the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Dragon.Dragon64Machine));
            AssertDraws("dragon64",
                "Draws 989 pixels of content on the VDG's coloured field, measured 2026-09-05.");
        }

        [Test]
        public void PcAt286_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("pcat286",
                "Draws 9 109 pixels of POST text at about 1.1 s, measured 2026-09-05.");
        }

        [Test]
        public void PcAt386_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("pcat386",
                "KNOWN BLOCKED: publishes 128 000-pixel frames that are entirely black - zero "
                + "pixels ever differ. The 286 on the same display path draws its POST fine, so the "
                + "display wiring works and this is the 386 machine itself.");
        }

        [Test]
        public void Sun4c_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("sun4c",
                "Draws the banner on its cgthree card, measured 2026-12-28. It needs the card's ROM "
                + "sunw,501-1415.bin beside the boot PROM; without it the PROM uses ttya.");
        }

        [Test]
        public void Sun4m_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("sun4m",
                "Draws the OpenBIOS banner at about 7 s of the machine's time, measured 2026-12-31. It "
                + "needs the cgthree FCode ROM (QEMU,cgthree.bin in the Fcode folder); without it the "
                + "console is ttya and the frames stay black.");
        }

        [Test]
        public void Tiki100_DrawsThroughTheAvaloniaHost()
        {
            // The TIKI-100 holds no ROM bytes of its own: say plainly which file is missing before
            // the host puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Tiki100.Tiki100Machine));
            AssertDraws("tiki100",
                "Draws 642 pixels of content at about 1.7 s, measured 2026-09-05.");
        }

        [Test]
        public void ZXSpectrum_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("zxspectrum",
                "Draws 19 520 pixels of content, measured 2026-09-05.");
        }

        [Test]
        public void ZXSpectrum128_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("zxspectrum128",
                "Draws 6 579 pixels of content, measured 2026-09-05.");
        }

        [Test]
        public void ZXSpectrumPlus_DrawsThroughTheAvaloniaHost()
        {
            AssertDraws("zxspectrumplus",
                "Draws 19 520 pixels of content, measured 2026-09-05.");
        }

        /// <summary>
        /// Watches a machine for a long run, reporting both what it DRAWS and whether the
        /// emulation lock is still obtainable — the two halves of "it crashed and took the UI
        /// with it".
        /// </summary>
        /// <remarks>
        /// Reported 2026-09-05 for the Macintosh SE: a white screen, and afterwards RetroCore
        /// could not power the machine off, start another, or quit. That second half is the
        /// interesting one. Every one of those actions goes through EmulationEngine.Invoke, which
        /// takes the engine lock, and the emulation thread holds that lock across machine.Run().
        /// So a Run that never returns freezes the whole application, which is exactly the shape
        /// the report describes.
        ///
        /// This samples both: the lit-pixel count, and whether a trivial action can get the lock
        /// inside 50 ms. A run of LOCK-BUSY samples with frames frozen is the fault reproduced.
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Long watch of one machine; run by name.")]
        public void Report_LongWatch_MachineAndEngineLock()
        {
            string[] machines = { "mac128", "mac512" };
            const int WatchMilliseconds = 30000;

            // An unhandled exception on the EMULATION thread takes the whole process down, and
            // with it every line this test has written. Measured 2026-09-05: driving macse
            // through the host aborts the test host outright ("Test host process crashed"), which
            // is the same event the user sees as RetroCore becoming unusable. So the fault has to
            // be written to a file from the handler, before the process is gone.
            string crashPath = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "retrocore-macse-crash.txt");
            try { if (System.IO.File.Exists(crashPath)) System.IO.File.Delete(crashPath); }
            catch (System.IO.IOException) { }

            void OnUnhandled(object sender, UnhandledExceptionEventArgs e)
            {
                try
                {
                    Exception? ex = e.ExceptionObject as Exception;
                    System.IO.File.WriteAllText(crashPath,
                        "UNHANDLED on thread: "
                        + System.Threading.Thread.CurrentThread.ManagedThreadId
                        + Environment.NewLine
                        + (ex != null
                            ? ex.GetType().FullName + ": " + ex.Message + Environment.NewLine + ex.StackTrace
                            : "non-Exception: " + e.ExceptionObject));
                }
                catch (System.IO.IOException) { }
            }

            AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
            TestContext.Out.WriteLine("crash log: " + crashPath);

            // Stage markers, appended to the same file. A hang loses TestContext output just as
            // surely as a crash does, so the last marker on disk is what says WHERE it stopped.
            void Stage(string what)
            {
                try
                {
                    System.IO.File.AppendAllText(crashPath,
                        DateTime.Now.ToString("HH:mm:ss.fff") + "  " + what + Environment.NewLine);
                }
                catch (System.IO.IOException) { }
            }
            Stage("test start");

            for (int m = 0; m < machines.Length; m++)
            {
                string id = machines[m];
                RetroCoreHost.SuppressBackgroundServices = true;
                RetroCoreHost host = new RetroCoreHost();
                List<string> lines = new List<string>();
                void Capture(string line, bool isError) => lines.Add(line);
                host.Output.LineEmitted += Capture;

                try
                {
                    Stage(id + ": before machine.start");
                    host.RunCommand("machine.start " + id);
                    Stage(id + ": after machine.start");

                    Stopwatch clock = Stopwatch.StartNew();
                    long nextSample = 0;
                    int lastLit = -1;
                    int lockBusy = 0;
                    int frameStalls = 0;
                    long lastFrameAt = 0;
                    string trail = string.Empty;

                    while (clock.ElapsedMilliseconds < WatchMilliseconds)
                    {
                        if (host.Engine.Frames.TryConsume(out uint[]? buffer, out int w, out int h)
                            && buffer != null)
                        {
                            lastFrameAt = clock.ElapsedMilliseconds;
                            if (clock.ElapsedMilliseconds >= nextSample)
                            {
                                int lit = CountLit(buffer, w * h);
                                int nm = CountNonModal(buffer, w * h);

                                // Can a UI-style action get the lock? This is what Stop, power
                                // off, machine.start and quit all have to do.
                                bool got = host.Engine.TryInvoke(() => { }, 50);
                                if (!got) lockBusy++;

                                Stage(id + ": sample at " + clock.ElapsedMilliseconds + "ms lit=" + lit
                                    + " nm=" + nm + (got ? " lock=ok" : " lock=BUSY"));
                                trail += clock.ElapsedMilliseconds / 1000 + "s:" + lit + "/nm" + nm
                                    + (got ? "" : "/LOCK-BUSY") + "  ";
                                lastLit = lit;
                                nextSample = clock.ElapsedMilliseconds + 2000;
                            }
                            Thread.Sleep(5);
                        }
                        else
                        {
                            // No frame available. If that persists, the emulation thread is not
                            // publishing — the other half of a freeze.
                            if (lastFrameAt > 0 && clock.ElapsedMilliseconds - lastFrameAt > 3000)
                            {
                                frameStalls++;
                                lastFrameAt = clock.ElapsedMilliseconds;
                                // Lock-free, so it still answers while the tick is stuck.
                                Stage(id + ": NO FRAME FOR 3s at " + clock.ElapsedMilliseconds
                                    + "ms  phase=" + host.Engine.CurrentTickPhase
                                    + " phaseMs=" + host.Engine.CurrentTickPhaseMs);
                                trail += "[NO FRAME FOR 3s AT " + clock.ElapsedMilliseconds / 1000 + "s]  ";
                            }
                            Thread.Sleep(10);
                        }
                    }

                    Stage(id + ": watch loop done");
                    TestContext.Out.WriteLine(id + "  lastLit=" + lastLit + "  lockBusySamples="
                        + lockBusy + "  frameStalls=" + frameStalls + "  notice=" + host.Engine.HasNotice);
                    TestContext.Out.WriteLine("   " + trail);
                    if (host.Engine.HasNotice)
                    {
                        TestContext.Out.WriteLine("   notice: "
                            + host.Engine.NoticeText.Replace(Environment.NewLine, " | "));
                    }
                    TestContext.Out.WriteLine("   output: " + string.Join(" | ", lines));
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(id + " THREW " + ex.GetType().Name + ": " + ex.Message);
                    TestContext.Out.WriteLine(ex.StackTrace ?? string.Empty);
                }
                finally
                {
                    host.Output.LineEmitted -= Capture;
                    Stage(id + ": before host.Shutdown");
                    host.Shutdown();
                    Stage(id + ": after host.Shutdown");
                }
            }

            Stage("test end");
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Samples the lit-pixel count over time for one machine, so a frame that arrives
        /// INSTANTLY can be told apart from a machine that actually drew something.
        /// </summary>
        /// <remarks>
        /// The survey reported several machines as having content at 0 ms — the very first
        /// published frame. That is consistent with power-on RAM garbage rather than a boot, and
        /// the two are indistinguishable from a single sample. A trajectory separates them: a
        /// machine that is running changes its screen, a frozen garbage field does not.
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Frame trajectory for one machine; run by name with the id edited below.")]
        public void Report_FrameTrajectory_ForSuspectMachines()
        {
            string[] suspects = { "tdv2215", "mac128", "mac512", "macclassic" };

            for (int m = 0; m < suspects.Length; m++)
            {
                string id = suspects[m];
                RetroCoreHost.SuppressBackgroundServices = true;
                RetroCoreHost host = new RetroCoreHost();
                try
                {
                    host.RunCommand("machine.start " + id);

                    Stopwatch clock = Stopwatch.StartNew();
                    long nextSample = 0;
                    int samples = 0;
                    int firstLit = -1;
                    int lastLit = -1;
                    int distinct = 0;
                    string trail = string.Empty;

                    while (clock.ElapsedMilliseconds < 20000 && samples < 40)
                    {
                        if (host.Engine.Frames.TryConsume(out uint[]? buffer, out int w, out int h)
                            && buffer != null)
                        {
                            if (clock.ElapsedMilliseconds >= nextSample)
                            {
                                int lit = CountLit(buffer, w * h);
                                int nm = CountNonModal(buffer, w * h);
                                if (firstLit < 0) firstLit = lit;
                                if (lit != lastLit) distinct++;
                                lastLit = lit;
                                trail += clock.ElapsedMilliseconds + "ms lit=" + lit + "/nm=" + nm + "  ";
                                nextSample = clock.ElapsedMilliseconds + 500;
                                samples++;
                            }
                        }
                        else
                        {
                            Thread.Sleep(5);
                        }
                    }

                    TestContext.Out.WriteLine(id + "  first=" + firstLit + " last=" + lastLit
                        + " distinctValues=" + distinct);
                    TestContext.Out.WriteLine("   " + trail);
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(id + " THREW " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    host.Shutdown();
                }
            }

            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Machines with a display that this gate does not yet cover, for the survey below.
        /// </summary>
        /// <remarks>
        /// Every catalogue id that declares a screen, minus the ones already asserted above.
        /// Deliberately EXCLUDED as having no display to publish: accp, cpm80, cpmz80, the
        /// generic CPU harnesses and tinybasic68k. Those are console or bare-CPU machines, so a
        /// black frame is their correct output and asserting a picture would be asserting a
        /// falsehood.
        /// </remarks>
        private static readonly string[] UncoveredGraphicalMachines =
        {
            "applei", "appleii-clone", "appleii-jplus", "appleii-original",
            "appleiie", "appleiie-enhanced", "appleiiplus",
            "atarist", "megast",
            "bbcmicro", "bbcmicroa", "bbcmicrobplus64", "bbcmicrobplus128", "bbcmaster128",
            "c64", "c128", "commodorelcd",
            "coco1", "coco2", "dragon32", "dragon64",
            "pcat286", "pcat386",
            "sun4c", "sun4m",
            "tiki100",
            "zxspectrum", "zxspectrum128", "zxspectrumplus", "zxspectrumplus2", "zxspectrumplus2a", "zxspectrumplus3",
            "zxspectrum16k",
        };

        /// <summary>
        /// Drives every not-yet-covered graphical machine through the Avalonia host and reports
        /// what each one does, so the per-machine tests can be written from MEASUREMENT.
        /// </summary>
        /// <remarks>
        /// Explicit, because it is a survey rather than a gate and it deliberately spends its
        /// budget on machines that fail. Run it by name when extending the coverage above.
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Survey of uncovered machines; run by name when extending this gate.")]
        public void Report_UncoveredMachines_WhatDrawsThroughTheHost()
        {
            // Short budget on purpose: this is triage across many machines, not a verdict on any
            // one of them. A machine that needs longer shows up as a near-miss worth re-measuring
            // at the full budget, which is more useful than 30 x 90 s of waiting.
            const int SurveyBudgetMs = 25000;

            List<string> draws = new List<string>();
            List<string> blank = new List<string>();

            for (int i = 0; i < UncoveredGraphicalMachines.Length; i++)
            {
                string id = UncoveredGraphicalMachines[i];
                string line;
                try
                {
                    Outcome o = Drive(id, SurveyBudgetMs);
                    string ratio = o.Pixels > 0 ? ((double)o.Lit / o.Pixels).ToString("P1") : "n/a";
                    line = id.PadRight(20) + " lit=" + o.Lit + "/" + o.Pixels + " (" + ratio + ")"
                        + " nonModal=" + o.NonModal
                        + " content=" + o.Content + " after " + o.Milliseconds + " ms"
                        + " notice=" + o.Notice;
                    if (o.Notice) line += " :: " + o.NoticeText.Replace(Environment.NewLine, " | ");
                    if (o.Content) draws.Add(id + " (" + o.Milliseconds + " ms)"); else blank.Add(id);
                }
                catch (Exception ex)
                {
                    // One machine throwing must not end the survey — the point is the whole map.
                    line = id.PadRight(20) + " THREW " + ex.GetType().Name + ": " + ex.Message;
                    blank.Add(id + " (threw)");
                }
                TestContext.Out.WriteLine(line);
            }

            TestContext.Out.WriteLine(string.Empty);
            TestContext.Out.WriteLine("DRAWS (" + draws.Count + "): " + string.Join(", ", draws));
            TestContext.Out.WriteLine("BLANK (" + blank.Count + "): " + string.Join(", ", blank));
            Assert.Pass("Reported.");
        }

        [Test]
        [Category("Diagnostic")]
        [Explicit("Reports what the host shows for a console-only machine; run by name.")]
        public void Report_Cpm80_WhatTheHostShows()
        {
            // For "machine cpm 2.2 doesnt show anything in the display. its black" (2026-09-04).
            //
            // CPM80 has no display chip at all — it is IConsoleHost only. The host is supposed to
            // stand a VT100 console surface in for the missing framebuffer
            // (ConsoleAutoAttach.OnMachineAttached → SetFallbackDisplay), so this reports whether
            // that substitution actually reaches the window, rather than asserting a picture that
            // this machine has no way to produce.
            Outcome o = Drive("cpm80");
            TestContext.Out.WriteLine("cpm80: lit=" + o.Lit + "/" + o.Pixels
                + "  content=" + o.Content + "  notice=" + o.Notice + "  noticeText=" + o.NoticeText);
            Assert.Pass("Reported.");
        }

        [Test]
        [Category("Diagnostic")]
        [Explicit("Reports what the host shows for the RISC-V desktop in its first 30 seconds; run by name.")]
        public void Report_RiscV64DebianDesktop_WhatTheHostShows()
        {
            // RISC-V plan Phase 6: the desktop machine in the Avalonia host. XFCE takes about two
            // hours of wall time to come up (RiscVDebianDesktopTests), so this only reports what
            // the host does at the start: whether the machine starts with no notice, whether the
            // hart runs, and what the display shows before Linux has set a scanout.
            //
            // The machine writes to its own disk image, so the image's write time is reported
            // too: 30 seconds stays in the firmware and early kernel, before the root file system
            // is mounted, and a changed time would say otherwise.
            string disk = RetroCore.Machines.RiscV.RiscV64DebianDesktopMachine.DiskPath();
            bool hasDisk = System.IO.File.Exists(disk);
            DateTime before = hasDisk ? System.IO.File.GetLastWriteTimeUtc(disk) : DateTime.MinValue;
            Outcome o = Drive("riscv64-debian-desktop", 30000);
            DateTime after = hasDisk ? System.IO.File.GetLastWriteTimeUtc(disk) : DateTime.MinValue;
            TestContext.Out.WriteLine("riscv64-debian-desktop: lit=" + o.Lit + "/" + o.Pixels
                + "  nonModal=" + o.NonModal + "  content=" + o.Content + "  instructions=" + o.Instructions
                + "  notice=" + o.Notice + "  noticeText=" + o.NoticeText);
            TestContext.Out.WriteLine("disk " + (hasDisk ? (before == after ? "not written" : "WRITTEN") : "missing"));
            TestContext.Out.WriteLine("output: " + o.Output);
            Assert.Pass("Reported.");
        }
    }
}
