//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Hosting.Tests.Fakes;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A machine that cannot boot must SAY so on the screen.
    ///
    /// <para><b>The defect these tests exist for:</b> a machine whose required ROM is missing still
    /// constructs, attaches and runs — the CPU simply executes zeroed memory. Its framebuffer is
    /// therefore real, live, and completely uninformative: a black rectangle. The only trace of the
    /// cause was one <c>Error</c> line on a log channel nothing was listening to. The engine now
    /// paints the reason onto the surface the host is already blitting.</para>
    /// </summary>
    [TestFixture]
    public sealed class NoticeScreenTests
    {
        /// <summary>Machine declaring a required ROM slot whose file does not exist anywhere.</summary>
        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = true,
            Description = "System ROM, without which nothing runs.",
            Files = new[] { "no-such-file-anywhere.rom" })]
        private sealed class MissingRomMachine : MachineBase
        {
            public MissingRomMachine() : base(new NullBus(), new StubCpu(new NullBus()))
            {
                SetRomReport(RomManager.Resolve(typeof(MissingRomMachine)));
            }

            public override void Reset() { }
            public override long Run(int maxInstructions) => 0L;
        }

        /// <summary>Machine declaring only an OPTIONAL slot — a missing file here is not a failure.</summary>
        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("extras", Required = false, Files = new[] { "no-such-file-anywhere.rom" })]
        private sealed class OptionalRomMachine : MachineBase
        {
            public OptionalRomMachine() : base(new NullBus(), new StubCpu(new NullBus()))
            {
                SetRomReport(RomManager.Resolve(typeof(OptionalRomMachine)));
            }

            public override void Reset() { }
            public override long Run(int maxInstructions) => 0L;
        }

        /// <summary>Machine that runs, with a graphics card that can lack its ROM.</summary>
        private sealed class CardRomMachine : MachineBase
        {
            public string? Missing = "The card has no ROM: card.bin is missing.";

            public CardRomMachine() : base(new NullBus(), new StubCpu(new NullBus()))
            {
            }

            public override string? MissingScreenRom => Missing;

            public override void Reset() { }
            public override long Run(int maxInstructions) => 0L;
        }

        /// <summary>Minimal display chip standing in for a machine framebuffer.</summary>
        private sealed class FakeDisplay : IDisplayChip
        {
            private readonly uint[] _buffer = new uint[64];
            private readonly DisplayCapabilities _caps =
                new DisplayCapabilities { Width = 8, Height = 8, IsActive = true };

            public string Name => "fake-display";
            public string ChipType => "FakeDisplay";
            public bool IsEnabled { get => true; set { } }
            public DisplayCapabilities Capabilities => _caps;
            public bool HasNewFrame => true;
            public uint[]? GetDisplayBuffer() => _buffer;
            public DisplayStatistics GetDisplayStatistics() => default;
            public void SetActive(bool active) { }
            public void Reset() { }
        }

        /// <summary>Count pixels with any colour in them.</summary>
        /// <param name="frame">ARGB frame.</param>
        /// <returns>Number of lit pixels.</returns>
        private static int CountLit(uint[] frame)
        {
            int n = 0;
            for (int i = 0; i < frame.Length; i++)
            {
                if ((frame[i] & 0x00FFFFFFu) != 0) n++;
            }
            return n;
        }

        [Test]
        public void AttachingAMachineWithAMissingRequiredRom_PutsANoticeOnTheScreen()
        {
            EmulationEngine engine = new EmulationEngine();
            MissingRomMachine machine = new MissingRomMachine();

            Assert.That(machine.HasMissingRequiredRoms, Is.True,
                "Test precondition: the slot must genuinely be unsatisfied, or this proves nothing.");

            engine.AttachMachine(machine);

            Assert.That(engine.HasNotice, Is.True,
                "A machine that cannot boot must not be shown as a silent black window.");
            Assert.That(engine.NoticeText, Does.Contain("system"),
                "The notice must name the slot the user has to supply. Got: " + engine.NoticeText);
            Assert.That(engine.NoticeText, Does.Contain("machine.rom"),
                "The notice must say how to fix it, not only what is wrong.");
        }

        [Test]
        public void TheNoticeIsMadeOfRealPixels_NotJustText()
        {
            // The whole point is that it reaches a user who never opens a console. If it only
            // existed as a string, this feature would be no better than the log line that already
            // existed and that nobody saw.
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new MissingRomMachine());

            IDisplayChip? active = engine.ActiveDisplay;
            Assert.That(active, Is.Not.Null, "The notice must present itself as a display chip.");

            uint[]? frame = active!.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);
            Assert.That(CountLit(frame!), Is.GreaterThan(0),
                "The notice screen is blank — the message never made it into pixels.");
        }

        [Test]
        public void TheNoticeIsLightTextOnADarkGround_NotAWhitePage()
        {
            // Caught by reading TerminalBase.SetColor: ColorStyle.WhiteOnBlack sets
            // background=white, foreground=black — inverted with respect to its name. Picking the
            // name-obvious preset made the notice 97% lit, i.e. a full white screen replacing the
            // machine's black one. Most of a text screen is background, so the background colour is
            // what the lit-pixel ratio actually measures.
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new MissingRomMachine());

            uint[]? frame = engine.ActiveDisplay!.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);

            int lit = CountLit(frame!);
            double ratio = (double)lit / frame!.Length;
            TestContext.Out.WriteLine("notice lit ratio = " + ratio.ToString("P1"));

            Assert.That(lit, Is.GreaterThan(0), "There must be text on it.");
            Assert.That(ratio, Is.LessThan(0.5),
                "Over half the notice is lit, so it is dark text on a light ground — a white page. "
                + "It should be light text on a dark ground.");
        }

        [Test]
        public void TheNoticeWinsOverTheMachinesOwnFramebuffer()
        {
            // This is the case that matters and the easy one to get wrong: the machine DOES have a
            // display. It is producing frames. They are just meaningless, because the CPU is
            // running zeroed memory. Preferring the machine's display here would show the user the
            // same black rectangle the notice exists to replace.
            EmulationEngine engine = new EmulationEngine();
            FakeDisplay machineDisplay = new FakeDisplay();
            engine.SetFallbackDisplay(machineDisplay);

            engine.AttachMachine(new MissingRomMachine());

            Assert.That(engine.ActiveDisplay, Is.Not.SameAs(machineDisplay),
                "The notice must take precedence over the surface that would otherwise be blitted.");
        }

        [Test]
        public void ClearingTheNoticeGivesTheScreenBackToTheMachine()
        {
            EmulationEngine engine = new EmulationEngine();
            FakeDisplay standIn = new FakeDisplay();
            engine.SetFallbackDisplay(standIn);
            engine.AttachMachine(new MissingRomMachine());

            engine.ClearNotice();

            Assert.That(engine.HasNotice, Is.False);
            Assert.That(engine.NoticeText, Is.Empty);
            Assert.That(engine.ActiveDisplay, Is.SameAs(standIn),
                "Once dismissed, the host must go back to blitting the real surface.");
        }

        [Test]
        public void AnOptionalRomThatIsMissing_RaisesNoNotice()
        {
            // Optional means optional. Nagging about a slot the machine runs fine without would
            // train the user to ignore the notice screen, which is the one thing it must not be.
            EmulationEngine engine = new EmulationEngine();
            OptionalRomMachine machine = new OptionalRomMachine();

            Assert.That(machine.HasMissingRequiredRoms, Is.False,
                "Test precondition: an optional slot must not count as critical.");

            engine.AttachMachine(machine);

            Assert.That(engine.HasNotice, Is.False,
                "An unsatisfied OPTIONAL slot must not raise the cannot-boot notice.");
        }

        [Test]
        public void ACardWithoutItsRom_IsNamedOnTheScreen_UntilACardThatHasItIsFitted()
        {
            EmulationEngine engine = new EmulationEngine();
            CardRomMachine machine = new CardRomMachine();
            engine.AttachMachine(machine);
            Assert.That(engine.NoticeText, Does.Contain("card.bin"));

            machine.Missing = null;
            engine.FollowMissingScreenRom();
            Assert.That(engine.HasNotice, Is.False);

            machine.Missing = "The other card has no ROM: other.bin is missing.";
            engine.FollowMissingScreenRom();
            Assert.That(engine.NoticeText, Does.Contain("other.bin"));
        }

        [Test]
        public void TheCardNotice_StaysAwayOnceTheUserDismissedIt()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new CardRomMachine());

            engine.ClearNotice();
            engine.FollowMissingScreenRom();

            Assert.That(engine.HasNotice, Is.False);
        }

        [Test]
        public void TheCardNotice_DoesNotReplaceAnotherNotice_NorTakeItAway()
        {
            EmulationEngine engine = new EmulationEngine();
            CardRomMachine machine = new CardRomMachine { Missing = null };
            engine.AttachMachine(machine);
            engine.ShowNotice("Machine stopped", new[] { "a fault" });

            machine.Missing = "The card has no ROM: card.bin is missing.";
            engine.FollowMissingScreenRom();
            Assert.That(engine.NoticeText, Does.Contain("a fault"));

            machine.Missing = null;
            engine.FollowMissingScreenRom();
            Assert.That(engine.NoticeText, Does.Contain("a fault"));
        }

        [Test]
        public void DetachingTheMachineTakesItsNoticeWithIt()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new MissingRomMachine());
            Assert.That(engine.HasNotice, Is.True);

            engine.DetachMachine();

            Assert.That(engine.HasNotice, Is.False,
                "A notice describes one machine; leaving it up would make the NEXT machine look "
                + "broken when it is fine.");
        }

        [Test]
        public void TheNoticeReachesTheFrameExchange_EvenAfterSomethingElseReadTheBuffer()
        {
            // The step the other tests skip. Reading ActiveDisplay proves the notice was SELECTED;
            // it does not prove a host ever receives it. The publisher skips a chip that reports no
            // new frame, and a notice is painted exactly ONCE — so the screenshot command, the
            // display.save command, or a test that peeks at the buffer first consumes that single
            // signal, and the window then stays black. Which is the failure the notice exists to
            // prevent, reintroduced by the fix for it.
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new MissingRomMachine());

            // Steal the new-frame signal. It is READING HasNewFrame that clears it — the property
            // getter has a side effect — not pulling the buffer, so this is the line that
            // reproduces the hazard. (Checking GetDisplayBuffer instead makes this test pass with
            // or without the fix, which is how the first version of it was wrong.)
            _ = engine.ActiveDisplay!.HasNewFrame;

            engine.Start();
            try
            {
                uint[]? buffer = null;
                int width = 0;
                int height = 0;
                bool got = false;

                // The loop paces to ~60 Hz, so a couple of frames is milliseconds; allow plenty.
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 3000)
                {
                    if (engine.Frames.TryConsume(out buffer, out width, out height))
                    {
                        got = true;
                        break;
                    }

                    System.Threading.Thread.Sleep(10);
                }

                Assert.That(got, Is.True,
                    "No frame ever reached the exchange, so the host would show nothing at all.");
                Assert.That(width, Is.GreaterThan(0));
                Assert.That(height, Is.GreaterThan(0));
                Assert.That(CountLit(buffer!), Is.GreaterThan(0),
                    "A frame arrived but it was blank — the notice text did not make it through "
                    + "the publish path.");
            }
            finally
            {
                engine.Stop();
            }
        }

        /// <summary>Machine whose Run always throws, like a CPU that faults on its first instruction.</summary>
        private sealed class FaultingMachine : MachineBase
        {
            public int RunCalls;

            public FaultingMachine() : base(new NullBus(), new StubCpu(new NullBus())) { }

            public override void Reset() { }

            public override long Run(int maxInstructions)
            {
                RunCalls++;
                throw new InvalidOperationException("68K Trap #3 (AddressError) at PC=$FFFFFFFF");
            }
        }

        [Test]
        public void AMachineThatFaultsEveryTick_SaysSoInsteadOfShowingNothing()
        {
            // Measured on the real Sun2: Run() throws Cpu68KTrapException on the first tick and
            // every tick after it, the run loop swallowed it whole, and the user got a black window
            // for as long as they cared to wait. The swallow's own comment claimed the failure
            // "surfaces through RunState" - it does not: a machine that throws immediately leaves
            // RunState at exactly the value a healthy machine shows.
            EmulationEngine engine = new EmulationEngine();
            FaultingMachine machine = new FaultingMachine();
            engine.AttachMachine(machine);

            Assert.That(engine.HasNotice, Is.False, "Nothing has run yet, so there is nothing to report.");

            engine.Start();
            try
            {
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                while (!engine.HasNotice && clock.ElapsedMilliseconds < 3000)
                {
                    System.Threading.Thread.Sleep(10);
                }

                Assert.That(engine.HasNotice, Is.True,
                    "The guest fault was swallowed with no message at all.");
                Assert.That(engine.NoticeText, Does.Contain("AddressError"),
                    "The notice must carry the actual fault, not a generic apology. Got: " + engine.NoticeText);
            }
            finally
            {
                engine.Stop();
            }
        }

        [Test]
        public void AFaultStopsTheMachine_AndContinueRunsItAgain()
        {
            // The notice says the machine is stopped. 2026-12-29: an LX ran on behind it to its login,
            // while the window still said "stopped".
            EmulationEngine engine = new EmulationEngine();
            FaultingMachine machine = new FaultingMachine();
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                while (!engine.HasNotice && clock.ElapsedMilliseconds < 3000)
                {
                    System.Threading.Thread.Sleep(10);
                }
                Assert.That(engine.HasNotice, Is.True, "Precondition: the fault must have been reported.");

                IDisplayChip? first = engine.ActiveDisplay;

                // Time for many more ticks.
                System.Threading.Thread.Sleep(300);

                Assert.That(machine.RunCalls, Is.EqualTo(1), "a stopped machine is not run");
                Assert.That(engine.AutoRun, Is.False);
                Assert.That(engine.ActiveDisplay, Is.SameAs(first), "the notice is made once");

                // Continue: the machine runs again, and a second fault is told again.
                engine.SetAutoRun(true);
                clock.Restart();
                while (machine.RunCalls < 2 && clock.ElapsedMilliseconds < 3000)
                {
                    System.Threading.Thread.Sleep(10);
                }
                Assert.That(machine.RunCalls, Is.EqualTo(2));
                clock.Restart();
                while (!engine.HasNotice && clock.ElapsedMilliseconds < 3000)
                {
                    System.Threading.Thread.Sleep(10);
                }
                Assert.That(engine.HasNotice, Is.True, "the second fault is reported too");
            }
            finally
            {
                engine.Stop();
            }
        }

        [Test]
        public void DismissingTheFaultNoticeMakesItStayDismissed()
        {
            // The notice must be dismissable. If clearing it re-armed the report, the very next
            // faulting tick would put it straight back and the user could never get rid of it.
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new FaultingMachine());
            engine.Start();

            try
            {
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                while (!engine.HasNotice && clock.ElapsedMilliseconds < 3000)
                {
                    System.Threading.Thread.Sleep(10);
                }
                Assert.That(engine.HasNotice, Is.True, "Precondition: the fault must have been reported.");

                engine.ClearNotice();
                System.Threading.Thread.Sleep(200);

                Assert.That(engine.HasNotice, Is.False,
                    "The notice came back by itself, so it cannot be dismissed.");
            }
            finally
            {
                engine.Stop();
            }
        }

        /// <summary>Display that refuses to publish for a while, then starts working.</summary>
        /// <remarks>
        /// Models the early-exit paths in the publisher: a chip that reports a zero size, or whose
        /// buffer is not ready yet, produces no frame however hard the host tries.
        /// </remarks>
        private sealed class LateReadyDisplay : IDisplayChip
        {
            private readonly uint[] _buffer = new uint[64];
            private int _callsBeforeReady;

            public LateReadyDisplay(int callsBeforeReady)
            {
                _callsBeforeReady = callsBeforeReady;
            }

            public string Name => "late-ready";
            public string ChipType => "LateReadyDisplay";
            public bool IsEnabled { get => true; set { } }

            // Zero size until it is ready — PublishOne bails out on this before publishing.
            public DisplayCapabilities Capabilities => _callsBeforeReady > 0
                ? new DisplayCapabilities { Width = 0, Height = 0, IsActive = true }
                : new DisplayCapabilities { Width = 8, Height = 8, IsActive = true };

            public bool HasNewFrame => false;

            public uint[]? GetDisplayBuffer()
            {
                if (_callsBeforeReady > 0) _callsBeforeReady--;
                for (int i = 0; i < _buffer.Length; i++) _buffer[i] = 0xFFFFFFFFu;
                return _buffer;
            }

            public DisplayStatistics GetDisplayStatistics() => default;
            public void SetActive(bool active) { }
            public void Reset() { }
        }

        [Test]
        public void AForcedNoticeKeepsTryingUntilTheFrameIsActuallyHandedOver()
        {
            // The forced publish must be spent on a SUCCESSFUL hand-over, not on the first attempt.
            // Clearing the pending flag next to the state read would burn it on a call that
            // returned early, and the notice would never appear - which is the exact failure the
            // notice exists to prevent.
            EmulationEngine engine = new EmulationEngine();
            LateReadyDisplay late = new LateReadyDisplay(callsBeforeReady: 3);

            // A machine must be attached first: the run loop does not publish frames with nothing
            // running, so without this the test would prove only that an idle engine is idle.
            // OptionalRomMachine raises no notice of its own, and attaching CLEARS any notice, so
            // the order here matters.
            engine.AttachMachine(new OptionalRomMachine());
            engine.ShowNotice("Held up", new List<string> { "not ready yet" });

            // Swap the painted notice for one that refuses to publish at first. Reflection is
            // deliberate: the notice display is private precisely so no production code can do
            // this, but the retry behaviour is not observable any other way.
            System.Reflection.FieldInfo? field = typeof(EmulationEngine).GetField(
                "_noticeDisplay",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "The notice display field was renamed; update this test.");
            field!.SetValue(engine, late);

            engine.Start();
            try
            {
                bool got = false;
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 3000)
                {
                    if (engine.Frames.TryConsume(out uint[]? buffer, out _, out _) && buffer != null)
                    {
                        got = true;
                        break;
                    }

                    System.Threading.Thread.Sleep(10);
                }

                Assert.That(got, Is.True,
                    "The notice gave up after its first failed attempt, so it never reached the host.");
            }
            finally
            {
                engine.Stop();
            }
        }

        [Test]
        public void ShowNoticeAcceptsAnArbitraryMessage()
        {
            // Missing ROMs are the first user of the notice screen, not the only possible one.
            EmulationEngine engine = new EmulationEngine();

            engine.ShowNotice("Disk image unreadable", new List<string> { "line one", "line two" });

            Assert.That(engine.HasNotice, Is.True);
            Assert.That(engine.NoticeText, Does.Contain("Disk image unreadable"));
            Assert.That(engine.NoticeText, Does.Contain("line two"));
        }

        [Test]
        public void ShowMissingRomNoticeReportsWhetherItShowedAnything()
        {
            EmulationEngine engine = new EmulationEngine();

            Assert.That(engine.ShowMissingRomNotice(new OptionalRomMachine()), Is.False,
                "Nothing was wrong, so nothing was shown.");
            Assert.That(engine.ShowMissingRomNotice(new MissingRomMachine()), Is.True,
                "A required slot was unsatisfied, so a notice went up.");
        }
    }
}
