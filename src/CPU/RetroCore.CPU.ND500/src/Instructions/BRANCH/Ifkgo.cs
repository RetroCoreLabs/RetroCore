//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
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
        /// IFKGO - Conditional jump if flag set
        ///
        /// Format: IF K GO &lt;&lt;displacement&gt;&gt;
        ///
        /// Assembly:
        ///   IF K GO:B (conditional jump if flag set, byte displacement)    Hex 0xD0
        ///   IF K GO:H (conditional jump if flag set, halfword displacement) Hex 0xD1
        ///
        /// Operation: if K = 1 then P + &lt;&lt;displacement&gt;&gt; -&gt; P
        ///
        /// Description:
        ///   A conditional jump causes transfer of control if and only if the K flag
        ///   is set (K = 1). If the condition is true, the sign-extended displacement
        ///   is added to the program counter. The K flag is used for signalling
        ///   purposes and is set/reset by special instructions.
        ///
        /// Trap conditions: Addressing traps, Branch trap (BT), Illegal operand value (IOV)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void Ifkgo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: IFKGO expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check if K flag is set
            if (regs.ST.K)
            {
                // Read displacement operand
                long displacement = (int)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

                // Sign-extend displacement based on data width
                if (fi.DataWidth == 1) // Byte displacement
                {
                    displacement = (sbyte)displacement;
                }
                else if (fi.DataWidth == 2) // Halfword displacement
                {
                    displacement = (short)displacement;
                }

                // Add displacement to program counter.
                // Manual section 8.16.1: branch displacements are relative to the FIRST byte of the
                // branch instruction (fi.StartAddress), NOT the byte after it. Using regs.PC
                // here was an end-relative bug (regs.PC has already advanced past the operand);
                // the C port inherited it and was fixed 2026-07-09 -- keep both sides aligned.
                regs.PC = (uint)((long)fi.StartAddress + displacement);

                // Handle branch trap (BT) if jump occurs: at the end of the instruction, and only when it is enabled
                cpu.NoteJump();

                // DEBUG: Logger.Log($"ND-500: IFKGO instruction implemented at PC={regs.PC:X8} (K flag set, jumped by {displacement})", Logger.LogLevel.Machine);
            }
            else
            {
                // DEBUG: Logger.Log($"ND-500: IFKGO instruction implemented at PC={regs.PC:X8} (K flag not set, no jump)", Logger.LogLevel.Machine);
            }

            // Data status bits are unaffected for this instruction
        }
    }
}
