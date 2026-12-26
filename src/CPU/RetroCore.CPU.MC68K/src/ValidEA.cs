// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Valid effective address modes for instruction operands.
    /// Used by [Opcode] attributes to declare which EA modes are legal for an instruction.
    /// The source generator filters expanded opcodes at compile time: only opcodes whose
    /// EA bits map to a mode in this mask get dispatched to the handler.
    /// Invalid EA combos dispatch to OpILLEGAL automatically.
    /// </summary>
    [Flags]
    public enum ValidEA : ushort
    {
        /// <summary>No EA filtering — all modes allowed (backward-compatible default).</summary>
        None = 0,

        // ===== Individual modes (12 standard 68K EA modes) =====

        /// <summary>Data register direct: Dn — mode 000</summary>
        DataReg = 1 << 0,

        /// <summary>Address register direct: An — mode 001</summary>
        AddrReg = 1 << 1,

        /// <summary>Address register indirect: (An) — mode 010</summary>
        AddrInd = 1 << 2,

        /// <summary>Address register indirect with post-increment: (An)+ — mode 011</summary>
        PostInc = 1 << 3,

        /// <summary>Address register indirect with pre-decrement: -(An) — mode 100</summary>
        PreDec = 1 << 4,

        /// <summary>Address register indirect with displacement: (d16,An) — mode 101</summary>
        Displacement = 1 << 5,

        /// <summary>Address register indirect with index: (d8,An,Xn) — mode 110</summary>
        Index = 1 << 6,

        /// <summary>Absolute short: (xxx).W — mode 111, reg 000</summary>
        AbsShort = 1 << 7,

        /// <summary>Absolute long: (xxx).L — mode 111, reg 001</summary>
        AbsLong = 1 << 8,

        /// <summary>PC indirect with displacement: (d16,PC) — mode 111, reg 010</summary>
        PCDisp = 1 << 9,

        /// <summary>PC indirect with index: (d8,PC,Xn) — mode 111, reg 011</summary>
        PCIndex = 1 << 10,

        /// <summary>Immediate data: #imm — mode 111, reg 100</summary>
        Immediate = 1 << 11,

        // ===== Composed masks (M68K Programmer's Reference Manual categories) =====

        /// <summary>All 12 standard addressing modes.</summary>
        All = 0xFFF,

        /// <summary>Data addressing: all modes except address register direct.</summary>
        Data = All & ~AddrReg,

        /// <summary>Memory addressing: all modes except register direct (Dn, An).</summary>
        Memory = All & ~(DataReg | AddrReg),

        /// <summary>Alterable addressing: all modes except PC-relative and immediate.</summary>
        Alterable = All & ~(PCDisp | PCIndex | Immediate),

        /// <summary>Data alterable: data addressing that is also alterable.</summary>
        DataAlterable = Data & Alterable,

        /// <summary>Memory alterable: memory addressing that is also alterable.</summary>
        MemoryAlterable = Memory & Alterable,

        /// <summary>Control addressing: modes that compute an effective address (no register direct, no post-inc/pre-dec, no immediate).</summary>
        Control = AddrInd | Displacement | Index | AbsShort | AbsLong | PCDisp | PCIndex,

        /// <summary>Control alterable: control addressing without PC-relative modes.</summary>
        ControlAlterable = Control & ~(PCDisp | PCIndex),
    }
}
