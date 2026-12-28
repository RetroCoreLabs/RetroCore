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
    /// What an instruction does with its operands, as far as the 486's extra clocks depend on it
    /// (<see cref="ExtraClocks486"/>).
    /// </summary>
    [Flags]
    internal enum OperandUse : ushort
    {
        /// <summary>It writes no general register and has no immediate.</summary>
        None = 0,
        /// <summary>It writes EAX (or AX, AL, AH).</summary>
        Eax = 0x01,
        /// <summary>It writes ECX.</summary>
        Ecx = 0x02,
        /// <summary>It writes EDX.</summary>
        Edx = 0x04,
        /// <summary>It writes EBX.</summary>
        Ebx = 0x08,
        /// <summary>It writes ESP other than by pushing or popping.</summary>
        Esp = 0x10,
        /// <summary>It writes EBP.</summary>
        Ebp = 0x20,
        /// <summary>It writes ESI.</summary>
        Esi = 0x40,
        /// <summary>It writes EDI.</summary>
        Edi = 0x80,
        /// <summary>The eight registers, in the order of the ModR/M byte.</summary>
        Registers = 0xFF,
        /// <summary>It writes the register in the reg field of the ModR/M byte.</summary>
        WritesReg = 0x100,
        /// <summary>It writes the operand in the r/m field of the ModR/M byte, when that is a register.</summary>
        WritesRm = 0x200,
        /// <summary>It writes the register in the low three bits of the opcode.</summary>
        WritesLow3 = 0x400,
        /// <summary>The registers above are byte registers: 4 to 7 are AH, CH, DH and BH.</summary>
        Bytes = 0x800,
        /// <summary>It has an immediate operand.</summary>
        Immediate = 0x1000,
        /// <summary>It pushes or pops, with ESP as its base register.</summary>
        Stack = 0x2000,
    }
}
