//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Threading;

namespace RetroCore.Machines.Base.Activity
{
    /// <summary>
    /// One indicator's momentary-access input, for a caller that pulses it often (a drive lamp on
    /// every served block): <see cref="Pulse"/> takes no lock, looks nothing up and allocates
    /// nothing.
    /// </summary>
    /// <remarks>
    /// Got from <see cref="DeviceActivityHub.FindPulse"/>. A pulse is recorded as pending and the
    /// hub turns it into full level the next time it decays or snapshots its indicators, before
    /// anything else, so what the host draws is the same as with
    /// <see cref="DeviceActivityHub.Pulse(string)"/>. A handle of an indicator that has been
    /// unregistered since does nothing; <see cref="DeviceActivityHub.Version"/> tells a caller
    /// that keeps handles when to fetch them again.
    /// </remarks>
    public sealed class DeviceActivityPulse
    {
        // 1 while a pulse has come and the hub has not taken it yet.
        private int _pending;

        /// <summary>
        /// Records a momentary access: the indicator lights at the hub's next decay or snapshot.
        /// </summary>
        public void Pulse()
        {
            Volatile.Write(ref _pending, 1);
        }

        /// <summary>
        /// Takes the pending pulse, if any; called by the hub under its lock.
        /// </summary>
        /// <returns>
        /// True when a pulse came since the last call.
        /// </returns>
        internal bool TakePending()
        {
            return Interlocked.Exchange(ref _pending, 0) != 0;
        }
    }

    /// <summary>
    /// What kind of indicator an activity LED is — drives the host's grouping (the vertical-bar
    /// sections) and its colour.
    /// </summary>
    public enum DeviceActivityCategory
    {
        /// <summary>Fixed-disk / CF / SCSI HDD busy lamp.</summary>
        HardDisk,

        /// <summary>Floppy drive motor "in use" lamp.</summary>
        Floppy,

        /// <summary>Cassette / tape motor lamp.</summary>
        Tape,

        /// <summary>Serial / HDLC transmit (TX).</summary>
        SerialTransmit,

        /// <summary>Serial / HDLC receive (RX).</summary>
        SerialReceive,

        /// <summary>Network (Econet / Ethernet) — future.</summary>
        Network,

        /// <summary>Anything else.</summary>
        Other,
    }

    /// <summary>
    /// How an indicator behaves over time.
    /// </summary>
    public enum DeviceActivityMode
    {
        /// <summary>
        /// Held on/off — a motor-on "in use" lamp. Stays lit until switched off; the host does NOT
        /// fade it while it is active.
        /// </summary>
        Level,

        /// <summary>
        /// Momentary blink per event (a served block, a transmitted/received byte); the host lights
        /// it then fades it.
        /// </summary>
        Pulse,
    }

    /// <summary>
    /// One indicator's current state, copied out for the host to draw an LED. Immutable snapshot.
    /// </summary>
    public readonly struct DeviceActivitySample
    {
        /// <summary>Stable indicator id, for example <c>floppy:0</c> or <c>serial0:tx</c>.</summary>
        public readonly string Id;

        /// <summary>Human label, for example <c>Drive 1</c> or <c>COM1 TX</c>.</summary>
        public readonly string Label;

        /// <summary>Section key for the host's vertical-bar grouping (e.g. <c>floppy</c>, <c>serial0</c>).</summary>
        public readonly string Group;

        /// <summary>Indicator kind (grouping order + colour).</summary>
        public readonly DeviceActivityCategory Category;

        /// <summary>Level (held) vs Pulse (momentary).</summary>
        public readonly DeviceActivityMode Mode;

        /// <summary>Current decaying activity level, 0 (idle) to 1 (just active).</summary>
        public readonly float Level;

        /// <summary>For a <see cref="DeviceActivityMode.Level"/> lamp: whether it is currently on.</summary>
        public readonly bool IsActive;

        /// <summary>
        /// Initializes a new <see cref="DeviceActivitySample"/>.
        /// </summary>
        /// <param name="id">Stable indicator id.</param>
        /// <param name="label">Human label.</param>
        /// <param name="group">Section key for grouping.</param>
        /// <param name="category">Indicator kind.</param>
        /// <param name="mode">Level or Pulse.</param>
        /// <param name="level">Current activity level (0..1).</param>
        /// <param name="isActive">Whether a level lamp is currently on.</param>
        public DeviceActivitySample(string id, string label, string group, DeviceActivityCategory category, DeviceActivityMode mode, float level, bool isActive)
        {
            Id = id;
            Label = label;
            Group = group;
            Category = category;
            Mode = mode;
            Level = level;
            IsActive = isActive;
        }
    }

    /// <summary>
    /// Central per-machine aggregator of device-activity indicators (drive lamps, serial TX/RX), fed
    /// by the machine's device managers and read by the host to draw LEDs.
    /// </summary>
    /// <remarks>
    /// <para>Each indicator is <see cref="Register"/>ed once (with its identity / category / group),
    /// then driven by events the managers raise: <see cref="Pulse"/> for a momentary access (a served
    /// block, a TX/RX byte) and <see cref="SetActive"/> for a held lamp (a drive motor). The host
    /// thread periodically calls <see cref="Decay"/> to fade idle Pulse lamps and <see cref="Snapshot"/>
    /// to read the levels. <b>No polling:</b> levels change only on the managers' events; the host just
    /// renders the aggregated snapshot.</para>
    ///
    /// <para>A held <see cref="DeviceActivityMode.Level"/> lamp is pinned at full level by
    /// <see cref="Decay"/> while its <c>IsActive</c> is true (a motor-on lamp does not fade mid-spin);
    /// it only fades after <see cref="SetActive"/>(<c>false</c>). One coarse lock guards the small list
    /// — accesses are per block / per UI frame, never on the CPU hot path.</para>
    /// </remarks>
    public sealed class DeviceActivityHub
    {
        /// <summary>Guards <see cref="_entries"/> across the emulation and host threads.</summary>
        private readonly object _lock = new object();

        /// <summary>Registered indicators in registration order (drives the host's display order).</summary>
        private readonly List<Entry> _entries = new List<Entry>();

        /// <summary>Fast id → entry lookup for the managers' activity events.</summary>
        private readonly Dictionary<string, Entry> _byId = new Dictionary<string, Entry>();

        /// <summary>Counts every change of the indicator list; see <see cref="Version"/>.</summary>
        private int _version;

        /// <summary>
        /// A number that changes whenever an indicator is registered or removed, so a caller that
        /// keeps <see cref="DeviceActivityPulse"/> handles knows to fetch them again.
        /// </summary>
        public int Version => Volatile.Read(ref _version);

        /// <summary>
        /// Registers an indicator. Ignored when an indicator with the same <paramref name="id"/> is
        /// already present, so re-initialisation is idempotent.
        /// </summary>
        /// <param name="id">Stable indicator id (for example <c>floppy:0</c>, <c>serial0:tx</c>).</param>
        /// <param name="label">Human label shown by the host.</param>
        /// <param name="group">Section key for the host's vertical-bar grouping.</param>
        /// <param name="category">Indicator kind.</param>
        /// <param name="mode">Level (held) or Pulse (momentary).</param>
        public void Register(string id, string label, string group, DeviceActivityCategory category, DeviceActivityMode mode)
        {
            lock (_lock)
            {
                if (_byId.ContainsKey(id))
                {
                    return;
                }

                Entry entry = new Entry(id, label, group, category, mode);
                _entries.Add(entry);
                _byId.Add(id, entry);
                _version++;
            }
        }

        /// <summary>
        /// Removes one indicator, when the device behind it went away (a serial port the machine no
        /// longer has). Unknown ids are ignored.
        /// </summary>
        /// <param name="id">The indicator id.</param>
        public void Unregister(string id)
        {
            lock (_lock)
            {
                if (_byId.TryGetValue(id, out Entry? entry) && entry != null)
                {
                    _byId.Remove(id);
                    _entries.Remove(entry);
                    _version++;
                }
            }
        }

        /// <summary>
        /// Removes every registered indicator. Call on machine detach.
        /// </summary>
        public void Clear()
        {
            lock (_lock)
            {
                _entries.Clear();
                _byId.Clear();
                _version++;
            }
        }

        /// <summary>
        /// Records a momentary access (a served block, a transmitted/received byte) — the indicator
        /// lights and then fades. Unknown ids are ignored (a manager may report before registration).
        /// </summary>
        /// <remarks>
        /// Coalesce calls to one per served block / per byte — do NOT call this inside a per-cycle loop.
        /// </remarks>
        /// <param name="id">The indicator id.</param>
        public void Pulse(string id)
        {
            lock (_lock)
            {
                if (_byId.TryGetValue(id, out Entry? entry) && entry != null)
                {
                    entry.Level = 1.0f;
                }
            }
        }

        /// <summary>
        /// Sets a held (motor-on) lamp on or off. While on, <see cref="Decay"/> keeps it at full level;
        /// turning it off lets it fade. Unknown ids are ignored.
        /// </summary>
        /// <param name="id">The indicator id.</param>
        /// <param name="active">Whether the lamp is on.</param>
        public void SetActive(string id, bool active)
        {
            lock (_lock)
            {
                if (_byId.TryGetValue(id, out Entry? entry) && entry != null)
                {
                    entry.IsActive = active;
                    if (active)
                    {
                        entry.Level = 1.0f;
                    }
                }
            }
        }

        /// <summary>
        /// Fades every Pulse indicator's level toward zero; held active Level lamps stay pinned at full.
        /// </summary>
        /// <remarks>
        /// Call on a host timer (around ten times a second). Mirrors the legacy disk-LED feel.
        /// </remarks>
        /// <param name="factor">Per-tick retention factor in 0..1 (smaller fades faster). Defaults to 0.78.</param>
        public void Decay(float factor = 0.78f)
        {
            lock (_lock)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    Entry entry = _entries[i];
                    TakePulse(entry);

                    // A held lamp that is on never fades — it represents a steady motor-on state.
                    if (entry.IsActive)
                    {
                        entry.Level = 1.0f;
                        continue;
                    }

                    entry.Level *= factor;
                    if (entry.Level < 0.02f)
                    {
                        entry.Level = 0.0f;
                    }
                }
            }
        }

        /// <summary>
        /// Copies every indicator's current state into the caller's list (registration order).
        /// </summary>
        /// <remarks>
        /// Clears <paramref name="destination"/> and refills it; reuse the same list each call to
        /// avoid allocation.
        /// </remarks>
        /// <param name="destination">The list to receive one <see cref="DeviceActivitySample"/> per indicator.</param>
        public void Snapshot(List<DeviceActivitySample> destination)
        {
            destination.Clear();
            lock (_lock)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    Entry e = _entries[i];
                    TakePulse(e);
                    destination.Add(new DeviceActivitySample(e.Id, e.Label, e.Group, e.Category, e.Mode, e.Level, e.IsActive));
                }
            }
        }

        /// <summary>
        /// Finds the lock-free pulse input of one indicator, for a caller that pulses it on every
        /// block or byte.
        /// </summary>
        /// <param name="id">The indicator id.</param>
        /// <returns>
        /// The indicator's pulse input, or null when no indicator has that id (yet).
        /// </returns>
        public DeviceActivityPulse? FindPulse(string id)
        {
            lock (_lock)
            {
                return _byId.TryGetValue(id, out Entry? entry) && entry != null ? entry.PulseInput : null;
            }
        }

        // A pulse that came through the entry's lock-free input lights it, as Pulse(id) would have
        // done when it came. Called under the lock, before the entry is decayed or copied.
        private static void TakePulse(Entry entry)
        {
            if (entry.PulseInput.TakePending())
            {
                entry.Level = 1.0f;
            }
        }

        /// <summary>
        /// Mutable per-indicator record. Class (not struct) so its level/active fields can be updated
        /// in place while it sits in the backing list (mirrors the storage hub's <c>Slot</c> design).
        /// </summary>
        private sealed class Entry
        {
            /// <summary>Stable indicator id.</summary>
            public readonly string Id;

            /// <summary>Human label.</summary>
            public readonly string Label;

            /// <summary>Section key for grouping.</summary>
            public readonly string Group;

            /// <summary>Indicator kind.</summary>
            public readonly DeviceActivityCategory Category;

            /// <summary>Level or Pulse.</summary>
            public readonly DeviceActivityMode Mode;

            /// <summary>Current decaying activity level (0..1).</summary>
            public float Level;

            /// <summary>For a Level lamp: whether it is currently on.</summary>
            public bool IsActive;

            /// <summary>The lock-free pulse input (see <see cref="DeviceActivityPulse"/>).</summary>
            public readonly DeviceActivityPulse PulseInput = new DeviceActivityPulse();

            /// <summary>
            /// Initializes a new <see cref="Entry"/> at zero activity.
            /// </summary>
            /// <param name="id">Stable indicator id.</param>
            /// <param name="label">Human label.</param>
            /// <param name="group">Section key.</param>
            /// <param name="category">Indicator kind.</param>
            /// <param name="mode">Level or Pulse.</param>
            public Entry(string id, string label, string group, DeviceActivityCategory category, DeviceActivityMode mode)
            {
                Id = id;
                Label = label;
                Group = group;
                Category = category;
                Mode = mode;
                Level = 0.0f;
                IsActive = false;
            }
        }
    }
}
