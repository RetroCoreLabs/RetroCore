//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.Debugger.Symbols
{
    /// <summary>
    /// In-memory <see cref="ISymbolProvider"/> that supports runtime
    /// <see cref="Add(uint, string)"/> / <see cref="Remove(uint)"/> /
    /// <see cref="Clear"/> mutation. The legacy ergonomics layer behind
    /// <c>CpuBase.AddSymbol(addr, name)</c> — gives every CPU a working
    /// symbol surface without forcing the consumer to load a file.
    /// </summary>
    /// <remarks>
    /// <para>The frozen / file-backed providers (<see cref="RetroCore.Debugger.Symbols.Readers.Vice.ViceLabelProvider"/>,
    /// future stabs / a.out / nd100-ld readers) deliver the high-end
    /// <see cref="ISymbolProvider"/> surface — source lines, scopes,
    /// inline frames, multi-module enumeration. <see cref="MutableSymbolProvider"/>
    /// covers the narrow but useful "I know address X is function Y" case
    /// — boot-ROM disassemblies, OS jump tables, hand-curated annotations,
    /// the cases the legacy <c>cpu.AddSymbol</c> served.</para>
    /// <para>Source-line / scope / inline-frame / executable-line / module
    /// methods all return empty — this provider has no such information.
    /// <see cref="EnumerateSymbols"/> returns every added entry.</para>
    /// <para>Thread-safety: all mutation and lookup methods take an
    /// internal lock. Per-call lookup contention is negligible (Z80 /
    /// 6502 symbol counts are in the hundreds, not thousands) but the
    /// lock matters because the DAP server, CLI, and CPU disassembler
    /// can all hit a provider concurrently.</para>
    /// </remarks>
    public sealed class MutableSymbolProvider : IMutableSymbolProvider
    {
        // Two indices so name- and address-keyed lookups are both O(1).
        // The same string instance lives in both — Add/Remove keep them in sync.
        // An address holds all its symbols, in the order they were added; nearly always one.
        private readonly Dictionary<uint, SymbolEntry[]> _byAddress = new Dictionary<uint, SymbolEntry[]>();
        private readonly Dictionary<string, SymbolEntry> _byName = new Dictionary<string, SymbolEntry>(StringComparer.Ordinal);
        private int _count;
        private readonly object _lock = new object();

        // Snapshot caches — rebuilt lazily after mutation so nearest-preceding
        // lookups and EnumerateSymbols don't allocate per call when the
        // table is unchanged.
        private uint[]? _sortedAddresses;
        private SymbolEntry[]? _enumerationCache;

        /// <summary>Construct an empty mutable provider.</summary>
        /// <param name="name">Friendly name surfaced via <see cref="Name"/>. Defaults to <c>"Mutable"</c>.</param>
        public MutableSymbolProvider(string name = "Mutable")
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
        }

        // ── Mutation API ─────────────────────────────────────────────────

        /// <summary>
        /// Add a label at <paramref name="address"/>. Both the
        /// address→name and name→address indices are updated. Names already
        /// at the address stay; a name already used for another address now
        /// resolves to this one.
        /// </summary>
        /// <param name="address">Address to label.</param>
        /// <param name="name">Label name. Case-sensitive, ordinal-compared.</param>
        public void Add(uint address, string name) => Add(address, name, SymbolKind.Label);

        /// <inheritdoc/>
        /// <remarks>
        /// The lookups that give one name for an address give the last function added there, or
        /// with no function there the last symbol added.
        /// </remarks>
        public void Add(uint address, string name, SymbolKind kind)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            lock (_lock)
            {
                SymbolEntry entry = MakeEntry(name, address, kind);
                if (_byAddress.TryGetValue(address, out SymbolEntry[]? old))
                {
                    // The same name again takes the place of its earlier entry; the new one goes last.
                    int same = -1;
                    for (int i = 0; i < old.Length; i++)
                    {
                        if (string.Equals(old[i].Name, name, StringComparison.Ordinal)) { same = i; break; }
                    }

                    SymbolEntry[] all = new SymbolEntry[same < 0 ? old.Length + 1 : old.Length];
                    int n = 0;
                    for (int i = 0; i < old.Length; i++)
                    {
                        if (i != same) all[n++] = old[i];
                    }
                    all[n] = entry;
                    _byAddress[address] = all;
                    if (same < 0) _count++;
                }
                else
                {
                    _byAddress[address] = new[] { entry };
                    _count++;
                }
                _byName[name] = entry;
                InvalidateCaches();
            }
        }

        /// <summary>Remove every name at <paramref name="address"/>, if any. Returns <see langword="true"/> when an entry was removed.</summary>
        /// <param name="address">Address to clear.</param>
        public bool Remove(uint address)
        {
            lock (_lock)
            {
                if (!_byAddress.TryGetValue(address, out SymbolEntry[]? all)) return false;
                _byAddress.Remove(address);
                _count -= all.Length;
                for (int i = 0; i < all.Length; i++)
                {
                    if (_byName.TryGetValue(all[i].Name, out SymbolEntry named) && named.Address == address) _byName.Remove(all[i].Name);
                }
                InvalidateCaches();
                return true;
            }
        }

        /// <summary>Drop every label.</summary>
        public void Clear()
        {
            lock (_lock)
            {
                _byAddress.Clear();
                _byName.Clear();
                _count = 0;
                InvalidateCaches();
            }
        }

        /// <summary>Number of symbols currently held. Two names at one address count as two.</summary>
        public int Count
        {
            get
            {
                lock (_lock) return _count;
            }
        }

        // ── ISymbolProvider identity ──────────────────────────────────────

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public bool HasSymbols
        {
            get
            {
                lock (_lock) return _byAddress.Count > 0;
            }
        }

        // ── Cold-path lookups ─────────────────────────────────────────────

        /// <inheritdoc/>
        public bool TryResolveAddress(uint address, out SymbolEntry entry)
        {
            lock (_lock)
            {
                if (_byAddress.TryGetValue(address, out SymbolEntry[]? exact))
                {
                    entry = exact[MainIndex(exact)];
                    return true;
                }
                uint[] sorted = GetOrBuildSortedAddresses();
                int idx = NearestPrecedingIndex(sorted, address);
                if (idx < 0)
                {
                    entry = default;
                    return false;
                }
                uint addr = sorted[idx];
                SymbolEntry[] nearest = _byAddress[addr];
                entry = nearest[MainIndex(nearest)];
                return true;
            }
        }

        /// <inheritdoc/>
        public bool TryResolveExactAddress(uint address, out SymbolEntry entry)
        {
            lock (_lock)
            {
                if (_byAddress.TryGetValue(address, out SymbolEntry[]? n))
                {
                    entry = n[MainIndex(n)];
                    return true;
                }
                entry = default;
                return false;
            }
        }

        /// <inheritdoc/>
        /// <remarks>In the order they were added.</remarks>
        public IReadOnlyList<SymbolEntry> GetSymbolsAt(uint address)
        {
            lock (_lock)
            {
                // The arrays are never changed after they are stored, only replaced; the copy
                // keeps a caller from writing into the table through a cast.
                if (_byAddress.TryGetValue(address, out SymbolEntry[]? all)) return (SymbolEntry[])all.Clone();
                return Array.Empty<SymbolEntry>();
            }
        }

        /// <inheritdoc/>
        public bool TryResolveName(string name, out SymbolEntry entry)
        {
            if (name == null) { entry = default; return false; }
            lock (_lock)
            {
                return _byName.TryGetValue(name, out entry);
            }
        }

        /// <inheritdoc/>
        public bool TryGetSourceLocation(uint address, out SourceLocation location)
        {
            // No source-line info in a mutable label provider.
            location = default;
            return false;
        }

        /// <inheritdoc/>
        public AddressLookupResult FindAddress(string sourcePath, int line)
            => AddressLookupResult.NoMatch;

        /// <inheritdoc/>
        public IReadOnlyList<uint> FindAllAddresses(string sourcePath, int line)
            => Array.Empty<uint>();

        // ── Hot-path lookups (provider-owned spans) ───────────────────────

        /// <inheritdoc/>
        /// <remarks>
        /// The returned span is into the provider-owned string and remains
        /// valid until the next mutation. Callers MUST NOT cache the span
        /// across an <see cref="Add(uint, string)"/> / <see cref="Remove"/> /
        /// <see cref="Clear"/> call.
        /// </remarks>
        public bool TryResolveAddressName(uint address, out ReadOnlySpan<char> name, out uint baseAddress)
        {
            lock (_lock)
            {
                if (_byAddress.TryGetValue(address, out SymbolEntry[]? exact))
                {
                    name = exact[MainIndex(exact)].Name.AsSpan();
                    baseAddress = address;
                    return true;
                }
                uint[] sorted = GetOrBuildSortedAddresses();
                int idx = NearestPrecedingIndex(sorted, address);
                if (idx < 0)
                {
                    name = default;
                    baseAddress = 0;
                    return false;
                }
                uint addr = sorted[idx];
                SymbolEntry[] nearest = _byAddress[addr];
                name = nearest[MainIndex(nearest)].Name.AsSpan();
                baseAddress = addr;
                return true;
            }
        }

        /// <inheritdoc/>
        public bool TryGetSourceLine(uint address, out ReadOnlySpan<char> filePath, out int line)
        {
            filePath = default;
            line = 0;
            return false;
        }

        // ── Scope-filtered lookups ────────────────────────────────────────

        /// <inheritdoc/>
        public IReadOnlyList<SymbolEntry> GetSymbolsInScope(uint pc, SymbolScopeFilter filter)
            => Array.Empty<SymbolEntry>();

        /// <inheritdoc/>
        public IReadOnlyList<SourceLineRef> GetExecutableLines(string sourcePath, int startLine, int endLine)
            => Array.Empty<SourceLineRef>();

        /// <inheritdoc/>
        public IReadOnlyList<InlineFrame> GetInlineFrames(uint pc)
            => Array.Empty<InlineFrame>();

        // ── Cold-path enumeration ─────────────────────────────────────────

        /// <inheritdoc/>
        public IReadOnlyList<SymbolEntry> EnumerateSymbols()
        {
            lock (_lock)
            {
                if (_enumerationCache != null) return _enumerationCache;
                int n = _count;
                if (n == 0)
                {
                    _enumerationCache = Array.Empty<SymbolEntry>();
                    return _enumerationCache;
                }
                SymbolEntry[] arr = new SymbolEntry[n];
                int i = 0;
                foreach (KeyValuePair<uint, SymbolEntry[]> kv in _byAddress)
                {
                    SymbolEntry[] at = kv.Value;
                    for (int k = 0; k < at.Length; k++) arr[i++] = at[k];
                }
                _enumerationCache = arr;
                return arr;
            }
        }

        /// <inheritdoc/>
        public IReadOnlyList<SourceFileEntry> EnumerateSourceFiles() => Array.Empty<SourceFileEntry>();

        /// <inheritdoc/>
        public IReadOnlyList<SymbolModule> EnumerateModules() => Array.Empty<SymbolModule>();

        /// <inheritdoc/>
        public string? TryGetSourceContent(string sourcePathOrReference) => null;

        // ── Internals ─────────────────────────────────────────────────────

        private void InvalidateCaches()
        {
            _sortedAddresses = null;
            _enumerationCache = null;
        }

        private uint[] GetOrBuildSortedAddresses()
        {
            // Caller already holds _lock.
            if (_sortedAddresses != null) return _sortedAddresses;
            int n = _byAddress.Count;
            if (n == 0)
            {
                _sortedAddresses = Array.Empty<uint>();
                return _sortedAddresses;
            }
            uint[] arr = new uint[n];
            int i = 0;
            foreach (uint a in _byAddress.Keys) arr[i++] = a;
            Array.Sort(arr);
            _sortedAddresses = arr;
            return arr;
        }

        /// <summary>Binary-search for the largest index <c>i</c> with <c>sorted[i]</c> at or below <c>addr</c>. Returns <c>-1</c> when every entry is greater than <paramref name="addr"/>.</summary>
        private static int NearestPrecedingIndex(uint[] sorted, uint addr)
        {
            int lo = 0;
            int hi = sorted.Length - 1;
            int best = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (sorted[mid] <= addr) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return best;
        }

        /// <summary>
        /// Which of the symbols at one address is the one name to show: the last function added,
        /// or with no function the last symbol added.
        /// </summary>
        /// <param name="all">The symbols at the address, in the order added; never empty.</param>
        private static int MainIndex(SymbolEntry[] all)
        {
            for (int i = all.Length - 1; i >= 0; i--)
            {
                if (all[i].Kind == SymbolKind.Function) return i;
            }
            return all.Length - 1;
        }

        private static SymbolEntry MakeEntry(string name, uint address, SymbolKind kind)
            => new SymbolEntry(
                name: name,
                address: address,
                endAddress: 0,
                kind: kind,
                attributes: SymbolAttributes.None,
                binding: SymbolBinding.Global,
                visibility: SymbolVisibility.Default,
                storage: StorageLocation.None,
                typeString: null,
                scopeFunctionName: null,
                sourcePath: null,
                line: 0,
                moduleId: 0);
    }
}
