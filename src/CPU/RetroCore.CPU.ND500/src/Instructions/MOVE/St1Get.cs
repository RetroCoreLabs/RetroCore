//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// St1Get (st1=:) - Store ST.ST1 register
        /// Operation: ST.ST1 -&gt; &lt;dest&gt;
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void St1Get()
        {
            var fi = regs.fetchedInstruction;

            ulong value = regs.ST.ST1;
            WriteOperandValue(fi.Operands[0], value, DataType.W, 4);

            // NO status update. Confirmed against the REAL B30 microcode (microword-accurate
            // CpuND5000UC): the store-ST1 path STORST1 @001107 -> @001110 -> READST1 (@015017-@015025)
            // -> @001111 -> @001112 (G,OOPS) executes with Status=0 on EVERY word - there is no
            // ST,SAVA anywhere, so storing the status register to the destination leaves the macro
            // condition flags (Z/S/C/O) UNCHANGED. Previously this called SetStatusZS(value, W),
            // which wrongly cleared Z whenever ST1 was non-zero (every MOVE_st1=_ vector diverged Z).
        }
    }
}
