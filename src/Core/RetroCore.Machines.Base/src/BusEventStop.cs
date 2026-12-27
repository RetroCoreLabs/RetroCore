//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>One event that stops the machine, see <see cref="BusEventStops"/>.</summary>
    public sealed class BusEventStop
    {
        private readonly BusEventStops _list;
        private readonly MachineBase _machine;

        /// <summary>Builds it.</summary>
        /// <param name="list">The list it is in.</param>
        /// <param name="number">Its number in the list.</param>
        /// <param name="machine">The machine to stop.</param>
        /// <param name="busId">The bus's id.</param>
        internal BusEventStop(BusEventStops list, int number, MachineBase machine, string busId)
        {
            _list = list;
            Number = number;
            BusId = busId;
            _machine = machine;
        }

        /// <summary>Gets its number in the list, from 1.</summary>
        public int Number { get; }

        /// <summary>Gets the id of the bus.</summary>
        public string BusId { get; }

        /// <summary>Gets the event as it was asked for.</summary>
        public string Text => Watch.Text;

        /// <summary>Gets how often it stopped the machine.</summary>
        public int Hits { get; private set; }

        /// <summary>Gets or sets what looks for the event.</summary>
        internal BusTraceWatch Watch { get; set; } = null!;

        /// <summary>
        /// Says why it cannot come now: the trace is off, or its filter leaves the event out.
        /// </summary>
        /// <returns>The words, or empty when it can come.</returns>
        public string WhyNot()
        {
            if (!Watch.Trace.IsTracing)
            {
                return "the trace is off";
            }
            BusTraceWatch.TryCreate(Watch.Trace, Text, OnHit, out _, out string error);
            return error;
        }

        /// <summary>
        /// The event came. The CPU gets the debugger's pause, the same as at a breakpoint, so the
        /// machine stops after the present instruction and the debugger's continue starts it again.
        /// </summary>
        /// <param name="watch">What found it.</param>
        /// <param name="record">The record.</param>
        internal void OnHit(BusTraceWatch watch, in BusTraceRecord record)
        {
            Hits++;
            _list.Came(_machine, "Bus event on " + BusId + " (" + Text + "): " + watch.Describe(in record));
        }
    }
}
