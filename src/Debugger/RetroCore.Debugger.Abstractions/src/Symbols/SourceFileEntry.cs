//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// One source-file entry returned by
    /// <see cref="ISymbolProvider.EnumerateSourceFiles"/>. Shaped to feed
    /// DAP <c>loadedSources</c> directly so the DAP handler doesn't need
    /// to re-synthesise name / path / sourceReference / origin.
    /// </summary>
    public readonly struct SourceFileEntry
    {
        /// <summary>Short display name (e.g. <c>"main.c"</c>).</summary>
        public string Name { get; }

        /// <summary>Filesystem path — null indicates a synthetic source; the DAP client retrieves it via the <c>source</c> request using <see cref="SourceReference"/>.</summary>
        public string? Path { get; }

        /// <summary>Opaque handle used by the DAP <c>source</c> request when <see cref="Path"/> is null. Zero when <see cref="Path"/> is set.</summary>
        public int SourceReference { get; }

        /// <summary>Origin tag for the IDE (<c>"stabs"</c>, <c>"dwarf"</c>, <c>"vice-labels"</c>, <c>"linker-map"</c>, etc.) — surfaced in DAP <c>Source.origin</c>.</summary>
        public string? Origin { get; }

        /// <summary>Construct a source-file entry.</summary>
        public SourceFileEntry(string name, string? path, int sourceReference, string? origin)
        {
            Name = name;
            Path = path;
            SourceReference = sourceReference;
            Origin = origin;
        }
    }
}
