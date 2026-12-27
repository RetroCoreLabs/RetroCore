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
        /// Clebi - Chapter 10.29
        /// Reference: ND-500 Reference Manual, Chapter 10.29
        /// </summary>
        void Clebi()
        {
            var fi = regs.fetchedInstruction;
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            byte bitNo = (byte)ReadOperandValue(fi.Operands[1], DataType.BY, 1);
            int bits = fi.DataWidth * 8;
            if (bitNo >= bits)
            {
                cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "CLEBI illegal bit number");
                return;
            }
            ulong result = value & ~(1ul << bitNo);
            // DIAGNOSTIC - see the note in Putbi. CLEBI always writes 0, by definition.
            CpuND500.Nd500StoreBitNo = bitNo;
            CpuND500.Nd500StoreBitValue = 0;
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);
            // CLEBI status is UNCONDITIONAL: the microcode (CLE_BIT_1 @003346) runs
            // ALU,FZRO + ST,SAVA - it saves the status of a FORCED-ZERO ALU result, NOT
            // the status of the modified operand. So Z is always 1 and S/C/O are always 0,
            // regardless of the operand value or which bit was cleared.
            //   ND-500 Reference Manual 10.29 "Clear bit": "1 -> Z" (S/C/O clear per ST,SAVA).
            //   Real B30 microcode CLEBIBY/HW/W = 000444/000450/000454 -> CLE_BIT_1 003346.
            // Matches the microword CpuND5000UC ground truth (this was previously only setting
            // Z and leaving S/C/O stale - the bitfield_clebi golden diverged on Z).
            regs.ST.Z = true;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
