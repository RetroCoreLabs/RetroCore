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
        /// SHL - Logical Shift Left/Right
        /// Reference: ND-500 Reference Manual, Chapter 10.24
        ///
        /// Performs a logical shift operation on an operand.
        /// - Positive shift count: shift left (multiply by 2^n)
        /// - Negative shift count: shift right (divide by 2^n, unsigned)
        /// - Bits shifted out are lost
        /// - Vacated bit positions are filled with zeros
        ///
        /// Syntax: t SHL operand, count
        /// Where: t = BY (byte), H (halfword), W (word)
        ///
        /// Flags affected: Z (zero), S (sign)
        /// Trap: IOV if shift count >= data width in bits
        /// </summary>
        void Shl()
        {
            var fi = regs.fetchedInstruction;

            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            sbyte rawShift = (sbyte)ReadOperandValue(fi.Operands[1], DataType.BY, 1);
            int bits = fi.DataWidth * 8;

            int absShift = rawShift >= 0 ? rawShift : -rawShift;
            // IOV is an IGNORABLE trap per ND-500 Reference Manual 6.5.3.1
            // "If the IOV trap condition is ignored the instruction will be terminated (act as a NOOP)"
            // "On the IOV trap condition the destination field is not changed"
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

                // Raise IOV trap - if trap handler is enabled it will execute
                // The operand stays as it was, and Z and S follow it: the microprogram shifts by 0 and saves
                // the status (001453B-001457B; ND-5000: 003260B-003265B, 003300B-003304B, 003317B-003323B).
                SetStatusZS(value, fi.DataType);
                cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "SHL shift count >= data width");
                // Don't modify destination, return (act as NOOP if trap is ignored)
                return;
            }

            ulong result = rawShift >= 0 ? (value << absShift) : (value >> absShift);
            result = MaskToDataType((uint)result, fi.DataType);

            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);
            SetStatusZS(result, fi.DataType);
        }
    }
}
