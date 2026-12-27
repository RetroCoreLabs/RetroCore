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
        /// WEXT - Write to device external to CPU ('87 extension)
        ///
        /// Format: Wn WEXT &lt;device/r/W&gt;
        ///
        /// Assembly:
        ///   Wn WEXT                                   Hex 0xFFEC+(n-1)
        ///
        /// Operation: In -&gt; &lt;device&gt;
        ///
        /// Description:
        ///   "Privileged instruction."
        ///   "Device = 0 : OCTO-bus / ACCP."  "Further devices will be supported in
        ///   later versions."
        ///
        /// Trap conditions: Illegal instruction code (IIC)
        ///
        /// Data status bits: "Unable to write data 1 -&gt; K, else 0 -&gt; K"
        ///
        /// Reference: ND-500 Reference Manual ND-05.009.4, Chapter 16.29
        ///
        /// WHAT THE MICROCODE DOES (MICRO-5800-B30, entry 001055 WEXT, body at 010546):
        ///   - privilege test, else ILLEG;
        ///   - the device number is tested against 7: anything above 7 goes to WRIT_DEVIL,
        ///     which sets K = 1 and does nothing else, and of 0..7 only vector 0
        ///     (WRIT_DEV00) does any work;
        ///   - WRIT_DEV00 tests an AFLAG bit; if the ACCP cannot take a word K = 1,
        ///     otherwise the register goes to the ACCP input buffer (D,SPEC,AIB) and K = 0.
        ///     That is the buffer the microcode's own GIVEINT writes its answer-interrupt
        ///     frame to, so the register holds an octobus frame in transmit format:
        ///     destination station in bits 13-8.
        ///
        /// MEASURED 11-OCT-2026 in nd100x/nd500x under SINTRAN III VSX/500 L with two
        /// ND-5000 CPUs: the swapper on CPU 1 executes W3 WEXT at P=0x08008A68 as soon as a
        /// process is placed on CPU 2, and never with one CPU. Without the instruction it
        /// took an illegal-instruction trap and SINTRAN reported "The Swapper stopped".
        ///
        /// NOT MEASURED IN RETROCORE: this port has not been run under SINTRAN here.
        /// </summary>
        void Wext()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                return;
            }

            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "WEXT requires privileged mode");
                return;
            }

            uint device = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint value = ReadIntegerRegister(fi.TargetRegister);

            // Only device 0 exists; the microcode sends every other number to WRIT_DEVIL.
            bool unable = device != 0 || !cpu.WriteExternalDeviceAccp(value);
            regs.ST.K = unable;
        }
    }
}
