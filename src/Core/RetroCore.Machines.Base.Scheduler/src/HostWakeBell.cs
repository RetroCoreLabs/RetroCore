//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;

namespace RetroCore.Machines.Base.Scheduler
{
    /// <summary>
    /// The machine's wake bell: any thread rings it when it has handed the machine something to
    /// do, so a machine thread asleep in an idle wait wakes at once instead of at the end of its
    /// sleep.
    /// </summary>
    /// <remarks>
    /// <para>The bell carries no work itself. Whoever rings it has first put the work where the
    /// machine thread finds it: a device's host wake (<see cref="DeviceScheduler"/> keeps those),
    /// a stop request, a host command waiting for the machine. A host thread never touches the
    /// scheduler; it only rings.</para>
    /// <para>The machine thread sleeps with <see cref="IsRung"/> looked at first and the
    /// <see cref="Handle"/> waited on, and calls <see cref="TakeRung"/> after it wakes. A ring
    /// between the look and the wait sets the handle, so the wait ends at once; a ring is never
    /// lost. Only the first ring after a <see cref="TakeRung"/> makes a kernel call, so a
    /// burst of bytes costs one.</para>
    /// </remarks>
    public sealed class HostWakeBell
    {
        private readonly AutoResetEvent _event = new AutoResetEvent(false);

        // 1 from a ring until the machine thread takes it.
        private int _rung;

        // Rings that set the handle.
        private long _rings;

        /// <summary>Gets a value indicating whether the bell has been rung since the last <see cref="TakeRung"/>.</summary>
        public bool IsRung => Volatile.Read(ref _rung) != 0;

        /// <summary>Gets the handle a sleeping machine thread waits on; set by a ring.</summary>
        public WaitHandle Handle => _event;

        /// <summary>Gets the number of rings that set the handle (first ring after each take), for tests and measurements.</summary>
        public long Rings => Volatile.Read(ref _rings);

        /// <summary>Ring the bell. Any thread.</summary>
        public void Ring()
        {
            if (Interlocked.Exchange(ref _rung, 1) != 0) return;
            Interlocked.Increment(ref _rings);
            _event.Set();
        }

        /// <summary>
        /// Take the ring, if any, so the next sleep is not ended by it. Call on the machine thread.
        /// </summary>
        /// <returns>True when the bell had been rung.</returns>
        public bool TakeRung()
        {
            if (Interlocked.Exchange(ref _rung, 0) == 0) return false;

            // A ring between the exchange and this reset leaves the flag set with the handle clear:
            // the next sleep looks at IsRung first and does not sleep, so that ring is not lost.
            _event.Reset();
            return true;
        }
    }
}
