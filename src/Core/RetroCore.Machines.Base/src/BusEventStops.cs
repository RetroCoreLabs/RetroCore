//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// The bus events that stop a machine (<c>bus.stop</c>), one list for each machine
    /// (<see cref="BusDebugRegistry.Stops"/>), so the commands, the MCP tools and the windows show the
    /// same one. Change it on the machine's thread or under the emulation engine's lock.
    /// </summary>
    public sealed class BusEventStops
    {
        private readonly List<BusEventStop> _stops = new List<BusEventStop>();
        private int _next = 1;
        private MachineBase? _stopped;
        private bool _justCame;

        /// <summary>Gets the stops, oldest first.</summary>
        public IReadOnlyList<BusEventStop> All => _stops;

        /// <summary>
        /// Gets why the machine stands still, when a bus event stopped it; empty when none did or it
        /// runs again.
        /// </summary>
        public string Reason => _stopped != null && _stopped.Cpu.StopMode == CPU.Base.StopMode.PAUSED ? _stopped.Cpu.LastStopReason : string.Empty;

        /// <summary>
        /// Says once whether a bus event has stopped the machine, for the host that runs it: it then
        /// gives it no more time until the user lets it run again.
        /// </summary>
        /// <returns>True after an event came.</returns>
        public bool TakeJustCame()
        {
            bool came = _justCame;
            _justCame = false;
            return came;
        }

        /// <summary>
        /// Lets the CPU go again when a bus event paused it. The host calls it when the user lets the
        /// machine run; it leaves a pause of the debugger's alone.
        /// </summary>
        public void LetGo()
        {
            if (Reason.Length > 0)
            {
                _stopped!.Cpu.ClearStopMode();
            }
            _stopped = null;
        }

        /// <summary>Adds an event that stops the machine each time it comes.</summary>
        /// <param name="machine">The machine.</param>
        /// <param name="bus">The bus, which must have a trace that is on.</param>
        /// <param name="text">The event.</param>
        /// <param name="stop">The stop, or null when it was refused.</param>
        /// <param name="error">Why it was refused, in plain words; empty when taken.</param>
        /// <returns>True when it was taken.</returns>
        public bool TryAdd(MachineBase machine, in DebugBusEntry bus, string? text, out BusEventStop? stop, out string error)
        {
            stop = null;
            IBusTraceSource? trace = bus.Trace;
            if (trace == null)
            {
                error = "The " + bus.Name + " bus has no recorder yet.";
                return false;
            }
            if (!trace.IsTracing)
            {
                error = "The " + bus.Name + " trace is off, so no event can be seen. Switch it on with: bus.trace on " + bus.Id + ".";
                return false;
            }
            BusEventStop made = new BusEventStop(this, _next, machine, bus.Id);
            if (!BusTraceWatch.TryCreate(trace, text, made.OnHit, out BusTraceWatch? watch, out error))
            {
                return false;
            }
            _next++;
            made.Watch = watch!;
            watch!.Start();
            _stops.Add(made);
            stop = made;
            return true;
        }

        /// <summary>An event came: stops the machine.</summary>
        /// <param name="machine">The machine.</param>
        /// <param name="reason">What came.</param>
        internal void Came(MachineBase machine, string reason)
        {
            machine.Cpu.EnterStopMode(CPU.Base.StopMode.PAUSED, reason);

            // Some machines look at the CPU's stop mode only between slices of thousands of
            // instructions (the C64); every machine's Run looks at this request after each one.
            machine.Stop();
            _stopped = machine;
            _justCame = true;
        }

        /// <summary>Takes one stop away.</summary>
        /// <param name="number">Its number.</param>
        /// <returns>False when there is none with that number.</returns>
        public bool Remove(int number)
        {
            for (int i = 0; i < _stops.Count; i++)
            {
                if (_stops[i].Number == number)
                {
                    _stops[i].Watch.Stop();
                    _stops.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>Takes every stop away.</summary>
        /// <returns>How many there were.</returns>
        public int Clear()
        {
            int count = _stops.Count;
            for (int i = 0; i < count; i++)
            {
                _stops[i].Watch.Stop();
            }
            _stops.Clear();
            return count;
        }
    }
}
