//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// PsSet (ps:=) - Load PS register
        /// Operation: &lt;source&gt; -&gt; PS
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void PsSet()
        {
            var fi = regs.fetchedInstruction;

            // "PS :=" has no section in ND-05.009.4; its opcode 0xFF44 is RES19 in the
            // manual's table. B30 LOAD_PS @012247 settles it: the instruction is PRIVILEGED
            // and raises an illegal instruction code without the privilege; it keeps the high
            // 16 bits of PS and takes the low 16 from the operand; and it saves no status.
            // This wrote all 32 bits, set Z and S, and ran in any mode.
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "PS := is privileged");
                return;
            }
            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            regs.PS = (regs.PS & 0xFFFF0000u) | (uint)(value & 0xFFFFu);
        }
    }
}
