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
        // The CPU's local clock ('87 extension). One Instructionset belongs to one CPU,
        // so this is one clock per CPU. The real one counts microseconds of real time,
        // so this reads the host's monotonic clock.
        private long localClockBaseTimestamp;
        private bool localClockStarted;

        /// <summary>
        /// Microseconds since the last CLINIT, as the 32 bits the machine keeps.
        /// A CPU that never executed CLINIT counts from the first time its clock is
        /// looked at; the manual does not say what such a clock holds.
        /// </summary>
        private uint ReadLocalClockMicroseconds()
        {
            long now = Stopwatch.GetTimestamp();
            if (!localClockStarted)
            {
                localClockBaseTimestamp = now;
                localClockStarted = true;
            }

            // Host ticks to whole microseconds without a floating-point intermediate.
            long ticks = now - localClockBaseTimestamp;
            long whole = ticks / Stopwatch.Frequency;
            long rest = ticks % Stopwatch.Frequency;
            ulong micro = (ulong)whole * 1_000_000UL + (ulong)(rest * 1_000_000L / Stopwatch.Frequency);

            // "the clock counts for a period of 2**32 microseconds after which it starts
            // from zero again."
            return (uint)micro;
        }

        /// <summary>
        /// CLINIT - Initialise the CPU's local clock ('87 extension)
        ///
        /// Format: CLINIT
        ///
        /// Assembly:
        ///   CLINIT                                    Hex 0xFF1E
        ///
        /// Operation: 0 -&gt; &lt;clock&gt;
        ///
        /// Description:
        ///   "Privileged instruction"
        ///   "The CPU contains a local clock running at 1 microsecond cycle time."
        ///   "Clock is reset and started."
        ///
        /// Trap conditions: the manual says none; the privilege test still applies, as
        /// it does for 16.13 DMON, which carries the same wording.
        ///
        /// Data status bits: unaffected
        ///
        /// Reference: ND-500 Reference Manual ND-05.009.4, Chapter 15.17
        /// </summary>
        void Clinit()
        {
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "CLINIT requires privileged mode");
                return;
            }

            localClockBaseTimestamp = Stopwatch.GetTimestamp();
            localClockStarted = true;
        }
    }
}
