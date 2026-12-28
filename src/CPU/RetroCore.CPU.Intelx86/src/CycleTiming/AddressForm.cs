//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>
    /// How the last ModR/M byte gave its operand: the base register, and whether there was an index
    /// register or a displacement; or the register that is the operand itself.
    /// </summary>
    [Flags]
    public enum AddressForm : byte
    {
        /// <summary>The number of the base register, or of the operand's register.</summary>
        Register = 0x07,
        /// <summary>The address has a base register.</summary>
        Base = 0x08,
        /// <summary>The address has an index register.</summary>
        Index = 0x10,
        /// <summary>The address has a displacement, or is one.</summary>
        Displacement = 0x20,
    }
}
