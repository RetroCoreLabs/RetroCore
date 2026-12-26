//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>
    /// Builds the machine list every host shows: Favourites, then Recent, then All machines, the last divided
    /// by CPU, by brand, or not at all (house UI style guide, section 3).
    /// </summary>
    /// <remarks>
    /// CPU and brand are the machine's own <c>Family</c> and <c>Vendor</c> from its machine attribute.
    /// A machine that states none is listed under <see cref="Unstated"/>; nothing is guessed. The
    /// window app draws these rows in its side menu, and <c>ui.machines.list</c> prints them in both
    /// hosts.
    /// </remarks>
    public static class MachineList
    {
        /// <summary>The heading for machines that state no CPU family or no maker (the Machine menu uses the same word).</summary>
        public const string Unstated = "Other";

        /// <summary>The Favourites heading.</summary>
        public const string FavouritesTitle = "Favourites";

        /// <summary>The Recent heading.</summary>
        public const string RecentTitle = "Recent";

        /// <summary>The heading of the section with every machine.</summary>
        public const string AllTitle = "All machines";

        /// <summary>The groupings in the order they are offered; <see cref="Label"/> gives what each is called.</summary>
        public static readonly MachineListGrouping[] Groupings =
        {
            MachineListGrouping.Cpu,
            MachineListGrouping.Brand,
            MachineListGrouping.Alphabetical,
        };

        /// <summary>What a grouping is called on screen.</summary>
        /// <param name="grouping">The grouping.</param>
        /// <returns>"CPU", "Brand" or "A-Z".</returns>
        public static string Label(MachineListGrouping grouping)
        {
            switch (grouping)
            {
                case MachineListGrouping.Brand: return "Brand";
                case MachineListGrouping.Alphabetical: return "A-Z";
                default: return "CPU";
            }
        }

        /// <summary>The word for a grouping in commands and in the settings file.</summary>
        /// <param name="grouping">The grouping.</param>
        /// <returns>"cpu", "brand" or "az".</returns>
        public static string Word(MachineListGrouping grouping)
        {
            switch (grouping)
            {
                case MachineListGrouping.Brand: return "brand";
                case MachineListGrouping.Alphabetical: return "az";
                default: return "cpu";
            }
        }

        /// <summary>Reads a grouping from its word or its on-screen name.</summary>
        /// <param name="text">The text.</param>
        /// <param name="grouping">The grouping, or CPU when the text is not one.</param>
        /// <returns>True when the text named a grouping.</returns>
        public static bool TryParse(string? text, out MachineListGrouping grouping)
        {
            for (int i = 0; i < Groupings.Length; i++)
            {
                if (string.Equals(text, Word(Groupings[i]), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(text, Label(Groupings[i]), StringComparison.OrdinalIgnoreCase))
                {
                    grouping = Groupings[i];
                    return true;
                }
            }

            grouping = MachineListGrouping.Cpu;
            return false;
        }

        /// <summary>Builds the rows.</summary>
        /// <param name="entries">Every machine the program has.</param>
        /// <param name="favourites">The starred machine ids, in the user's order.</param>
        /// <param name="recent">The machine ids used lately, newest first.</param>
        /// <param name="grouping">How the All section is divided.</param>
        /// <returns>The rows, top to bottom. An empty Favourites or Recent section is left out.</returns>
        public static IReadOnlyList<MachineListRow> Build(
            IReadOnlyList<MachineCatalogueEntry> entries,
            IReadOnlyList<string> favourites,
            IReadOnlyList<string> recent,
            MachineListGrouping grouping)
        {
            List<MachineListRow> rows = new List<MachineListRow>(entries.Count + 16);
            AddSection(rows, FavouritesTitle, entries, favourites);
            AddSection(rows, RecentTitle, entries, recent);

            List<MachineCatalogueEntry> sorted = new List<MachineCatalogueEntry>(entries.Count);
            for (int i = 0; i < entries.Count; i++) sorted.Add(entries[i]);
            sorted.Sort((a, b) => Compare(a, b, grouping));

            rows.Add(new MachineListRow(MachineListRowKind.Section, AllTitle, null));
            string? current = null;
            for (int i = 0; i < sorted.Count; i++)
            {
                if (grouping != MachineListGrouping.Alphabetical)
                {
                    string group = GroupOf(sorted[i], grouping);
                    if (current == null || !string.Equals(current, group, StringComparison.OrdinalIgnoreCase))
                    {
                        current = group;
                        rows.Add(new MachineListRow(MachineListRowKind.Group, group, null));
                    }
                }

                rows.Add(new MachineListRow(MachineListRowKind.Machine, sorted[i].DisplayName, sorted[i]));
            }

            return rows;
        }

        /// <summary>The heading a machine is listed under.</summary>
        /// <param name="entry">The machine.</param>
        /// <param name="grouping">CPU or brand.</param>
        /// <returns>Its CPU family or maker, or <see cref="Unstated"/>.</returns>
        private static string GroupOf(MachineCatalogueEntry entry, MachineListGrouping grouping)
        {
            string value = grouping == MachineListGrouping.Brand ? entry.Vendor : entry.Family;
            return string.IsNullOrWhiteSpace(value) ? Unstated : value.Trim();
        }

        /// <summary>Orders two machines: by heading (the unstated ones last), then by name.</summary>
        /// <param name="a">One machine.</param>
        /// <param name="b">The other.</param>
        /// <param name="grouping">The grouping.</param>
        /// <returns>The usual comparison result.</returns>
        private static int Compare(MachineCatalogueEntry a, MachineCatalogueEntry b, MachineListGrouping grouping)
        {
            if (grouping != MachineListGrouping.Alphabetical)
            {
                string ga = GroupOf(a, grouping);
                string gb = GroupOf(b, grouping);
                bool oa = string.Equals(ga, Unstated, StringComparison.OrdinalIgnoreCase);
                bool ob = string.Equals(gb, Unstated, StringComparison.OrdinalIgnoreCase);
                if (oa != ob) return oa ? 1 : -1;
                int byGroup = string.Compare(ga, gb, StringComparison.OrdinalIgnoreCase);
                if (byGroup != 0) return byGroup;
            }

            int byName = string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : string.CompareOrdinal(a.Id, b.Id);
        }

        /// <summary>Adds a section of named machines, when any of them still exists.</summary>
        /// <param name="rows">The rows so far.</param>
        /// <param name="title">The heading.</param>
        /// <param name="entries">Every machine.</param>
        /// <param name="ids">The ids to list, in order.</param>
        private static void AddSection(List<MachineListRow> rows, string title, IReadOnlyList<MachineCatalogueEntry> entries, IReadOnlyList<string> ids)
        {
            bool heading = false;
            for (int i = 0; i < ids.Count; i++)
            {
                for (int e = 0; e < entries.Count; e++)
                {
                    if (!string.Equals(entries[e].Id, ids[i], StringComparison.OrdinalIgnoreCase)) continue;
                    if (!heading)
                    {
                        rows.Add(new MachineListRow(MachineListRowKind.Section, title, null));
                        heading = true;
                    }
                    rows.Add(new MachineListRow(MachineListRowKind.Machine, entries[e].DisplayName, entries[e]));
                    break;
                }
            }
        }
    }
}
