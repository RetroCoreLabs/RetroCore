//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// ELF symbol visibility (the low 2 bits of the ELF <c>st_other</c> field).
    /// A symbol has <b>exactly one</b> visibility — this is NOT a flags enum.
    /// Non-ELF readers always emit <see cref="Default"/>.
    /// </summary>
    public enum SymbolVisibility
    {
        /// <summary>ELF STV_DEFAULT — visibility as specified by <see cref="SymbolBinding"/>. The default for non-ELF readers.</summary>
        Default,

        /// <summary>ELF STV_INTERNAL — processor-supplement meaning, typically more restrictive than <see cref="Hidden"/>.</summary>
        Internal,

        /// <summary>ELF STV_HIDDEN — not visible to other components, but symbol references from the defining component still resolve.</summary>
        Hidden,

        /// <summary>ELF STV_PROTECTED — visible, but cannot be preempted by a definition in another component.</summary>
        Protected,
    }
}
