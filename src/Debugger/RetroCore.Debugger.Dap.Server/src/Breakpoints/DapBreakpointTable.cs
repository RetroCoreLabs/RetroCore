//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace RetroCore.Debugger.Dap.Server.Breakpoints
{
    /// <summary>
    /// O(1) PC-keyed instruction-breakpoint table. Queried from the CPU's
    /// execute loop via <see cref="Contains"/> — the happy path returns false
    /// in a single dictionary lookup, so zero-breakpoint sessions pay nothing.
    /// </summary>
    public sealed class DapBreakpointTable
    {
        private readonly Dictionary<uint, BreakpointEntry> _byAddress = new Dictionary<uint, BreakpointEntry>();
        private readonly Dictionary<int, uint> _byId = new Dictionary<int, uint>();

        /// <summary>
        /// The condition and hit count rule of the break points that have one, by address. Most
        /// break points have none, so <see cref="Contains"/> stays one lookup.
        /// </summary>
        private readonly Dictionary<uint, DapBreakpointCheck> _checks = new Dictionary<uint, DapBreakpointCheck>();

        /// <summary>
        /// Addresses where a one-time stop (step over, step out) lies on top of a break point
        /// the user set. The user's entry stays as it is; this set only remembers that the
        /// next arrival there stops whatever the user's condition says, once.
        /// </summary>
        private readonly HashSet<uint> _oneShotOver = new HashSet<uint>();
        // On or off, count and last time, per address. Made the first time it is needed.
        private readonly Dictionary<uint, DapBreakpointUse> _uses = new Dictionary<uint, DapBreakpointUse>();
        private volatile BoundBreakpoint[] _bound = System.Array.Empty<BoundBreakpoint>();
        private int _nextId = 1;
        private bool _hadAny;

        /// <summary>Raised when <see cref="HasAny"/> has changed.</summary>
        public delegate void HasAnyChangedHandler();

        /// <summary>Raised when the first breakpoint has come or the last one has gone.</summary>
        public event HasAnyChangedHandler? HasAnyChanged;

        /// <summary>True when at least one breakpoint is installed.</summary>
        public bool HasAny => _byAddress.Count > 0 || _bound.Length > 0;

        /// <summary>
        /// Gets the break points that need more than a look at the program's address. A new array is put in place
        /// at each change, so the CPU's thread can go through it at any time.
        /// </summary>
        public BoundBreakpoint[] Bound => _bound;

        /// <summary>Fast hot-path check — is <paramref name="pc"/> a breakpoint address?</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Contains(uint pc) => _byAddress.ContainsKey(pc);

        /// <summary>Resolve the breakpoint id at <paramref name="pc"/>, or <c>0</c> when none.</summary>
        public int GetId(uint pc)
        {
            if (_byAddress.TryGetValue(pc, out BreakpointEntry entry))
            {
                return entry.Id;
            }
            return 0;
        }

        /// <summary>
        /// Gives the condition and hit count rule of the break point at an address.
        /// </summary>
        /// <param name="pc">The address.</param>
        /// <param name="check">Receives the check.</param>
        /// <returns><see langword="false"/> when the break point there stops every time.</returns>
        public bool TryGetCheck(uint pc, out DapBreakpointCheck? check) => _checks.TryGetValue(pc, out check);

        /// <summary>
        /// Says whether a client's break point lies at the address (not only the one-time stop
        /// of a step over or step out).
        /// </summary>
        /// <param name="address">The address.</param>
        /// <returns>True for a client's break point.</returns>
        public bool IsUserBreakpoint(uint address)
        {
            return _byAddress.TryGetValue(address, out BreakpointEntry e) && !e.IsOneShot;
        }

        /// <summary>
        /// On or off, count and last time of the break point at an address. Made when it is
        /// first asked for.
        /// </summary>
        /// <param name="address">The address of a client's break point.</param>
        /// <returns>The record for that break point.</returns>
        public DapBreakpointUse UseAt(uint address)
        {
            if (!_uses.TryGetValue(address, out DapBreakpointUse? use))
            {
                use = new DapBreakpointUse();
                _uses[address] = use;
            }
            return use;
        }

        /// <summary>The same as <see cref="UseAt"/>, without making one.</summary>
        /// <param name="address">The address.</param>
        /// <param name="use">The record, when there is one.</param>
        /// <returns>False while the break point has not been reached or switched.</returns>
        public bool TryGetUse(uint address, out DapBreakpointUse? use) => _uses.TryGetValue(address, out use);

        /// <summary>Finds the address of a client's break point by its number.</summary>
        /// <param name="id">The break point's number.</param>
        /// <param name="address">Its address.</param>
        /// <returns>False when there is no client's break point with that number.</returns>
        public bool TryGetAddress(int id, out uint address)
        {
            return _byId.TryGetValue(id, out address) && IsUserBreakpoint(address);
        }

        /// <summary>
        /// Gives the numbers from <paramref name="first"/> on to the break points that follow. The tables of
        /// several processors behind one connection have ranges of their own.
        /// </summary>
        /// <param name="first">
        /// The number of the next break point.
        /// </param>
        internal void StartNumbersAt(int first) => _nextId = first;

        /// <summary>
        /// Finds the place of a client's break point by its number.
        /// </summary>
        /// <param name="id">
        /// The number.
        /// </param>
        /// <param name="place">
        /// Receives the place.
        /// </param>
        /// <returns>
        /// False when there is no client's break point with that number.
        /// </returns>
        public bool TryGetPlace(int id, out BreakpointPlace place)
        {
            if (TryGetAddress(id, out uint address))
            {
                place = address;
                return true;
            }
            BoundBreakpoint[] bound = _bound;
            for (int i = 0; i < bound.Length; i++)
            {
                if (bound[i].Entry.Id != id) continue;
                place = bound[i].Entry.Place;
                return true;
            }
            place = default;
            return false;
        }

        /// <summary>
        /// Gives the number of the client's break point at a place.
        /// </summary>
        /// <param name="place">
        /// The place.
        /// </param>
        /// <returns>
        /// The number, or 0 when there is none.
        /// </returns>
        public int GetIdAt(in BreakpointPlace place)
        {
            if (place.IsPlain) return IsUserBreakpoint(place.Address) ? GetId(place.Address) : 0;
            return FindBound(place)?.Entry.Id ?? 0;
        }

        /// <summary>
        /// The same as <see cref="UseAt"/> for any place.
        /// </summary>
        /// <param name="place">
        /// The place of a client's break point.
        /// </param>
        /// <returns>
        /// The record, or null while the break point has not been reached or switched.
        /// </returns>
        public DapBreakpointUse? FindUse(in BreakpointPlace place)
        {
            if (!place.IsPlain) return FindBound(place)?.Use;
            return _uses.TryGetValue(place.Address, out DapBreakpointUse? use) ? use : null;
        }

        /// <summary>
        /// Puts a break point at a place. One that is there already is replaced.
        /// </summary>
        /// <param name="place">
        /// The place.
        /// </param>
        /// <param name="condition">
        /// The condition as sent.
        /// </param>
        /// <param name="hitCondition">
        /// The hit count rule as sent.
        /// </param>
        /// <param name="check">
        /// The texts read and ready to be asked; null when the break point stops every time.
        /// </param>
        /// <param name="logMessage">
        /// The message as sent.
        /// </param>
        /// <returns>
        /// The number of the new break point.
        /// </returns>
        public int AddAt(in BreakpointPlace place, string? condition, string? hitCondition, DapBreakpointCheck? check, string? logMessage)
        {
            if (place.IsPlain) return Add(place.Address, condition, hitCondition, check, logMessage);
            int id = _nextId++;
            List<BoundBreakpoint> now = new List<BoundBreakpoint>(_bound.Length + 1);
            for (int i = 0; i < _bound.Length; i++)
            {
                if (_bound[i].Entry.Place != place) now.Add(_bound[i]);
            }
            now.Add(new BoundBreakpoint(new BreakpointEntry(id, place, condition, hitCondition, isOneShot: false, logMessage), check));
            _bound = now.ToArray();
            CountChanged();
            return id;
        }

        private BoundBreakpoint? FindBound(in BreakpointPlace place)
        {
            BoundBreakpoint[] bound = _bound;
            for (int i = 0; i < bound.Length; i++)
            {
                if (bound[i].Entry.Place == place) return bound[i];
            }
            return null;
        }

        private bool RemoveBound(int id)
        {
            for (int i = 0; i < _bound.Length; i++)
            {
                if (_bound[i].Entry.Id != id) continue;
                List<BoundBreakpoint> now = new List<BoundBreakpoint>(_bound);
                now.RemoveAt(i);
                _bound = now.ToArray();
                CountChanged();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Install a breakpoint at <paramref name="address"/>. Returns the
        /// assigned id (stable for the lifetime of the session, used in
        /// <c>stopped.hitBreakpointIds</c>).
        /// </summary>
        /// <param name="address">The address.</param>
        /// <param name="condition">The condition text as the client sent it, for listings.</param>
        /// <param name="hitCondition">The hit count rule text as the client sent it, for listings.</param>
        /// <param name="check">The two texts read and ready to be asked; null when the break point stops every time.</param>
        /// <param name="logMessage">The message text as the client sent it, for listings.</param>
        /// <returns>The number of the new break point.</returns>
        public int Add(uint address, string? condition = null, string? hitCondition = null, DapBreakpointCheck? check = null, string? logMessage = null)
        {
            // Replace if already present at this address — DAP semantics: a new set replaces the old.
            if (_byAddress.TryGetValue(address, out BreakpointEntry existing))
            {
                _byId.Remove(existing.Id);
                // A step that waits here keeps its one-time stop.
                if (existing.IsOneShot) _oneShotOver.Add(address);
            }
            // A new break point is switched on and has not been reached.
            _uses.Remove(address);
            int id = _nextId++;
            BreakpointEntry entry = new BreakpointEntry(id, address, condition, hitCondition, isOneShot: false, logMessage);
            _byAddress[address] = entry;
            if (check != null) _checks[address] = check;
            else _checks.Remove(address);
            _byId[id] = address;
            CountChanged();
            return id;
        }

        /// <summary>
        /// Finds a client's break point that is the same as one the client asks for: the same
        /// address, condition, hit count and message. It then stays as it is, with its number,
        /// its count and its switch.
        /// </summary>
        /// <param name="place">The address and what it is bound to.</param>
        /// <param name="condition">The condition text.</param>
        /// <param name="hitCondition">The hit count rule text.</param>
        /// <param name="logMessage">The message text.</param>
        /// <param name="id">The number of the break point that is there.</param>
        /// <returns>False when there is none, or it differs.</returns>
        public bool TryFindSame(in BreakpointPlace place, string? condition, string? hitCondition, string? logMessage, out int id)
        {
            id = 0;
            BreakpointEntry e;
            if (place.IsPlain)
            {
                if (!_byAddress.TryGetValue(place.Address, out e) || e.IsOneShot) return false;
            }
            else
            {
                BoundBreakpoint? bound = FindBound(place);
                if (bound == null) return false;
                e = bound.Entry;
            }
            if (!SameText(e.Condition, condition) || !SameText(e.HitCondition, hitCondition) || !SameText(e.LogMessage, logMessage)) return false;
            id = e.Id;
            return true;
        }

        /// <summary>Compares two texts of a break point; one left out is the same as an empty one.</summary>
        /// <param name="a">One text.</param>
        /// <param name="b">The other.</param>
        /// <returns>True when they are the same.</returns>
        internal static bool SameText(string? a, string? b) => string.Equals(a ?? "", b ?? "", System.StringComparison.Ordinal);

        /// <summary>
        /// Install a one-shot breakpoint at <paramref name="address"/> — the
        /// entry is automatically removed by the first <see cref="ConsumeOneShot"/>
        /// call against its address. Used by stepOut and step-over to install
        /// a transient stop without leaking a persistent BP.
        /// </summary>
        /// <param name="address">Instruction address where execution should pause once.</param>
        /// <returns>Assigned id.</returns>
        public int AddOneShot(uint address)
        {
            if (_byAddress.TryGetValue(address, out BreakpointEntry existing))
            {
                // The user's break point (with its condition and its number) stays. A one-time
                // stop that is already there is enough.
                if (!existing.IsOneShot) _oneShotOver.Add(address);
                return existing.Id;
            }
            int id = _nextId++;
            BreakpointEntry entry = new BreakpointEntry(id, address, condition: null, hitCondition: null, isOneShot: true);
            _byAddress[address] = entry;
            _byId[id] = address;
            CountChanged();
            return id;
        }

        /// <summary>
        /// Tells whether a one-time stop waits at an address, alone or on top of a break point
        /// the user set.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <returns><see langword="true"/> when the next arrival there stops once, whatever a condition says.</returns>
        public bool HasOneShot(uint address)
        {
            if (_oneShotOver.Contains(address)) return true;
            return _byAddress.TryGetValue(address, out BreakpointEntry e) && e.IsOneShot;
        }

        /// <summary>
        /// If the breakpoint at <paramref name="address"/> is one-shot, remove
        /// it and return <see langword="true"/>. Called by the BP-hit
        /// handler after dispatching the <c>stopped</c> event so the
        /// transient BP doesn't fire again.
        /// </summary>
        /// <param name="address">PC the BP-hit handler just stopped at.</param>
        /// <returns><see langword="true"/> when a one-shot BP was consumed.</returns>
        public bool ConsumeOneShot(uint address)
        {
            // On top of a user's break point: only the one-time stop goes.
            if (_oneShotOver.Remove(address)) return true;
            if (_byAddress.TryGetValue(address, out BreakpointEntry e) && e.IsOneShot)
            {
                _byAddress.Remove(address);
                _byId.Remove(e.Id);
                CountChanged();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Takes away every one-time stop and leaves the break points the user set. Called
        /// when the CPU stops, for whatever reason: a step over or step out ends at the first
        /// stop, also when that stop is somewhere else than where the step was heading.
        /// </summary>
        public void ClearOneShots()
        {
            _oneShotOver.Clear();
            int count = _byAddress.Count;
            if (count == 0) return;

            uint[] addresses = System.Buffers.ArrayPool<uint>.Shared.Rent(count);
            int found = 0;
            Dictionary<uint, BreakpointEntry>.Enumerator e = _byAddress.GetEnumerator();
            while (e.MoveNext())
            {
                if (e.Current.Value.IsOneShot) addresses[found++] = e.Current.Key;
            }
            for (int i = 0; i < found; i++)
            {
                _byId.Remove(_byAddress[addresses[i]].Id);
                _byAddress.Remove(addresses[i]);
            }
            CountChanged();
            System.Buffers.ArrayPool<uint>.Shared.Return(addresses);
        }

        /// <summary>Remove by id. Returns true when the id existed.</summary>
        public bool Remove(int id)
        {
            if (!_byId.TryGetValue(id, out uint address)) return RemoveBound(id);
            _byId.Remove(id);
            _byAddress.Remove(address);
            _checks.Remove(address);
            _uses.Remove(address);
            // A one-time stop that lay on top of it stays, now alone.
            if (_oneShotOver.Remove(address)) AddOneShot(address);
            CountChanged();
            return true;
        }

        /// <summary>Remove every breakpoint — called when the client replaces the full set.</summary>
        public void Clear()
        {
            _byAddress.Clear();
            _byId.Clear();
            _checks.Clear();
            _uses.Clear();
            _oneShotOver.Clear();
            _bound = System.Array.Empty<BoundBreakpoint>();
            CountChanged();
        }

        private void CountChanged()
        {
            bool any = HasAny;
            if (any == _hadAny) return;
            _hadAny = any;
            HasAnyChanged?.Invoke();
        }

        /// <summary>
        /// Takes away every break point the user set and keeps the one-time stops, so that
        /// setting the break points again while a step over or step out is under way does not
        /// leave that step without its stop.
        /// </summary>
        public void ClearLasting()
        {
            int count = _byAddress.Count;
            if (count == 0)
            {
                Clear();
                return;
            }

            uint[] oneShots = System.Buffers.ArrayPool<uint>.Shared.Rent(count);
            int kept = 0;
            Dictionary<uint, BreakpointEntry>.Enumerator e = _byAddress.GetEnumerator();
            while (e.MoveNext())
            {
                BreakpointEntry entry = e.Current.Value;
                if (entry.IsOneShot || _oneShotOver.Contains(entry.Address))
                {
                    oneShots[kept++] = entry.Address;
                }
            }

            Clear();
            for (int i = 0; i < kept; i++)
            {
                AddOneShot(oneShots[i]);
            }
            System.Buffers.ArrayPool<uint>.Shared.Return(oneShots);
        }

        /// <summary>
        /// Snapshot every installed breakpoint — used by handlers that need to
        /// know what was removed (e.g., so the <c>breakpoint</c> event fires
        /// with <c>reason=removed</c>).
        /// </summary>
        public IReadOnlyList<BreakpointEntry> Snapshot()
        {
            List<BreakpointEntry> result = new List<BreakpointEntry>(_byAddress.Count);
            foreach (BreakpointEntry e in _byAddress.Values) result.Add(e);
            BoundBreakpoint[] bound = _bound;
            for (int i = 0; i < bound.Length; i++) result.Add(bound[i].Entry);
            return result;
        }

        /// <summary>Stored breakpoint record.</summary>
        public readonly struct BreakpointEntry
        {
            /// <summary>Stable breakpoint id.</summary>
            public int Id { get; }

            /// <summary>Instruction address.</summary>
            public uint Address => Place.Address;

            /// <summary>The address and what it is bound to: space, level, program.</summary>
            public BreakpointPlace Place { get; }

            /// <summary>Optional condition expression (not yet evaluated by this table).</summary>
            public string? Condition { get; }

            /// <summary>Optional hit-count expression.</summary>
            public string? HitCondition { get; }

            /// <summary>True when the entry should be auto-removed on its first hit (stepOut, step-over).</summary>
            public bool IsOneShot { get; }

            /// <summary>The message to write instead of stopping, as the client sent it.</summary>
            public string? LogMessage { get; }

            /// <summary>Construct a new breakpoint record.</summary>
            public BreakpointEntry(int id, BreakpointPlace place, string? condition, string? hitCondition, bool isOneShot = false, string? logMessage = null)
            {
                LogMessage = logMessage;
                Id = id;
                Place = place;
                Condition = condition;
                HitCondition = hitCondition;
                IsOneShot = isOneShot;
            }
        }
    }
}
