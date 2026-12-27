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
        /// <summary>
        /// AssignTo (:=) - Load register from source operand
        /// 
        /// Format: tn := &lt;source/r/t&gt;
        /// 
        /// Assembly:
        ///   BIn := (load bit)          Hex 0xFC04 + (n-1)
        ///   BYn := (load byte)         Hex 0x0004 + (n-1)
        ///   Hn  := (load halfword)     Hex 0x0008 + (n-1)
        ///   Wn  := (load word)         Hex 0x000C + (n-1)
        ///   Fn  := (load float)        Hex 0x0010 + (n-1)
        ///   Dn  := (load double float) Hex 0x0014 + (n-1)
        /// 
        /// Operation: &lt;source&gt; -> Rn
        /// 
        /// Description:
        ///   The value of the operand (&lt;source&gt;) is loaded into the register 
        ///   specified in the instruction code. When the data type is BI, BY, H, 
        ///   or W, one of the I registers is loaded. The value is right justified 
        ///   in the register; the least significant bit of the operand goes in the 
        ///   least significant bit of the register. With BI, BY, or H as data type, 
        ///   the rest of the register is zero filled. One of the floating point 
        ///   registers is loaded when the data type is F or D.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits:
        ///   &lt;source&gt; = 0 -> Z
        ///   &lt;source&gt;.signbit -> S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.1
        /// </summary>
        void AssignTo()
        {
            var fi = regs.fetchedInstruction;

            // Validate we have exactly 1 operand
            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: AssignTo expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                cpu.TrapIllegalOperand(regs.PC, "AssignTo requires exactly 1 operand");
                return;
            }

            // Read source operand value
            DecodedOperand source = fi.Operands[0];
            ulong value = ReadOperandValue(source, fi.DataType, fi.DataWidth);

            // ABORT if the source read page-faulted: the handler is dispatched and `value` is
            // garbage. Do not load the destination register or set flags; := re-executes after
            // pagein. Mirrors nd500x MOVE/AssignTo.c:56. See CpuND500.Trap.cs InstructionAborted.
            if (cpu.InstructionAborted)
                return;

            // Determine target register based on data type
            if (fi.UsesFloatRegisters)
            {
                // Float/Double registers (A1-A4, E1-E4)
                if (fi.DataType == DataType.F)
                {
                    // Single-precision float (32-bit) -> An
                    WriteFloatRegister(fi.TargetRegister, (uint)value);
                }
                else if (fi.DataType == DataType.D)
                {
                    // Double-precision float (64-bit) -> An+En
                    WriteDoubleRegister(fi.TargetRegister, value);
                }
            }
            else
            {
                // Integer registers (I1-I4)
                // Zero-extend for sub-word types (BI, BY, H)
                uint intValue = MaskToDataType((uint)value, fi.DataType);
                WriteIntegerRegister(fi.TargetRegister, intValue);
            }

            // Update status flags: Z (zero) and S (sign bit)
            SetStatusZS(value, fi.DataType);
        }
    }
}
