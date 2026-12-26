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
    /// Two-way file-path ↔ uint id interner. Source-line tables key by
    /// id so a 100K-entry line table costs four bytes per row instead of
    /// 16 bytes for a string reference. Once <see cref="Freeze"/> is
    /// called the interner is read-only and zero-alloc on lookup.
    /// </summary>
    /// <remarks>
    /// Build-time only — populate from a <see cref="SymbolTableBuilder"/>,
    /// freeze, then hand to a <see cref="FrozenSymbolTable"/>. The frozen
    /// state is two parallel arrays plus a hash dictionary for the string
    /// → id direction.
    /// </remarks>
    public sealed class FilePathInterner
    {
        private string[] _byId;
        private Dictionary<string, uint> _byPath;
        private bool _frozen;

        /// <summary>Construct an empty interner.</summary>
        public FilePathInterner()
        {
            _byId = Array.Empty<string>();
            _byPath = new Dictionary<string, uint>(StringComparer.Ordinal);
        }

        /// <summary>Number of distinct paths interned.</summary>
        public int Count => _byPath.Count;

        /// <summary><c>true</c> after <see cref="Freeze"/> has been called.</summary>
        public bool IsFrozen => _frozen;

        /// <summary>
        /// Intern <paramref name="path"/>, returning its id. Allocates on
        /// first occurrence; subsequent calls with the same string return
        /// the existing id. Build-time only — throws once frozen.
        /// </summary>
        public uint Intern(string path)
        {
            if (_frozen) throw new InvalidOperationException("FilePathInterner is frozen.");
            if (_byPath.TryGetValue(path, out uint existing)) return existing;
            uint id = (uint)_byPath.Count;
            _byPath[path] = id;
            return id;
        }

        /// <summary>Freeze the interner. After this, build into a flat
        /// id-keyed array for O(1) <see cref="GetPath"/>. Idempotent.</summary>
        public void Freeze()
        {
            if (_frozen) return;
            string[] arr = new string[_byPath.Count];
            foreach (KeyValuePair<string, uint> kvp in _byPath)
            {
                arr[(int)kvp.Value] = kvp.Key;
            }
            _byId = arr;
            _frozen = true;
        }

        /// <summary>Resolve id → path. Caller must ensure <paramref name="id"/> is valid.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public string GetPath(uint id) => _byId[id];

        /// <summary>Resolve id → path as a span — zero-allocation. Use this on hot paths.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ReadOnlySpan<char> GetPathSpan(uint id) => _byId[id].AsSpan();

        /// <summary>Try to resolve path → id without interning. Read-only after freeze.</summary>
        public bool TryGetId(string path, out uint id) => _byPath.TryGetValue(path, out id);
    }
}
