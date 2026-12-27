//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Threading;

namespace RetroCore.Hosting
{
    /// <summary>
    /// The clock the engine paces a machine by, and the waits it makes for that.
    /// </summary>
    /// <remarks>
    /// This class is the computer's own clock. A test gives the engine another one, whose time only
    /// moves when the engine waits. Whether sound and pictures come in time then does not depend on what
    /// else the computer is doing. The watchdog that looks for a machine that hangs always uses the
    /// computer's clock.
    /// </remarks>
    public class HostClock
    {
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

        /// <summary>
        /// Gets the time since the clock was made, in milliseconds.
        /// </summary>
        public virtual double NowMs => _stopwatch.Elapsed.TotalMilliseconds;

        /// <summary>
        /// Lets the calling thread sleep.
        /// </summary>
        /// <param name="milliseconds">
        /// How long, at least.
        /// </param>
        public virtual void Sleep(int milliseconds)
        {
            Thread.Sleep(milliseconds);
        }

        /// <summary>
        /// Lets other threads run, without a wait.
        /// </summary>
        public virtual void Yield()
        {
            Thread.Yield();
        }
    }
}
