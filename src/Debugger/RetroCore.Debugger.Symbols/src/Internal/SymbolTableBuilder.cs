//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.Debugger.Symbols.Internal
{
    /// <summary>
    /// Mutable builder used by format readers (PccStabsReader,
    /// ViceLabelReader, ...) to accumulate <see cref="SymbolEntry"/>
    /// records and source-line / scope metadata, then freeze into an
    /// immutable <see cref="FrozenSymbolTable"/>.
    /// </summary>
    /// <remarks>
    /// <para>Build-time only. Allocation-free is NOT a requirement here
    /// — this runs once per symbol-file load, off every hot path. All
    /// internal lists are discarded after <see cref="Freeze"/>; only the
    /// frozen sorted arrays survive.</para>
    /// <para>Usage: construct, call <see cref="AddSymbol"/> / <c>AddSourceLine</c>
    /// / <see cref="AddScope"/> any number of times in any order, then
    /// call <see cref="Freeze"/> once. The builder MUST NOT be reused
    /// after freezing.</para>
    /// </remarks>
    public sealed class SymbolTableBuilder
    {
        private readonly List<SymbolEntry> _entries = new List<SymbolEntry>();
        private readonly FilePathInterner _files = new FilePathInterner();

        // (fileId, line, pc) triples accumulated unsorted.
        private readonly List<(uint FileId, int Line, uint Pc)> _lineRows = new List<(uint, int, uint)>();

        // Addresses where the lines before them end.
        private readonly List<uint> _lineEnds = new List<uint>();

        // Pending scope regions — each carries the entry-indices of the
        // variables it owns, NOT the slot offsets (which are assigned
        // during freeze).
        private readonly List<(uint StartPc, uint EndPc, List<int> Vars)> _scopes = new List<(uint, uint, List<int>)>();

        private bool _frozen;

        /// <summary>Number of entries added so far.</summary>
        public int Count => _entries.Count;

        /// <summary>Access to the path interner so readers can pre-intern paths and pass ids around.</summary>
        public FilePathInterner Files => _files;

        /// <summary>Add a symbol entry. Returns the entry's index for use in scope additions.</summary>
        public int AddSymbol(SymbolEntry entry)
        {
            ThrowIfFrozen();
            _entries.Add(entry);
            return _entries.Count - 1;
        }

        /// <summary>Add a (file, line, pc) row for the source-line index.</summary>
        public void AddSourceLine(string sourcePath, int line, uint pc)
        {
            ThrowIfFrozen();
            uint fileId = _files.Intern(sourcePath);
            _lineRows.Add((fileId, line, pc));
        }

        /// <summary>Tell that the lines before an address end there: from it on no line is known until the next row.</summary>
        /// <param name="pc">The first address without a line.</param>
        public void AddSourceLineEnd(uint pc)
        {
            ThrowIfFrozen();
            _lineEnds.Add(pc);
        }

        /// <summary>Add a (file, line, pc) row using a pre-interned file id.</summary>
        public void AddSourceLine(uint fileId, int line, uint pc)
        {
            ThrowIfFrozen();
            _lineRows.Add((fileId, line, pc));
        }

        /// <summary>
        /// Add a lexical scope covering <c>[startPc, endPc]</c> containing
        /// the given variable entry-indices. Used by stabs N_LBRAC /
        /// N_RBRAC pair processing and DWARF lexical-block readers (v2).
        /// </summary>
        public void AddScope(uint startPc, uint endPc, IReadOnlyList<int> variableEntryIndices)
        {
            ThrowIfFrozen();
            List<int> copy = new List<int>(variableEntryIndices.Count);
            for (int i = 0; i < variableEntryIndices.Count; i++) copy.Add(variableEntryIndices[i]);
            _scopes.Add((startPc, endPc, copy));
        }

        /// <summary>
        /// Freeze the builder into an immutable <see cref="FrozenSymbolTable"/>.
        /// Idempotent — once frozen the builder must not be reused; calling
        /// <see cref="AddSymbol"/> etc. throws.
        /// </summary>
        public FrozenSymbolTable Freeze()
        {
            ThrowIfFrozen();
            _frozen = true;
            _files.Freeze();

            SymbolEntry[] entries = _entries.ToArray();

            // Address index: skip entries without an address (LineMapping,
            // SourceFile, IncludedFile, ScopeBegin/End — handled via
            // separate indices). Sort by Address.
            List<(uint Addr, int Idx)> addrPairs = new List<(uint, int)>(entries.Length);
            for (int i = 0; i < entries.Length; i++)
            {
                SymbolEntry e = entries[i];
                if (e.Kind == SymbolKind.LineMapping
                    || e.Kind == SymbolKind.SourceFile
                    || e.Kind == SymbolKind.IncludedFile
                    || e.Kind == SymbolKind.ScopeBegin
                    || e.Kind == SymbolKind.ScopeEnd) continue;
                addrPairs.Add((e.Address, i));
            }
            addrPairs.Sort((a, b) => a.Addr.CompareTo(b.Addr));
            uint[] addresses = new uint[addrPairs.Count];
            int[] entryIdx = new int[addrPairs.Count];
            for (int i = 0; i < addrPairs.Count; i++)
            {
                addresses[i] = addrPairs[i].Addr;
                entryIdx[i] = addrPairs[i].Idx;
            }
            AddressIndex addressIndex = addresses.Length == 0
                ? AddressIndex.Empty
                : new AddressIndex(addresses, entryIdx);

            // Name index: first-add wins per the design.
            NameIndex nameIndex = new NameIndex(entries.Length);
            for (int i = 0; i < entries.Length; i++)
            {
                SymbolEntry e = entries[i];
                if (string.IsNullOrEmpty(e.Name)) continue;
                if (e.Kind == SymbolKind.LineMapping
                    || e.Kind == SymbolKind.ScopeBegin
                    || e.Kind == SymbolKind.ScopeEnd) continue;
                nameIndex.Add(e.Name, i);
            }

            // Source-line index: group by file id, sort each table by
            // (Line, Pc).
            Dictionary<uint, List<(int Line, uint Pc)>> grouping = new Dictionary<uint, List<(int, uint)>>();
            for (int i = 0; i < _lineRows.Count; i++)
            {
                (uint fileId, int line, uint pc) = _lineRows[i];
                if (!grouping.TryGetValue(fileId, out List<(int, uint)>? list))
                {
                    list = new List<(int, uint)>();
                    grouping[fileId] = list;
                }
                list.Add((line, pc));
            }
            Dictionary<uint, SourceLineIndex.Row[]> byFile = new Dictionary<uint, SourceLineIndex.Row[]>(grouping.Count);
            foreach (KeyValuePair<uint, List<(int, uint)>> kvp in grouping)
            {
                List<(int Line, uint Pc)> list = kvp.Value;
                list.Sort((a, b) =>
                {
                    int c = a.Line.CompareTo(b.Line);
                    return c != 0 ? c : a.Pc.CompareTo(b.Pc);
                });
                SourceLineIndex.Row[] rows = new SourceLineIndex.Row[list.Count];
                for (int i = 0; i < list.Count; i++) rows[i] = new SourceLineIndex.Row(list[i].Line, list[i].Pc);
                byFile[kvp.Key] = rows;
            }
            SourceLineIndex sourceLineIndex = byFile.Count == 0
                ? SourceLineIndex.Empty
                : new SourceLineIndex(byFile, BuildAddressRows(entries));

            // Scope tree: pack variable indices into a flat array, then
            // sort regions by (StartPc asc, EndPc desc).
            int totalVars = 0;
            for (int i = 0; i < _scopes.Count; i++) totalVars += _scopes[i].Vars.Count;
            int[] packedVars = new int[totalVars];
            ScopeTree.Region[] regions = new ScopeTree.Region[_scopes.Count];
            int cursor = 0;
            for (int i = 0; i < _scopes.Count; i++)
            {
                (uint start, uint end, List<int> vars) = _scopes[i];
                for (int v = 0; v < vars.Count; v++) packedVars[cursor + v] = vars[v];
                regions[i] = new ScopeTree.Region(start, end, cursor, vars.Count);
                cursor += vars.Count;
            }
            Array.Sort(regions, (a, b) =>
            {
                int c = a.StartPc.CompareTo(b.StartPc);
                return c != 0 ? c : b.EndPc.CompareTo(a.EndPc);
            });
            ScopeTree scopeTree = regions.Length == 0 ? ScopeTree.Empty : new ScopeTree(regions, packedVars);

            return new FrozenSymbolTable(entries, addressIndex, nameIndex, sourceLineIndex, scopeTree, _files);
        }

        /// <summary>
        /// Makes the table from address to line. A function that has no line of its own at its first
        /// address gets a row without a line there, so the lines in front of it end.
        /// </summary>
        /// <param name="entries">
        /// All symbols.
        /// </param>
        /// <returns>
        /// The rows, sorted by address, one for each address.
        /// </returns>
        private SourceLineIndex.AddressRow[] BuildAddressRows(SymbolEntry[] entries)
        {
            List<SourceLineIndex.AddressRow> rows = new List<SourceLineIndex.AddressRow>(_lineRows.Count);
            for (int i = 0; i < _lineRows.Count; i++)
            {
                rows.Add(new SourceLineIndex.AddressRow(_lineRows[i].Pc, _lineRows[i].FileId, _lineRows[i].Line));
            }
            // Line 0 sorts first, so a line that begins at the same address wins.
            for (int i = 0; i < _lineEnds.Count; i++) rows.Add(new SourceLineIndex.AddressRow(_lineEnds[i], 0, 0));
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].Kind == SymbolKind.Function)
                {
                    rows.Add(new SourceLineIndex.AddressRow(entries[i].Address, 0, 0));
                }
            }
            rows.Sort((a, b) =>
            {
                int c = a.Pc.CompareTo(b.Pc);
                if (c == 0) c = a.Line.CompareTo(b.Line);
                return c != 0 ? c : a.FileId.CompareTo(b.FileId);
            });

            // Of several rows at one address the last one counts: the line of the opening brace and
            // that of the first statement often stand at the same address.
            int kept = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (kept > 0 && rows[kept - 1].Pc == rows[i].Pc) kept--;
                rows[kept++] = rows[i];
            }
            rows.RemoveRange(kept, rows.Count - kept);
            return rows.ToArray();
        }

        private void ThrowIfFrozen()
        {
            if (_frozen) throw new InvalidOperationException("SymbolTableBuilder is frozen — construct a new one.");
        }
    }
}
