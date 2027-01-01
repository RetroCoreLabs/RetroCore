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
        /// Ote1Set (ote1:=) - Load OTE1 register
        /// Operation: &lt;source&gt; -&gt; OTE1
        /// Reference: ND-500 Reference Manual, Chapter 10
        /// </summary>
        void Ote1Set()
        {
            var fi = regs.fetchedInstruction;

            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            // ND-05.009.4 16.7 (load special register): "When loading the Own Trap Enable
            // register, the operand is compared with a modify mask (TEMM) found in the domain
            // description table. If a bit in this mask is set, the corresponding bit in the trap
            // enable register is modifiable. An attempt to modify a non-modifiable bit in the Own
            // Trap Enable register will cause an illegal operand value trap condition."
            // Only bits that change are checked; OTE1 is left unchanged on the trap.
            // A refused load leaves the data status bits alone: 6.5.3.1, "If the IOV trap condition is ignored the instruction will be
            // terminated (act as a NOOP instruction)". Both microprograms save the status of the register that stayed instead
            // (ND-500 012507B, ND-5000 012137B); the manual is followed. NOOP leaves the data status bits "Unaffected" (15.10), so the
            // bits that were reset before the instruction ran are put back.
            cpu.TakeTrapEnableMaskFromDIT();
            uint changed = (uint)value ^ cpu.OwnTrapEnables1;
            if ((changed & ~regs.TEMM1) != 0)
            {
                cpu.RestoreReplacedStatus();
                cpu.TrapIllegalOperandValue(regs.PC, "OTE1:= changes a bit TEMM1 does not allow");
                return;
            }
            cpu.OwnTrapEnables1 = (uint)value;
            SetStatusZS(value, DataType.W);

            // BPT, DR, STO and STU (20, 25, 27 and 28) go off when their trap is on, so that an old bit gives no trap now (ND-500 012512B to 012515B).
            regs.ST.ST1 &= ~((uint)value & 0x1A100000u);
        }
    }
}
