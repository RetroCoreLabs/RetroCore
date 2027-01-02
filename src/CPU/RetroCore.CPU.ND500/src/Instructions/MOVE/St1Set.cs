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
        /// St1Set (st1:=) - Load ST.ST1 register
        /// Operation: &lt;source&gt; -&gt; ST.ST1
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void St1Set()
        {
            var fi = regs.fetchedInstruction;

            // ND-05.009.4, 16.7: "The instruction ST1:= will load the data status bits from the operand."
            // The microprogram of the ND-500 does it at 002651B to 002657B:
            //   - bits 5 to 18 and 21 to 29 of the operand are taken (AND 07771777740);
            //   - PIA, PSD, DT and DE (1, 4, 30 and 31) keep their old value (AND 30000000022 with S1);
            //   - DR, STO and STU (25, 27 and 28) are not taken when the trap is enabled (TE AND 03200000000);
            //   - the trace bits 17, 18 and 21 are gone when the instruction ends.
            // The ND-5000 (MICRO-5800-B30, 012052B to 012067B) loads Z, C, S and O too: the word 012062B has
            // ST,LOAD, with only bits 19 to 23 from the old status (AND 00076000000, 012057B to 012061B).
            // In the ND-5000 the bits ATR, ATW and AZ (22, 23 and 24: address trap read and write, address zero) are off in the next ST1 =: also
            // when nothing was read or written in between: the tables of Norsk Data's test program have 3E01FFE0 where the ND-500 has 3FC1FFE0
            // (N500-VERIFY, module LOADWORD).
            const uint Taken = 0x3FC1FFE0u;
            const uint DataAddressTraps = 0x01C00000u;
            const uint Kept = 0xC0000012u;
            const uint NotWhenEnabled = 0x1A000000u;
            uint value = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4) & Taken;
            value &= ~((uint)cpu.IgnorableTrapEnableMask() & NotWhenEnabled);
            if (cpu.Generation == Servicer.Nd500Generation.ND5000)
            {
                value &= ~DataAddressTraps;
            }
            regs.ST.ST1 = value | (regs.ST.ST1 & Kept);
        }
    }
}
