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
        private int _nextId = 1;

        /// <summary>True when at least one breakpoint is installed.</summary>
        public bool HasAny => _byAddress.Count > 0;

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
        /// Install a breakpoint at <paramref name="address"/>. Returns the
        /// assigned id (stable for the lifetime of the session, used in
        /// <c>stopped.hitBreakpointIds</c>).
        /// </summary>
        public int Add(uint address, string? condition = null, string? hitCondition = null)
        {
            // Replace if already present at this address — DAP semantics: a new set replaces the old.
            if (_byAddress.TryGetValue(address, out BreakpointEntry existing))
            {
                _byId.Remove(existing.Id);
            }
            int id = _nextId++;
            BreakpointEntry entry = new BreakpointEntry(id, address, condition, hitCondition, isOneShot: false);
            _byAddress[address] = entry;
            _byId[id] = address;
            return id;
        }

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
                _byId.Remove(existing.Id);
            }
            int id = _nextId++;
            BreakpointEntry entry = new BreakpointEntry(id, address, condition: null, hitCondition: null, isOneShot: true);
            _byAddress[address] = entry;
            _byId[id] = address;
            return id;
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
            if (_byAddress.TryGetValue(address, out BreakpointEntry e) && e.IsOneShot)
            {
                _byAddress.Remove(address);
                _byId.Remove(e.Id);
                return true;
            }
            return false;
        }

        /// <summary>Remove by id. Returns true when the id existed.</summary>
        public bool Remove(int id)
        {
            if (!_byId.TryGetValue(id, out uint address)) return false;
            _byId.Remove(id);
            _byAddress.Remove(address);
            return true;
        }

        /// <summary>Remove every breakpoint — called when the client replaces the full set.</summary>
        public void Clear()
        {
            _byAddress.Clear();
            _byId.Clear();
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
            return result;
        }

        /// <summary>Stored breakpoint record.</summary>
        public readonly struct BreakpointEntry
        {
            /// <summary>Stable breakpoint id.</summary>
            public int Id { get; }

            /// <summary>Instruction address.</summary>
            public uint Address { get; }

            /// <summary>Optional condition expression (not yet evaluated by this table).</summary>
            public string? Condition { get; }

            /// <summary>Optional hit-count expression.</summary>
            public string? HitCondition { get; }

            /// <summary>True when the entry should be auto-removed on its first hit (stepOut, step-over).</summary>
            public bool IsOneShot { get; }

            /// <summary>Construct a new breakpoint record.</summary>
            public BreakpointEntry(int id, uint address, string? condition, string? hitCondition, bool isOneShot = false)
            {
                Id = id;
                Address = address;
                Condition = condition;
                HitCondition = hitCondition;
                IsOneShot = isOneShot;
            }
        }
    }
}
