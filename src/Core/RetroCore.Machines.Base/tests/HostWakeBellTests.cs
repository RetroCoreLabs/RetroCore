//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Threading;
using RetroCore.Machines.Base.Scheduler;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// The machine's wake bell and the sleep that ends on it (<see cref="HostSleep.Microseconds(long, WaitHandle)"/>).
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class HostWakeBellTests
    {
        [Test]
        public void A_ring_from_another_thread_ends_a_long_sleep_at_once()
        {
            HostWakeBell bell = new HostWakeBell();
            Stopwatch sw = Stopwatch.StartNew();
            Thread ringer = new Thread(() =>
            {
                Thread.Sleep(30);
                bell.Ring();
            });
            ringer.Start();
            bool woken = HostSleep.Microseconds(2_000_000, bell.Handle);
            long ms = sw.ElapsedMilliseconds;
            ringer.Join();
            Assert.That(woken, Is.True, "the bell ended the sleep");
            Assert.That(ms, Is.InRange(25, 200), "about 30 ms, not the 2 s asked for");
            Assert.That(bell.TakeRung(), Is.True);
        }

        [Test]
        public void Without_a_ring_the_sleep_lasts_its_time()
        {
            HostWakeBell bell = new HostWakeBell();
            Stopwatch sw = Stopwatch.StartNew();
            bool woken = HostSleep.Microseconds(20_000, bell.Handle);
            Assert.That(woken, Is.False);
            Assert.That(sw.ElapsedMilliseconds, Is.GreaterThanOrEqualTo(15));
        }

        [Test]
        public void A_ring_before_the_sleep_is_not_lost()
        {
            // Rung while the machine thread was busy: the next sleep looks at IsRung, or the
            // handle is still set and the wait ends at once.
            HostWakeBell bell = new HostWakeBell();
            bell.Ring();
            Assert.That(bell.IsRung, Is.True);
            Stopwatch sw = Stopwatch.StartNew();
            Assert.That(HostSleep.Microseconds(1_000_000, bell.Handle), Is.True);
            Assert.That(sw.ElapsedMilliseconds, Is.LessThan(50));
        }

        [Test]
        public void A_taken_ring_does_not_end_the_next_sleep()
        {
            HostWakeBell bell = new HostWakeBell();
            bell.Ring();
            bell.Ring();
            Assert.That(bell.Rings, Is.EqualTo(1), "one kernel signal for a burst");
            Assert.That(bell.TakeRung(), Is.True);
            Assert.That(bell.TakeRung(), Is.False);
            Assert.That(HostSleep.Microseconds(10_000, bell.Handle), Is.False);
        }
    }
}
