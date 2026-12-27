//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// REXT - Read from device external to CPU ('87 extension)
        ///
        /// Format: Wn REXT &lt;device/r/W&gt;
        ///
        /// Assembly:
        ///   Wn REXT                                   Hex 0xFFE8+(n-1)
        ///
        /// Operation: &lt;device&gt; -&gt; In
        ///
        /// Description:
        ///   "Privileged instruction."
        ///   "Device = 0 : OCTO-bus / ACCP."
        ///
        /// Trap conditions: Illegal instruction code (IIC)
        ///
        /// Data status bits: "Nothing read 1 -&gt; K, else 0 -&gt; K"
        ///
        /// Reference: ND-500 Reference Manual ND-05.009.4, Chapter 16.28
        ///
        /// WHAT THE MICROCODE DOES (MICRO-5800-B30, entry 001053 REXT, body at 010517):
        ///   - privilege test, else ILLEG;
        ///   - a device number above 7 goes to READ_DEVIL, which sets K = 1, and of 0..7
        ///     only vector 0 (READ_DEV00) does any work;
        ///   - READ_DEV00 tests an AFLAG bit; with a word waiting the register gets the ACCP
        ///     output buffer (A,SPEC,AOB) and K = 0, otherwise the register gets 0 and K = 1.
        ///
        /// NOT MODELLED: THE WORD-WAITING CASE. No run, here or in nd100x/nd500x, has
        /// executed REXT, so there is no measurement of which word the ACCP would hand
        /// over. This always takes the microcode's "nothing waiting" branch: the register
        /// gets 0 and K = 1. A guest that depends on REXT reading a word will see K set.
        /// </summary>
        void Rext()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                return;
            }

            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "REXT requires privileged mode");
                return;
            }

            // The device number is read so an operand that faults does so here, as it
            // would on the machine; every device answers "nothing read" (see above).
            _ = ReadOperandValue(fi.Operands[0], DataType.W, 4);

            WriteIntegerRegister(fi.TargetRegister, 0);
            regs.ST.K = true;
        }
    }
}
