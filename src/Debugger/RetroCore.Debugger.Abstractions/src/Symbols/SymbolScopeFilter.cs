//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// Bitmask selecting which symbol kinds to include in a scope-filtered
    /// enumeration via <see cref="ISymbolProvider.GetSymbolsInScope"/>.
    /// Maps to DAP <c>scopes</c>: Arguments / Locals / Globals / Registers.
    /// </summary>
    [Flags]
    public enum SymbolScopeFilter
    {
        /// <summary>No filter — returns nothing.</summary>
        None = 0,

        /// <summary>Include <see cref="SymbolKind.LocalVariable"/> entries.</summary>
        Locals = 1 << 0,

        /// <summary>Include <see cref="SymbolKind.Parameter"/> entries.</summary>
        Parameters = 1 << 1,

        /// <summary>Include <see cref="SymbolKind.GlobalVariable"/> + <see cref="SymbolKind.StaticVariable"/> entries.</summary>
        Globals = 1 << 2,

        /// <summary>Include <see cref="SymbolKind.Register"/> entries (register-allocated locals).</summary>
        Registers = 1 << 3,

        /// <summary>All four scopes — useful for catch-all debugging UIs.</summary>
        All = Locals | Parameters | Globals | Registers,
    }
}
