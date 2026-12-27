//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Hosting.Machines.Bootstrap
{
    /// <summary>
    /// For a host with a plain loop of its own that runs the machine on a thread: lets the loop and the
    /// commands take turns.
    /// </summary>
    /// <remarks>
    /// Give <see cref="IsHeldByCaller"/> and <see cref="Run"/> to <see cref="CliBootstrapOptions"/>, and run
    /// each slice of the machine inside <see cref="RunSlice"/>. A host with an EmulationEngine does not
    /// need this: its Invoke does the same.
    /// </remarks>
    public sealed class MachineGate
    {
        private readonly object _lock = new object();
        private int _waiting;

        /// <summary>
        /// Gets whether the calling thread is inside <see cref="Run"/> or <see cref="RunSlice"/>.
        /// </summary>
        /// <returns>True when the machine is this thread's now.</returns>
        public bool IsHeldByCaller() => Monitor.IsEntered(_lock);

        /// <summary>
        /// Runs work on the machine between two slices.
        /// </summary>
        /// <param name="action">The work.</param>
        public void Run(MachineThreadAction action)
        {
            // Counted before the wait: the loop frees the lock and takes it again at once, and the lock
            // is not given in turn, so without this the work could wait for ever.
            Interlocked.Increment(ref _waiting);
            try
            {
                lock (_lock)
                {
                    action();
                }
            }
            finally
            {
                Interlocked.Decrement(ref _waiting);
            }
        }

        /// <summary>
        /// Runs one slice of the machine; work that waits goes first.
        /// </summary>
        /// <param name="slice">The slice.</param>
        public void RunSlice(MachineThreadAction slice)
        {
            while (Volatile.Read(ref _waiting) > 0)
            {
                Thread.Sleep(0);
            }
            lock (_lock)
            {
                slice();
            }
        }
    }
}
