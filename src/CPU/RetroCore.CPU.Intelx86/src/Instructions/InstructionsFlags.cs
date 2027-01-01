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
        /// 80386 Programmer's Reference Manual (1986), CLI: "#GP(0) if the current privilege level
        /// is greater (has less privilege) than the IOPL in the flags register", in virtual-8086
        /// mode "#GP(0) as for Protected Mode" (the level there is 3), in real mode no exception.
        /// The gate is
        /// <c>pmode &amp;&amp; ((!VM &amp;&amp; IOPL &lt; CPL) || (VM &amp;&amp; IOPL &lt; 3))</c>.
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
        /// <remarks>
        /// 80386 Programmer's Reference Manual (1986), STI: "#GP(0) if the current privilege level is
        /// greater (has less privilege) than the I/O privilege level". In virtual-8086 mode STI is one
        /// of the instructions that trap when IOPL is below 3 (i486 Programmer's Reference Manual
        /// (1992), section 23.4, pages 23-8 and 23-9).
        /// </remarks>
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
        /// <c>IOPL &lt; 3</c> (i486 Programmer's Reference Manual (1992), sections 8.3.1 and 23.4).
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
            // V86 mode with IOPL != 3 → #GP(0): "fault if the I/O privilege level is less than 3,
            // to permit emulation" (i486 PRM 1992, PUSHF, page 26-240).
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
                // unchanged. RF: "the RF flag reads as clear" (i486 PRM 1992, section 3.8.2,
                // PUSHFD). NOT FROM A DOCUMENT: that VM reads as clear too; the PUSHFD pages of the
                // 80386 and i486 manuals do not say it.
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
            // V86 mode with IOPL != 3 → #GP(0) (i486 PRM 1992, section 23.4, page 23-9). A fault,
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

            // Which flags this program may change here: IOPL only at privilege level 0, IF only at a
            // level IOPL allows. The others keep their value, with no exception (i486 PRM 1992,
            // POPF/POPFD, page 26-235).
            uint mask = FlagCompute.ChangeableFlags(in cpu, CurrentCpl(ref cpu), op32);

            FlagCompute.SetFlagsMasked(ref cpu, value, mask);
        }
    }
}
