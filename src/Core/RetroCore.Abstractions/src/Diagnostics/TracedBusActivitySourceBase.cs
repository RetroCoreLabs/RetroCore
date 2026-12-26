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
        private BusTraceRecorder? _recorder;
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
        protected TracedBusActivitySourceBase(string name, string positionLabel, ulong extent, BusActivityKind kinds, int ringCapacity = 4096)
            : base(name, positionLabel, extent, kinds, ringCapacity)
        {
        }

        /// <summary>
        /// Gets or sets what stamps each record with a time, for example the CPU's cycle count.
        /// Null stamps every record with 0.
        /// </summary>
        public BusTraceClock? Clock { get; set; }

        /// <inheritdoc/>
        public bool IsTracing => _on;

        /// <inheritdoc/>
        public BusTraceRecorder Recorder => _recorder ??= new BusTraceRecorder();

        /// <inheritdoc/>
        public string FilterText => _filterText;

        /// <inheritdoc/>
        public abstract string FilterHelp { get; }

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
            for (int i = 0; i < terms.Count; i++)
            {
                if (!CheckTerm(terms[i], out error))
                {
                    return false;
                }
            }

            _terms.Clear();
            _terms.AddRange(terms);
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
            BusTraceClock? clock = Clock;
            ulong time = clock != null ? clock() : 0;
            _recorder!.Add(time, address, value, kind, member);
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
