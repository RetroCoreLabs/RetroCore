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
            // Z/S come from the inserted field placed at its destination bit offset, evaluated as a
            // FULL 32-bit word (bit 31), NOT at the instruction datatype width. This is what the real
            // B30 microcode does: PUTBF_TAB @003503 "ALU,AND A,Q B,SC3 ST,SAVA" latches the flags from
            // Q AND SC3 = the field masked AND shifted into position, and the save takes the 32-bit
            // register sign (bit 31). TRACED both widths on the microword:
            //   W1 PUTBF I2,$24,$8 of 0xFF -> positioned 0xFF000000 -> bit31=1 -> S=1
            //   BY1 PUTBF I2,$4,$4 of 0xA  -> positioned 0x000000A0 -> bit31=0 -> S=0 (NOT byte bit7!)
            // The old code set flags from the UN-shifted field (regValue & mask) at the datatype width,
            // so W fields whose MSB lands on bit 31 wrongly read S=0. Using the DATATYPE width here would
            // ALSO be wrong (it would make the BY case S=1 from byte bit7). Adjudicated microword-right
            // (real microcode authority, same pattern as SLOCA/CHAIN/F-COMP). [PUTBF S-flag 2026-07-27]
            ulong positionedField = (regValue & mask) << bitNo;
            ulong clearedValue = value & ~(mask << bitNo);
            ulong result = clearedValue | positionedField;
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);
            SetStatusZS(positionedField, DataType.W);

            // The sign above is the ND-5000's. In the ND-500, S is the leftmost bit of the field, wherever
            // the field is put (microcode 001550B-001552B, and the manual in 10.32).
            if (cpu.Generation == Servicer.Nd500Generation.ND500)
            {
                regs.ST.S = ((regValue >> (fieldSize - 1)) & 1) != 0;
            }
        }
    }
}
