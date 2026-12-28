//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.Debugger.Symbols.Internal
{
    /// <summary>
    /// Frozen symbol table — the immutable storage layer behind every
    /// concrete <c>ISymbolProvider</c> in this package. Owns the flat
    /// <see cref="SymbolEntry"/> array plus the four indices that back
    /// the read API.
    /// </summary>
    /// <remarks>
    /// <para>Built by <see cref="SymbolTableBuilder.Freeze"/>; never
    /// mutated afterwards. All read methods are pure and thread-safe.
    /// Zero per-call allocation on the hot-path lookups
    /// (<see cref="TryResolveAddressName"/>, <see cref="TryGetSourceLine"/>).</para>
    /// <para>Provider implementations (<c>ViceLabelProvider</c>,
    /// <c>PccCompositeProvider</c>) delegate every <c>ISymbolProvider</c>
    /// method to the corresponding method here — the provider is a thin
    /// wrapper that adds the <c>Name</c>/<c>HasSymbols</c> identity and
    /// the module-list view, nothing more.</para>
    /// </remarks>
    public sealed class FrozenSymbolTable
    {
        private readonly SymbolEntry[] _entries;
        private readonly AddressIndex _byAddress;
        private readonly NameIndex _byName;
        private readonly SourceLineIndex _bySourceLine;
        private readonly ScopeTree _scopes;
        private readonly FilePathInterner _files;

        /// <summary>Construct from frozen components. Callers normally use <see cref="SymbolTableBuilder.Freeze"/> rather than this ctor directly.</summary>
        public FrozenSymbolTable(
            SymbolEntry[] entries,
            AddressIndex byAddress,
            NameIndex byName,
            SourceLineIndex bySourceLine,
            ScopeTree scopes,
            FilePathInterner files)
        {
            _entries = entries ?? throw new ArgumentNullException(nameof(entries));
            _byAddress = byAddress ?? throw new ArgumentNullException(nameof(byAddress));
            _byName = byName ?? throw new ArgumentNullException(nameof(byName));
            _bySourceLine = bySourceLine ?? throw new ArgumentNullException(nameof(bySourceLine));
            _scopes = scopes ?? throw new ArgumentNullException(nameof(scopes));
            _files = files ?? throw new ArgumentNullException(nameof(files));
        }

        /// <summary>An empty frozen table — returned by providers without loaded readers.</summary>
        public static readonly FrozenSymbolTable Empty = new FrozenSymbolTable(
            Array.Empty<SymbolEntry>(),
            AddressIndex.Empty,
            NameIndex.Empty,
            SourceLineIndex.Empty,
            ScopeTree.Empty,
            FreezeEmptyInterner());

        private static FilePathInterner FreezeEmptyInterner()
        {
            FilePathInterner f = new FilePathInterner();
            f.Freeze();
            return f;
        }

        /// <summary>Number of entries in the table.</summary>
        public int Count => _entries.Length;

        /// <summary><c>true</c> when the table has at least one entry.</summary>
        public bool HasSymbols => _entries.Length > 0;

        /// <summary>The flat entry array — exposed for benchmarks, diagnostics, and the cold-path enumeration helpers.</summary>
        public ReadOnlySpan<SymbolEntry> Entries => _entries;

        // ── Cold-path lookups ────────────────────────────────────────────

        /// <inheritdoc cref="ISymbolProvider.TryResolveAddress"/>
        public bool TryResolveAddress(uint address, out SymbolEntry entry)
        {
            int idx = _byAddress.FindNearest(address);
            if (idx < 0)
            {
                entry = default;
                return false;
            }
            entry = _entries[idx];

            // Tie-break: when several symbols share the EXACT same address
            // (BSD nm emits both `_main` and `init_main.o` at the compilation
            // unit's first instruction), prefer a Function over a Label /
            // GlobalVariable so DAP frame names read like `_main+0x4` not
            // `init_main.o+0x4`. Scan the cluster of equal addresses and
            // upgrade the entry if a better Kind is found. The cluster is
            // typically 1-3 entries; this is cold-path code.
            if (entry.Kind != SymbolKind.Function)
            {
                uint exact = entry.Address;
                // Walk forward — sorted by address then name, so equals are
                // contiguous.
                for (int i = idx + 1; i < _entries.Length && _entries[i].Address == exact; i++)
                {
                    if (_entries[i].Kind == SymbolKind.Function)
                    {
                        entry = _entries[i];
                        return true;
                    }
                }
                // And backward in case the function alphabetised earlier.
                for (int i = idx - 1; i >= 0 && _entries[i].Address == exact; i--)
                {
                    if (_entries[i].Kind == SymbolKind.Function)
                    {
                        entry = _entries[i];
                        return true;
                    }
                }
            }
            return true;
        }

        /// <inheritdoc cref="ISymbolProvider.TryResolveExactAddress"/>
        public bool TryResolveExactAddress(uint address, out SymbolEntry entry)
        {
            if (_byAddress.TryFindExact(address, out int idx))
            {
                entry = _entries[idx];
                return true;
            }
            entry = default;
            return false;
        }

        /// <inheritdoc cref="ISymbolProvider.GetSymbolsAt"/>
        public IReadOnlyList<SymbolEntry> GetSymbolsAt(uint address)
        {
            if (!_byAddress.TryFindExact(address, out int idx)) return Array.Empty<SymbolEntry>();

            // Sorted by address, so equal addresses stand together; the search may land
            // anywhere among them.
            int first = idx;
            while (first > 0 && _entries[first - 1].Address == address) first--;
            int last = idx;
            while (last + 1 < _entries.Length && _entries[last + 1].Address == address) last++;
            return _entries.AsSpan(first, last - first + 1).ToArray();
        }

        /// <inheritdoc cref="ISymbolProvider.TryResolveName"/>
        public bool TryResolveName(string name, out SymbolEntry entry)
        {
            if (_byName.TryGet(name, out int idx))
            {
                entry = _entries[idx];
                return true;
            }
            entry = default;
            return false;
        }

        /// <inheritdoc cref="ISymbolProvider.TryGetSourceLocation"/>
        public bool TryGetSourceLocation(uint address, out SourceLocation location)
        {
            int idx = _byAddress.FindNearest(address);
            if (idx >= 0)
            {
                SymbolEntry e = _entries[idx];
                if (e.SourcePath != null && e.Line > 0)
                {
                    location = new SourceLocation(e.SourcePath, e.Line, 0);
                    return true;
                }
            }
            location = default;
            return false;
        }

        /// <inheritdoc cref="ISymbolProvider.FindAddress"/>
        public AddressLookupResult FindAddress(string sourcePath, int line)
        {
            if (!_files.TryGetId(sourcePath, out uint fileId)) return AddressLookupResult.NoMatch;
            if (!_bySourceLine.TryFindNearest(fileId, line, out uint pc, out int resolved, out int diff))
                return AddressLookupResult.NoMatch;
            SymbolMatchKind kind = diff == 0 ? SymbolMatchKind.Exact : SymbolMatchKind.Nearest;
            return new AddressLookupResult(kind, pc, resolved, diff);
        }

        /// <inheritdoc cref="ISymbolProvider.FindAllAddresses"/>
        public IReadOnlyList<uint> FindAllAddresses(string sourcePath, int line)
        {
            if (!_files.TryGetId(sourcePath, out uint fileId)) return Array.Empty<uint>();
            return _bySourceLine.FindAll(fileId, line);
        }

        // ── Hot-path lookups (zero allocation) ───────────────────────────

        /// <inheritdoc cref="ISymbolProvider.TryResolveAddressName"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryResolveAddressName(uint address, out ReadOnlySpan<char> name, out uint baseAddress)
        {
            int idx = _byAddress.FindNearest(address);
            if (idx < 0)
            {
                name = ReadOnlySpan<char>.Empty;
                baseAddress = 0;
                return false;
            }
            SymbolEntry e = _entries[idx];
            name = e.Name.AsSpan();
            baseAddress = e.Address;
            return true;
        }

        /// <inheritdoc cref="ISymbolProvider.TryGetSourceLine"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetSourceLine(uint address, out ReadOnlySpan<char> filePath, out int line)
        {
            int idx = _byAddress.FindNearest(address);
            if (idx < 0)
            {
                filePath = ReadOnlySpan<char>.Empty;
                line = 0;
                return false;
            }
            SymbolEntry e = _entries[idx];
            if (e.SourcePath == null || e.Line == 0)
            {
                filePath = ReadOnlySpan<char>.Empty;
                line = 0;
                return false;
            }
            filePath = e.SourcePath.AsSpan();
            line = e.Line;
            return true;
        }

        // ── Scope-filtered lookups ───────────────────────────────────────

        /// <inheritdoc cref="ISymbolProvider.GetSymbolsInScope"/>
        public IReadOnlyList<SymbolEntry> GetSymbolsInScope(uint pc, SymbolScopeFilter filter)
        {
            if (filter == SymbolScopeFilter.None || _scopes.Count == 0) return Array.Empty<SymbolEntry>();
            List<int> hits = new List<int>();
            _scopes.CollectVisibleAt(pc, hits);
            if (hits.Count == 0) return Array.Empty<SymbolEntry>();

            // Apply the kind filter.
            List<SymbolEntry> result = new List<SymbolEntry>(hits.Count);
            for (int i = 0; i < hits.Count; i++)
            {
                SymbolEntry e = _entries[hits[i]];
                if (KindPassesFilter(e.Kind, filter)) result.Add(e);
            }
            return result;
        }

        /// <inheritdoc cref="ISymbolProvider.GetExecutableLines"/>
        public IReadOnlyList<SourceLineRef> GetExecutableLines(string sourcePath, int startLine, int endLine)
        {
            if (!_files.TryGetId(sourcePath, out uint fileId)) return Array.Empty<SourceLineRef>();
            ReadOnlySpan<SourceLineIndex.Row> span = _bySourceLine.GetRange(fileId, startLine, endLine);
            if (span.Length == 0) return Array.Empty<SourceLineRef>();

            // De-dup by Line (a single line may produce multiple basic-block PCs;
            // the gutter only renders one dot per line).
            SourceLineRef[] result = new SourceLineRef[span.Length];
            int outIdx = 0;
            int lastLine = -1;
            for (int i = 0; i < span.Length; i++)
            {
                int ln = span[i].Line;
                if (ln == lastLine) continue;
                result[outIdx++] = new SourceLineRef(ln, 0, 0, 0);
                lastLine = ln;
            }
            if (outIdx == result.Length) return result;
            SourceLineRef[] trimmed = new SourceLineRef[outIdx];
            Array.Copy(result, trimmed, outIdx);
            return trimmed;
        }

        // ── Cold-path enumeration ────────────────────────────────────────

        /// <inheritdoc cref="ISymbolProvider.EnumerateSymbols"/>
        public IReadOnlyList<SymbolEntry> EnumerateSymbols() => _entries;

        // ── Helpers ──────────────────────────────────────────────────────

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool KindPassesFilter(SymbolKind kind, SymbolScopeFilter filter)
        {
            switch (kind)
            {
                case SymbolKind.LocalVariable:
                    return (filter & SymbolScopeFilter.Locals) != 0;
                case SymbolKind.Parameter:
                    return (filter & SymbolScopeFilter.Parameters) != 0;
                case SymbolKind.GlobalVariable:
                case SymbolKind.StaticVariable:
                    return (filter & SymbolScopeFilter.Globals) != 0;
                case SymbolKind.Register:
                    return (filter & SymbolScopeFilter.Registers) != 0;
                default:
                    return false;
            }
        }
    }
}
