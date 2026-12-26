// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// 68K effective address mode — encoded in bits 5:3 of the opcode (and reg in 2:0).
    /// </summary>
    public enum AddressingMode
    {
        /// <summary>Data register direct: Dn (mode 000)</summary>
        DataRegDirect = 0,

        /// <summary>Address register direct: An (mode 001)</summary>
        AddrRegDirect = 1,

        /// <summary>Address register indirect: (An) (mode 010)</summary>
        AddrRegIndirect = 2,

        /// <summary>Address register indirect with post-increment: (An)+ (mode 011)</summary>
        PostIncrement = 3,

        /// <summary>Address register indirect with pre-decrement: -(An) (mode 100)</summary>
        PreDecrement = 4,

        /// <summary>Address register indirect with displacement: (d16,An) (mode 101)</summary>
        Displacement = 5,

        /// <summary>Address register indirect with index: (d8,An,Xn) (mode 110)</summary>
        Index = 6,

        /// <summary>
        /// Extended modes (mode 111) — register field selects:
        /// 000=Absolute Word, 001=Absolute Long, 010=PC+Displacement,
        /// 011=PC+Index, 100=Immediate
        /// </summary>
        Extended = 7,
    }

    /// <summary>
    /// Extended sub-modes when AddressingMode == Extended (mode 111).
    /// Encoded in bits 2:0 (register field) of the EA.
    /// </summary>
    public enum ExtendedMode
    {
        /// <summary>Absolute short: (xxx).W — sign-extended 16-bit address</summary>
        AbsoluteShort = 0,

        /// <summary>Absolute long: (xxx).L — full 32-bit address</summary>
        AbsoluteLong = 1,

        /// <summary>PC indirect with displacement: (d16,PC)</summary>
        PCDisplacement = 2,

        /// <summary>PC indirect with index: (d8,PC,Xn)</summary>
        PCIndex = 3,

        /// <summary>Immediate data: #imm</summary>
        Immediate = 4,
    }
}
