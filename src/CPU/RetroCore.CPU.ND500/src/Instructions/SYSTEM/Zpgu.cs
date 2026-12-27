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
        /// ZPGU - Clear Page Used bit
        ///
        /// Format: BI ZPGU &lt;bit no./r/W&gt;
        ///
        /// Assembly:
        ///   BI ZPGU (clear PGU bit)                    Hex 0xFE90
        ///
        /// Operation: 0 -&gt; specified PGU bit
        ///
        /// Description:
        ///   Privileged instruction that clears the specified bit in the Page Used
        ///   table. This instruction is used by the swapper routines after a new
        ///   page has been read from disk into physical memory. Separate program
        ///   and data PGU tables exist; ZPGU clears the specified bit in both tables.
        ///   This instruction is installation dependent; using it requires knowledge
        ///   of the physical memory configuration.
        ///
        /// Trap conditions: Illegal instruction code (IIC), Illegal operand value (IOV)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.21
        /// </summary>
        void Zpgu()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: ZPGU expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check privileged mode - ZPGU requires privileged access
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "ZPGU requires privileged mode");
                return;
            }

            // Read operand (bit number / physical page number)
            // READ THE OPERAND AS A NUMBER, NOT AS A BIT.
            //
            // ReadOperandValue has a special case: for DataType.BI it returns a single BIT
            // READ FROM MEMORY - 0 or 1 - rather than the operand value. These instructions
            // decode as BI, so passing fi.DataType here could only ever yield 0 or 1, and the
            // page number was thrown away before it arrived.
            //
            // MEASURED on the NC-A06 reproducer rather than reasoned about. SINTRAN drives
            // these from a loop counter: a 4-byte cell at B+28 (VA 0x08024470) written
            // 0,1,2,...,255 from P=0x08006E9C, with ZPGU reading it right after. So the
            // operand is a PAGE NUMBER held as a word, and 256 iterations were all collapsing
            // onto page 0 or page 1 - PGU/WIP were never aged for any other page.
            //
            // The BUFFERS these bits live in are generation-specific (ND500 hardware
            // broadside vs the ND-5000 PUWPT table in memory); the operand being a number is
            // not, so this is fixed for both.
            uint bitNumber = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // RECORD THE OPERAND AS THE MACHINE HANDED IT OVER. The microcode addresses a
            // broadside by the ten most significant bits of the REAL ADDRESS and clears with
            // a 16-bit MASK; this code reads the operand as a group index / bit number.
            // Logging the raw value with its data type is what says which SINTRAN means.
            cpu.NotePguWip($"ZPGU type={fi.DataType} operand=0x{bitNumber:X} ({bitNumber})"
                + " | " + PguWipOperandShape(fi)
                + $" P=0x{regs.PC:X8}");

            // Clear specified PGU bit (clears both program and data PGU tables in hardware)
            // Reference: f:\instructions.md Chapter 16.21
            cpu.ClearPGUBit(bitNumber);

            // DEBUG: Logger.Log($"ND-500: ZPGU cleared PGU bit at PC={regs.PC:X8} (page: {bitNumber})", Logger.LogLevel.Machine);
        }
    }
}
