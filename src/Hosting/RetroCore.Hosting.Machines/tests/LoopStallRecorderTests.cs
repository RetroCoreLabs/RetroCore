//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Hosting.Machines.Session;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The loop stall recorder: a step that lasts too long is named once at one second, again at
    /// five, and once more when it ends; a quick step is never reported. The tests give the clock
    /// (one tick is one millisecond) and do the watcher's look themselves, so nothing sleeps.
    /// </summary>
    [TestFixture]
    public sealed class LoopStallRecorderTests
    {
        // ── Fields ──

        private static readonly string[] Steps = { "reading window messages", "drawing the frame" };
        private long _now;
        private List<string> _reports = null!;
        private LoopStallRecorder _recorder = null!;

        // ── Set-up ──

        /// <summary>
        /// A recorder on a clock the test moves by hand.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _now = 10_000;
            _reports = new List<string>();
            _recorder = new LoopStallRecorder(Steps, message => _reports.Add(message), () => _now, 1000);
        }

        // ── Tests ──

        /// <summary>
        /// Lets time go by with the watcher looking every 100 ms, as its thread does, and once
        /// more at the end.
        /// </summary>
        private void Look(long milliseconds)
        {
            long end = _now + milliseconds;
            while (_now + 100 < end)
            {
                _now += 100;
                _recorder.Check();
            }
            _now = end;
            _recorder.Check();
        }

        /// <summary>
        /// Steps that each take a few milliseconds are never reported, however long the loop runs.
        /// </summary>
        [Test]
        public void QuickSteps_AreNeverReported()
        {
            for (int pass = 0; pass < 1000; pass++)
            {
                _recorder.Enter(0);
                _now += 3;
                _recorder.Check();
                _recorder.Enter(1);
                _now += 12;
                _recorder.Check();
                _recorder.Leave();
                _now += 16;
                _recorder.Check();
            }

            Assert.That(_reports, Is.Empty);
        }

        /// <summary>
        /// A step still running after one second is named once, however often the watcher looks;
        /// at five seconds it is named again with what Windows does then; when it ends, how long it
        /// took is said.
        /// </summary>
        [Test]
        public void AStuckStep_IsNamedAtOneSecond_AtFiveSeconds_AndWhenItEnds()
        {
            _recorder.Enter(1);

            Look(999);
            Assert.That(_reports, Is.Empty);

            Look(1);
            Look(500);
            Assert.That(_reports, Has.Count.EqualTo(1));
            Assert.That(_reports[0], Is.EqualTo("The step 'drawing the frame' has lasted 1000 ms and still runs."));

            Look(3500);
            Look(2000);
            Assert.That(_reports, Has.Count.EqualTo(2));
            Assert.That(_reports[1], Does.StartWith("The step 'drawing the frame' has lasted 5000 ms and still runs."));
            Assert.That(_reports[1], Does.Contain("Not responding"));

            _recorder.Enter(0);
            Assert.That(_reports, Has.Count.EqualTo(3));
            Assert.That(_reports[2], Is.EqualTo("The step 'drawing the frame' ended after 7000 ms."));
        }

        /// <summary>
        /// A slow step the watcher never caught (it began and ended between two looks) is still
        /// reported when it ends, with the detail number given at its start.
        /// </summary>
        [Test]
        public void ASlowStepTheWatcherMissed_IsReportedWhenItEnds_WithItsDetail()
        {
            _recorder.Enter(0, 0x401);
            _now += 2500;
            _recorder.Leave();

            Assert.That(_reports, Has.Count.EqualTo(1));
            Assert.That(_reports[0], Is.EqualTo("The step 'reading window messages (0x401)' ended after 2500 ms."));
        }

        /// <summary>
        /// Between two passes the loop is in no step: the wait there is never reported.
        /// </summary>
        [Test]
        public void TheTimeBetweenTwoPasses_IsNotAStep()
        {
            _recorder.Enter(0);
            _now += 5;
            _recorder.Leave();
            Look(60_000);
            _recorder.Enter(0);

            Assert.That(_reports, Is.Empty);
        }

        /// <summary>
        /// When the watcher's own looks are far apart, the whole program stood still, and that is
        /// said (with the step the loop was in reported as well).
        /// </summary>
        [Test]
        public void WhenTheWatcherItselfWasHeld_TheWholeProgramStoodStill()
        {
            _recorder.Enter(0);
            _recorder.Check();
            _now += 100;
            _recorder.Check();
            Assert.That(_reports, Is.Empty);

            _now += 4000;
            _recorder.Check();

            Assert.That(_reports, Has.Count.EqualTo(2));
            Assert.That(_reports[0], Does.StartWith("The whole program stood still for 4000 ms"));
            Assert.That(_reports[1], Does.Contain("'reading window messages' has lasted 4100 ms"));
        }

        /// <summary>
        /// A second stuck step is reported on its own, also when it is the same step as before.
        /// </summary>
        [Test]
        public void EachStuckStep_IsReportedOnItsOwn()
        {
            _recorder.Enter(1);
            Look(1200);
            _recorder.Enter(1);
            Look(1300);

            Assert.That(_reports, Has.Count.EqualTo(3));
            Assert.That(_reports[0], Does.Contain("has lasted 1000 ms"));
            Assert.That(_reports[1], Does.Contain("ended after 1200 ms"));
            Assert.That(_reports[2], Does.Contain("has lasted 1000 ms"));
        }
    }
}
