//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        // ╔══════════════════════════════════════════════════════════════════════════════╗
        // ║                    ND-500 CARRY FLAG CONVENTION FOR SUBTRACTION              ║
        // ╠══════════════════════════════════════════════════════════════════════════════╣
        // ║                                                                              ║
        // ║  For subtraction A - B:                                                      ║
        // ║    C = 1  when A >= B (unsigned) - NO borrow occurred                        ║
        // ║    C = 0  when A <  B (unsigned) - borrow occurred                           ║
        // ║                                                                              ║
        // ║  PROOF from ND-500 Reference Manual (Page 194, SUBC instruction):            ║
        // ║    Operation: "Rn + C - subtrahend - 1 -> Rn"                                ║
        // ║    This equals: Rn - subtrahend - (1 - C)                                    ║
        // ║    If C=1 (no borrow):  Rn - subtrahend                                      ║
        // ║    If C=0 (borrow):     Rn - subtrahend - 1                                  ║
        // ║                                                                              ║
        // ║  DO NOT CHANGE WITHOUT CONSULTING THE ND-500 REFERENCE MANUAL!               ║
        // ║  Source: ND-05.009.4 EN ND-500 Reference Manual, Page 194                    ║
        // ║                                                                              ║
        // ╚══════════════════════════════════════════════════════════════════════════════╝

        /// <summary>
        /// SUBC - Subtract with Carry
        ///
        /// Format: Wn SUBC subtrahend
        ///
        /// Assembly:
        ///   Wn SUBC (word subtract with carry) Hex 0xFE44 + (n-1)
        ///
        /// Operation: Rn + C - subtrahend - 1 -> Rn
        ///
        /// Description:
        ///   The carry bit in the status register (treated as 0 or 1) and the one's
        ///   complement of subtrahend are added to the contents of the specified register.
        ///   ND-500 convention: C=1 means NO borrow from previous operation.
        ///   Used for multiple-precision arithmetic.
        ///
        ///   IMPORTANT: This operation formula is the PROOF of ND-500's inverted carry:
        ///   - Rn + C - sub - 1 = Rn - sub - (1 - C)
        ///   - If C=1: Rn - sub (no extra subtraction)
        ///   - If C=0: Rn - sub - 1 (subtract extra 1 for previous borrow)
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        ///
        /// Data status bits:
        ///   - result = 0 -> Z
        ///   - result.signbit -> S
        ///   - carry -> C (C=1 means NO borrow, C=0 means borrow)
        ///   - integer overflow -> O
        ///
        /// Reference: ND-500 Reference Manual, Chapter 11.18, Page 194
        /// </summary>
        void Subc()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: SUBC expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read register and operand
            uint regValue = ReadIntegerRegister(fi.TargetRegister);
            uint subtrahend = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // ND-500 Manual: Rn + C - subtrahend - 1 -> Rn
            // This is equivalent to: Rn - subtrahend - (1 - C)
            // If C=1 (no borrow from previous): Rn - subtrahend
            // If C=0 (borrow from previous): Rn - subtrahend - 1
            ulong carryIn = regs.ST.C ? 1ul : 0ul;
            ulong result64 = (ulong)regValue + carryIn - (ulong)subtrahend - 1;
            uint result = (uint)(result64 & 0xFFFFFFFF);

            // Write result back to register
            WriteIntegerRegister(fi.TargetRegister, result);

            // Detect carry out - ND-500 convention: C=1 if NO borrow occurred
            // Using two's complement: A - B - (1-C) = A + ~B + C
            // Carry out = 1 when (regValue + carryIn) >= (subtrahend + 1) unsigned
            // This is equivalent to: no borrow needed
            bool carryOut = (regValue + carryIn) >= ((ulong)subtrahend + 1);

            // Detect overflow for signed subtraction
            bool overflow = DetectSubOverflow(regValue, subtrahend, result, DataType.W);

            // Update status flags
            regs.ST.Z = (result == 0);
            regs.ST.S = ((result & 0x80000000) != 0);
            regs.ST.C = carryOut;  // ND-500 convention: C=1 means NO borrow occurred
            regs.ST.O = overflow;
        }
    }
}
