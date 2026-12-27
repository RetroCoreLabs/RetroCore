//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>Told that a wait is over, on the machine's thread.</summary>
    /// <param name="wait">The wait.</param>
    public delegate void BusEventWaitFound(BusEventWait wait);

    /// <summary>
    /// Waits for one event on a bus: <c>bus.wait</c>. It is started on the machine's thread and waited
    /// for on another one, so the machine runs on meanwhile.
    /// </summary>
    public sealed class BusEventWait : IDisposable
    {
        private readonly ManualResetEventSlim _found = new ManualResetEventSlim();
        private readonly BusEventWaitFound? _tell;
        private BusTraceWatch? _watch;

        private BusEventWait(BusEventWaitFound? tell)
        {
            _tell = tell;
        }

        /// <summary>Gets whether the event came.</summary>
        public bool IsFound => _found.IsSet;

        /// <summary>Gets the event in words; empty until it comes.</summary>
        public string Words { get; private set; } = string.Empty;

        /// <summary>Gets the number of its record; 0 until it comes.</summary>
        public long Record { get; private set; }

        /// <summary>Gets the time of its record, in cycles of the clock the machine declares.</summary>
        public ulong Time { get; private set; }

        /// <summary>Starts to look for an event. On the machine's thread.</summary>
        /// <param name="trace">The bus's trace, which must be on.</param>
        /// <param name="text">The event.</param>
        /// <param name="tell">Whom to tell when it comes; null when somebody calls <see cref="Wait"/>.</param>
        /// <param name="wait">The wait, or null when the event was refused.</param>
        /// <param name="error">Why it was refused, in plain words; empty when taken.</param>
        /// <returns>True when it was taken.</returns>
        public static bool TryStart(IBusTraceSource trace, string? text, BusEventWaitFound? tell, out BusEventWait? wait, out string error)
        {
            wait = null;
            if (!trace.IsTracing)
            {
                error = "The " + trace.Name + " trace is off, so no event can be seen. Switch it on with: bus.trace on " + BusDebugRegistry.IdOf(trace.Name) + ".";
                return false;
            }
            BusEventWait made = new BusEventWait(tell);
            if (!BusTraceWatch.TryCreate(trace, text, made.OnHit, out BusTraceWatch? watch, out error))
            {
                made.Dispose();
                return false;
            }
            made._watch = watch;
            watch!.Start();
            wait = made;
            return true;
        }

        /// <summary>
        /// Waits until the event came or the time is up. Never on the machine's thread: the machine
        /// would stand still and nothing would come.
        /// </summary>
        /// <param name="milliseconds">The longest time to wait, in real time.</param>
        /// <returns>True when it came.</returns>
        public bool Wait(int milliseconds) => _found.Wait(milliseconds);

        /// <summary>Stops looking. On the machine's thread.</summary>
        public void Stop()
        {
            _watch?.Stop();
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            _found.Dispose();
        }

        private void OnHit(BusTraceWatch watch, in BusTraceRecord record)
        {
            watch.Stop();
            Words = watch.Describe(in record);
            Record = record.Number;
            Time = record.Time;
            _found.Set();
            _tell?.Invoke(this);
        }
    }
}
