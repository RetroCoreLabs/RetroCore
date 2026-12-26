//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Symbols.Readers.MacRom
{
    /// <summary>
    /// <see cref="ISymbolProvider"/> backed by a <see cref="FrozenSymbolTable"/>
    /// loaded from a RetroCoreLabs MacTest <c>.symmap</c> file. Covers the
    /// 21 Apple Mac ROMs MacTest has parsed from MPW 3.5 maps (MacintoshIIci,
    /// MacintoshIIfx, MacintoshSE, ...).
    /// </summary>
    /// <remarks>
    /// <para>The provider is a thin wrapper: every <see cref="ISymbolProvider"/>
    /// read method delegates to <see cref="FrozenSymbolTable"/>. The wrapper
    /// exists only to (a) carry the <c>Name</c> / <c>HasSymbols</c>
    /// identity, (b) report the per-machine ordinal from the header, and
    /// (c) supply the <see cref="SymbolModule"/> list — Mac ROM maps carry
    /// no source-file paths so the source-file enumeration is empty.</para>
    /// <para>Construct via <see cref="MacRomSymMapReader.FromBytes"/> or
    /// <see cref="MacRomSymMapReader.FromFile"/>.</para>
    /// </remarks>
    public sealed class MacRomSymMapProvider : FrozenTableSymbolProviderBase
    {
        /// <summary>The empty provider — used when no <c>.symmap</c> is loaded yet.</summary>
        public static readonly MacRomSymMapProvider Empty = new MacRomSymMapProvider(
            FrozenSymbolTable.Empty,
            Array.Empty<SymbolModule>(),
            machineOrdinal: 0);

        /// <summary>The machine-type ordinal recorded in the <c>.symmap</c> header. Informational — used by callers that want to verify the loaded map matches the expected Mac model.</summary>
        public ushort MachineOrdinal { get; }

        /// <summary>Construct from a frozen table + pre-built module list. Used by <see cref="MacRomSymMapReader"/> internally; callers should normally use the reader's <c>FromBytes</c> / <c>FromFile</c> factories.</summary>
        /// <param name="table">Frozen symbol storage.</param>
        /// <param name="modules">Module list (typically one entry — the ROM).</param>
        /// <param name="machineOrdinal">The machineType ordinal from the .symmap header.</param>
        public MacRomSymMapProvider(FrozenSymbolTable table, SymbolModule[] modules, ushort machineOrdinal)
            : base(table, modules, Array.Empty<SourceFileEntry>())
        {
            MachineOrdinal = machineOrdinal;
        }

        /// <inheritdoc/>
        public override string Name => "Mac ROM (.symmap)";
    }
}
