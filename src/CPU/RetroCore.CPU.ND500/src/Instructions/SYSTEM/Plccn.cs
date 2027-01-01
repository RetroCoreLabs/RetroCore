//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// PLCCN - Convert PLANC descriptor to ND-500 descriptor ('87 extension)
        ///
        /// Format: W PLCCN &lt;source/r/W&gt;,&lt;destination/w/W&gt;
        ///
        /// Assembly:
        ///   W PLCCN                                  Hex 0xFFFD (octal 177775)
        ///
        /// Operation (ND-500 Reference Manual 15.15):
        ///   (u-l+1) -> N
        ///   a + 1 -> A
        ///
        /// The source operand addresses a PLANC descriptor in memory, three words a, l, u in the
        /// order the manual draws them. The destination addresses an ND-500 descriptor, two words
        /// N and A.
        ///
        /// Settled (manual and the B30 microcode listing agree): N = u - l + 1, and 0 when that is
        /// negative; A = a + 4 * l (the manual prints "a + 1"; the microcode scales the lower
        /// bound by the element size, 4 for W); Z = (N = 0); the other status bits are reset.
        ///
        /// NOT settled, and mirrored from nd500x src/cpu/instructions/SYSTEM/Plccn.c:
        /// the byte offsets inside the two descriptors are taken from the order of the manual's
        /// drawing; which value S takes; and the manual gives two operands while the 1986
        /// PLANC-500 assembler only assembles W PLCCN with three general operands.
        /// </summary>
        void Plccn()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                return;
            }

            // The microcode needs both operands in memory.
            foreach (var op in new[] { fi.Operands[0], fi.Operands[1] })
            {
                if (op.Mode == AddressingMode.REGISTER || op.Mode == AddressingMode.CONSTANT ||
                    op.Mode == AddressingMode.CONSTANT_SHORT)
                {
                    cpu.TrapIllegalOperand(regs.PC, "PLCCN needs descriptors in memory");
                    return;
                }
            }

            uint source = fi.Operands[0].EffectiveAddress;
            uint a = (uint)ReadDataOf(fi.Operands[0], source, 4);
            uint l = (uint)ReadDataOf(fi.Operands[0], source + 4, 4);
            uint u = (uint)ReadDataOf(fi.Operands[0], source + 8, 4);
            if (cpu.InstructionAborted)
            {
                return;
            }

            int n = unchecked((int)(u - l + 1));
            if (n < 0)
            {
                n = 0;
            }
            uint address = unchecked(a + 4 * l);

            uint destination = fi.Operands[1].EffectiveAddress;
            WriteDataOf(fi.Operands[1], destination, (uint)n, 4);
            WriteDataOf(fi.Operands[1], destination + 4, address, 4);
            if (cpu.InstructionAborted)
            {
                return;
            }

            regs.ST.Z = (n == 0);
            regs.ST.S = (n < 0);
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
