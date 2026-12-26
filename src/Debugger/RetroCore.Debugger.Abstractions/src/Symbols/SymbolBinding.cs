//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// ELF symbol binding (the high nibble of the ELF <c>st_info</c> field).
    /// A symbol has <b>exactly one</b> binding — this is NOT a flags enum,
    /// the three values are mutually exclusive per the ELF spec. Defaults
    /// to <see cref="Global"/> for non-ELF readers (stabs, VICE labels,
    /// linker map, a.out).
    /// </summary>
    public enum SymbolBinding
    {
        /// <summary>ELF STB_GLOBAL — visible to all objects being combined. The default for non-ELF readers.</summary>
        Global,

        /// <summary>ELF STB_LOCAL — not visible outside the defining object file.</summary>
        Local,

        /// <summary>ELF STB_WEAK — like <see cref="Global"/> but lower link-precedence; a strong definition elsewhere wins.</summary>
        Weak,
    }
}
