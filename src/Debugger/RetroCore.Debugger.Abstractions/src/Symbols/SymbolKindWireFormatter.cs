//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// Pure-function mapping from <see cref="SymbolKind"/> to the
    /// DAP-wire <c>type</c> string used in the libdap <c>symbolList</c>
    /// response. Many-to-one — the 14 C# kinds collapse onto the six
    /// strings <c>"function" / "variable" / "local" / "parameter" /
    /// "register" / "constant"</c> plus the universal fallback
    /// <c>"label"</c>. <c>libdap</c>-strict clients only recognise the
    /// first three and the fallback; richer clients understand the rest
    /// (DAP / JSON ignore unknown values, so unknown kinds degrade
    /// gracefully).
    /// </summary>
    /// <remarks>
    /// Five "internal" kinds (<see cref="SymbolKind.SourceFile"/>,
    /// <see cref="SymbolKind.IncludedFile"/>,
    /// <see cref="SymbolKind.LineMapping"/>,
    /// <see cref="SymbolKind.ScopeBegin"/>,
    /// <see cref="SymbolKind.ScopeEnd"/>) are filtered before reaching
    /// the wire — they're consumed inside the DAP server (line→PC
    /// mapping, scope filtering for <c>variables</c>) rather than
    /// emitted to <c>symbolList</c>. <see cref="TryGetWireType"/>
    /// returns false for these kinds; <see cref="GetWireTypeOrLabel"/>
    /// always returns something (falling back to <c>"label"</c>) and
    /// is safe to call unconditionally.
    /// </remarks>
    public static class SymbolKindWireFormatter
    {
        /// <summary>Get the wire-string for <paramref name="kind"/>, or <c>false</c> when the kind is filtered (not user-visible on the wire).</summary>
        /// <param name="kind">The C# symbol kind.</param>
        /// <param name="wireType">The DAP-wire <c>type</c> string when the method returns <c>true</c>.</param>
        /// <returns><c>true</c> if the kind has a wire representation; <c>false</c> for filtered kinds.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryGetWireType(SymbolKind kind, out string wireType)
        {
            switch (kind)
            {
                case SymbolKind.Function: wireType = "function"; return true;
                case SymbolKind.GlobalVariable: wireType = "variable"; return true;
                case SymbolKind.StaticVariable: wireType = "variable"; return true;
                case SymbolKind.LocalVariable: wireType = "local"; return true;
                case SymbolKind.Parameter: wireType = "parameter"; return true;
                case SymbolKind.Register: wireType = "register"; return true;
                case SymbolKind.Constant: wireType = "constant"; return true;
                case SymbolKind.Label: wireType = "label"; return true;
                case SymbolKind.Unknown: wireType = "label"; return true;
                default: wireType = ""; return false;
            }
        }

        /// <summary>Get the wire-string for <paramref name="kind"/>, falling back to <c>"label"</c> for filtered kinds. Safe to call unconditionally — useful when the caller already filtered the kind elsewhere.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static string GetWireTypeOrLabel(SymbolKind kind)
        {
            return TryGetWireType(kind, out string wire) ? wire : "label";
        }

        /// <summary><c>true</c> when entries of <paramref name="kind"/> are excluded from the <c>symbolList</c> response (consumed internally by the DAP server instead). Filtered kinds: SourceFile / IncludedFile / LineMapping / ScopeBegin / ScopeEnd.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsFilteredFromSymbolList(SymbolKind kind)
        {
            switch (kind)
            {
                case SymbolKind.SourceFile:
                case SymbolKind.IncludedFile:
                case SymbolKind.LineMapping:
                case SymbolKind.ScopeBegin:
                case SymbolKind.ScopeEnd:
                    return true;
                default:
                    return false;
            }
        }
    }
}
