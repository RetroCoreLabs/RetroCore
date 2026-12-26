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
    /// Name → entry-index lookup. Pattern C consumers (CLI <c>break
    /// NAME</c>, DAP <c>setFunctionBreakpoints</c> / <c>evaluate</c>)
    /// hit this for O(1) resolution. Cold path — one Dictionary lookup is
    /// fine.
    /// </summary>
    /// <remarks>
    /// Built once and frozen forever — the underlying dictionary is
    /// constructed with <see cref="StringComparer.Ordinal"/> per the
    /// zero-alloc / no-culture rule.
    /// </remarks>
    public sealed class NameIndex
    {
        private readonly Dictionary<string, int> _byName;

        /// <summary>Construct an empty name index.</summary>
        public NameIndex()
        {
            _byName = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        /// <summary>Construct with capacity hint (build-time).</summary>
        public NameIndex(int capacity)
        {
            _byName = new Dictionary<string, int>(capacity, StringComparer.Ordinal);
        }

        /// <summary>Number of distinct names indexed.</summary>
        public int Count => _byName.Count;

        /// <summary>Empty index — used by providers without symbols.</summary>
        public static readonly NameIndex Empty = new NameIndex(0);

        /// <summary>
        /// Add a name → entry-index mapping. Build-time only. When
        /// <paramref name="name"/> already exists, the first add wins
        /// (matches libdap reader priority — primary table wins over
        /// secondaries).
        /// </summary>
        public void Add(string name, int entryIndex)
        {
            if (_byName.ContainsKey(name)) return;
            _byName.Add(name, entryIndex);
        }

        /// <summary>O(1) lookup. <paramref name="entryIndex"/> is the index into the FrozenSymbolTable's entry array.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGet(string name, out int entryIndex)
            => _byName.TryGetValue(name, out entryIndex);
    }
}
