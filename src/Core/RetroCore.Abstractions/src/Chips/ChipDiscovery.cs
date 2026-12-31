//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// One chip found on a bus by <see cref="ChipDiscovery.Collect"/>, with where the bus put it.
    /// </summary>
    public readonly struct DiscoveredChip
    {
        /// <summary>
        /// Build one entry.
        /// </summary>
        /// <param name="chip">The chip instance.</param>
        /// <param name="spaceName">Name of the memory space the chip sits in, or null on a flat machine.</param>
        /// <param name="scheduledFrequency">The frequency the scheduler ticks the chip at, or null when it is not scheduled.</param>
        public DiscoveredChip(object chip, string? spaceName, double? scheduledFrequency)
        {
            Chip = chip;
            SpaceName = spaceName;
            ScheduledFrequency = scheduledFrequency;
        }

        /// <summary>The chip instance.</summary>
        public object Chip { get; }

        /// <summary>
        /// Name of the <see cref="IMemorySpace"/> the chip is mapped in (first one wins when a chip
        /// appears in several), or null on a machine without memory spaces.
        /// </summary>
        public string? SpaceName { get; }

        /// <summary>Hertz the bus scheduler ticks this chip at; null when the chip is not on the scheduler.</summary>
        public double? ScheduledFrequency { get; }
    }

    /// <summary>
    /// Finds every chip on an <see cref="ISystemBus"/>. The bus deliberately exposes a handful of
    /// separate device lists rather than one "all chips" call, so a tool that wants the whole
    /// population has to walk them all and merge. This does that walk once, for every tool.
    /// </summary>
    /// <remarks>
    /// The sources, in the order they are visited:
    ///  - <see cref="ISystemBus.GetRegisteredDevices"/> — chips registered for lifecycle only
    ///  - <see cref="ISystemBus.GetMemoryDevices"/> — memory-mapped chips
    ///  - <see cref="ISystemBus.GetIODevices"/> — 8-bit port-mapped chips
    ///  - <see cref="ISystemBus.GetIODevices16"/> — 16-bit port-mapped chips
    ///  - <see cref="ISystemBus.MemorySpaces"/> — per-space device lists on MMU machines
    ///  - <see cref="ISystemBus.GetScheduledChips"/> — frequency-scheduled chips
    ///  - <see cref="ISystemBus.ClockedDevices"/> — chips on the clock of the machine
    /// After that the chips that a device itself has (<see cref="IChipHost"/>) are added.
    /// A chip reachable from several sources is reported once, at its first appearance, by
    /// reference identity.
    /// </remarks>
    public static class ChipDiscovery
    {
        /// <summary>
        /// Walk every device source on the bus and return each distinct chip once.
        /// </summary>
        /// <param name="bus">The bus to walk.</param>
        /// <returns>The chips, in discovery order.</returns>
        public static List<DiscoveredChip> Collect(ISystemBus bus)
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));

            // Reference identity, never Equals: two chips of the same type at different addresses
            // are two chips.
            HashSet<object> seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            List<object> order = new List<object>();
            Dictionary<object, string> spaceNames = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
            Dictionary<object, double> frequencies = new Dictionary<object, double>(ReferenceEqualityComparer.Instance);

            AddRange(seen, order, bus.GetRegisteredDevices());
            AddRange(seen, order, bus.GetMemoryDevices());
            AddRange(seen, order, bus.GetIODevices());
            AddRange(seen, order, bus.GetIODevices16());

            IReadOnlyList<IMemorySpace>? spaces = bus.MemorySpaces;
            if (spaces != null)
            {
                for (int s = 0; s < spaces.Count; s++)
                {
                    IMemorySpace space = spaces[s];
                    IReadOnlyList<IMemoryDevice> devices = space.GetDevices();
                    for (int i = 0; i < devices.Count; i++)
                    {
                        IMemoryDevice device = devices[i];
                        AddOne(seen, order, device);
                        if (!spaceNames.ContainsKey(device)) spaceNames.Add(device, space.Name);
                    }
                }
            }

            IReadOnlyList<ScheduledChipInfo> scheduled = bus.GetScheduledChips();
            for (int i = 0; i < scheduled.Count; i++)
            {
                ScheduledChipInfo info = scheduled[i];
                if (info.Chip == null) continue;
                AddOne(seen, order, info.Chip);
                if (!frequencies.ContainsKey(info.Chip)) frequencies.Add(info.Chip, info.Frequency);
            }

            // Chips that the machine steps itself. What only steps other things there is not a chip; the chips it hands out are.
            IReadOnlyList<object>? clocked = bus.ClockedDevices?.Invoke();
            for (int i = 0; clocked != null && i < clocked.Count; i++)
            {
                if (clocked[i] is IChip) AddOne(seen, order, clocked[i]);
                else if (clocked[i] is IChipHost host) AddRange(seen, order, host.ChipsOnBoard);
            }

            // Chips behind a device. The list grows while it is walked, so a chip on a card may have chips too.
            for (int i = 0; i < order.Count; i++)
            {
                if (order[i] is IChipHost host) AddRange(seen, order, host.ChipsOnBoard);
            }

            List<DiscoveredChip> result = new List<DiscoveredChip>(order.Count);
            for (int i = 0; i < order.Count; i++)
            {
                object chip = order[i];
                spaceNames.TryGetValue(chip, out string? spaceName);
                double? frequency = frequencies.TryGetValue(chip, out double hz) ? hz : (double?)null;
                result.Add(new DiscoveredChip(chip, spaceName, frequency));
            }

            return result;
        }

        /// <summary>
        /// Same as <see cref="Collect"/> but without the bus plumbing a user never means when they
        /// say "chip" (see <see cref="ChipRegisterInspection.IsInfrastructure"/>).
        /// </summary>
        /// <param name="bus">The bus to walk.</param>
        /// <returns>The real chips, in discovery order.</returns>
        public static List<DiscoveredChip> CollectVisible(ISystemBus bus)
        {
            List<DiscoveredChip> all = Collect(bus);
            List<DiscoveredChip> visible = new List<DiscoveredChip>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (ChipRegisterInspection.IsInfrastructure(all[i].Chip.GetType())) continue;
                visible.Add(all[i]);
            }

            return visible;
        }

        /// <summary>Add every item of a device list, skipping nulls and repeats.</summary>
        /// <typeparam name="T">Device type.</typeparam>
        /// <param name="seen">Identity set of chips already added.</param>
        /// <param name="order">Chips in discovery order.</param>
        /// <param name="items">The list, possibly null.</param>
        private static void AddRange<T>(HashSet<object> seen, List<object> order, IReadOnlyList<T>? items) where T : class
        {
            if (items == null) return;
            for (int i = 0; i < items.Count; i++)
            {
                AddOne(seen, order, items[i]);
            }
        }

        /// <summary>Add one chip unless it is null or already seen.</summary>
        /// <param name="seen">Identity set of chips already added.</param>
        /// <param name="order">Chips in discovery order.</param>
        /// <param name="chip">The chip, possibly null.</param>
        private static void AddOne(HashSet<object> seen, List<object> order, object? chip)
        {
            if (chip == null) return;
            if (!seen.Add(chip)) return;
            order.Add(chip);
        }
    }
}
