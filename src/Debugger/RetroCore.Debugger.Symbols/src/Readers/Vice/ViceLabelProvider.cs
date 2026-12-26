//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Symbols.Readers.Vice
{
    /// <summary>
    /// <see cref="ISymbolProvider"/> backed by a <see cref="FrozenSymbolTable"/>
    /// populated from a VICE-format label file. The first concrete provider
    /// shipped — covers C64, Vic20, C128, PET, and any other 6502 / Z80
    /// target whose cross-development toolchain emits VICE labels (ACME,
    /// Kick Assembler, cc65, 64tass, …).
    /// </summary>
    /// <remarks>
    /// The provider is a thin wrapper: every <see cref="ISymbolProvider"/>
    /// read method delegates to <see cref="FrozenSymbolTable"/>. The
    /// wrapper exists only to (a) carry the <c>Name</c> /
    /// <c>HasSymbols</c> identity, and (b) supply the
    /// <see cref="SymbolModule"/> list — VICE labels carry no module
    /// info inline so we synthesise one entry from the source file path.
    /// </remarks>
    public sealed class ViceLabelProvider : FrozenTableSymbolProviderBase
    {
        /// <summary>The empty provider — used when no labels are loaded yet.</summary>
        public static readonly ViceLabelProvider Empty = new ViceLabelProvider(
            FrozenSymbolTable.Empty,
            Array.Empty<SymbolModule>(),
            Array.Empty<SourceFileEntry>());

        /// <summary>Construct from a frozen table + pre-built module list. Used by the factory helpers below.</summary>
        public ViceLabelProvider(FrozenSymbolTable table, SymbolModule[] modules, SourceFileEntry[] sourceFiles)
            : base(table, modules, sourceFiles)
        {
        }

        /// <summary>Load a VICE labels file and wrap it in a provider.</summary>
        /// <param name="path">Path to a VICE-format <c>.lbl</c> / <c>.s</c> / <c>.sym</c> file.</param>
        public static ViceLabelProvider LoadFromFile(string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            FrozenSymbolTable table = ViceLabelReader.LoadFromFile(path);
            SymbolModule[] modules = table.HasSymbols
                ? new[]
                {
                    new SymbolModule(
                        id: 1u,
                        name: Path.GetFileName(path),
                        path: path,
                        symbolFilePath: path,
                        symbolStatus: "loaded"),
                }
                : Array.Empty<SymbolModule>();
            return new ViceLabelProvider(table, modules, Array.Empty<SourceFileEntry>());
        }

        /// <summary>Load VICE labels from <paramref name="content"/> and wrap in a provider. Used by tests and the symbols.reload CLI command.</summary>
        public static ViceLabelProvider LoadFromString(string content, string moduleName)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            if (moduleName == null) throw new ArgumentNullException(nameof(moduleName));
            FrozenSymbolTable table = ViceLabelReader.LoadFromString(content);
            SymbolModule[] modules = table.HasSymbols
                ? new[]
                {
                    new SymbolModule(
                        id: 1u,
                        name: moduleName,
                        path: null,
                        symbolFilePath: null,
                        symbolStatus: "loaded"),
                }
                : Array.Empty<SymbolModule>();
            return new ViceLabelProvider(table, modules, Array.Empty<SourceFileEntry>());
        }

        /// <inheritdoc/>
        public override string Name => "VICE labels";
    }
}
