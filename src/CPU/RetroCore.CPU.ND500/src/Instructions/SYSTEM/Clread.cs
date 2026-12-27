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
        /// CLREAD - Read the CPU's local clock ('87 extension)
        ///
        /// Format: CLREAD
        ///
        /// Assembly:
        ///   CLREAD                                    Hex 0xFF1F
        ///
        /// Operation: &lt;clock&gt; -&gt; W1
        ///
        /// Description:
        ///   "The clock value is read into register number 1. Time is an integer value
        ///   giving the number of microseconds since the last CLINIT instruction."
        ///   "the clock counts for a period of 2**32 microseconds after which it starts
        ///   from zero again."
        ///
        /// Trap conditions: none. CLREAD is not described as privileged, so it is not
        /// treated as one.
        ///
        /// Data status bits: &lt;clock&gt; = 0 -&gt; Z, &lt;clock&gt;.signbit -&gt; S
        ///
        /// Reference: ND-500 Reference Manual ND-05.009.4, Chapter 15.18
        ///
        /// MEASURED 11-OCT-2026 in nd100x/nd500x under SINTRAN III VSX/500 L with two
        /// ND-5000 CPUs: the swapper executes CLREAD at P=0x08008881 after it has kicked
        /// the other CPU with WEXT. With one CPU it never reaches either instruction.
        /// </summary>
        void Clread()
        {
            uint clock = ReadLocalClockMicroseconds();
            WriteIntegerRegister(1, clock);
            SetStatusZS(clock, DataType.W);
        }
    }
}
