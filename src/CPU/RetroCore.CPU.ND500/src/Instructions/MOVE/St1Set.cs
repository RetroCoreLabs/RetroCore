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

            // st1:= LOADS the ST1 status word (masked), but does NOT latch the live macro
            // condition flags Z/C/S/O - they are left UNCHANGED, exactly like the store st1=:.
            //
            // Verified against the REAL B30 microcode: the whole LOAST1 path
            //   LOAST1 @001012 (READ ADACT -> SC5)
            //   @001013 (A,ALU,STS -> SC6 : save old status)
            //   LOAD_ST1 @012052 : SC5 = value AND 0o7773777740 (= 0x3FEFFFE0, mask off the
            //     protected bits 0-4 Reserved0/PIA/PD/IR/PSD and bit17 SIT)
            //   @012053..@012070 : merge SC5 with the old status (SC6) and the IDU status,
            //     committing via ST,LOAD @012062 (loads the INTERNAL AluSts) and D,IDU,STS.
            // There is NO ST,SAVA / ST,SAVC anywhere in that path (the very next instruction
            // LOATE1 @001014 has ST,SAVA - st1:= deliberately does not). The engine only latches
            // the macro-visible flags on ST,SAV*, so st1:= leaves the live Z/C/S/O untouched.
            // (The microword CpuND5000UC confirms this: it reproduces the seeded flags bit-exact.)
            //
            // We therefore load the ST1 word but PRESERVE the four condition-flag bits. The old
            // SetStatusZS(value,W) was wrong twice over: it recomputed Z/S from value-as-a-number
            // AND it wrote flags this instruction must not touch.
            const uint St1LoadMask = 0x3FEFFFE0u; // 0o7773777740
            ulong value = ReadOperandValue(fi.Operands[0], DataType.W, 4);
            bool z = regs.ST.Z, c = regs.ST.C, s = regs.ST.S, o = regs.ST.O;
            regs.ST.ST1 = (uint)(value & St1LoadMask);
            regs.ST.Z = z; regs.ST.C = c; regs.ST.S = s; regs.ST.O = o;
        }
    }
}
