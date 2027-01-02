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
        /// BP - Break point instruction
        ///
        /// Format: BP
        ///
        /// Assembly:
        ///   BP (break point instruction)                Hex 0x002
        ///
        /// Operation: Cause a break point instruction trap condition
        ///
        /// Description:
        ///   This instruction causes a break point instruction trap condition.
        ///   If the break point trap is not enabled, it will cause an illegal
        ///   instruction code trap condition. The BP instruction is intended
        ///   for program debugging and the trap handler will normally invoke
        ///   a debug routine.
        ///
        /// Trap conditions: Break point instruction trap (BPT), Illegal instruction code (IIC)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.4
        /// </summary>
        void Bp()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: BP expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Manual ND-05.009.4: "BreakPoint instruction Trap condition occurs when a
            // breakpoint instruction (BP) is executed. If BPT is not enabled, a BP
            // instruction will cause an IIC trap condition", and on IIC: "... or execution
            // of a BP instruction with the BPT trap disabled." Two outcomes, no third; this
            // raised the breakpoint trap whatever the enable said.
            if (cpu.IsTrapEnabled((ulong)CpuND500.TrapCondition.BPT))
            {
                cpu.TrapBreakpoint(regs.PC);
            }
            else
            {
                // The breakpoint bit comes on in this case too, and the handler of IIC finds it in the saved status (ND-5000 011540B to 011552B;
                // Norsk Data's test program, TRAP-N-3).
                regs.ST.BPT = true;
                cpu.TrapIllegalInstruction(regs.PC, "BP with the breakpoint trap disabled");
            }

            // DEBUG: Logger.Log($"ND-500: BP instruction implemented at PC={regs.PC:X8} (breakpoint trap raised)", Logger.LogLevel.Machine);

            // No other status bits are affected by this instruction
        }
    }
}
