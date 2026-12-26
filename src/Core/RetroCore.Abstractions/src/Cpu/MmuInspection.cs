//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Abstractions.Cpu
{
    /// <summary>
    /// A copy of an MMU's inspectable state taken at one moment under the emulation lock, so a
    /// viewer can render it outside the lock and compare it with the previous one.
    /// </summary>
    public sealed class MmuSnapshot
    {
        /// <summary>Take a snapshot. Call under the emulation lock.</summary>
        /// <param name="mmu">The MMU.</param>
        public MmuSnapshot(IMmuInspectable mmu)
        {
            if (mmu == null) throw new ArgumentNullException(nameof(mmu));
            Name = mmu.MmuName ?? string.Empty;
            Enabled = mmu.MmuEnabled;

            IReadOnlyList<MmuStatusEntry> status = mmu.GetMmuStatus();
            MmuStatusEntry[] statusCopy = new MmuStatusEntry[status.Count];
            for (int i = 0; i < statusCopy.Length; i++) statusCopy[i] = status[i];
            Status = statusCopy;

            IReadOnlyList<MmuMappingEntry> map = mmu.GetMmuMappings();
            MmuMappingEntry[] mapCopy = new MmuMappingEntry[map.Count];
            ulong maxAddress = 0;
            for (int i = 0; i < mapCopy.Length; i++)
            {
                mapCopy[i] = map[i];
                if (map[i].LogicalEnd > maxAddress) maxAddress = map[i].LogicalEnd;
                if (map[i].PhysicalStart > maxAddress) maxAddress = map[i].PhysicalStart;
            }

            Mappings = mapCopy;
            AddressDigits = maxAddress > 0xFFFFFFFF ? 16 : maxAddress > 0xFFFFFF ? 8 : maxAddress > 0xFFFF ? 6 : 4;
        }

        /// <summary>The MMU's name.</summary>
        public string Name { get; }

        /// <summary>Whether translation was on when the snapshot was taken.</summary>
        public bool Enabled { get; }

        /// <summary>Status lines, in display order.</summary>
        public IReadOnlyList<MmuStatusEntry> Status { get; }

        /// <summary>Mappings, in the MMU's order.</summary>
        public IReadOnlyList<MmuMappingEntry> Mappings { get; }

        /// <summary>Hex digits that fit the largest address in the snapshot: 4, 6, 8 or 16.</summary>
        public int AddressDigits { get; }

        /// <summary>
        /// True when mapping <paramref name="index"/> differs from the mapping at the same logical
        /// start in <paramref name="previous"/>, or did not exist there. False when there is no
        /// previous snapshot.
        /// </summary>
        /// <param name="previous">The earlier snapshot, or null.</param>
        /// <param name="index">Mapping index in this snapshot.</param>
        /// <returns>True when the row changed.</returns>
        public bool MappingChangedSince(MmuSnapshot? previous, int index)
        {
            if (previous == null || index < 0 || index >= Mappings.Count) return false;
            MmuMappingEntry now = Mappings[index];
            IReadOnlyList<MmuMappingEntry> before = previous.Mappings;
            for (int i = 0; i < before.Count; i++)
            {
                if (before[i].LogicalStart != now.LogicalStart) continue;
                return before[i].LogicalEnd != now.LogicalEnd
                    || before[i].PhysicalStart != now.PhysicalStart
                    || !string.Equals(before[i].Kind, now.Kind, StringComparison.Ordinal)
                    || !string.Equals(before[i].Detail, now.Detail, StringComparison.Ordinal);
            }

            return true;
        }

        /// <summary>
        /// True when status line <paramref name="index"/> has a different value than the line of
        /// the same name in <paramref name="previous"/>. False when there is no previous snapshot.
        /// </summary>
        /// <param name="previous">The earlier snapshot, or null.</param>
        /// <param name="index">Status index in this snapshot.</param>
        /// <returns>True when the value changed.</returns>
        public bool StatusChangedSince(MmuSnapshot? previous, int index)
        {
            if (previous == null || index < 0 || index >= Status.Count) return false;
            MmuStatusEntry now = Status[index];
            IReadOnlyList<MmuStatusEntry> before = previous.Status;
            for (int i = 0; i < before.Count; i++)
            {
                if (string.Equals(before[i].Name, now.Name, StringComparison.Ordinal))
                {
                    return !string.Equals(before[i].Value, now.Value, StringComparison.Ordinal);
                }
            }

            return true;
        }

        /// <summary>Format an address with this snapshot's digit width.</summary>
        /// <param name="address">The address.</param>
        /// <returns>"0x" plus zero-padded hex.</returns>
        public string FormatAddress(ulong address)
        {
            return "0x" + address.ToString("X" + AddressDigits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Finds every <see cref="IMmuInspectable"/> a machine has and takes side-effect-free
    /// snapshots and translations through it. Shared by the Cli <c>mmu.*</c> commands and the
    /// Avalonia MMU inspector so both see the same MMUs in the same order.
    /// </summary>
    /// <remarks>
    /// The MMU can be the CPU itself (RISC-V Sv32/Sv39, a 68030 PMMU) or a chip on the bus (the
    /// CoCo 3 GIME), so both are searched: the CPU first, then every chip the bus reports, each
    /// once by reference.
    /// </remarks>
    public static class MmuInspection
    {
        /// <summary>Every MMU reachable from a CPU and a bus. Empty when the machine has none.</summary>
        /// <param name="cpu">The machine's CPU, or null.</param>
        /// <param name="bus">The machine's bus, or null.</param>
        /// <returns>The MMUs, CPU first, then bus chips in discovery order.</returns>
        public static List<IMmuInspectable> FindAll(object? cpu, ISystemBus? bus)
        {
            List<IMmuInspectable> result = new List<IMmuInspectable>();
            if (cpu is IMmuInspectable cpuMmu) result.Add(cpuMmu);

            if (bus != null)
            {
                List<DiscoveredChip> chips = ChipDiscovery.Collect(bus);
                for (int i = 0; i < chips.Count; i++)
                {
                    if (chips[i].Chip is IMmuInspectable chipMmu && !Contains(result, chipMmu))
                    {
                        result.Add(chipMmu);
                    }
                }
            }

            return result;
        }

        /// <summary>True when the machine has at least one MMU to inspect. Cheap enough for a capability flag.</summary>
        /// <param name="cpu">The machine's CPU, or null.</param>
        /// <param name="bus">The machine's bus, or null.</param>
        /// <returns>True when <see cref="FindAll"/> would return something.</returns>
        public static bool HasAny(object? cpu, ISystemBus? bus)
        {
            return FindAll(cpu, bus).Count > 0;
        }

        /// <summary>
        /// Parse an address the way a user types it: <c>0x</c> or <c>$</c> hex, <c>0o</c> octal,
        /// <c>0b</c> binary, else hex (not decimal: this is an address box).
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="address">The parsed address.</param>
        /// <returns>False when the text is not an address.</returns>
        public static bool TryParseAddress(string? text, out ulong address)
        {
            address = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            try
            {
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) address = Convert.ToUInt64(t.Substring(2), 16);
                else if (t.StartsWith("$", StringComparison.Ordinal)) address = Convert.ToUInt64(t.Substring(1), 16);
                else if (t.StartsWith("0o", StringComparison.OrdinalIgnoreCase)) address = Convert.ToUInt64(t.Substring(2), 8);
                else if (t.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) address = Convert.ToUInt64(t.Substring(2), 2);
                else address = Convert.ToUInt64(t, 16);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
            catch (OverflowException)
            {
                return false;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        /// <summary>Reference-identity membership test (an MMU may override Equals).</summary>
        /// <param name="list">The list.</param>
        /// <param name="item">The candidate.</param>
        /// <returns>True when already present.</returns>
        private static bool Contains(List<IMmuInspectable> list, IMmuInspectable item)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], item)) return true;
            }

            return false;
        }
    }
}
