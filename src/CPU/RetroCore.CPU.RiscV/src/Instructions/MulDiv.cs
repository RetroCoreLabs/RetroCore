//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
// - RISC-V ISA Manual release 20260120, Vol I chapter "M" Extension for Integer
//   Multiplication and Division
// - RISC-V Reader Chapter 3: "RISC-V Assembly Language"
// - xv6-riscv uses MUL/DIV extensively in kernel code
//
// Semantics and comments come from the legacy
//   Emulated.HW/RISC/CPU/RISC-V/Instructions.RV32M.cs
// per `feedback_preserve_comments_on_migration`.
//

using static RetroCore.CPU.RiscV.FieldExtract;
using static RetroCore.CPU.RiscV.RegisterAccess;

namespace RetroCore.CPU.RiscV
{
    // M Standard Extension - Integer Multiplication and Division.
    //
    // The M extension adds integer multiply and divide instructions to the base ISA.
    // These are essential for efficient arithmetic operations required by compilers and OS code.
    // All instructions are R-type with funct7 = 0x01 to tell them from the base ALU ops.
    internal static partial class Instructions
    {
        /// <summary>
        /// MUL rd, rs1, rs2: the lower XLEN bits of rs1 times rs2.
        /// </summary>
        /// <remarks>
        /// Signed and unsigned multiplication produce the same lower bits.
        /// rd = (rs1 × rs2)[XLEN-1:0]. Encoding: funct7=0x01, funct3=0x0, opcode=OP (0x33).
        /// </remarks>
        [Opcode(Mask = 0xFE00707F, Match = 0x02000033, Mnemonic = "mul", Ext = IsaExtensions.M, Format = OpcodeFormat.R)]
        internal static void OpMUL<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) * ReadX(ref cpu, Rs2(ir))));
        }

        /// <summary>
        /// MULH rd, rs1, rs2: the upper XLEN bits of signed times signed.
        /// </summary>
        /// <remarks>
        /// Used for detecting overflow in signed multiplication.
        /// rd = (signed(rs1) × signed(rs2))[2·XLEN-1:XLEN]. Encoding: funct7=0x01, funct3=0x1, opcode=OP (0x33).
        /// </remarks>
        [Opcode(Mask = 0xFE00707F, Match = 0x02001033, Mnemonic = "mulh", Ext = IsaExtensions.M, Format = OpcodeFormat.R)]
        internal static void OpMULH<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.MulH(ReadX(ref cpu, Rs1(ir)), ReadX(ref cpu, Rs2(ir))));
        }

        /// <summary>
        /// MULHSU rd, rs1, rs2: the upper XLEN bits of signed times unsigned.
        /// </summary>
        /// <remarks>
        /// rs1 is treated as signed, rs2 as unsigned.
        /// rd = (signed(rs1) × unsigned(rs2))[2·XLEN-1:XLEN]. Encoding: funct7=0x01, funct3=0x2, opcode=OP (0x33).
        /// </remarks>
        [Opcode(Mask = 0xFE00707F, Match = 0x02002033, Mnemonic = "mulhsu", Ext = IsaExtensions.M, Format = OpcodeFormat.R)]
        internal static void OpMULHSU<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.MulHSU(ReadX(ref cpu, Rs1(ir)), ReadX(ref cpu, Rs2(ir))));
        }

        /// <summary>
        /// MULHU rd, rs1, rs2: the upper XLEN bits of unsigned times unsigned.
        /// </summary>
        /// <remarks>
        /// Used for multi-precision arithmetic.
        /// rd = (unsigned(rs1) × unsigned(rs2))[2·XLEN-1:XLEN]. Encoding: funct7=0x01, funct3=0x3, opcode=OP (0x33).
        /// </remarks>
        [Opcode(Mask = 0xFE00707F, Match = 0x02003033, Mnemonic = "mulhu", Ext = IsaExtensions.M, Format = OpcodeFormat.R)]
        internal static void OpMULHU<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.MulHU(ReadX(ref cpu, Rs1(ir)), ReadX(ref cpu, Rs2(ir))));
        }

        /// <summary>
        /// DIV rd, rs1, rs2: signed division, truncated toward zero.
        /// </summary>
        /// <remarks>
        /// Special cases (spec section "Division Operations"):
        ///  - Division by zero: rd = -1 (all ones).
        ///  - Overflow (most negative value / -1): rd = the dividend.
        /// In RV32 the operands are sign-extended 32-bit values, so the 64-bit divide cannot
        /// overflow; 0x80000000 / -1 gives +2^31 and X.Fix turns it back into 0x80000000,
        /// the dividend, as the rule requires. The explicit test covers RV64.
        /// Encoding: funct7=0x01, funct3=0x4, opcode=OP (0x33).
        /// </remarks>
        [Opcode(Mask = 0xFE00707F, Match = 0x02004033, Mnemonic = "div", Ext = IsaExtensions.M, Format = OpcodeFormat.R)]
        internal static void OpDIV<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            long a = (long)ReadX(ref cpu, Rs1(ir));
            long b = (long)ReadX(ref cpu, Rs2(ir));
            ulong result;
            if (b == 0)
            {
                // Division by zero: return -1
                result = ulong.MaxValue;
            }
            else if (a == long.MinValue && b == -1)
            {
                // Overflow case: result is the dividend
                result = (ulong)a;
            }
            else
            {
                // Normal signed division (truncated toward zero)
                result = X.Fix((ulong)(a / b));
            }
            WriteX(ref cpu, Rd(ir), result);
        }

        /// <summary>
        /// DIVU rd, rs1, rs2: unsigned division.
        /// </summary>
        /// <remarks>
        /// Special case: division by zero gives rd = 2^XLEN - 1 (all ones).
        /// rd = unsigned(rs1) ÷ unsigned(rs2). Encoding: funct7=0x01, funct3=0x5, opcode=OP (0x33).
        /// </remarks>
        [Opcode(Mask = 0xFE00707F, Match = 0x02005033, Mnemonic = "divu", Ext = IsaExtensions.M, Format = OpcodeFormat.R)]
        internal static void OpDIVU<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong a = X.Zext(ReadX(ref cpu, Rs1(ir)));
            ulong b = X.Zext(ReadX(ref cpu, Rs2(ir)));
            // Division by zero: return 2^XLEN - 1
            WriteX(ref cpu, Rd(ir), b == 0 ? ulong.MaxValue : X.Fix(a / b));
        }

        /// <summary>
        /// REM rd, rs1, rs2: remainder of signed division.
        /// </summary>
        /// <remarks>
        /// The sign of the result equals the sign of the dividend (rs1). Special cases:
        ///  - Division by zero: rd = rs1 (the dividend).
        ///  - Overflow (most negative value % -1): rd = 0.
        /// Encoding: funct7=0x01, funct3=0x6, opcode=OP (0x33).
        /// </remarks>
        [Opcode(Mask = 0xFE00707F, Match = 0x02006033, Mnemonic = "rem", Ext = IsaExtensions.M, Format = OpcodeFormat.R)]
        internal static void OpREM<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            long a = (long)ReadX(ref cpu, Rs1(ir));
            long b = (long)ReadX(ref cpu, Rs2(ir));
            ulong result;
            if (b == 0)
            {
                // Division by zero: return dividend
                result = (ulong)a;
            }
            else if (a == long.MinValue && b == -1)
            {
                // Overflow case: remainder is 0
                result = 0;
            }
            else
            {
                // Normal signed remainder
                result = X.Fix((ulong)(a % b));
            }
            WriteX(ref cpu, Rd(ir), result);
        }

        /// <summary>
        /// REMU rd, rs1, rs2: remainder of unsigned division.
        /// </summary>
        /// <remarks>
        /// Special case: division by zero gives rd = rs1 (the dividend).
        /// Encoding: funct7=0x01, funct3=0x7, opcode=OP (0x33).
        /// </remarks>
        [Opcode(Mask = 0xFE00707F, Match = 0x02007033, Mnemonic = "remu", Ext = IsaExtensions.M, Format = OpcodeFormat.R)]
        internal static void OpREMU<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong dividend = ReadX(ref cpu, Rs1(ir));
            ulong b = X.Zext(ReadX(ref cpu, Rs2(ir)));
            // Division by zero: return dividend
            WriteX(ref cpu, Rd(ir), b == 0 ? dividend : X.Fix(X.Zext(dividend) % b));
        }
    }
}
