//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Intelx86.CycleTiming;

namespace RetroCore.CPU.Intelx86.Instructions
{
    /// <summary>
    /// Single-byte flag-control opcodes for the Intel 8086 / 8088 — CLC,
    /// STC, CMC, CLI, STI, CLD, STD, LAHF, SAHF, PUSHF, POPF.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage:</b>
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0xF5</c> — CMC: complement CF.</description></item>
    ///   <item><description><c>0xF8 / 0xF9</c> — CLC / STC.</description></item>
    ///   <item><description><c>0xFA / 0xFB</c> — CLI / STI.</description></item>
    ///   <item><description><c>0xFC / 0xFD</c> — CLD / STD.</description></item>
    ///   <item><description><c>0x9F</c> — LAHF: load AH from the low byte of FLAGS with the 8080-compatible bit layout (SF/ZF/0/AF/0/PF/1/CF).</description></item>
    ///   <item><description><c>0x9E</c> — SAHF: write AH into the low byte of FLAGS, affecting SF/ZF/AF/PF/CF only (the reserved bits 1/3/5 are not stored).</description></item>
    ///   <item><description><c>0x9C / 0x9D</c> — PUSHF / POPF: round-trip the packed 16-bit FLAGS word with the 8086 reserved-bit baseline (<see cref="FlagCompute.F_8086_BASELINE"/>) applied on PUSHF.</description></item>
    /// </list>
    /// <para>
    /// <b>Legacy semantic reference:</b> the legacy lives at
    /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/{CLC,STC,CMC,CLI,STI,CLD,STD,LAHF,SAHF,PUSHF,POPF}.cs</c>.
    /// LAHF's bit positions verbatim — bit 7 SF, bit 6 ZF, bit 5 always 0,
    /// bit 4 AF, bit 3 always 0, bit 2 PF, bit 1 always 1, bit 0 CF.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── 0xF5 — CMC ──────────────────────────────────────────────────

        /// <summary><c>0xF5</c> — CMC: complement (toggle) the carry flag. No other flags affected.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-53")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-61, printed as 2(2); 80C186XL data sheet (272431-005, 2002) page 47")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-32")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 4114")]
        [Cycles(CpuLevel.Intel80486, Reg = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 25098; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpCmc_F5(ref CpuState8086 cpu) => cpu.CF = !cpu.CF;

        // ── 0xF8 / 0xF9 — CLC / STC ─────────────────────────────────────

        /// <summary><c>0xF8</c> — CLC: clear the carry flag.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-53")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-58, printed as 2(2); 80C186XL data sheet (272431-005, 2002) page 47")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-28")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 3960")]
        [Cycles(CpuLevel.Intel80486, Reg = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 24967; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpClc_F8(ref CpuState8086 cpu) => cpu.CF = false;

        /// <summary><c>0xF9</c> — STC: set the carry flag.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-66")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-157, printed as 2(2); 80C186XL data sheet (272431-005, 2002) page 47")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-104")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 9298")]
        [Cycles(CpuLevel.Intel80486, Reg = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 33582; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpStc_F9(ref CpuState8086 cpu) => cpu.CF = true;

        // ── 0xFA / 0xFB — CLI / STI ─────────────────────────────────────

        /// <summary>
        /// <c>0xFA</c> — CLI: clear the interrupt-enable flag (mask maskable
        /// interrupts). In protected / V86 mode this is an IOPL-sensitive
        /// instruction: it raises #GP(0) when the current privilege level is
        /// not allowed to touch IF.
        /// </summary>
        /// <remarks>
        /// dosbox-x reference: CPU_CLI (cpu.cpp:756-772). The gate is
        /// <c>pmode &amp;&amp; ((!VM &amp;&amp; IOPL &lt; CPL) || (VM &amp;&amp; IOPL &lt; 3))</c>. Real
        /// mode (CPL effectively 0) always permits the clear.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-53")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-60, printed as 2(2); 80C186XL data sheet (272431-005, 2002) page 47")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-30")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Source = "80386 PRM (1986), 386INTEL.PT2 line 4029")]
        [Cycles(CpuLevel.Intel80486, Reg = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 25023; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpCli_FA(ref CpuState8086 cpu)
        {
            if (IoFlagAccessFaults(ref cpu))
            {
                // A fault: the saved CS:EIP names this instruction (V86TrapRestartTests).
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0);
                return;
            }
            cpu.IF = false;
        }

        /// <summary>
        /// <c>0xFB</c> — STI: set the interrupt-enable flag. IOPL-sensitive in
        /// protected / V86 mode exactly like <see cref="OpCli_FA"/> — raises
        /// #GP(0) when the privilege level may not modify IF. The 8086 delays
        /// the actual unmasking until after the next instruction (STI-shadow),
        /// modelled separately by the control-flow path.
        /// </summary>
        /// <remarks>dosbox-x reference: CPU_STI (cpu.cpp:756-772).</remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-66")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-159, printed as 2(2); 80C186XL data sheet (272431-005, 2002) page 47")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-106")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Source = "80386 PRM (1986), 386INTEL.PT2 line 9365")]
        [Cycles(CpuLevel.Intel80486, Reg = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 33636; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpSti_FB(ref CpuState8086 cpu)
        {
            if (IoFlagAccessFaults(ref cpu))
            {
                // A fault: the saved CS:EIP names this instruction (V86TrapRestartTests).
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0);
                return;
            }
            // Interrupts are recognized only after the NEXT instruction: "the RET
            // instruction is allowed to execute before external interrupts are
            // recognized" (i486 PRM 1992, STI, 486prm.txt lines 33646-33649). Only when IF
            // was clear: with IF already set nothing new is enabled.
            if (!cpu.IF)
            {
                cpu.InterruptInhibit = true;
            }
            cpu.IF = true;
        }

        /// <summary>
        /// True when CLI / STI must raise #GP(0) at the current privilege level:
        /// protected mode with <c>IOPL &lt; CPL</c> (non-V86) or V86 mode with
        /// <c>IOPL &lt; 3</c>. dosbox-x: CPU_CLI/CPU_STI (cpu.cpp:756-772).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <returns><c>true</c> when the IF write is not permitted.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IoFlagAccessFaults(ref CpuState8086 cpu)
        {
            if (!cpu.Pmode)
            {
                return false;
            }
            if (cpu.Vm)
            {
                return cpu.Iopl < 3;
            }
            return cpu.Iopl < CurrentCpl(ref cpu);
        }

        // ── 0xFC / 0xFD — CLD / STD ─────────────────────────────────────

        /// <summary><c>0xFC</c> — CLD: clear the direction flag (string ops increment).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-53")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-59, printed as 2(2); 80C186XL data sheet (272431-005, 2002) page 47")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-29")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 3993")]
        [Cycles(CpuLevel.Intel80486, Reg = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 24991; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpCld_FC(ref CpuState8086 cpu) => cpu.DF = false;

        /// <summary><c>0xFD</c> — STD: set the direction flag (string ops decrement).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-66")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-158, printed as 2(2); 80C186XL data sheet (272431-005, 2002) page 47")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-105")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 9330")]
        [Cycles(CpuLevel.Intel80486, Reg = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 33605; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpStd_FD(ref CpuState8086 cpu) => cpu.DF = true;

        // ── 0x9F — LAHF ─────────────────────────────────────────────────

        /// <summary>
        /// <c>0x9F</c> — LAHF: pack SF / ZF / AF / PF / CF into AH using the
        /// 8080-compatible layout (bit 7 SF, bit 6 ZF, bit 5 always 0, bit 4
        /// AF, bit 3 always 0, bit 2 PF, bit 1 always 1, bit 0 CF). Other
        /// flags (TF / IF / DF / OF) are NOT transferred. AH is the only
        /// architectural state affected; flags themselves are unchanged.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-59")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-106, printed as 4(2); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-59")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6027")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 30089; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpLahf_9F(ref CpuState8086 cpu)
        {
            byte ah = 0x02;             // bit 1 always 1 per Intel.
            if (cpu.CF) ah |= 0x01;
            if (cpu.PF) ah |= 0x04;
            if (cpu.AF) ah |= 0x10;
            if (cpu.ZF) ah |= 0x40;
            if (cpu.SF) ah |= 0x80;
            // Bits 3 and 5 stay zero.
            cpu.AX = (ushort)((cpu.AX & 0x00FF) | (ah << 8));
        }

        // ── 0x9E — SAHF ─────────────────────────────────────────────────

        /// <summary>
        /// <c>0x9E</c> — SAHF: copy AH into the low byte of FLAGS. Affects
        /// SF/ZF/AF/PF/CF only — TF/IF/DF/OF stay untouched (they live in
        /// the high byte). The reserved bits in AH (1/3/5) are not stored
        /// back to flag state.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-64")]
        [Cycles(CpuLevel.Intel80186, Reg = 3, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-147, printed as 4(3); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-96")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Source = "80386 PRM (1986), 386INTEL.PT2 line 8570")]
        [Cycles(CpuLevel.Intel80486, Reg = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 32814; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpSahf_9E(ref CpuState8086 cpu)
        {
            byte ah = (byte)(cpu.AX >> 8);
            cpu.CF = (ah & 0x01) != 0;
            cpu.PF = (ah & 0x04) != 0;
            cpu.AF = (ah & 0x10) != 0;
            cpu.ZF = (ah & 0x40) != 0;
            cpu.SF = (ah & 0x80) != 0;
        }

        // ── 0x9C — PUSHF ────────────────────────────────────────────────

        /// <summary>
        /// <c>0x9C</c> — PUSHF: push the packed 16-bit FLAGS word (with the
        /// 8086 reserved-bit baseline applied per
        /// <see cref="FlagCompute.PackFlags"/>) onto the SS:SP stack.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63")]
        [Cycles(CpuLevel.Intel80186, Reg = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-136, printed as 10(9); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-89")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 7997")]
        [Cycles(CpuLevel.Intel80486, Reg = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32211; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpPushf_9C(ref CpuState8086 cpu)
        {
            // V86 mode with IOPL != 3 → #GP(0) (dosbox CPU_PUSHF cpu.cpp:790-800).
            if (cpu.Pmode && cpu.Vm && cpu.Iopl != 3)
            {
                // A fault: the saved CS:EIP names the PUSHF (V86TrapRestartTests).
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0);
                return;
            }

            if (cpu.OperandSize == 4)
            {
                // PUSHFD pushes the full EFLAGS image with RF (bit 16) and VM
                // (bit 17) FORCED CLEAR in the pushed copy — the live flags are
                // unchanged. dosbox-x: reg_flags & 0xfcffff (cpu.cpp:797).
                uint image = FlagCompute.PackEFlags(ref cpu) & 0x00FCFFFFu;
                PushDword(ref cpu, image);
            }
            else
            {
                PushWord(ref cpu, FlagCompute.PackFlags(ref cpu));
            }
        }

        // ── 0x9D — POPF ─────────────────────────────────────────────────

        /// <summary>
        /// <c>0x9D</c> — POPF: pop a 16-bit FLAGS word from the SS:SP stack
        /// and unpack into the individual flag fields. Reserved bits in the
        /// popped value are discarded by <see cref="FlagCompute.UnpackFlags"/>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63")]
        [Cycles(CpuLevel.Intel80186, Reg = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-131, printed as 8(8); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Source = "80286 PRM (210498-005, 1987), page B-86")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 7808")]
        [Cycles(CpuLevel.Intel80486, Reg = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 31994; App E 486prm.txt line 35694 (page E-10, PDF p.822)")]
        internal static void OpPopf_9D(ref CpuState8086 cpu)
        {
            // V86 mode with IOPL != 3 → #GP(0) (dosbox CPU_POPF cpu.cpp:774-788). A fault,
            // checked before the pop: the saved CS:EIP names the POPF and the stack pointer is
            // unchanged (i486 PRM 1992, section 9.1). Until 2026-11-09 the value was popped
            // first, so ESP was 2 or 4 too high and EIP named the next instruction
            // (V86TrapRestartTests).
            if (cpu.Pmode && cpu.Vm && cpu.Iopl != 3)
            {
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0);
                return;
            }

            bool op32 = cpu.OperandSize == 4;
            uint value = op32 ? PopDword(ref cpu) : PopWord(ref cpu);

            // Privilege-narrowed write mask (dosbox CPU_POPF cpu.cpp:774-788):
            //  - start from all user+system bits;
            //  - CPL > 0 cannot change IOPL;
            //  - IOPL < CPL (non-V86) cannot change IF.
            int cpl = CurrentCpl(ref cpu);
            uint mask = FlagCompute.FMASK_ALL;
            if (cpu.Pmode && cpl > 0)
            {
                mask &= ~FlagCompute.F_IOPL;
            }
            if (cpu.Pmode && !cpu.Vm && cpu.Iopl < cpl)
            {
                mask &= ~(uint)FlagCompute.F_IF;
            }
            if (op32)
            {
                // 32-bit POPFD may write the AC flag (80486+). VIF/VIP are not
                // user-writable via POPF.
                // The ID flag (bit 21) can only be changed on a processor with CPUID, and neither
                // the 80386 nor the early i486 has one: programs flip ID to find out whether
                // CPUID exists, then run it. Until 2026-11-10 ID was writable from the 80386 on
                // (Early486Tests).
                if (cpu.Level >= (byte)CpuLevel.Intel80486) mask |= FlagCompute.F_AC;
                // The later 486 DX has CPUID, and with it a writable ID flag: "Support of this
                // instruction is indicated by the presence of a user-modifiable bit in position
                // EFLAGS.21, referred to as the EFLAGS.ID bit" (SL Enhanced Intel486 data sheet
                // addendum, 241696-002, November 1993, section 5.4.1, page 2-755).
                if (cpu.Level >= (byte)CpuLevel.Intel80486DX) mask |= FlagCompute.F_ID;
            }
            else
            {
                mask &= 0xFFFFu;
            }
            FlagCompute.SetFlagsMasked(ref cpu, value, mask);
        }
    }
}
