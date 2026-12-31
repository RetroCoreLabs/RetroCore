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
        /// Comp - Compare register with operand
        /// 
        /// Format: tn COMP &lt;operand/r/t&gt;
        /// 
        /// Assembly:
        ///   BIn COMP (register bit compare)     Hex 0xFC18 + (n-1)
        ///   BYn COMP (register byte compare)    Hex 0x0030 + (n-1)
        ///   Hn  COMP (register halfword compare) Hex 0xFC1C + (n-1)
        ///   Wn  COMP (register word compare)    Hex 0x0034 + (n-1)
        ///   Fn  COMP (register float compare)   Hex 0x0038 + (n-1)
        ///   Dn  COMP (register double float compare) Hex 0x003C + (n-1)
        /// 
        /// Operation: Rn - &lt;operand&gt;
        /// 
        /// Description:
        ///   The compare instruction subtracts the operand from the contents of 
        ///   the specified register. The result of the subtraction is not saved, 
        ///   but rather compared to zero, and this result is saved in the data 
        ///   status bits. The instruction is a true comparison, hence the sign 
        ///   bit is changed in case of integer overflow.
        /// 
        /// Trap conditions: Addressing traps, Floating overflow (FO), Floating underflow (FU)
        /// 
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit XOR Overflow -&gt; S
        ///   C = 1 if NO borrow (reg >= operand unsigned), C = 0 if borrow
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.9
        /// </summary>
        void Comp()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
                return;

            // DOUBLE compare is NUMERIC, not bit-pattern. The ND-5000 microword routes D COMP to
            // COMPD @002147 = AAP2,SUBBA (a floating-point subtract in the AAP), and nd500x converts
            // to IEEE and subtracts numerically. Ronny-adjudicated 2026-07-24 (microcode + nd500x
            // win over the old bit-pattern subtract, which only agreed for integer-valued doubles).
            // Z = (reg-op == 0), S = (reg-op < 0), C = 0 (COMPD saves flags via ST,SAVF which clears
            // carry - same C=0 as the earlier adjudication), O = 0. FLOAT (F) COMP stays bit-pattern:
            // it shares the INTEGER entry 161 in the microword (see Comp.cs F/entry-161 note).
            // F COMP runs COMPF @002143 and D COMP runs COMPD @002147: both are AAP floating
            // subtracts, so both compare NUMERICALLY, and the difference is formed exactly
            // (FloatExactOp). A host double keeps 53 of the 55 double significand bits, so
            // doubles differing only in their last two bits compared equal. Ronny ruled on
            // 2026-09-19 that the listing routines decide, reversing the earlier reading in
            // which F COMP shared the integer entry 161 of the reconstructed dispatch table.
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = isDouble
                    ? ReadDoubleRegister(fi.TargetRegister)
                    : ReadFloatRegister(fi.TargetRegister);
                ulong fb = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fd = FloatExactOp('-', fa, fb, isDouble, out uint fexc);
                FloatCompareStatus(fd, fexc, isDouble);
                return;
            }

            // Read register and operand values, then bound BOTH to the datatype width.
            // ReadIntegerRegister returns the full 32-bit register unmasked, so an H/BY
            // COMP on a register whose upper bits are dirty (e.g. last written as W) would
            // otherwise compare those stale bits and mis-set Z/C. Masking both operands to
            // width before the subtraction is width-correct and mirrors the nd500x reference.
            ulong mask = DataTypeWidthMask(fi.DataType);
            ulong regValue = mask & (fi.UsesFloatRegisters
                ? (fi.DataType == DataType.F ? ReadFloatRegister(fi.TargetRegister) : ReadDoubleRegister(fi.TargetRegister))
                : ReadIntegerRegister(fi.TargetRegister));

            ulong operand = mask & ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Perform subtraction (result not stored)
            ulong result = regValue - operand;

            // ND-500 convention: C=1 means NO borrow (regValue >= operand unsigned)
            // This matches the conditional jump table where IF>>= GO jumps when C=1.
            // EXCEPTION - DOUBLE compare sets NO carry: the microword routes D COMP to the real
            // COMPD @002147, which saves flags via ST,SAVF (float status) that CLEARS C. So a
            // bit-pattern unsigned carry would be wrong for D. Ronny-adjudicated against the
            // microword COMPD when the differential oracle surfaced the mismatch (C=0 wins).
            // NOTE scoped to D only: FLOAT (F) compare still runs on the shared integer entry 161
            // in the microword (C=carry there), so leaving F as carry keeps the two engines in
            // agreement; if F COMP is ever remapped to COMPF @002143 this must extend to F too.
            //
            // BI (bit) COMPARE: KEEPS the unsigned no-borrow carry (C = regValue >= operand). NOTE:
            // the TEST_BI CS 003243 "SC5-256 -> C=0" adjudication does NOT extend to COMP-BI - the
            // live microword oracle (MacroOracleBitTestCorpusTests) shows the B30 COMP-BI path emits
            // C=1 (carry), so BI COMP is left on carry to stay flag-identical with the microword.
            // Only TEST-BI (Test.cs) clears C. Verified 2026-07-23 via RunBoth live-vs-live.
            bool carry = (fi.DataType == DataType.D) ? false : (regValue >= operand);
            // FLOAT (F) COMP runs on the SHARED INTEGER compare microcode (DispatchMapB30 opcode
            // 56-59 -> entry 161 = the W COMP cell @000241, "ALU,B-A ... ST,SAVC"), so the float
            // words are subtracted AS 32-BIT INTEGERS and the "true comparison" sign correction uses
            // the WORD-width overflow, exactly like W COMP. DetectSubOverflow has no F case (it would
            // return 0), which made S = raw bit 31 and diverged from the microword on opposite-sign
            // compares (e.g. -1.0 vs a large +float: raw bit31=0 gave S=0, but the real B30 ST,SAVC
            // gives S = sign XOR overflow = 1). Treat F as W here so the overflow correction applies.
            // ADJUDICATED vs the traced real microcode @000241 (MSgn=0, MOvfl=1 -> S=1), Ronny 2026-07-27
            // - the earlier "overflow=0 for float compare" assumption was wrong. Locked by the sweep +
            // FloatCompSignTests. (DOUBLE COMP is unaffected: it takes the IEEE early-return path above.)
            DataType overflowType = fi.DataType == DataType.F ? DataType.W : fi.DataType;
            bool overflow = DetectSubOverflow(regValue, operand, result, overflowType);

            // Update status flags: Z, S (XOR overflow), C
            regs.ST.Z = (result == 0);
            regs.ST.C = carry;
            regs.ST.O = false;   // the list does not name O, so it is reset (6.5.1)

            // Sign bit XOR overflow for true comparison
            bool signBit = false;
            switch (fi.DataType)
            {
                // BI (bit) compare: the microword COMP_BI @003234 performs the compare-subtract
                // as a BYTE (ALU,B-A ... TYP,BY), so the "true comparison" sign is the BYTE sign
                // (bit 0x80) of reg-op, NOT bit 0. reg,op are single bits (0/1) so reg-op is in
                // {-1,0,+1}: +1 (reg=1,op=0) is byte 0x01 -> S=0 (reg NOT < op); -1 (reg=0,op=1)
                // is byte 0xFF -> S=1 (reg < op). Using bit 0 (& 0x01) WRONGLY flagged the +1 case
                // as negative (reg=1 vs op=0 => S=1). Adjudicated vs real B30 microcode: microword
                // S=(reg<op)=[0,0,1,0], the architecturally-correct signed ordering; both functional
                // (bit-0 bug) and nd500x (is_negative BI=false) were wrong. See
                // MacroOracleBitTestCorpusTests + project_nd500_three_core_json_conformance.
                case DataType.BI: signBit = (result & 0x80) != 0; break;
                case DataType.BY: signBit = (result & 0x80) != 0; break;
                case DataType.H: signBit = (result & 0x8000) != 0; break;
                case DataType.W:
                case DataType.F: signBit = (result & 0x80000000) != 0; break;
                case DataType.D: signBit = (result & 0x8000000000000000ul) != 0; break;
            }
            regs.ST.S = signBit ^ overflow;  // XOR for true comparison
        }
    }
}
