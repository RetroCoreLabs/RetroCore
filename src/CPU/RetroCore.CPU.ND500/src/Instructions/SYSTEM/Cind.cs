//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// CIND - Calculate index
        ///
        /// Format: tn CIND &lt;index/r/t&gt;, &lt;lower/r/t&gt;, &lt;upper/r/t&gt;
        ///
        /// Assembly:
        ///   BYn CIND (byte calculate index)            Hex 0xFD14+(n-1)
        ///   Hn  CIND (halfword calculate index)        Hex 0xFD18+(n-1)
        ///   Wn  CIND (word calculate index)            Hex 0xB0+(n-1)
        ///   Fn  CIND (floating calculate index)        Hex 0xFFD0+(n-1)
        ///   Dn  CIND (double float calculate index)    Hex 0xFFD4+(n-1)
        ///
        /// Operation:
        ///   if &lt;index&gt; &lt; &lt;lower&gt; or &lt;index&gt; &gt; &lt;upper&gt; then
        ///     1 -&gt; K
        ///     1 -&gt; IX
        ///   else
        ///     0 -&gt; K
        ///     0 -&gt; IX
        ///   endif
        ///
        /// Description:
        ///   The &lt;index&gt; operand is checked to ensure it is within the bounds
        ///   defined by &lt;lower&gt; and &lt;upper&gt; operands. If the index is out of
        ///   bounds, the K flag and IX (Illegal Index) status bit are set.
        ///   This instruction is used for array bounds checking.
        ///
        /// Trap conditions: Addressing traps
        ///
        /// Data status bits:
        ///   index out of bounds -&gt; K=1, IX=1
        ///   index in bounds -&gt; K=0, IX=0
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.9
        /// </summary>
        void Cind()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: CIND expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands
            ulong index = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            ulong lower = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
            ulong upper = ReadOperandValue(fi.Operands[2], fi.DataType, fi.DataWidth);

            // Check if index is within bounds (lower <= index <= upper)
            bool outOfBounds = SignExtendByDataType(index, fi.DataType) < SignExtendByDataType(lower, fi.DataType)
                || SignExtendByDataType(index, fi.DataType) > SignExtendByDataType(upper, fi.DataType);

            // Set status bits based on bounds check (K/IX). The real B30 microcode does this
            // bounds check in CIND_CHK (@003144-003152: sets MIC,STS bit -> K,ONE when the index
            // is below lower or above upper), so the K/IX behaviour is preserved.
            regs.ST.K = outOfBounds;
            regs.ST.IX = outOfBounds;

            // MULTI-DIMENSIONAL INDEX ACCUMULATION (the part the functional core was missing).
            //   In := In*(upper-lower+1) + index
            // where In is the accumulator held in the target register Rn. This mirrors the real
            // B30 microcode CIND_W (@027116-027121):
            //   @027116  SC7 := upper - lower            (A-B CRY,ONE ; A=SC12=upper, B=SC11=lower)
            //   @027117  SC7 := SC7 + 1                  (range = upper-lower+1)
            //   @027120  SC5 := In * SC7   (AAP2,IMUL, ST,ACCM ; A=REG37=In accumulator)
            //   @027121  SC5 := SC5 + index (A+B, ST,ACCA ; B=SC10=index) -> written back to In
            // The final ST,SAVA/ACCM/ACCA latch Z=(result==0), S=result sign, O=overflow. The
            // functional core previously computed no result and set no Z/S/O, leaving every CIND
            // golden's In and status stale (the SYSTEM_cind sweep divergence). [CIND @027116-027121]
            ulong inAcc = ReadIntegerRegister(fi.TargetRegister);
            ulong range = unchecked(upper - lower + 1);
            ulong result = unchecked(inAcc * range + index);

            // The accumulated result is MASKED to the datatype width before it is written back to
            // In (verified vs the microword: BY CIND with 0x55555555 operands -> i1 = 0x00000055,
            // NOT 0x55555555; H CIND -> 0x00005555). CIND's typed write differs from LIND here -
            // LIND stores the loaded index verbatim, but CIND's final D,ALU,REG37 write of the
            // multiply-accumulate is TYP,DR-typed and masks to the datatype. [CIND @027116-027121]
            uint masked = MaskToDataType((uint)result, fi.DataType);
            WriteIntegerRegister(fi.TargetRegister, masked);

            // Data status per the microcode ST,SAVA on the accumulated result: Z=(result==0) at
            // the datatype width, S=result sign bit at the datatype's sign position. [CIND @027116-027121]
            // C is named by neither instruction, so it is reset (manual 6.5.1).
            regs.ST.C = false;
            // 15.9: "overflow -> O", with the integer overflow trap condition. Every step runs in the data type and the
            // overflow of each is kept, also when a later step brings the number back into range: ND-500 002200B-002214B
            // collect the status in AL#27, ND-5000 027117B-027122B add to it with ST,ACCA and ST,ACCM.
            // The steps: upper - lower, + 1, * In, + index.
            bool overflow = false;
            long step = CindStep(SignExtendByDataType(upper, fi.DataType) - SignExtendByDataType(lower, fi.DataType), fi.DataType, ref overflow);
            step = CindStep(step + 1, fi.DataType, ref overflow);
            step = CindStep(SignExtendByDataType(inAcc, fi.DataType) * step, fi.DataType, ref overflow);
            CindStep(step + SignExtendByDataType(index, fi.DataType), fi.DataType, ref overflow);
            regs.ST.O = overflow;
            regs.ST.Z = (masked == 0);
            regs.ST.S = fi.DataType == DataType.BI ? false : IsNegativeResult(result, fi.DataType);
            if (overflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "CIND integer overflow");
            }

            // DEBUG: Logger.Log($"ND-500: CIND instruction implemented at PC={regs.PC:X8} (index: {index}, bounds: [{lower}, {upper}], outOfBounds: {outOfBounds}, In={inAcc} -> {result})", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// The result of one step of CIND, cut to the data type.
        /// </summary>
        /// <param name="exact">
        /// The exact result. The product of two words fits in 64 bits.
        /// </param>
        /// <param name="dataType">
        /// The data type of the instruction.
        /// </param>
        /// <param name="overflow">
        /// Set when the result does not fit, else left alone.
        /// </param>
        /// <returns>
        /// The result with sign.
        /// </returns>
        private static long CindStep(long exact, DataType dataType, ref bool overflow)
        {
            long kept = SignExtendByDataType((ulong)exact, dataType);
            overflow |= kept != exact;
            return kept;
        }
    }
}
