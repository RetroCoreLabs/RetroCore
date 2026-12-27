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
        /// TUTTI - Enable process switch
        ///
        /// Format: TUTTI
        ///
        /// Assembly:
        ///   TUTTI (enable process switch)               Hex 0xFE01
        ///
        /// Operation: process switch is enabled
        ///
        /// Description:
        ///   Enables process switching. Used with SOLO to implement critical sections and
        ///   synchronization mechanisms: TUTTI re-enables process switching after a SOLO
        ///   has disabled it. Ignorable trap conditions are ignored in SOLO-TUTTI
        ///   sequences regardless of enabling of these traps.
        ///
        ///   NOT PRIVILEGED. This comment used to say "Privileged instruction" and to list
        ///   IIC below, and neither is true - the code here has never enforced privilege,
        ///   the ND-5000 control store has no privilege test in the microroutine, and
        ///   TrapConditionSpec.cs lists tutti's conditions as DT and DE only. Ch.16.1's
        ///   rule that "unprivileged users are not allowed to run in SOLO for more than
        ///   256 cycles" only means something if unprivileged code can execute SOLO and
        ///   TUTTI at all; a privileged-only pair would make that rule, and the whole DT
        ///   timeout, dead text. The stale comment is what seeded a wrong IIC expectation
        ///   in the test generator (fixed in ComprehensiveSystemGenerator).
        ///
        /// Trap conditions: Disable process switch timeout (DT), Disable process switch error (DE)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.2
        /// </summary>
        void Tutti()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: TUTTI expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Clear Process Switch Disabled flag
            // Reference: f:\instructions.md Chapter 16.2 - "allows normal interleaving of process execution"
            regs.ST.PSD = false;

            // Reset timeout counter
            cpu.ProcessSwitchTimeoutCounter = 0;

            // DEBUG: Logger.Log($"ND-500: TUTTI enabled process switch at PC={regs.PC:X8}", Logger.LogLevel.Machine);
        }
    }
}
