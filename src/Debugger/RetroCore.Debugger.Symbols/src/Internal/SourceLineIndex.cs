//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace RetroCore.Debugger.Symbols.Internal
{
    /// <summary>
    /// (file, line) → PC lookup. One sorted per-file table of
    /// (line, pc) pairs, plus a dictionary from interned file id to that
    /// table. Backs <see cref="FrozenSymbolTable.FindAddress"/>,
    /// <see cref="FrozenSymbolTable.FindAllAddresses"/>, and
    /// <see cref="FrozenSymbolTable.GetExecutableLines"/>.
    /// </summary>
    /// <remarks>
    /// Per-file table is built lazily by <see cref="SymbolTableBuilder"/>:
    /// add (fileId, line, pc) triples in any order; freeze sorts each
    /// table by (line, pc) for binary search. Distinct (line, pc) pairs
    /// on the same line are preserved — this is how
    /// <see cref="FindAll"/> returns multiple PCs for a single source
    /// line (the basic-block scenario).
    /// </remarks>
    public sealed class SourceLineIndex
    {
        /// <summary>One row in a per-file table.</summary>
        public readonly struct Row
        {
            /// <summary>1-based line number.</summary>
            public int Line { get; }
            /// <summary>PC associated with the line.</summary>
            public uint Pc { get; }

            /// <summary>Construct a row.</summary>
            public Row(int line, uint pc) { Line = line; Pc = pc; }
        }

        /// <summary>
        /// One row of the table from address to line: from this address on, up to the next row, the
        /// code belongs to this line.
        /// </summary>
        public readonly struct AddressRow
        {
            /// <summary>
            /// The first address of the row.
            /// </summary>
            public uint Pc { get; }

            /// <summary>
            /// The file, as numbered by the <see cref="FilePathInterner"/>.
            /// </summary>
            public uint FileId { get; }

            /// <summary>
            /// The line, counted from 1. 0 = no line is known from here on: a function without lines
            /// begins, and the lines of the code in front of it do not reach into it.
            /// </summary>
            public int Line { get; }

            /// <summary>
            /// Makes a row.
            /// </summary>
            /// <param name="pc">
            /// The first address of the row.
            /// </param>
            /// <param name="fileId">
            /// The number of the file.
            /// </param>
            /// <param name="line">
            /// The line, counted from 1, or 0 for no line.
            /// </param>
            public AddressRow(uint pc, uint fileId, int line)
            {
                Pc = pc;
                FileId = fileId;
                Line = line;
            }
        }

        // Sorted by Line ascending, then Pc ascending within the same Line.
        private readonly Dictionary<uint, Row[]> _byFileId;

        // Sorted by Pc ascending; one row for each address.
        private readonly AddressRow[] _byAddress;

        /// <summary>Construct the read-only index from a frozen per-file map.</summary>
        public SourceLineIndex(Dictionary<uint, Row[]> byFileId)
            : this(byFileId, Array.Empty<AddressRow>())
        {
        }

        /// <summary>
        /// Constructs the index with both directions: from line to address and from address to line.
        /// </summary>
        /// <param name="byFileId">
        /// The rows of each file, sorted by line and then by address.
        /// </param>
        /// <param name="byAddress">
        /// The rows from address to line, sorted by address, one for each address.
        /// </param>
        public SourceLineIndex(Dictionary<uint, Row[]> byFileId, AddressRow[] byAddress)
        {
            _byFileId = byFileId ?? throw new ArgumentNullException(nameof(byFileId));
            _byAddress = byAddress ?? throw new ArgumentNullException(nameof(byAddress));
        }

        /// <summary>
        /// Finds the line that the code at an address belongs to. Allocates nothing.
        /// </summary>
        /// <param name="address">
        /// The address to look up.
        /// </param>
        /// <param name="fileId">
        /// The number of the file.
        /// </param>
        /// <param name="line">
        /// The line, counted from 1.
        /// </param>
        /// <returns>
        /// False when no line is known for the address.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryFindLine(uint address, out uint fileId, out int line)
        {
            int lo = 0;
            int hi = _byAddress.Length - 1;
            int best = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (_byAddress[mid].Pc <= address)
                {
                    best = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            if (best < 0 || _byAddress[best].Line == 0)
            {
                fileId = 0;
                line = 0;
                return false;
            }
            fileId = _byAddress[best].FileId;
            line = _byAddress[best].Line;
            return true;
        }

        /// <summary>Empty index — used by providers without source-line info.</summary>
        public static readonly SourceLineIndex Empty = new SourceLineIndex(new Dictionary<uint, Row[]>());

        /// <summary>Number of files with line tables.</summary>
        public int FileCount => _byFileId.Count;

        /// <summary>Get the per-file table for <paramref name="fileId"/>, or an empty span on miss.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ReadOnlySpan<Row> GetRowsForFile(uint fileId)
        {
            return _byFileId.TryGetValue(fileId, out Row[]? rows)
                ? rows.AsSpan()
                : ReadOnlySpan<Row>.Empty;
        }

        /// <summary>
        /// Nearest-match lookup. Finds the row with the smallest Line ≥
        /// <paramref name="line"/> in <paramref name="fileId"/>'s table.
        /// Sets <paramref name="lineDiff"/> = matched line − requested line
        /// (≥ 0). Returns <c>false</c> when no row meets the criterion.
        /// </summary>
        public bool TryFindNearest(uint fileId, int line, out uint pc, out int resolvedLine, out int lineDiff)
        {
            pc = 0; resolvedLine = 0; lineDiff = 0;
            if (!_byFileId.TryGetValue(fileId, out Row[]? rows)) return false;
            if (rows.Length == 0) return false;

            // Lower-bound binary search on the Line column.
            int lo = 0;
            int hi = rows.Length - 1;
            int best = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                int v = rows[mid].Line;
                if (v >= line)
                {
                    best = mid;
                    hi = mid - 1;
                }
                else
                {
                    lo = mid + 1;
                }
            }
            if (best < 0) return false;
            Row r = rows[best];
            pc = r.Pc;
            resolvedLine = r.Line;
            lineDiff = r.Line - line;
            return true;
        }

        /// <summary>
        /// All PCs whose <see cref="Row.Line"/> == <paramref name="line"/>
        /// in the file's table. Used by DAP <c>gotoTargets</c>. Allocates
        /// a list per call (cold path).
        /// </summary>
        public IReadOnlyList<uint> FindAll(uint fileId, int line)
        {
            if (!_byFileId.TryGetValue(fileId, out Row[]? rows)) return Array.Empty<uint>();
            // First row with Line >= line:
            int first = LowerBoundLine(rows, line);
            if (first < 0 || first >= rows.Length || rows[first].Line != line) return Array.Empty<uint>();
            // Collect contiguous rows with the same Line.
            int last = first;
            while (last + 1 < rows.Length && rows[last + 1].Line == line) last++;
            int count = last - first + 1;
            if (count == 1) return new[] { rows[first].Pc };
            uint[] result = new uint[count];
            for (int i = 0; i < count; i++) result[i] = rows[first + i].Pc;
            return result;
        }

        /// <summary>
        /// All (line, pc) rows whose <see cref="Row.Line"/> ∈
        /// [<paramref name="startLine"/>, <paramref name="endLine"/>].
        /// Used by DAP <c>breakpointLocations</c> for gutter-dot rendering.
        /// </summary>
        public ReadOnlySpan<Row> GetRange(uint fileId, int startLine, int endLine)
        {
            if (!_byFileId.TryGetValue(fileId, out Row[]? rows) || rows.Length == 0)
                return ReadOnlySpan<Row>.Empty;
            int first = LowerBoundLine(rows, startLine);
            if (first < 0 || first >= rows.Length) return ReadOnlySpan<Row>.Empty;
            // Walk forward to find the last row whose Line ≤ endLine.
            int last = first;
            while (last + 1 < rows.Length && rows[last + 1].Line <= endLine) last++;
            if (rows[first].Line > endLine) return ReadOnlySpan<Row>.Empty;
            return rows.AsSpan(first, last - first + 1);
        }

        private static int LowerBoundLine(Row[] rows, int line)
        {
            int lo = 0;
            int hi = rows.Length - 1;
            int best = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (rows[mid].Line >= line)
                {
                    best = mid;
                    hi = mid - 1;
                }
                else
                {
                    lo = mid + 1;
                }
            }
            return best;
        }
    }
}
