//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Writes the last column of the debugger's memory map for one run of pages.
    /// </summary>
    /// <param name="attributes">
    /// The bits all pages of the run share.
    /// </param>
    /// <returns>
    /// The text.
    /// </returns>
    internal delegate string MmuRunText(uint attributes);

    /// <summary>
    /// Collects pages in address order and joins neighbours that go to neighbouring memory with the
    /// same attributes, so the debugger's map shows a few areas and not thousands of pages.
    /// </summary>
    internal sealed class MmuRunList
    {
        /// <summary>
        /// The most areas listed. Page tables full of rubbish could give a million.
        /// </summary>
        internal const int Limit = 4096;

        private readonly List<Run> _runs = new List<Run>();
        private ulong _cutAt;
        private bool _cut;

        /// <summary>
        /// Adds the pages of one entry. Call in the order of the virtual addresses.
        /// </summary>
        /// <param name="start">
        /// The first virtual address.
        /// </param>
        /// <param name="size">
        /// The bytes mapped.
        /// </param>
        /// <param name="physical">
        /// The physical address of the first byte.
        /// </param>
        /// <param name="kind">
        /// What the address goes to.
        /// </param>
        /// <param name="attributes">
        /// The bits shown in the last column; a run holds pages with equal ones.
        /// </param>
        /// <returns>
        /// <c>false</c> when the list is full and the rest is left out.
        /// </returns>
        internal bool Add(ulong start, ulong size, ulong physical, string kind, uint attributes)
        {
            if (_runs.Count > 0)
            {
                Run last = _runs[_runs.Count - 1];
                if (last.Start + last.Size == start && last.Physical + last.Size == physical
                    && last.Attributes == attributes && last.Kind == kind)
                {
                    last.Size += size;
                    _runs[_runs.Count - 1] = last;
                    return true;
                }
            }
            if (_runs.Count == Limit)
            {
                _cut = true;
                _cutAt = start;
                return false;
            }
            _runs.Add(new Run { Start = start, Size = size, Physical = physical, Kind = kind, Attributes = attributes });
            return true;
        }

        /// <summary>
        /// The areas, ordered by virtual address.
        /// </summary>
        /// <param name="text">
        /// Writes the last column.
        /// </param>
        /// <returns>
        /// One entry for each area, and one that says so when the list was cut.
        /// </returns>
        internal IReadOnlyList<MmuMappingEntry> ToMappings(MmuRunText text)
        {
            List<MmuMappingEntry> map = new List<MmuMappingEntry>(_runs.Count + 1);
            for (int i = 0; i < _runs.Count; i++)
            {
                Run run = _runs[i];
                map.Add(new MmuMappingEntry(run.Start, run.Start + (run.Size - 1), run.Physical, run.Kind, text(run.Attributes)));
            }
            if (_cut)
            {
                map.Add(new MmuMappingEntry(_cutAt, uint.MaxValue, 0, "not listed", "the list stops after " + Limit + " areas"));
            }
            return map;
        }

        private struct Run
        {
            public ulong Start;
            public ulong Size;
            public ulong Physical;
            public string Kind;
            public uint Attributes;
        }
    }
}
