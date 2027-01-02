//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// A bus's one trace object that is both a source for the bus activity window
    /// (<see cref="IBusActivitySource"/>) and a recorder for the <c>bus.*</c> commands and the MCP
    /// (<see cref="IBusTraceSource"/>). A bus package subclasses it, hooks and unhooks its bus
    /// events in <see cref="Hook"/> / <see cref="Unhook"/>, and from its event handlers calls
    /// <see cref="Record"/> (while <see cref="IsTracing"/>) and <see cref="Show"/> (for the
    /// window).
    /// </summary>
    /// <remarks>
    /// <para><b>One hook for both users.</b> The bus events are joined while the trace records OR
    /// a window watches, and left when neither does. With neither, the bus pays only the null
    /// check on its own event it always paid.</para>
    /// <para><b>The filter</b> limits what is RECORDED. The base splits the text
    /// (<see cref="BusTraceFilterText"/>), asks the subclass to check each term
    /// (<see cref="CheckTerm"/>), and hands the taken terms to <see cref="Compile"/>, which turns
    /// them into the subclass's own cheap test. What the window draws is not filtered here.</para>
    /// <para>Call <see cref="SetTracing"/> and <see cref="TrySetFilter"/> from the machine thread
    /// or under the emulation engine's lock, as <see cref="IBusTraceSource"/> says.</para>
    /// </remarks>
    public abstract class TracedBusActivitySourceBase : BusActivitySourceBase, IBusTraceSource
    {
        private readonly object _hookLock = new object();
        private readonly List<BusTraceFilterTerm> _terms = new List<BusTraceFilterTerm>();
        private readonly bool _linesApart;
        private BusTraceRecorder? _recorder;
        private BusTraceRecorder? _lineRecorder;
        private string _filterText = string.Empty;
        private bool _on;
        private bool _hooked;

        /// <summary>
        /// Builds the trace.
        /// </summary>
        /// <param name="name">
        /// The bus's registered name.
        /// </param>
        /// <param name="positionLabel">
        /// What a position is on this bus, for the window.
        /// </param>
        /// <param name="extent">
        /// Number of positions, for the window.
        /// </param>
        /// <param name="kinds">
        /// Kinds this bus records.
        /// </param>
        /// <param name="ringCapacity">
        /// Slots in the window's hand-off ring.
        /// </param>
        /// <param name="linesApart">
        /// True for a bus whose line changes by far outnumber its commands and bytes: line changes get a
        /// store of their own (<see cref="LineRecorder"/>), and each of the two stores drops its oldest
        /// records when full instead of refusing new ones.
        /// </param>
        protected TracedBusActivitySourceBase(string name, string positionLabel, ulong extent, BusActivityKind kinds, int ringCapacity = 4096, bool linesApart = false)
            : base(name, positionLabel, extent, kinds, ringCapacity)
        {
            _linesApart = linesApart;
        }

        /// <summary>
        /// Gets or sets what stamps each record with a time, for example the CPU's cycle count.
        /// Null stamps every record with 0.
        /// </summary>
        public BusTraceClock? Clock { get; set; }

        /// <inheritdoc/>
        public bool IsTracing => _on;

        /// <inheritdoc/>
        public BusTraceRecorder Recorder => _recorder ??= new BusTraceRecorder
        {
            Mode = _linesApart ? BusTraceFullMode.KeepNewest : BusTraceFullMode.KeepFirst,
        };

        /// <inheritdoc/>
        public BusTraceRecorder? LineRecorder
        {
            get
            {
                if (_linesApart && _lineRecorder == null)
                {
                    // One counter for both, until the machine puts its own in.
                    _lineRecorder = new BusTraceRecorder { Mode = BusTraceFullMode.KeepNewest };
                    Recorder.Order ??= new BusTraceOrder();
                    _lineRecorder.Order = Recorder.Order;
                }
                return _lineRecorder;
            }
        }

        /// <inheritdoc/>
        public string FilterText => _filterText;

        /// <inheritdoc/>
        public abstract string FilterHelp { get; }

        /// <summary>
        /// Gets the keys the bus's own test takes as keeping terms (<see cref="CheckTerm"/>, <see cref="Compile"/>),
        /// in lower case. A keeping term on another key, and every term that takes away, goes to
        /// <see cref="BusRecordFilter"/> when the bus hands out its fields (<see cref="IBusFilterFields"/>).
        /// </summary>
        protected abstract string[] OwnFilterKeys { get; }

        /// <summary>
        /// Gets whether the bus events are joined now (the trace records or a window watches).
        /// For tests of the "costs nothing while off" rule.
        /// </summary>
        public bool IsHooked => _hooked;

        /// <inheritdoc/>
        public void SetTracing(bool on)
        {
            if (on == _on)
            {
                return;
            }
            if (on)
            {
                _ = Recorder;
                _ = LineRecorder;
            }
            _on = on;
            UpdateHook(IsAttached);
        }

        /// <inheritdoc/>
        public bool TrySetFilter(string? text, out string error)
        {
            List<BusTraceFilterTerm> terms = new List<BusTraceFilterTerm>();
            if (!BusTraceFilterText.TryParse(text, terms, out error))
            {
                return false;
            }
            // The bus's own test gets the keeping terms on its own keys; the one filter every bus shares gets the rest.
            List<BusTraceFilterTerm> own = new List<BusTraceFilterTerm>();
            if (!BusRecordFilter.TryCompileForRecording(terms, this as IBusFilterFields, OwnFilterKeys, own, out BusRecordFilter? shared, out error))
            {
                return false;
            }
            for (int i = 0; i < own.Count; i++)
            {
                if (!CheckTerm(own[i], out error))
                {
                    return false;
                }
            }

            _terms.Clear();
            _terms.AddRange(own);
            Recorder.Filter = shared;
            BusTraceRecorder? lines = LineRecorder;
            if (lines != null)
            {
                lines.Filter = shared;
            }
            _filterText = text == null ? string.Empty : text.Trim();
            Compile(_terms);
            return true;
        }

        /// <inheritdoc/>
        public abstract string DescribeRecord(in BusTraceRecord record);

        /// <inheritdoc/>
        protected sealed override void OnAttach()
        {
            UpdateHook(true);
        }

        /// <inheritdoc/>
        protected sealed override void OnDetach()
        {
            UpdateHook(false);
        }

        /// <summary>
        /// Joins the bus's events.
        /// </summary>
        protected abstract void Hook();

        /// <summary>
        /// Leaves the bus's events.
        /// </summary>
        protected abstract void Unhook();

        /// <summary>
        /// Says whether a filter term is one this bus knows, with values it can read.
        /// </summary>
        /// <param name="term">
        /// The term.
        /// </param>
        /// <param name="error">
        /// Why it was refused, in plain words; empty when taken.
        /// </param>
        /// <returns>
        /// True when the term is taken.
        /// </returns>
        protected abstract bool CheckTerm(in BusTraceFilterTerm term, out string error);

        /// <summary>
        /// Turns the taken terms into the bus's own test. An empty list records everything.
        /// </summary>
        /// <param name="terms">
        /// The terms, each already passed by <see cref="CheckTerm"/>.
        /// </param>
        protected abstract void Compile(IReadOnlyList<BusTraceFilterTerm> terms);

        /// <summary>
        /// Stores one event in the trace. Call only while <see cref="IsTracing"/> and only for an
        /// event the compiled filter takes.
        /// </summary>
        /// <param name="address">
        /// Where on the bus.
        /// </param>
        /// <param name="value">
        /// The value carried.
        /// </param>
        /// <param name="kind">
        /// What happened.
        /// </param>
        /// <param name="member">
        /// Which device or what else the bus numbers.
        /// </param>
        protected void Record(uint address, uint value, BusActivityKind kind, int member)
        {
            _recorder!.Add(Now(), address, value, kind, member);
        }

        /// <summary>
        /// Stores one event of a moment already read with <see cref="Now"/>, for a bus that makes more than
        /// one thing of an event: they then have one time, and the clock is read once.
        /// </summary>
        /// <param name="time">
        /// The moment.
        /// </param>
        /// <param name="address">
        /// Where on the bus.
        /// </param>
        /// <param name="value">
        /// The value carried.
        /// </param>
        /// <param name="kind">
        /// What happened.
        /// </param>
        /// <param name="member">
        /// Which device did it.
        /// </param>
        protected void RecordAt(ulong time, uint address, uint value, BusActivityKind kind, int member)
        {
            _recorder!.Add(time, address, value, kind, member);
        }

        /// <summary>
        /// Reads the clock the records are stamped with.
        /// </summary>
        /// <returns>
        /// The moment; 0 without a clock.
        /// </returns>
        protected ulong Now()
        {
            BusTraceClock? clock = Clock;
            return clock != null ? clock() : 0;
        }

        /// <summary>
        /// Stores one line change, in the store of its own when the bus has one. The same rules as for
        /// <see cref="Record"/>.
        /// </summary>
        /// <param name="address">
        /// Which line.
        /// </param>
        /// <param name="value">
        /// The lines after the change.
        /// </param>
        /// <param name="member">
        /// Which device did it.
        /// </param>
        protected void RecordLine(uint address, uint value, int member)
        {
            BusTraceClock? clock = Clock;
            (_lineRecorder ?? _recorder!).Add(clock != null ? clock() : 0, address, value, BusActivityKind.Control, member);
        }

        /// <summary>
        /// Hands one event to the window's heat map, when a window watches.
        /// </summary>
        /// <param name="position">
        /// Where on the window's axis.
        /// </param>
        /// <param name="kind">
        /// What happened.
        /// </param>
        /// <param name="value">
        /// A value carried with it.
        /// </param>
        protected void Show(ulong position, BusActivityKind kind, uint value)
        {
            if (IsAttached)
            {
                Push(position, kind, value);
            }
        }

        // Joins the events while anyone needs them, leaves them when nobody does. The window
        // attaches on its own thread, the commands switch on the machine thread: the lock keeps
        // the two from joining twice.
        private void UpdateHook(bool watching)
        {
            lock (_hookLock)
            {
                bool wanted = _on || watching;
                if (wanted && !_hooked)
                {
                    Hook();
                    _hooked = true;
                }
                else if (!wanted && _hooked)
                {
                    Unhook();
                    _hooked = false;
                }
            }
        }
    }
}
