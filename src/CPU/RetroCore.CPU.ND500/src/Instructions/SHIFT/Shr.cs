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
        /// SHR - Rotational Shift (Circular Shift)
        /// Reference: ND-500 Reference Manual, Chapter 10.26
        ///
        /// Performs a circular (rotational) shift where bits that are shifted out
        /// wrap around to the other side. No bits are lost.
        ///
        /// Direction, per the ND-500 manual ("positive shiftcount implies left shift, negative
        /// right") AND the microcode (SHR_PSC Q,Q*ROT @003334 / SHR_NSC Q,Q/ROT @003330):
        /// - Positive shift count: rotate LEFT  (bits wrap from MSB to LSB)
        /// - Negative shift count: rotate RIGHT (bits wrap from LSB to MSB)
        ///
        /// CORRECTED 2026-07-30: this comment used to claim the OPPOSITE ("empirically verified
        /// ... positive = rotate RIGHT"), citing test expectations. The body below had already
        /// been fixed to follow the manual and microcode, so the comment contradicted the code
        /// it documented, and the "empirical" evidence was circular - it was the tests agreeing
        /// with the older, reversed implementation. The tests were corrected to match.
        ///
        /// Syntax: t SHR operand, count
        /// Where: t = BY (byte), H (halfword), W (word)
        ///
        /// Flags affected: Z (zero), S (sign)
        /// Trap: IOV if shift count >= data width in bits
        /// </summary>
        void Shr()
        {
            var fi = regs.fetchedInstruction;
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            sbyte shiftCount = (sbyte)ReadOperandValue(fi.Operands[1], DataType.BY, 1);
            int bits = fi.DataWidth * 8;
            int shift = shiftCount >= 0 ? shiftCount : -shiftCount;

            if (shift >= bits)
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
                SetStatusZS(value, fi.DataType);
                cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "SHR illegal shift count");
                return;
            }

            // SHR = Rotational Shift instruction. Microcode SHR_PSC (Q,Q*ROT @003334)
            // and the manual ("positive shiftcount implies left shift, negative right"):
            // Positive count: rotate LEFT; Negative count: rotate RIGHT. count 0 = unchanged.
            // (The prior code had the direction reversed.)
            ulong result;
            if (shift == 0)
            {
                result = value;
            }
            else if (shiftCount > 0)
            {
                // Left rotation: (value << shift) | (value >> (bits - shift))
                result = (value << shift) | (value >> (bits - shift));
            }
            else
            {
                // Right rotation: (value >> shift) | (value << (bits - shift))
                result = (value >> shift) | (value << (bits - shift));
            }

            result = MaskToDataType((uint)result, fi.DataType);
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);
            // Z, S from result; K, C, O cleared (rule 4040 - only Z and S named for SHR).
            // Z and S from the result; C and O are reset by the helper, because only Z and
            // S are named for SHR. K is KEPT: it is not a data status bit (Table 7), and the
            // SHR microcode cell has ST,SAVA but no K field.
            SetStatusZS(result, fi.DataType);
        }
    }
}
