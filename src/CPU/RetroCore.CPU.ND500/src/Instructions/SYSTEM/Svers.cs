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
        /// SVERS - Store version
        ///
        /// Format: SVERS &lt;destination/w/W&gt;
        ///
        /// Assembly:
        ///   SVERS (store version)                    Hex 0xFFFB (ND-05.009.4 16.35; 0xFFFE is NCPLC, 15.16)
        ///
        /// Operation: &lt;VERSION&gt; -&gt; &lt;destination&gt;
        ///
        /// Description:
        ///   Store version number in destination address. The version number
        ///   identifies the specific implementation of the ND-500 CPU architecture.
        ///   This instruction is used by system software to determine which
        ///   features and capabilities are available.
        ///
        /// Trap conditions: Addressing traps
        ///
        /// Data status bits: Status bit set according to version.
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.35
        /// </summary>
        void Svers()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: SVERS expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Define version number (implementation specific)
            // This would typically come from the system configuration
            // The B30 image answers a constant: VERSION @000001 loads the long argument
            // 0x00002E9A. 0x00010000 was made up.
            const uint VERSION_NUMBER = 0x00002E9A;

            // Write version number to destination operand
            WriteOperandValue(fi.Operands[0], VERSION_NUMBER, DataType.W, 4);

            // DEBUG: Logger.Log($"ND-500: SVERS instruction implemented at PC={regs.PC:X8} (version: 0x{VERSION_NUMBER:X8})", Logger.LogLevel.Machine);

            // Status bits set according to version (implementation dependent)
            // For now, set Z flag based on version number
            // ST,SAVA over the stored value (SAVE_RES @012011): Z and S from it, C and O
            // reset (manual 6.5.1). C and O were being kept.
            SetStatusZS(VERSION_NUMBER, DataType.W);
        }
    }
}
