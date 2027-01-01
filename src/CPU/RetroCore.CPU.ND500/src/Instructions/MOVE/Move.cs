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
        /// Move - Transfer data from source to destination
        /// 
        /// Format: t MOVE &lt;source/r/t&gt;,&lt;dest/w/t&gt;
        /// 
        /// Assembly:
        ///   BI MOVE (move bit)           Hex 0xFC0B
        ///   BY MOVE (move byte)          Hex 0x0019
        ///   H  MOVE (move halfword)      Hex 0xFC14
        ///   W  MOVE (move word)          Hex 0x001A
        ///   F  MOVE (move float)         Hex 0x001B
        ///   D  MOVE (move double float)  Hex 0x002C
        /// 
        /// Operation: &lt;source&gt; -&gt; &lt;dest&gt;
        /// 
        /// Description:
        ///   The number of bits needed to represent the data type are moved from 
        ///   source to destination. The source is unaffected, and a constant 
        ///   destination operand is illegal.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits:
        ///   &lt;source&gt; = 0 -&gt; Z
        ///   &lt;source&gt;.signbit -&gt; S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.7
        /// </summary>
        void Move()
        {
            var fi = regs.fetchedInstruction;

            // Validate operand count
            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: Move expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source operand
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // ABORT if the source read page-faulted: the handler is dispatched and `value` is
            // garbage. Do not write the destination or set flags; MOVE re-executes after pagein.
            // Mirrors nd500x MOVE/Move.c:53. See CpuND500.Trap.cs InstructionAborted.
            if (cpu.InstructionAborted)
                return;

            // Update status flags. They are saved with the first operand, before the store (ND-500 000020B, ND-5000 000231B), so they
            // are the new ones also when the store traps.
            cpu.KeepReplacedStatus();
            SetStatusZS(value, fi.DataType);

            // Write to destination operand
            WriteOperandValue(fi.Operands[1], value, fi.DataType, fi.DataWidth);
        }
    }
}
