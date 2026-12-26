//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.S370Channel;
using RetroCore.Devices.S370.CommLines;

namespace RetroCore.Devices.S370.Tcu2703
{
    /// <summary>A 2703 line met something the manuals leave open or that is not built.</summary>
    /// <param name="message">What, with the manual and page.</param>
    public delegate void Ibm2703Problem(string message);

    /// <summary>
    /// An IBM 2703 Transmission Control with one line set: one subchannel per line on a
    /// multiplexer channel (GA27-2703-2 page 13: "Each communications line is assigned a unique
    /// address"). It is the scheduled device of its lines: it sleeps until a line's next bit time,
    /// its far end's next poll or a timer, and runs the lines up to the machine's time.
    /// </summary>
    /// <remarks>
    /// <para>The common controls are shared: while the 2703 performs a reset it answers every line's
    /// selection with Busy, Status Modifier and Control Unit End for 5.1 ms (page 29), and gives
    /// Control Unit End to each refused line when the reset is over.</para>
    /// <para>Something the manuals leave open, or that is not built, throws
    /// <see cref="NotSupportedException"/> inside one line, and only that line answers it; the other
    /// lines go on. At initial selection the command gets Unit Check with Command Reject (GA27-2703-2
    /// page 30: a command not acceptable to the 2703 gets Unit Check at initial selection; pages
    /// 31-34.1: Command Reject is "a command that is not defined or cannot be executed by the 2703").
    /// Met at a command's start or in the middle of an operation, that one command ends with Channel
    /// End, Device End and Unit Check, sense Equipment Check (page 31: a check condition detected
    /// within the 2703). The sense byte is per line (MCW-2), and nothing in the manual stops a whole
    /// line set. Each gap is named once per line through <see cref="Problem"/> and
    /// <see cref="LastProblem"/>, so a program that polls the line again and again does not fill
    /// the machine's problem list.</para>
    /// </remarks>
    public sealed class Ibm2703 : IWakeableDevice
    {
        /// <summary>The 2703's busy time after a reset: 5.1 ms (page 29).</summary>
        public const long ResetNanoseconds = 5_100_000;

        private readonly Tcu2703Line[] _lines;
        private readonly bool[] _refused;
        private DeviceWake? _wake;
        private double _clockHz = 1e9;
        private long _now;
        private long _resetUntil;
        private bool _onlyReschedule;

        /// <summary>Make the line set.</summary>
        /// <param name="group">Its settings.</param>
        /// <param name="stations">The far end of each line, or null entries (or a null array) for none.</param>
        /// <exception cref="ArgumentException">A far end is an <see cref="HdlcFrameStation"/>: a 2703 has no SDLC lines.</exception>
        public Ibm2703(Tcu2703Group group, ILineStation?[]? stations)
        {
            ArgumentNullException.ThrowIfNull(group);
            group.Validate();
            Group = group;
            _lines = new Tcu2703Line[group.Lines];
            _refused = new bool[group.Lines];
            for (int i = 0; i < _lines.Length; i++)
            {
                ILineStation? station = stations != null && i < stations.Length ? stations[i] : null;

                // An HDLC frame far end takes SDLC frames apart; a 2703 line carries binary
                // synchronous or start-stop characters, which have no flags and no frame check.
                if (station is HdlcFrameStation)
                {
                    throw new ArgumentException("line " + i.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " of the 2703: an HDLC frame far end is for SDLC lines (a 3705's); a 2703 line sends "
                        + (group.Kind == Tcu2703LineKind.BinarySynchronous ? "binary synchronous characters with SYN, not SDLC frames" : "start-stop characters, not SDLC frames")
                        + " - use a TCP line end (bits as records) instead.", nameof(stations));
                }

                _lines[i] = new Tcu2703Line(this, group, i, station);
            }
        }

        /// <summary>A line met something the manuals leave open, or that is not built (once per line and gap).</summary>
        public event Ibm2703Problem? Problem;

        /// <summary>Gets the settings.</summary>
        public Tcu2703Group Group { get; }

        /// <summary>Gets the number of lines.</summary>
        public int LineCount => _lines.Length;

        /// <summary>Gets the last problem a line met, or empty.</summary>
        public string LastProblem { get; private set; } = string.Empty;

        /// <summary>Gets the machine time the lines have been run to.</summary>
        public long Now => _now;

        /// <summary>Gets a value indicating whether the common controls are busy with a reset (page 29).</summary>
        internal bool Resetting => _now < _resetUntil;

        /// <summary>A line.</summary>
        /// <param name="index">0 to <see cref="LineCount"/> - 1.</param>
        /// <returns>The line, an <see cref="IS370Device"/> to attach at its address.</returns>
        public Tcu2703Line Line(int index) => _lines[index];

        /// <summary>The 2703 performs a general reset (a system reset reached every line): busy for 5.1 ms.</summary>
        public void GeneralReset()
        {
            CatchUp();
            _resetUntil = _now + ResetNanoseconds;
            Reschedule();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            long due = long.MaxValue;
            if (_resetUntil > _now) due = _resetUntil;
            for (int i = 0; i < _lines.Length; i++)
            {
                long d = _lines[i].NextDue(_now);
                if (d < due) due = d;
            }

            return due == long.MaxValue ? IWakeableDevice.NoWorkUntilWoken : WakeClocks.Until(_now, due, _clockHz);
        }

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick)
        {
            long now = tick.EmulatedNanoseconds;
            if (now < _now)
            {
                // The machine was reset and its time began again.
                long back = _now - now;
                for (int i = 0; i < _lines.Length; i++) _lines[i].TimeWentBack(back);
                _resetUntil = 0;
            }

            _now = now;
            if (_onlyReschedule) return;
            if (_resetUntil != 0 && now >= _resetUntil)
            {
                _resetUntil = 0;
                for (int i = 0; i < _lines.Length; i++)
                {
                    if (!_refused[i]) continue;
                    _refused[i] = false;
                    _lines[i].RaiseStatus(S370UnitStatus.ControlUnitEnd);
                }
            }

            for (int i = 0; i < _lines.Length; i++)
            {
                try
                {
                    _lines[i].Run(now);
                }
                catch (NotSupportedException ex)
                {
                    // Met in the middle of an operation: that line's command ends with equipment
                    // check; the other lines run on in this same clock.
                    _lines[i].EndOnGap(ex.Message);
                }
            }
        }

        /// <summary>Bring the lines up to now: waking a sleeping device clocks it first.</summary>
        internal void CatchUp() => _wake?.Invoke();

        /// <summary>
        /// A line's next work time moved earlier: the scheduler asks <see cref="ClocksUntilWork"/>
        /// again. The lines were caught up when the call began, and this wake runs none of them,
        /// so no line can end an operation inside the channel's call.
        /// </summary>
        internal void Reschedule()
        {
            _onlyReschedule = true;
            try
            {
                _wake?.Invoke();
            }
            finally
            {
                _onlyReschedule = false;
            }
        }

        /// <summary>A selection during the reset: control unit busy, and control unit end owed (page 29).</summary>
        internal S370UnitStatus RefuseWhileResetting(Tcu2703Line line)
        {
            _refused[line.Index] = true;
            return S370UnitStatus.Busy | S370UnitStatus.StatusModifier | S370UnitStatus.ControlUnitEnd;
        }

        /// <summary>
        /// Keep and raise a problem a line met. The line has already answered it on its own; the
        /// other lines are not touched. The line calls this once per gap (see
        /// <see cref="Tcu2703Line"/>), so a polling program cannot flood the problem list.
        /// </summary>
        /// <param name="message">What, with the manual and page.</param>
        internal void Report(string message)
        {
            LastProblem = message;
            Problem?.Invoke(message);
        }
    }
}
