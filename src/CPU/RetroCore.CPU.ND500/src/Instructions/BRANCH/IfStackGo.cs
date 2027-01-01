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
        /// IF ST GO - Conditional jump if specified bit in status register set
        ///
        /// Format: IF ST GO &lt;bit No./r/BY&gt;, &lt;&lt;displacement&gt;&gt;
        ///
        /// Assembly:
        ///   IF ST GO:B (conditional jump if status bit set, byte displacement)    Hex 0xFC7B
        ///   IF ST GO:H (conditional jump if status bit set, halfword displacement) Hex 0xFD64
        ///
        /// Operation: if specified bit in status register is set then P + &lt;&lt;displacement&gt;&gt; -&gt; P
        ///
        /// Description:
        ///   A conditional jump causes transfer of control if and only if the specified
        ///   bit in the status register is set. The &lt;bit No.&gt; operand specifies which
        ///   bit in the status register to test. &lt;bit No.&gt; has the range 0 to 29 inclusive.
        ///   Other values for &lt;bit No.&gt; will cause an illegal operand value trap condition.
        ///
        /// Trap conditions: Addressing traps, Branch trap (BT), Illegal operand value (IOV)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.3
        /// </summary>
        void IfStackGo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: IF ST GO expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read bit number operand
            uint bitNumber = (uint)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Validate bit number (0 to 29 inclusive)
            // A number outside it sets the trap bit and counts as a bit that is off, so this negated form jumps: 002232B and 002240B on the ND-500,
            // 003644B, 003645B and 003665B on the ND-5000.
            bool outside = bitNumber > 29;
            uint instructionEnd = regs.PC;

            // Check if specified bit in status register is set
            bool bitSet = !outside && IsStatusBitSet(bitNumber);
            if (!outside)
            {
                cpu.ResetLimitBit();
            }

            // "IF -ST GO" branches when the named status bit is CLEAR, which is what the
            // minus in the mnemonic says and what the negated opcodes 0xFD65 and 0xFC84 are
            // for. It was branching when the bit was SET, the plain IFSTGO behaviour.
            if (!bitSet)
            {
                // Read displacement operand
                long displacement = (int)ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

                // Sign-extend displacement based on data width
                if (fi.DataWidth == 1) // Byte displacement
                {
                    displacement = (sbyte)displacement;
                }
                else if (fi.DataWidth == 2) // Halfword displacement
                {
                    displacement = (short)displacement;
                }

                // Add displacement to program counter (relative to instruction START address)
                regs.PC = (uint)(fi.StartAddress + displacement);

                // Handle branch trap (BT) if jump occurs: at the end of the instruction, and only when it is enabled
                cpu.NoteJump();

                // DEBUG: Logger.Log($"ND-500: IF ST GO instruction stub at PC={regs.PC:X8} (bit {bitNumber} set, simulated jump by {displacement})", Logger.LogLevel.Machine);
            }
            else
            {
                // DEBUG: Logger.Log($"ND-500: IF ST GO instruction stub at PC={regs.PC:X8} (bit {bitNumber} not set, no jump)", Logger.LogLevel.Machine);
            }

            if (outside)
            {
                // Operand value out of legal range is IOV (bit 16), not IVO (bit 11).
                // ND-05.009.4 6.5.3.1 names the bit-field/call family as its example.
                // After the jump, so that a trap handler returns to where the jump goes.
                cpu.TrapIllegalOperandValue(instructionEnd, "IF ST GO bit number must be 0-29");
            }

            // Data status bits are unaffected for this instruction
        }
    }
}
