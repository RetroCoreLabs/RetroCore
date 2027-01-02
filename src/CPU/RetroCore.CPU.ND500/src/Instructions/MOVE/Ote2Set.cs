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
        /// OTE2:= - Load 2nd Own Trap Enable register
        ///
        /// Format: OTE2:= &lt;operand/aa/W&gt;
        ///
        /// Assembly:
        ///   OTE2:= (load 2nd own trap enable) Hex 0xFDBC
        ///
        /// Operation: &lt;operand&gt; -> OTE2
        ///
        /// Description:
        ///   Load the contents of the specified operand into OTE2
        ///   (Own Trap Enable register, high 32 bits).
        ///
        ///   The OTE register (64 bits) controls which trap conditions are enabled:
        ///   - OTE1 = bits 0-31 (low)
        ///   - OTE2 = bits 32-63 (high)
        ///
        ///   Each bit enables a specific trap condition. When set, the trap
        ///   handler is called; when clear, the trap is ignored.
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Illegal operand specifier (IOS)
        ///
        /// Data status bits:
        ///   OTE2 = 0 -> Z
        ///   OTE2.signbit -> S
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.8
        /// </summary>
        void Ote2Set()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: OTE2:= expects 1 operand, got {fi.OperandCount}", Logger.LogLevel.Machine);
                return;
            }

            // Read operand value and load into OTE2 register
            uint value = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            // ND-05.009.4 16.7 (load special register): "When loading the Own Trap Enable
            // register, the operand is compared with a modify mask (TEMM) found in the domain
            // description table. If a bit in this mask is set, the corresponding bit in the trap
            // enable register is modifiable. An attempt to modify a non-modifiable bit in the Own
            // Trap Enable register will cause an illegal operand value trap condition."
            // Only bits that change are checked; OTE2 is left unchanged on the trap.
            // A refused load sets Z and S from the register that stayed, and resets C and O. The manual says otherwise: 6.5.3.1, "If the IOV trap
            // condition is ignored the instruction will be terminated (act as a NOOP instruction)", and NOOP leaves the data status bits
            // "Unaffected" (15.10). This is right after both microprograms (ND-500 012525B, ND-5000 012137B) and Norsk Data's test program
            // N500-VERIFY, module SPEC-REG, on all three machines.
            cpu.TakeTrapEnableMaskFromDIT();
            uint changed = value ^ cpu.OwnTrapEnables2;
            if ((changed & ~regs.TEMM2) != 0)
            {
                SetStatusZS(cpu.OwnTrapEnables2, DataType.W);
                cpu.KeepReplacedStatus();
                cpu.TrapIllegalOperandValue(regs.PC, "OTE2:= changes a bit TEMM2 does not allow");
                return;
            }
            cpu.OwnTrapEnables2 = value;

            // Update status flags based on new OTE2 value
            // The word 012527B stores the status of a value that is only moved (ST,SAVA): C and O are off.
            SetStatusZS(value, DataType.W);
        }
    }
}
