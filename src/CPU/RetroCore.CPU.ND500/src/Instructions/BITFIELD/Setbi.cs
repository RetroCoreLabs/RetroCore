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
        /// Setbi - Chapter 10.30
        /// Reference: ND-500 Reference Manual, Chapter 10.30
        /// </summary>
        void Setbi()
        {
            var fi = regs.fetchedInstruction;
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            byte bitNo = (byte)ReadOperandValue(fi.Operands[1], DataType.BY, 1);
            int bits = fi.DataWidth * 8;
            if (bitNo >= bits)
            {
                cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "SETBI illegal bit number");
                return;
            }
            ulong result = value | (1ul << bitNo);
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);
            // The manual says "All cleared", which is every data status bit: Z C S O.
            // K is not one of them (Table 7) and is left alone.
            regs.ST.Z = false; regs.ST.S = false; regs.ST.C = false; regs.ST.O = false;
        }
    }
}
