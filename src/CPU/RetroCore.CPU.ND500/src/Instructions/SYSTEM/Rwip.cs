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
        /// RWIP - Read Written In Page table
        ///
        /// Format: tn RWIP &lt;bit or group no./r/W&gt;
        ///
        /// Assembly:
        ///   BIn RWIP (read WIP bit)                  Hex 0xFE94+(n-1)
        ///   Hn  RWIP (read WIP group)                Hex 0xFE98+(n-1)
        ///
        /// Operation: specified WIP bit or group -&gt; Rn
        ///
        /// Description:
        ///   Privileged instruction that reads a bit or 16-bit group from the
        ///   Written In Page table into the specified register. The operand specifies
        ///   the physical memory page number (BIn RWIP) or physical page number/16
        ///   (Hn RWIP). A bit set in this table indicates that the page has been
        ///   written into and must be written back to disk before being replaced.
        ///
        /// Trap conditions: Illegal instruction code (IIC), Illegal operand value (IOV)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.17
        /// </summary>
        void Rwip()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: RWIP expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Check privileged mode - RWIP requires privileged access
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "RWIP requires privileged mode");
                return;
            }

            // Read operand (page number or group number)
            // READ THE OPERAND AS A NUMBER, NOT AS A BIT.
            //
            // ReadOperandValue has a special case: for DataType.BI it returns a single BIT
            // READ FROM MEMORY - 0 or 1 - rather than the operand value. These instructions
            // decode as BI, so passing fi.DataType here could only ever yield 0 or 1, and the
            // page number was thrown away before it arrived.
            //
            // MEASURED on the NC-A06 reproducer rather than reasoned about. SINTRAN drives
            // these from a loop counter: a 4-byte cell at B+28 (VA 0x08024470) written
            // 0,1,2,...,255 from P=0x08006E9C, with RWIP reading it right after. So the
            // operand is a PAGE NUMBER held as a word, and 256 iterations were all collapsing
            // onto page 0 or page 1 - PGU/WIP were never aged for any other page.
            //
            // The BUFFERS these bits live in are generation-specific (ND500 hardware
            // broadside vs the ND-5000 PUWPT table in memory); the operand being a number is
            // not, so this is fixed for both.
            uint bitOrGroupNumber = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // RECORD THE OPERAND AS THE MACHINE HANDED IT OVER. The microcode addresses a
            // broadside by the ten most significant bits of the REAL ADDRESS and clears with
            // a 16-bit MASK; this code reads the operand as a group index / bit number.
            // Logging the raw value with its data type is what says which SINTRAN means.
            cpu.NotePguWip($"RWIP type={fi.DataType} operand=0x{bitOrGroupNumber:X} ({bitOrGroupNumber})"
                + " | " + PguWipOperandShape(fi)
                + $" P=0x{regs.PC:X8}");

            uint result = 0;

            if (fi.DataType == DataType.BI)
            {
                // Read single WIP bit for specified physical page
                // Reference: f:\instructions.md Chapter 16.17
                bool bitValue = cpu.GetWIPBit(bitOrGroupNumber);
                result = bitValue ? 1u : 0u;


            }
            else if (fi.DataType == DataType.H)
            {
                // Read 16-bit WIP group (16 consecutive bits starting at groupNumber * 16)
                // Reference: f:\instructions.md Chapter 16.17
                uint startBit = bitOrGroupNumber * 16;
                result = 0;

                for (int i = 0; i < 16; i++)
                {
                    if (cpu.GetWIPBit(startBit + (uint)i))
                    {
                        result |= (1u << i);
                    }
                }


            }

            // Write result to target register
            WriteIntegerRegister(fi.TargetRegister, result);

            // "bit or bit group = 0 -> Z". S, C and O are not named, so they are reset
            // (manual 6.5.1); only Z was being written.
            SetStatusZS(result != 0 ? 1u : 0u, DataType.W);

            // DEBUG: Logger.Log($"ND-500: RWIP read WIP {(fi.DataType == DataType.BI ? "bit" : "group")} at PC={regs.PC:X8} (index: {bitOrGroupNumber}, result: 0x{result:X})", Logger.LogLevel.Machine);
        }
    }
}
