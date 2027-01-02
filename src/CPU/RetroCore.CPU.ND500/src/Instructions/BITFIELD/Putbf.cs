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
        /// Putbf - Chapter 10.32
        /// Reference: ND-500 Reference Manual, Chapter 10.32
        /// </summary>
        void Putbf()
        {
            var fi = regs.fetchedInstruction;
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            byte bitNo = (byte)ReadOperandValue(fi.Operands[1], DataType.BY, 1);
            byte fieldSize = (byte)ReadOperandValue(fi.Operands[2], DataType.BY, 1);
            int bits = fi.DataWidth * 8;
            // A constant destination comes first, also when the field is wrong.
            if (DestinationRefused(fi.Operands[0]))
            {
                return;
            }

            if (fieldSize <= 0 || bitNo >= bits || (bitNo + fieldSize) > bits)
            {
                // The operand is not written. The ND-500 saves the status of the register (001524B-001526B).
                // The ND-5000 saves a status too (003474B), but of what is not proved.
                SetStatusZS(ReadIntegerRegister(fi.TargetRegister), DataType.W);
                cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "PUTBF illegal field params");
                return;
            }
            uint regValue = ReadIntegerRegister(fi.TargetRegister);
            ulong mask = (1ul << fieldSize) - 1;
            // Z and S are those of the field, wherever it is put (manual 10.32). ND-500: 001533B, and 001550B-001552B take S from the
            // bit at (field size - 1). ND-5000: PUTBF_TAB @003503 "ALU,AND A,Q B,SC3 ST,SAVA" saves the status of the field at its
            // place, which gives Z; then @003545-@003547 test the leftmost bit of the field (SC4 AND SC10) and put S (BM07) on or off
            // with ST,LOAD. The sign that 003503B leaves, bit 31 of the word, is never seen by the program.
            ulong positionedField = (regValue & mask) << bitNo;
            ulong clearedValue = value & ~(mask << bitNo);
            ulong result = clearedValue | positionedField;
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);
            SetStatusZS(positionedField, DataType.W);
            regs.ST.S = ((regValue >> (fieldSize - 1)) & 1) != 0;
        }
    }
}
