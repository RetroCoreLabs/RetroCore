//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND100.OldFramework.CPU
{
    // This list stood in the CPU base class file of the old repository (CpuBase.cs). The CPU base
    // class of this repository has no such list (symbols here go through ISymbolProvider with
    // SymbolKind), so the list lives here, with its old comments, for the Norsk Data loaders,
    // the ND-500 disassembler and the tests that name its values.
    [Flags]
    public enum SymbolType
    {
        Unknown = 0,

        /// <summary>
        /// Address, used to look up symbol for JMP or JSR addresses (legacy, prefer Text)
        /// </summary>
        Code = 1 << 0,

        /// <summary>
        /// Data, used to look up symbol for LDA or STA addresses (legacy, use for initialized data)
        /// </summary>
        Data = 1 << 1,

        /// <summary>
        /// Text segment (N_TEXT) - executable code section
        /// </summary>
        Text = 1 << 2,

        /// <summary>
        /// BSS segment (N_BSS) - uninitialized data section
        /// </summary>
        Bss = 1 << 3,

        /// <summary>
        /// Absolute symbol (N_ABS) - value doesn't change with relocation
        /// </summary>
        Absolute = 1 << 4,

        /// <summary>
        /// Undefined symbol (N_UNDF) - external reference not yet resolved
        /// </summary>
        Undefined = 1 << 5,

        /// <summary>
        /// Common symbol (N_COMM) - common block (unallocated)
        /// </summary>
        Common = 1 << 6,

        /// <summary>
        /// External symbol flag (N_EXT) - visible outside current module
        /// </summary>
        External = 1 << 7,

        /// <summary>
        /// Debug symbol flag (N_STAB) - debugging information (stabs format)
        /// </summary>
        Debug = 1 << 8,

        /// <summary>
        /// All types
        /// </summary>
        All = Code | Data | Text | Bss

    }
}
