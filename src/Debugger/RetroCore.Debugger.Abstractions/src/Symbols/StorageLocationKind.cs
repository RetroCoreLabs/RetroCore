//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// Where the runtime value of a symbol lives. Selects how the DAP
    /// <c>variables</c> handler reads the value: a memory address, a
    /// register, or a frame-relative offset that requires the current
    /// CPU frame to evaluate.
    /// </summary>
    public enum StorageLocationKind
    {
        /// <summary>Not a runtime-locatable symbol (Label / SourceFile / IncludedFile / LineMapping / ScopeBegin / ScopeEnd). <c>variables</c> never asks for storage; the IDE shows the name only.</summary>
        None,

        /// <summary>Globals and functions — <see cref="SymbolEntry.Address"/> IS the location. Read directly from the bus.</summary>
        Absolute,

        /// <summary>ND-100 / ND-500 stack frames — <c>B + offset</c> (signed). Offset in machine words.</summary>
        BRegisterOffset,

        /// <summary>SP-relative locals (6502 / 8080 / x86 with no frame pointer). Offset in bytes.</summary>
        StackPointerOffset,

        /// <summary>Frame-pointer-relative (generic ABI). Offset in bytes.</summary>
        FramePointerOffset,

        /// <summary>Value lives in a CPU register named by <c>StorageRegister</c>. <c>Offset</c> is unused.</summary>
        Register,
    }
}
