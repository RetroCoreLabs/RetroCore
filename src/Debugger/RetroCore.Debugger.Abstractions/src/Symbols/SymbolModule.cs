//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// One symbol-bearing module returned by
    /// <see cref="ISymbolProvider.EnumerateModules"/>. Drives DAP
    /// <c>modules</c> responses and the per-loaded-reader breakdown
    /// in <c>loadedSources</c>. <see cref="Id"/> is C#-side <c>uint</c>;
    /// it stringifies on the DAP wire for libdap parity (libdap's
    /// <c>DAPModule.id</c> is a string field).
    /// </summary>
    public readonly struct SymbolModule
    {
        /// <summary>Stable provider-assigned id. <c>0</c> = ambient / no module.</summary>
        public uint Id { get; }

        /// <summary>Display name (e.g. <c>"main.a.out"</c>, <c>"kernel.lst"</c>, <c>"c64.lbl"</c>).</summary>
        public string Name { get; }

        /// <summary>Path to the binary the module describes — null when the module is synthetic / in-memory.</summary>
        public string? Path { get; }

        /// <summary>Path to the symbol-bearing file (often the same as <see cref="Path"/>, sometimes a sidecar like <c>main.a.out.map</c>).</summary>
        public string? SymbolFilePath { get; }

        /// <summary>Symbol-loading status — <c>"loaded"</c>, <c>"partial"</c>, or <c>"none"</c>. Matches DAP <c>Module.symbolStatus</c>.</summary>
        public string SymbolStatus { get; }

        /// <summary>Construct a module entry.</summary>
        public SymbolModule(uint id, string name, string? path, string? symbolFilePath, string symbolStatus)
        {
            Id = id;
            Name = name;
            Path = path;
            SymbolFilePath = symbolFilePath;
            SymbolStatus = symbolStatus;
        }
    }
}
