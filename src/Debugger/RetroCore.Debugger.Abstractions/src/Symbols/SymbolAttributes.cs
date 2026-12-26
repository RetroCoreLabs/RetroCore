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
    /// Composable modifiers on a <see cref="SymbolEntry"/>. Multiple flags may
    /// be set on a single entry — these are orthogonal to <see cref="SymbolKind"/>.
    /// A symbol can legitimately be <c>Function | Inlined | Indirect</c> (an
    /// inlined STT_GNU_IFUNC), or <c>GlobalVariable | ThreadLocal | Common</c>
    /// (an uninitialized TLS common-block variable).
    /// </summary>
    /// <remarks>
    /// All-zero (<see cref="None"/>) is the common case — readers without
    /// ELF/DWARF semantics (VICE labels, stabs, a.out without N_EXT, linker
    /// map) leave every bit clear and the consumer treats the entry as a
    /// plain ordinary symbol.
    /// </remarks>
    [Flags]
    public enum SymbolAttributes : uint
    {
        /// <summary>No modifiers — the entry is a plain ordinary symbol.</summary>
        None = 0,

        /// <summary>DWARF DW_TAG_inlined_subroutine instance. One entry per call site; <see cref="SymbolEntry.Address"/> is the inlined-body PC, <see cref="SymbolEntry.Name"/> is the original (inlined) function name.</summary>
        Inlined = 1u << 0,

        /// <summary>ELF STT_GNU_IFUNC — function whose final address is resolved at load time by a resolver routine. Transparent to the IDE.</summary>
        Indirect = 1u << 1,

        /// <summary>ELF STT_TLS — Thread-Local Storage. <see cref="SymbolEntry.Address"/>+<see cref="SymbolEntry.Storage"/> describe the TLS-image offset, not an absolute address.</summary>
        ThreadLocal = 1u << 2,

        /// <summary>ELF STT_COMMON — uninitialized common block. Same as a global variable on the wire; the flag preserves the distinction for tools that care.</summary>
        Common = 1u << 3,

        /// <summary>DWARF DW_AT_artificial — compiler-generated (e.g. C++ <c>this</c>, vtable pointer). IDEs hide these by default; debugger consumers opt in via filter.</summary>
        Artificial = 1u << 4,

        /// <summary>ELF <c>st_shndx == SHN_UNDEF</c> — unresolved reference (the symbol is declared but defined elsewhere).</summary>
        Undefined = 1u << 5,

        /// <summary>ELF <c>st_shndx == SHN_ABS</c> — fixed address, no relocation applies. Common for memory-mapped registers and ROM-vector entries.</summary>
        Absolute = 1u << 6,

        /// <summary>a.out N_EXT bit set — externally visible. Distinct from ELF binding because a.out has no separate binding nibble; ELF readers populate <see cref="SymbolEntry.Binding"/> instead.</summary>
        External = 1u << 7,
    }
}
