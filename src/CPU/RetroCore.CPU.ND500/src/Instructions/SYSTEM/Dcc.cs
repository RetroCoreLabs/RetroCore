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
        /// DCC - Data cache clear
        ///
        /// Format: DCC
        ///
        /// Assembly:
        ///   DCC (data cache clear)                    Hex 0xFF15
        ///
        /// Operation: Clear data cache
        ///
        /// Description:
        ///   Privileged instruction that clears the data cache. This instruction
        ///   is used to invalidate all entries in the data cache, forcing all
        ///   subsequent data accesses to go to main memory. This is typically
        ///   used during system initialization or when cache coherency needs to
        ///   be maintained in multiprocessor systems.
        ///
        /// Trap conditions: Illegal instruction code (IIC)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.10
        /// </summary>
        void Dcc()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: DCC expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // NOT privileged. Manual 16.10 "Data cache clear" has no "Privileged instruction"
            // line in its description, which is where the manual records privilege - 15.17
            // CLINIT and 16.13 DMON both carry it and both still say "Trap conditions: None",
            // so the trap list is not the marker. The control store agrees: DCC @000720 goes
            // straight on with no privilege test.

            // EMULATOR NO-OP - Data cache clear is not implemented in emulator
            // In hardware, this would clear the data cache to force subsequent
            // data accesses to go to main memory for cache coherency
            // DEBUG: Logger.Log($"ND-500: DCC (Data Cache Clear) - EMULATOR NO-OP at PC={regs.PC:X8}", Logger.LogLevel.Machine);

            // No status bits affected for this instruction
        }
    }
}
