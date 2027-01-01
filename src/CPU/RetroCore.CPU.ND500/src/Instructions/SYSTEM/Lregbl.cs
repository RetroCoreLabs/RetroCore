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
        /// LREGBL - Load register block
        ///
        /// Format: LREGBL &lt;mask/r/W&gt;, &lt;address/r/W&gt;
        ///
        /// Assembly:
        ///   LREGBL (load register block)             Hex 0xFFF6
        ///
        /// Operation: Load register block from logical address according to 'mask'.
        ///
        /// Description:
        ///   The registers specified in the mask are loaded from logical memory
        ///   locations addressed by &lt;address&gt; plus register number*4. When executed
        ///   in non-privileged mode, the 'mask' will be reduced to include only
        ///   registers that may be modified by assembly instructions in non-privileged
        ///   mode. Registers residing in the domain information table are handled
        ///   according to the mask specification.
        ///
        /// Trap conditions: Illegal instruction code (IIC), Illegal operand value (IOV)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.27.2
        /// </summary>
        void Lregbl()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: LREGBL expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands
            uint mask = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint address = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);

            LoadRegisterBlock(regs.ST.PIA ? mask : mask & OrdinaryModeMask, address, false);
        }
    }
}
