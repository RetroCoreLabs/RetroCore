//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading;
using RetroCore.Hosting.Tests.Fakes;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A misbehaving machine must never be able to take the host down with it.
    /// </summary>
    /// <remarks>
    /// <para><b>What happened</b></para>
    /// Reported 2026-09-05: the Macintosh SE showed a white screen, and afterwards RetroCore could
    /// not power it off, start another machine, or quit. Reproduced through the real host — every
    /// 50 ms TryInvoke failed, and the first blocking read after the watch loop never returned.
    ///
    /// <para><b>Why</b></para>
    /// TickOnce holds the state lock across machine.Run(), and the SE's slice costs about 28 ms
    /// against a 16.6 ms frame period. So the emulation thread released the lock and re-acquired
    /// it immediately, over and over. Monitor is not fair: a waiting UI thread can be barged past
    /// indefinitely. Nothing was deadlocked and nothing had crashed — the control thread simply
    /// never won the lock, which looks exactly like a freeze.
    ///
    /// <para>Note what this was NOT. The machine did not fault, and its slice was not pathological
    /// — measured standalone at 25 to 42 ms. ANY machine that cannot hit its frame budget in real
    /// time behaves this way, so the fix belongs in the engine, not in the SE.</para>
    ///
    /// <para><b>The contract these tests pin</b></para>
    ///  - control always gets in, however far behind the machine is running.
    ///  - the kill switch never takes the lock, because the lock is the thing that fails.
    ///  - a slice that runs away is stopped rather than allowed to hold the host for ever.
    /// </remarks>
    [TestFixture]
    public class EngineControlFailSafeTests
    {
        /// <summary>
        /// A machine that always overruns its frame budget, like a guest running behind real time.
        /// </summary>
        private sealed class SlowMachine : MachineBase
        {
            /// <summary>Milliseconds each Run slice sleeps for.</summary>
            private readonly int _sliceMs;

            /// <summary>Number of slices run so far.</summary>
            public int RunCalls;

            /// <summary>
            /// The protected stop flag, surfaced for the test.
            /// </summary>
            /// <remarks>
            /// MachineBase keeps StopRequested protected, which is right — it is the machine's own
            /// business. The fake exposes it rather than widening the base class for a test.
            /// </remarks>
            public bool SawStopRequest
            {
                get { return StopRequested; }
            }

            /// <summary>
            /// Creates a machine whose every slice takes the given time.
            /// </summary>
            /// <param name="sliceMs">
            /// How long one Run slice should take, in milliseconds.
            /// </param>
            public SlowMachine(int sliceMs) : base(new NullBus(), new StubCpu(new NullBus()))
            {
                _sliceMs = sliceMs;
            }

            /// <summary>
            /// Sets the machine's declared CPU clock, which is protected on the base type.
            /// </summary>
            /// <param name="hz">
            /// The clock to declare, in hertz.
            /// </param>
            public void DeclareClockHz(double hz)
            {
                CpuClockHz = hz;
            }

            /// <summary>
            /// Resets the machine. Nothing to do.
            /// </summary>
            public override void Reset() { }

            /// <summary>
            /// Burns wall-clock time the way a slow guest does, in small steps so a stop request
            /// between batches is honoured — which is what every real machine's Run loop does.
            /// </summary>
            /// <param name="maxInstructions">
            /// Ignored; this machine is paced by time, not instructions.
            /// </param>
            /// <returns>
            /// The number of instructions claimed to have run.
            /// </returns>
            public override long Run(int maxInstructions)
            {
                RunCalls++;
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < _sliceMs && !StopRequested)
                {
                    Thread.Sleep(1);
                }
                return maxInstructions;
            }
        }

        /// <summary>
        /// The stop limit these tests use, in milliseconds.
        /// </summary>
        /// <remarks>
        /// The engine's own default is thirty seconds. The tests set two seconds so a stuck
        /// machine is caught quickly; <see cref="RunawayMachine"/> sleeps 2500 ms so it overruns it.
        /// </remarks>
        private const int TestOverrunStopMs = 2000;

        /// <summary>
        /// A machine that ignores stop requests entirely and sits inside one enormous slice.
        /// </summary>
        private sealed class RunawayMachine : MachineBase
        {
            /// <summary>
            /// How many slices the engine has started on this machine.
            /// </summary>
            public volatile int Slices;

            /// <summary>
            /// Creates the runaway machine.
            /// </summary>
            public RunawayMachine() : base(new NullBus(), new StubCpu(new NullBus())) { }

            /// <summary>
            /// Resets the machine. Nothing to do.
            /// </summary>
            public override void Reset() { }

            /// <summary>
            /// Sleeps far past any legitimate slice, and does NOT test StopRequested — the worst
            /// case the engine has to survive.
            /// </summary>
            /// <param name="maxInstructions">
            /// Ignored.
            /// </param>
            /// <returns>
            /// The number of instructions claimed to have run.
            /// </returns>
            public override long Run(int maxInstructions)
            {
                Interlocked.Increment(ref Slices);
                Thread.Sleep(2500);
                return maxInstructions;
            }
        }

        /// <summary>
        /// A machine whose slice NEVER returns on its own, but which honours a stop request.
        /// </summary>
        /// <remarks>
        /// This is the shape the Macintosh SE showed on 2026-09-05: the engine published no frame
        /// for 27 seconds while holding the state lock, so the tick was not returning at all. It
        /// is the case an after-the-slice overrun check cannot catch, because the slice never ends.
        /// </remarks>
        private sealed class HangingMachine : MachineBase
        {
            /// <summary>
            /// Creates the hanging machine.
            /// </summary>
            public HangingMachine() : base(new NullBus(), new StubCpu(new NullBus())) { }

            /// <summary>
            /// Resets the machine. Nothing to do.
            /// </summary>
            public override void Reset() { }

            /// <summary>
            /// Never returns until asked to stop — the way a guest stuck in a loop behaves.
            /// </summary>
            /// <param name="maxInstructions">
            /// Ignored.
            /// </param>
            /// <returns>
            /// The number of instructions claimed to have run.
            /// </returns>
            public override long Run(int maxInstructions)
            {
                while (!StopRequested)
                {
                    Thread.Sleep(1);
                }
                return maxInstructions;
            }
        }

        /// <summary>
        /// The watchdog must hand control back when a slice never returns.
        /// </summary>
        [Test]
        public void AMachineWhoseSliceNeverReturns_IsRescuedByTheWatchdog()
        {
            // Without the watchdog this test hangs for ever: the engine holds the state lock
            // inside the tick, and Invoke below waits on that lock with no timeout — exactly what
            // the user hit when RetroCore would not power off, switch machine, or quit.
            EmulationEngine engine = new EmulationEngine();
            engine.RunOverrunStopMs = TestOverrunStopMs; // short limit keeps these tests fast
            HangingMachine machine = new HangingMachine();
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                // Let the machine get into its stuck slice and hold the lock.
                Thread.Sleep(500);

                Assert.That(engine.CurrentTickPhase, Is.EqualTo("cpu-slice"),
                    "the engine should report WHERE it is stuck without needing the lock");

                // Ask for control on another thread so a failure shows up as a timeout here
                // rather than hanging the whole test run.
                bool regained = false;
                Thread control = new Thread(() =>
                {
                    engine.Invoke(() => { });
                    regained = true;
                });
                control.IsBackground = true;
                control.Start();

                bool finished = control.Join(15000);

                Assert.That(finished, Is.True,
                    "control never came back. The watchdog must stop a machine whose slice does "
                    + "not return, so power off / machine swap / quit can take the lock.");
                Assert.That(regained, Is.True, "the control action must have run");
            }
            finally
            {
                engine.Stop();
                engine.Dispose();
            }
        }

        /// <summary>
        /// Control must get the lock even when every frame overruns.
        /// </summary>
        [Test]
        public void Invoke_GetsThrough_EvenWhenEveryFrameOverruns()
        {
            // The reported freeze, in miniature: a 40 ms slice against a 16.6 ms frame period, so
            // the emulation thread wants the lock essentially all of the time. Before the
            // hand-off, a control caller here could wait for ever.
            EmulationEngine engine = new EmulationEngine();
            engine.RunOverrunStopMs = TestOverrunStopMs; // short limit keeps these tests fast
            SlowMachine machine = new SlowMachine(40);
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                // Let the loop get properly under way and into its re-acquire rhythm.
                Thread.Sleep(300);

                Stopwatch sw = Stopwatch.StartNew();
                bool ran = false;
                engine.Invoke(() => ran = true);
                sw.Stop();

                Assert.That(ran, Is.True, "the control action must actually run");
                Assert.That(sw.ElapsedMilliseconds, Is.LessThan(2000),
                    "Invoke waited " + sw.ElapsedMilliseconds + " ms on a machine that overruns "
                    + "every frame. The run loop must stand aside for control callers instead of "
                    + "re-acquiring the lock the instant it drops it.");
            }
            finally
            {
                engine.Stop();
                engine.Dispose();
            }
        }

        /// <summary>
        /// The kill switch must not depend on the lock it is rescuing the user from.
        /// </summary>
        [Test]
        public void RequestMachineStop_Works_WhileASliceHoldsTheLock()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.RunOverrunStopMs = TestOverrunStopMs; // short limit keeps these tests fast
            SlowMachine machine = new SlowMachine(400);
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                Thread.Sleep(200);

                Stopwatch sw = Stopwatch.StartNew();
                bool asked = engine.RequestMachineStop();
                sw.Stop();

                Assert.That(asked, Is.True, "a machine was attached, so the stop must be delivered");
                Assert.That(sw.ElapsedMilliseconds, Is.LessThan(100),
                    "RequestMachineStop took " + sw.ElapsedMilliseconds + " ms. It must not wait "
                    + "on the emulation lock — that lock is the thing that is stuck.");
                Assert.That(machine.SawStopRequest, Is.True,
                    "the machine must actually see the stop request");
            }
            finally
            {
                engine.Stop();
                engine.Dispose();
            }
        }

        /// <summary>
        /// A machine the engine stopped can be brought back, which is what Reset does.
        /// </summary>
        /// <remarks>
        /// <para><b>The report this comes from</b></para>
        /// 11 September 2026: after "Machine stopped: it stopped responding", neither Reset nor
        /// Power cycle would restart the machine — the application had to be restarted.
        ///
        /// <para>The machine half was never broken: every Run loop begins with
        /// <c>EnterRunning</c>, which clears its own stop request. The ENGINE's half was. Auto-run
        /// stayed parked, the fault latches stayed set and the notice stayed up, so the machine
        /// reset correctly and was then never run again. This drives a real watchdog stop and then
        /// asks for exactly what the host's Reset asks for.</para>
        /// </remarks>
        [Test]
        public void AStoppedMachine_CanBeBroughtBackByClearingTheFault()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.RunOverrunStopMs = TestOverrunStopMs; // short limit keeps these tests fast
            RunawayMachine machine = new RunawayMachine();
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                while (!engine.HasNotice && sw.ElapsedMilliseconds < 10000)
                {
                    Thread.Sleep(50);
                }

                Assert.That(engine.HasNotice, Is.True, "precondition: the engine stopped it.");
                Assert.That(engine.AutoRun, Is.False,
                    "precondition: stopping a machine parks auto-run.");

                bool cleared = engine.ClearFault();

                Assert.That(cleared, Is.True, "a latched fault should report being cleared.");
                Assert.That(engine.HasNotice, Is.False,
                    "the notice must come down, or the user still sees a failure that is over.");
                Assert.That(engine.AutoRun, Is.True,
                    "auto-run must come back, or the machine is reset and then never run - which "
                    + "is precisely what 'Reset does nothing' looked like.");
            }
            finally
            {
                engine.Stop();
                engine.Dispose();
            }
        }

        /// <summary>
        /// Running a machine the engine stopped takes the notice down, the same as Reset.
        /// </summary>
        /// <remarks>
        /// <para><b>The report this comes from</b></para>
        /// 10 November 2026, OS/2 Warp 3 installing on the 486 board: a debugger trace made one
        /// step slow, the watchdog stopped the machine and put up "Machine stopped: it stopped
        /// responding". Run (machine.run) started the CPU again and the install carried on, but
        /// the notice stayed over the screen, because only Reset and Power cleared the fault.
        /// Resuming is the user's decision to carry on, so it must clear the fault as well.</para>
        /// </remarks>
        [Test]
        public void AStoppedMachine_RunAgain_TakesTheNoticeDown()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.RunOverrunStopMs = TestOverrunStopMs; // short limit keeps these tests fast
            RunawayMachine machine = new RunawayMachine();
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                while (!engine.HasNotice && sw.ElapsedMilliseconds < 10000)
                {
                    Thread.Sleep(50);
                }

                Assert.That(engine.HasNotice, Is.True, "precondition: the engine stopped it.");

                // Wait for the stopped slice to finish, so the count below only moves if the
                // engine really starts the machine again.
                sw.Restart();
                while (engine.CurrentRunSliceMs != 0 && sw.ElapsedMilliseconds < 10000)
                {
                    Thread.Sleep(50);
                }
                int slicesWhenStopped = machine.Slices;

                engine.SetAutoRun(true);

                Assert.That(engine.HasNotice, Is.False,
                    "the machine is running again, so the notice saying it stopped must go.");
                Assert.That(engine.AutoRun, Is.True);

                // And it must really run again, not just look as if it does.
                sw.Restart();
                while (machine.Slices == slicesWhenStopped && sw.ElapsedMilliseconds < 5000)
                {
                    Thread.Sleep(20);
                }
                Assert.That(machine.Slices, Is.GreaterThan(slicesWhenStopped),
                    "after Continue the engine must start the machine's next slice.");
            }
            finally
            {
                engine.Stop();
                engine.Dispose();
            }
        }

        /// <summary>
        /// A slice that runs away is stopped and reported instead of holding the host.
        /// </summary>
        [Test]
        public void AMachineWhoseSliceRunsAway_IsStoppedAndReported()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.RunOverrunStopMs = TestOverrunStopMs; // short limit keeps these tests fast
            RunawayMachine machine = new RunawayMachine();
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                // One slice is 2500 ms, past the 2000 ms overrun limit. Allow for the slice plus
                // the engine noticing when it returns.
                Stopwatch sw = Stopwatch.StartNew();
                while (!engine.HasNotice && sw.ElapsedMilliseconds < 10000)
                {
                    Thread.Sleep(50);
                }

                Assert.That(engine.HasNotice, Is.True,
                    "a slice that overran by seconds must be reported, not absorbed in silence");
                // Either stop is correct here, and which one fires is a race by design: the
                // slice overruns by 2500 ms and the watchdog trips at 2000 ms, so the WATCHDOG
                // now usually gets there first — during the slice rather than after it, which is
                // the better outcome. Asserting the word "overran" pinned one of the two wordings
                // and went red the moment the watchdog started announcing itself, even though the
                // behaviour under test had improved.
                string notice = engine.NoticeText.ToLowerInvariant();
                Assert.That(notice.Contains("overran") || notice.Contains("stopped responding"),
                    Is.True,
                    "the notice must say the machine was stopped and why, whichever guard caught "
                    + "it. Got: " + engine.NoticeText);
                Assert.That(engine.NoticeText, Does.Contain(nameof(RunawayMachine)),
                    "and it must name the machine, so the user knows what stopped.");
            }
            finally
            {
                engine.Stop();
                engine.Dispose();
            }
        }

        /// <summary>
        /// With the engine's own limit, a slice a few seconds slow is not stopped.
        /// </summary>
        /// <remarks>
        /// 10 November 2026: a debugger trace made one frame step of a live OS/2 Warp 3 install
        /// take just over two seconds, and the old two-second limit stopped the machine. The
        /// user asked for thirty seconds. <see cref="RunawayMachine"/> overruns by 2500 ms, which
        /// the old limit stopped and the new one must let through.
        /// </remarks>
        [Test]
        public void ASliceAFewSecondsSlow_IsNotStopped_WithTheDefaultLimit()
        {
            EmulationEngine engine = new EmulationEngine();
            Assert.That(engine.RunOverrunStopMs, Is.EqualTo(30000), "the default limit is thirty seconds");
            RunawayMachine machine = new RunawayMachine();
            engine.AttachMachine(machine);
            engine.Start();

            try
            {
                // Two whole slices: long enough for either guard to have fired at two seconds.
                Stopwatch sw = Stopwatch.StartNew();
                while (!engine.HasNotice && sw.ElapsedMilliseconds < 5500)
                {
                    Thread.Sleep(50);
                }

                Assert.That(engine.HasNotice, Is.False,
                    "a slice 2.5 s slow is a busy machine, not a hung one. Got: " + engine.NoticeText);
                Assert.That(engine.WatchdogTripped, Is.False);
            }
            finally
            {
                engine.Stop();
                engine.Dispose();
            }
        }

        /// <summary>
        /// A machine that declares a clock but enables no scheduler still reports its rated speed.
        /// </summary>
        /// <remarks>
        /// RatedClockHz used to read the DeviceScheduler alone and return 0 whenever a machine had
        /// none — which is the normal shape for CpmZ80 and the CP/M 2.2 machine, both of which
        /// declare a clock on their [Machine] attribute. The host then displayed a blank speed for
        /// a machine that knows exactly how fast it should run.
        /// </remarks>
        [Test]
        public void RatedClockHz_ReportsADeclaredClock_WithNoScheduler()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.RunOverrunStopMs = TestOverrunStopMs; // short limit keeps these tests fast
            SlowMachine machine = new SlowMachine(1);
            machine.DeclareClockHz(1_500_000);
            engine.AttachMachine(machine);

            try
            {
                Assert.That(machine.DeviceScheduler, Is.Null,
                    "this fake deliberately has no scheduler, which is the case that regressed");
                Assert.That(engine.RatedClockHz, Is.EqualTo(1_500_000).Within(1.0),
                    "the declared clock must be reported even with no scheduler present");
            }
            finally
            {
                engine.Dispose();
            }
        }

        /// <summary>
        /// The slice timer reads zero when nothing is running.
        /// </summary>
        [Test]
        public void CurrentRunSliceMs_IsZero_WhenNoSliceIsRunning()
        {
            using EmulationEngine engine = new EmulationEngine();

            Assert.That(engine.CurrentRunSliceMs, Is.Zero,
                "with no machine attached and no slice in flight there is nothing to report");
        }
    }
}
