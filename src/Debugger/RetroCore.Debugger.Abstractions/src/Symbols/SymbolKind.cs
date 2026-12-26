//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// What kind of thing a <see cref="SymbolEntry"/> represents. Vocabulary
    /// is drawn from STABS first (so PCC pipelines round-trip losslessly),
    /// with additional kinds for ELF/DWARF concepts that don't fit any
    /// STABS bucket. Composable modifiers (Inlined / Indirect / ThreadLocal /
    /// Common / Artificial / Undefined / Absolute / External) live on the
    /// separate <see cref="SymbolAttributes"/> <c>[Flags]</c> enum so a
    /// single Kind can carry orthogonal qualities (a STT_GNU_IFUNC inlined
    /// function is <c>Function | Inlined | Indirect</c>).
    /// </summary>
    /// <remarks>
    /// Mapping to the DAP-wire <c>type</c> string lives in
    /// <c>SymbolKindWireFormatter</c>. Full ELF / DWARF / STABS / a.out /
    /// nd100-ld alignment table is at
    /// <c>src/docs/symbol-provider.md</c> §5.2.7.
    /// </remarks>
    public enum SymbolKind
    {
        /// <summary>Kind could not be determined (libsymbols SYMBOL_TYPE_UNKNOWN equivalent).</summary>
        Unknown = 0,

        /// <summary>Executable function entry point. STABS N_FUN, a.out N_TEXT, ELF STT_FUNC, DWARF DW_TAG_subprogram. With <see cref="SymbolAttributes.Inlined"/> = DW_TAG_inlined_subroutine; with <see cref="SymbolAttributes.Indirect"/> = ELF STT_GNU_IFUNC.</summary>
        Function,

        /// <summary>Externally-visible variable. STABS N_GSYM, a.out N_DATA/N_BSS with N_EXT, ELF STT_OBJECT (global), DWARF DW_TAG_variable (file-scope, external). With <see cref="SymbolAttributes.ThreadLocal"/> = ELF STT_TLS; with <see cref="SymbolAttributes.Common"/> = ELF STT_COMMON.</summary>
        GlobalVariable,

        /// <summary>File-scope variable with internal linkage. STABS N_STSYM, ELF STT_OBJECT with STB_LOCAL, DWARF DW_TAG_variable (file-scope, internal). Distinct from <see cref="LocalVariable"/> which is function-scope.</summary>
        StaticVariable,

        /// <summary>Function-scope local variable. STABS N_LSYM, DWARF DW_TAG_variable (function-scope). <see cref="SymbolEntry.Storage"/> carries the stack/frame offset.</summary>
        LocalVariable,

        /// <summary>Function parameter. STABS N_PSYM, DWARF DW_TAG_formal_parameter. <see cref="SymbolEntry.Storage"/> carries the stack/frame offset.</summary>
        Parameter,

        /// <summary>Register-allocated local. STABS N_RSYM, DWARF DW_TAG_variable with <c>DW_OP_regN</c> location. <see cref="SymbolEntry.Storage"/> kind is <see cref="StorageLocationKind.Register"/>.</summary>
        Register,

        /// <summary>Named compile-time constant. DWARF DW_TAG_constant. No runtime storage.</summary>
        Constant,

        /// <summary>Generic label — ELF STT_NOTYPE, DWARF DW_TAG_label, asm equates, VICE labels. The fallback kind when nothing more specific applies.</summary>
        Label,

        /// <summary>Compilation-unit source file. STABS N_SO, ELF STT_FILE, DWARF DW_TAG_compile_unit.</summary>
        SourceFile,

        /// <summary>Included source file (header / inline-asm file). STABS N_SOL.</summary>
        IncludedFile,

        /// <summary>PC ↔ (file, line) mapping entry. STABS N_SLINE, DWARF <c>.debug_line</c>. Consumed by <c>setBreakpoints</c> line→PC resolution; never emitted to the DAP <c>symbolList</c> response.</summary>
        LineMapping,

        /// <summary>Lexical scope begin. STABS N_LBRAC, DWARF DW_TAG_lexical_block <c>DW_AT_low_pc</c>. Paired with <see cref="ScopeEnd"/>.</summary>
        ScopeBegin,

        /// <summary>Lexical scope end. STABS N_RBRAC, DWARF DW_TAG_lexical_block <c>DW_AT_high_pc</c>. Paired with <see cref="ScopeBegin"/>.</summary>
        ScopeEnd,
    }
}
