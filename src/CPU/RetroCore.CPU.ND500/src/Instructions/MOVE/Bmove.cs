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
        /// Bmove - Block Move or Fill
        ///
        /// Format: t BMOVE &lt;source&gt;, &lt;dest&gt;, &lt;count&gt;
        ///
        /// Two Operating Modes:
        ///   1. Block Copy (source is memory): copy count elements from source to dest
        ///   2. Block Fill (source is register/constant): fill dest with count copies of source value
        ///
        /// Operands:
        ///   [0] source - source address OR fill value (read, type t)
        ///   [1] dest   - destination address (write, type t)
        ///   [2] count  - number of elements (read, always Word)
        ///
        /// Trap conditions: Addressing traps
        ///
        /// Data status bits: All cleared (Z, S, C, V -> 0)
        ///
        /// Reference: ND-500 Reference Manual, Section 15.1
        /// </summary>
        void Bmove()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
                return;

            // "Constants and registers are illegal as destination operands" (15.1). Nothing has been moved.
            if (fi.Operands[1].Mode == AddressingMode.REGISTER || fi.Operands[1].Mode == AddressingMode.CONSTANT || fi.Operands[1].Mode == AddressingMode.CONSTANT_SHORT)
            {
                cpu.TrapIllegalOperand(regs.PC, "BMOVE to a constant or a register");
                return;
            }

            // Read count (operand 2, always Word)
            uint count = (uint)ReadOperandValue(fi.Operands[2], DataType.W, 4);

            // Check if source is register/constant (fill mode) or memory (copy mode)
            bool fillMode = (fi.Operands[0].Mode == AddressingMode.CONSTANT ||
                             fi.Operands[0].Mode == AddressingMode.CONSTANT_SHORT ||
                             fi.Operands[0].Mode == AddressingMode.REGISTER);

            ulong fillValue = 0;
            uint srcBase = 0;

            if (fillMode)
            {
                // Fill mode: source is the value to fill with
                fillValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            }
            else
            {
                // Copy mode: source is memory address
                srcBase = fi.Operands[0].EffectiveAddress;
            }

            // ABORT if reading count or the fill value page-faulted - the loop below would run a
            // garbage count / store a garbage fill. Re-executes after pagein. See InstructionAborted.
            if (cpu.InstructionAborted)
                return;

            uint dstBase = fi.Operands[1].EffectiveAddress;

            // Determine copy direction for overlapping regions.
            // If dst > src and the regions overlap, copy backward to avoid
            // corrupting source bytes that have not been read yet. This is the
            // ND500 memmove() vs memcpy() problem. Fill mode never overlaps in
            // a way that matters (the source value is already latched above).
            uint totalBytes = count * fi.DataWidth;
            bool copyBackward = false;

            if (!fillMode)
            {
                // Overlap when dst is within [src, src + totalBytes)
                if (dstBase > srcBase && dstBase < srcBase + totalBytes)
                {
                    copyBackward = true;
                }
            }

            // Transfer elements
            for (uint iter = 0; iter < count; iter++)
            {
                // Pick element index based on copy direction
                uint i = copyBackward ? (count - 1 - iter) : iter;

                uint dstAddr = dstBase + (i * fi.DataWidth);
                ulong value;

                if (fillMode)
                {
                    value = fillValue;
                }
                else
                {
                    uint srcAddr = srcBase + (i * fi.DataWidth);
                    value = ReadDataOf(fi.Operands[0], srcAddr, fi.DataWidth);
                }

                // ABORT if the element read (copy mode) faulted: `value` is garbage, do not store it.
                // Restart-safe - BMOVE re-executes from the top after pagein. Mirrors nd500x
                // MOVE/Bmove.c:125. See CpuND500.Trap.cs InstructionAborted.
                if (cpu.InstructionAborted)
                    return;

                // Write to destination
                WriteDataOf(fi.Operands[1], dstAddr, value, fi.DataWidth);

                // ABORT if the store faulted: do not continue the block from inside the dispatched
                // handler and do not commit the cleared status flags. Mirrors nd500x MOVE/Bmove.c:149.
                if (cpu.InstructionAborted)
                    return;
            }

            // All flags cleared per ND-500 documentation, K with them: the microprogram ends with K off
            regs.ST.K = false;
            regs.ST.Z = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
