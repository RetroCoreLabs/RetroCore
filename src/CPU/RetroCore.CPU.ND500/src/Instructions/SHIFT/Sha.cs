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
        /// SHA - Arithmetic Shift Left/Right
        /// Reference: ND-500 Reference Manual, Chapter 10.25
        ///
        /// Performs an arithmetic shift operation on an operand.
        /// - Positive shift count: shift left (same as logical shift left)
        /// - Negative shift count: shift right with sign extension (preserves sign bit)
        ///
        /// Unlike logical shift (SHL), arithmetic right shift preserves the sign bit,
        /// making it suitable for signed integer division by powers of 2.
        ///
        /// Syntax: t SHA operand, count
        /// Where: t = BY (byte), H (halfword), W (word)
        ///
        /// Flags affected: Z (zero), S (sign)
        /// Trap: IOV if shift count >= data width in bits
        /// </summary>
        void Sha()
        {
            var fi = regs.fetchedInstruction;
            ulong rawValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            sbyte shiftCount = (sbyte)ReadOperandValue(fi.Operands[1], DataType.BY, 1);
            int bits = fi.DataWidth * 8;
            int absShift = shiftCount >= 0 ? shiftCount : -shiftCount;

            if (absShift >= bits)
            {
                // On the ND-500 the bit of IOV is on before the store, so the handler of an illegal operand specifier (a constant to be shifted) finds
                // it in the saved status. The ND-5000 refuses the constant first. (Norsk Data's test program, TRAP-N-4, has both machines.)
                if (fi.Operands[0].IsConstant && cpu.Generation == Servicer.Nd500Generation.ND500)
                {
                    regs.ST.IOV = true;
                }

                if (DestinationRefused(fi.Operands[0]))
                {
                    return;
                }

                // The operand stays as it was, and Z and S follow it: the microprogram shifts by 0 and saves
                // the status (001453B-001457B; ND-5000: 003260B-003265B, 003300B-003304B, 003317B-003323B).
                SetStatusZS(rawValue, fi.DataType);
                cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "SHA illegal shift count");
                return;
            }

            ulong result;
            if (shiftCount >= 0)
            {
                // Left shift: same as logical shift
                result = rawValue << absShift;
            }
            else
            {
                // Right shift: arithmetic (sign-extending)
                // Need to sign-extend based on data width for proper arithmetic shift
                switch (fi.DataType)
                {
                    case DataType.BY:
                    {
                        sbyte signedValue = (sbyte)(rawValue & 0xFF);
                        result = (ulong)(byte)(signedValue >> absShift);
                        break;
                    }
                    case DataType.H:
                    {
                        short signedValue = (short)(rawValue & 0xFFFF);
                        result = (ulong)(ushort)(signedValue >> absShift);
                        break;
                    }
                    case DataType.W:
                    default:
                    {
                        int signedValue = (int)(rawValue & 0xFFFFFFFF);
                        result = (uint)(signedValue >> absShift);
                        break;
                    }
                }
            }

            result = MaskToDataType((uint)result, fi.DataType);
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);
            SetStatusZS(result, fi.DataType);
        }
    }
}
