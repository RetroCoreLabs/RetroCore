//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using RetroCore.Commands.Abstractions;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Bootstrap
{
    /// <summary>
    /// Per-attach <see cref="IMachineAttachmentInfo"/> instance the Cli
    /// bootstrap publishes into the runner service container. Updated by the
    /// bootstrap on every successful machine attach / detach so command
    /// modules and the gate evaluator see a fresh snapshot of "what's
    /// attached right now".
    /// </summary>
    /// <remarks>
    /// The shape is intentionally simple: one mutable singleton that captures
    /// the machine, its CPU, its <c>[Machine].Family</c>, the full chip set
    /// (deduplicated by reference), the set of chip CLR types, the set of
    /// interfaces those chips implement (filtered to the
    /// <c>RetroCore.*</c> namespace so a noisy
    /// <c>IDisposable</c> / <see cref="IEquatable{T}"/> doesn't pollute gate
    /// matches), and the set of <c>[Chip].PartNumber</c> strings.
    /// <para>
    /// Updates are atomic via field-swap: a single
    /// <see cref="Snapshot"/> reference is stored in <see cref="_snapshot"/>;
    /// readers take a local copy of the reference once and inspect it without
    /// any locking.
    /// </para>
    /// </remarks>
    internal sealed class MachineAttachmentInfo : IMachineAttachmentInfo
    {
        private sealed class Snapshot
        {
            public Type? MachineType;
            public Type? CpuType;
            public string? MachineFamily;
            public HashSet<Type> ChipTypes = new HashSet<Type>();
            public HashSet<Type> ChipInterfaces = new HashSet<Type>();
            public HashSet<string> ChipPartNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public List<object> AllChips = new List<object>();
            public Dictionary<string, object> ChipsByName = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            // Reference-keyed map of chip → scheduler frequency in Hz.
            // Populated from bus.GetScheduledChips() on Refresh. Looked up
            // by GetScheduledFrequency.
            public Dictionary<object, double> ScheduledFrequencies = new Dictionary<object, double>();
            // chip → memory-space name. Populated by Refresh when the bus
            // exposes MemorySpaces (MMU-based machines). Reference identity
            // mapping — a chip installed into multiple spaces gets tagged
            // with the FIRST one encountered (which mirrors the bus's
            // first-wins device-list order so the visible space matches the
            // one the hot path uses for that chip's address range).
            public Dictionary<object, string> ChipSpaceNames = new Dictionary<object, string>();
            public ISoundMixer? SoundMixer;
        }

        private static readonly Snapshot s_empty = new Snapshot();

        private Snapshot _snapshot = s_empty;

        /// <inheritdoc />
        public Type? MachineType => _snapshot.MachineType;

        /// <inheritdoc />
        public Type? CpuType => _snapshot.CpuType;

        /// <inheritdoc />
        public string? MachineFamily => _snapshot.MachineFamily;

        /// <inheritdoc />
        public IReadOnlyCollection<Type> ChipTypes => _snapshot.ChipTypes;

        /// <inheritdoc />
        public IReadOnlyCollection<Type> ChipInterfaces => _snapshot.ChipInterfaces;

        /// <inheritdoc />
        public IReadOnlyCollection<string> ChipPartNumbers => _snapshot.ChipPartNumbers;

        /// <inheritdoc />
        public IReadOnlyList<object> AllChips => _snapshot.AllChips;

        /// <inheritdoc />
        public IReadOnlyList<T> GetChips<T>() where T : class
        {
            Snapshot s = _snapshot;
            List<T> result = new List<T>();
            for (int i = 0; i < s.AllChips.Count; i++)
            {
                if (s.AllChips[i] is T t) result.Add(t);
            }
            return result;
        }

        /// <inheritdoc />
        public T? GetChip<T>() where T : class
        {
            Snapshot s = _snapshot;
            for (int i = 0; i < s.AllChips.Count; i++)
            {
                if (s.AllChips[i] is T t) return t;
            }
            return null;
        }

        /// <inheritdoc />
        public ISoundMixer? SoundMixer => _snapshot.SoundMixer;

        /// <inheritdoc />
        public double? GetScheduledFrequency(object chip)
        {
            if (chip == null) return null;
            Snapshot s = _snapshot;
            return s.ScheduledFrequencies.TryGetValue(chip, out double hz) ? hz : (double?)null;
        }

        /// <inheritdoc />
        public string? GetChipSpaceName(object chip)
        {
            if (chip == null) return null;
            Snapshot s = _snapshot;
            return s.ChipSpaceNames.TryGetValue(chip, out string? name) ? name : null;
        }

        /// <inheritdoc />
        public object? FindChipByName(string chipName)
        {
            if (string.IsNullOrEmpty(chipName)) return null;
            Snapshot s = _snapshot;
            s.ChipsByName.TryGetValue(chipName, out object? chip);
            return chip;
        }

        /// <summary>
        /// Refresh the snapshot from the attached machine. Called by the
        /// bootstrap inside its session attach handler. Safe to call with
        /// <see langword="null"/> to clear (detach).
        /// </summary>
        /// <param name="machine">Attached machine instance or <see langword="null"/> to clear.</param>
        internal void Refresh(MachineBase? machine)
        {
            if (machine == null)
            {
                _snapshot = s_empty;
                return;
            }

            Snapshot s = new Snapshot
            {
                MachineType = machine.GetType(),
                CpuType = machine.Cpu?.GetType(),
                MachineFamily = ReadMachineFamily(machine.GetType()),
            };

            ISystemBus bus = machine.Bus;

            // Reflect over the machine's public properties / fields for an
            // ISoundMixer (machines typically expose a `Mixer` property —
            // Dragon32Machine.Mixer is the canonical example). Surfaces the
            // mixer through the same service-container lookup the chip
            // browser uses, so `sound.mixer` works without each machine
            // having to register the mixer manually.
            s.SoundMixer = ReflectFindISoundMixer(machine);

            // Collect from every chip source on ISystemBus, deduplicated by
            // reference. The bus interface deliberately exposes a handful of
            // orthogonal device sources rather than a single GetAllChips
            // (registered devices, memory devices, 8- and 16-bit I/O devices,
            // per-space device lists on MMU machines, scheduled chips); the
            // shared ChipDiscovery walks them all so the Avalonia chip
            // inspector and this snapshot agree on the population. Each entry
            // carries the memory-space name (first-wins when a chip appears in
            // several spaces — flows out via GetChipSpaceName so chip.list can
            // render a Space column) and the scheduler tick rate.
            List<DiscoveredChip> discovered = ChipDiscovery.Collect(bus);
            for (int i = 0; i < discovered.Count; i++)
            {
                DiscoveredChip d = discovered[i];
                AddOne(s, d.Chip);
                if (d.SpaceName != null && !s.ChipSpaceNames.ContainsKey(d.Chip)) s.ChipSpaceNames.Add(d.Chip, d.SpaceName);
                if (d.ScheduledFrequency.HasValue && !s.ScheduledFrequencies.ContainsKey(d.Chip)) s.ScheduledFrequencies.Add(d.Chip, d.ScheduledFrequency.Value);
            }

            _snapshot = s;
        }

        private static void AddOne(Snapshot s, object chip)
        {
            s.AllChips.Add(chip);

            Type t = chip.GetType();
            s.ChipTypes.Add(t);

            // Walk interfaces. Only keep those from the RetroCore.*
            // namespace so we don't pollute the set with IDisposable, IEquatable<T>,
            // and other CLR base interfaces.
            Type[] interfaces = t.GetInterfaces();
            for (int i = 0; i < interfaces.Length; i++)
            {
                Type iface = interfaces[i];
                string? ns = iface.Namespace;
                if (ns != null && ns.StartsWith("RetroCore.", StringComparison.Ordinal))
                {
                    s.ChipInterfaces.Add(iface);
                }
            }

            // [Chip] attribute → part-number + named lookup. Optional —
            // chips without the attribute still show up in AllChips, just
            // without name / part-number indexing.
            ChipAttribute? attr = (ChipAttribute?)Attribute.GetCustomAttribute(t, typeof(ChipAttribute));
            if (attr != null)
            {
                if (!string.IsNullOrEmpty(attr.PartNumber)) s.ChipPartNumbers.Add(attr.PartNumber);
                if (!string.IsNullOrEmpty(attr.Name) && !s.ChipsByName.ContainsKey(attr.Name))
                {
                    s.ChipsByName.Add(attr.Name, chip);
                }
            }
        }

        /// <summary>
        /// Find the attached machine's <see cref="ISoundMixer"/> by reflecting
        /// over its public properties and fields. Dragon / Tiki / C64 / etc.
        /// each expose a <c>Mixer</c> property (or similar) that returns the
        /// <see cref="SoundMixer"/> concrete — picking it up here means the
        /// Cli <c>sound.mixer</c> command works without each machine having
        /// to manually register the mixer with the service container.
        /// </summary>
        /// <param name="machine">Attached machine instance.</param>
        /// <returns>First <see cref="ISoundMixer"/> reachable from the machine, or <see langword="null"/>.</returns>
        private static ISoundMixer? ReflectFindISoundMixer(object machine)
        {
            Type t = machine.GetType();
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance;
            // Public + non-public properties.
            System.Reflection.PropertyInfo[] props = t.GetProperties(flags);
            for (int i = 0; i < props.Length; i++)
            {
                System.Reflection.PropertyInfo p = props[i];
                if (!typeof(ISoundMixer).IsAssignableFrom(p.PropertyType)) continue;
                if (!p.CanRead) continue;
                try
                {
                    if (p.GetValue(machine) is ISoundMixer m) return m;
                }
                catch { /* skip indexers / properties that throw */ }
            }
            // Then fields (non-public mixer field on machines that don't expose
            // a public Mixer property).
            System.Reflection.FieldInfo[] fields = t.GetFields(flags);
            for (int i = 0; i < fields.Length; i++)
            {
                System.Reflection.FieldInfo f = fields[i];
                if (!typeof(ISoundMixer).IsAssignableFrom(f.FieldType)) continue;
                try
                {
                    if (f.GetValue(machine) is ISoundMixer m) return m;
                }
                catch { }
            }
            return null;
        }

        private static string? ReadMachineFamily(Type machineType)
        {
            MachineAttribute? m = (MachineAttribute?)Attribute.GetCustomAttribute(machineType, typeof(MachineAttribute));
            if (m == null) return null;
            return string.IsNullOrEmpty(m.Family) ? null : m.Family;
        }
    }
}
