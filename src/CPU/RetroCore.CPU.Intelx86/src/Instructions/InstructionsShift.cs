//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Intelx86.Decode;
using RetroCore.CPU.Intelx86.CycleTiming;

namespace RetroCore.CPU.Intelx86.Instructions
{
    /// <summary>
    /// Group-2 shift / rotate instruction family for the Intel 8086 / 8088 —
    /// ROL, ROR, RCL, RCR, SHL/SAL, SHR, SAR and the undocumented SETMO
    /// sub-opcode that shares opcode space at reg=6.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage</b> (Intel 8086 Family User's Manual, Appendix A —
    /// Group 2 layout, primary-table entries <c>0xD0..0xD3</c>):
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0xD0</c> — <c>OP r/m8, 1</c> (count is the literal 1).</description></item>
    ///   <item><description><c>0xD1</c> — <c>OP r/m16, 1</c>.</description></item>
    ///   <item><description><c>0xD2</c> — <c>OP r/m8, CL</c> (count from the CL register).</description></item>
    ///   <item><description><c>0xD3</c> — <c>OP r/m16, CL</c>.</description></item>
    /// </list>
    /// <para>
    /// <b>ModR/M reg field selects the sub-op:</b>
    /// 0=ROL, 1=ROR, 2=RCL, 3=RCR, 4=SHL (= SAL), 5=SHR,
    /// 6=SETMO (undocumented on 8086 — behaves like SHL; later silicon
    /// documents reg=6 as an SHL alias), 7=SAR.
    /// </para>
    /// <para>
    /// <b>8086 quirk:</b> CL is <b>NOT</b> masked to 5 bits — the shift count
    /// is whatever CL holds (up to 255). The 80186 added the modulo-32 mask.
    /// We follow the legacy <c>InstructionSet.Shift.cs</c> verbatim and the
    /// SingleStepTests/8088 dataset enforces this behaviour.
    /// </para>
    /// <para>
    /// <b>Count == 0 quirk:</b> on real 8086 silicon a shift / rotate with
    /// count 0 leaves all flags untouched — even CF / OF. Each helper here
    /// short-circuits before touching any flag bit when the (raw) count is
    /// zero. SingleStepTests/8088 catches this.
    /// </para>
    /// <para>
    /// <b>Legacy semantic reference:</b>
    /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/ShiftRotate.cs</c> +
    /// <c>InstructionSet.Shift.cs</c>. Flag tables matched verbatim against
    /// the 8086tiny reference and the SingleStepTests/8088 dataset.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── Primary dispatch entry points ───────────────────────────────

        /// <summary><c>0xD0</c> — <c>OP r/m8, 1</c>. Sub-op from ModR/M reg field.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Mem = 15, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63 (RCL, RCR), 2-64 (ROL, ROR), 2-65 (SAL, SAR) and 2-66 (SHR), all the same; printed as 2 and 15+EA. Reg field 6 is not listed; it is measured to take the same clocks as 4 (SingleStepTests hardware recordings, a real 8088)")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Mem = 15, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-138 to 3-156 (the seven shifts and rotates), all the same, printed as 2(2) and 15(15)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 50, printed as 2/15")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Mem = 7, Source = "80286 PRM (210498-005, 1987), page B-90 (rotates) and page B-97 (shifts); printed as 2,mem=7. Reg field 6 is not listed; it is measured to take the same clocks as 4 (SingleStepTests hardware recordings, a real 80286)")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8074")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8089")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8038")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8056")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8604")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8648")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Source = "80386 PRM (1986), 386INTEL.PT2: /6 not listed (shift tables lines 8036, 8602); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Source = "i486 PRM (1992), 486prm.txt: /6 not listed (ch26 lines 32250, 32838; App E line 35342); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8617")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpShift_D0_Rm8_1(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            DispatchShiftByte(ref cpu, in m, 1u);
        }

        /// <summary><c>0xD1</c> — <c>OP r/m16, 1</c>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Mem = 15, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63 (RCL, RCR), 2-64 (ROL, ROR), 2-65 (SAL, SAR) and 2-66 (SHR), all the same; printed as 2 and 15+EA. Reg field 6 is not listed; it is measured to take the same clocks as 4 (SingleStepTests hardware recordings, a real 8088)")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Mem = 15, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-138 to 3-156 (the seven shifts and rotates), all the same, printed as 2(2) and 15(15)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 50, printed as 2/15")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Mem = 7, Source = "80286 PRM (210498-005, 1987), page B-90 (rotates) and page B-97 (shifts); printed as 2,mem=7. Reg field 6 is not listed; it is measured to take the same clocks as 4 (SingleStepTests hardware recordings, a real 80286)")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8074")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8089")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8038")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8056")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8604")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8648")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Source = "80386 PRM (1986), 386INTEL.PT2: /6 not listed (shift tables lines 8036, 8602); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Source = "i486 PRM (1992), 486prm.txt: /6 not listed (ch26 lines 32250, 32838; App E line 35342); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8617")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpShift_D1_Rm16_1(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                DispatchShiftDword(ref cpu, in m, 1u);
                return;
            }
            DispatchShiftWord(ref cpu, in m, 1u);
        }

        /// <summary><c>0xD2</c> — <c>OP r/m8, CL</c>. Count masked per silicon: full 8-bit CL on 8086/8088, 5 bits on 80186+.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Mem = 20, PerBit = 4, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63 (RCL, RCR), 2-64 (ROL, ROR), 2-65 (SAL, SAR) and 2-66 (SHR), all the same; printed as 8+4/bit and 20+EA+4/bit")]
        [Cycles(CpuLevel.Intel80186, Reg = 5, Mem = 17, PerBit = 1, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-138 to 3-156 (the seven shifts and rotates), all the same, printed as (5+1/bit) and (17+1/bit)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 50, printed as 5+n/17+n")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Mem = 8, PerBit = 1, Source = "80286 PRM (210498-005, 1987), page B-90 (rotates) and page B-97 (shifts); printed as 5,mem=8 plus 1 for each shift")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8075")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8090")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8040")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 8, Mem = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818); printed as the range 8-30, the low end is charged; printed as the range 9-31, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8058")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 8, Mem = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818); printed as the range 8-30, the low end is charged; printed as the range 9-31, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8605")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8650")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Source = "80386 PRM (1986), 386INTEL.PT2: /6 not listed (shift tables lines 8036, 8602); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Source = "i486 PRM (1992), 486prm.txt: /6 not listed (ch26 lines 32250, 32838; App E line 35342); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8619")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpShift_D2_Rm8_Cl(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            // 8086/8088 use the full 8-bit count; 80186+ mask CL to 5 bits
            // (cpu.ShiftCountMask = 0xFF or 0x1F). See CpuState8086.ShiftCountMask.
            uint count = (uint)(cpu.CX & cpu.ShiftCountMask);
            DispatchShiftByte(ref cpu, in m, count);
        }

        /// <summary><c>0xD3</c> — <c>OP r/m16, CL</c>. Count masked per silicon: full 8-bit CL on 8086/8088, 5 bits on 80186+.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Mem = 20, PerBit = 4, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63 (RCL, RCR), 2-64 (ROL, ROR), 2-65 (SAL, SAR) and 2-66 (SHR), all the same; printed as 8+4/bit and 20+EA+4/bit")]
        [Cycles(CpuLevel.Intel80186, Reg = 5, Mem = 17, PerBit = 1, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-138 to 3-156 (the seven shifts and rotates), all the same, printed as (5+1/bit) and (17+1/bit)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 50, printed as 5+n/17+n")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Mem = 8, PerBit = 1, Source = "80286 PRM (210498-005, 1987), page B-90 (rotates) and page B-97 (shifts); printed as 5,mem=8 plus 1 for each shift")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8075")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8090")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8040")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 8, Mem = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818); printed as the range 8-30, the low end is charged; printed as the range 9-31, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8058")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 8, Mem = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818); printed as the range 8-30, the low end is charged; printed as the range 9-31, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8605")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8650")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Source = "80386 PRM (1986), 386INTEL.PT2: /6 not listed (shift tables lines 8036, 8602); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Source = "i486 PRM (1992), 486prm.txt: /6 not listed (ch26 lines 32250, 32838; App E line 35342); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8619")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 3, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpShift_D3_Rm16_Cl(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            uint count = (uint)(cpu.CX & cpu.ShiftCountMask);
            if (cpu.OperandSize == 4)
            {
                DispatchShiftDword(ref cpu, in m, count);
                return;
            }
            DispatchShiftWord(ref cpu, in m, count);
        }

        // ── 80186+ shift-by-immediate (Wave 4.5b.2) ─────────────────────

        /// <summary>
        /// <c>0xC0</c> — <c>OP r/m8, imm8</c> (80186+ only).
        /// </summary>
        /// <remarks>
        /// The 80186 introduced the "shift / rotate by immediate count" forms
        /// at <c>0xC0</c> (r/m8) and <c>0xC1</c> (r/m16). On 8088 silicon these
        /// opcode bytes were RET aliases (DispatchTable wires the alias only
        /// for levels below Intel80186). The immediate count is
        /// <b>masked to 5 bits</b> per legacy <c>GetShiftCount</c> rule for
        /// imm8 (matches Intel 80186 silicon — see
        /// <c>Emulated.HW/Intel/CPU/IX86/InstructionSet.Shift.cs:31-35</c>).
        /// Sub-op dispatch (reg field 0..7) is identical to <c>0xD0..0xD3</c>.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 5, Mem = 17, PerBit = 1, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-138 to 3-156 (the seven shifts and rotates), all the same, printed as (5+1/bit) and (17+1/bit); iAPX 186 data sheet (210451-002, Dec 1982) page 50, printed as 5+n/17+n")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Mem = 8, PerBit = 1, Source = "80286 PRM (210498-005, 1987), page B-90 (rotates) and page B-97 (shifts); printed as 5,mem=8 plus 1 for each shift")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8077")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 2, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8092")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 2, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8042")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 8, Mem = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818); printed as the range 8-30, the low end is charged; printed as the range 9-31, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8060")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 8, Mem = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818); printed as the range 8-30, the low end is charged; printed as the range 9-31, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8606")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 2, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8652")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 2, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Source = "80386 PRM (1986), 386INTEL.PT2: /6 not listed (shift tables lines 8036, 8602); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Source = "i486 PRM (1992), 486prm.txt: /6 not listed (ch26 lines 32250, 32838; App E line 35342); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8621")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 2, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpShift_C0_Rm8_Imm8(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte imm = MemoryAccess.FetchByte(ref cpu);
            // 80186+ immediate shifts mask to 5 bits (legacy GetShiftCount).
            uint count = (uint)(imm & 0x1F);
            DispatchShiftByte(ref cpu, in m, count);
        }

        /// <summary>
        /// <c>0xC1</c> — <c>OP r/m16, imm8</c> (80186+ only). 16-bit counterpart
        /// to <see cref="OpShift_C0_Rm8_Imm8"/>; count masked to 5 bits.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 5, Mem = 17, PerBit = 1, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-138 to 3-156 (the seven shifts and rotates), all the same, printed as (5+1/bit) and (17+1/bit); iAPX 186 data sheet (210451-002, Dec 1982) page 50, printed as 5+n/17+n")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Mem = 8, PerBit = 1, Source = "80286 PRM (210498-005, 1987), page B-90 (rotates) and page B-97 (shifts); printed as 5,mem=8 plus 1 for each shift")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8077")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 2, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8092")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 2, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8042")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 8, Mem = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818); printed as the range 8-30, the low end is charged; printed as the range 9-31, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 9, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8060")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 8, Mem = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 32250; App E 486prm.txt line 35342 (page E-6, PDF p.818); printed as the range 8-30, the low end is charged; printed as the range 9-31, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8606")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 2, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8652")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 2, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Source = "80386 PRM (1986), 386INTEL.PT2: /6 not listed (shift tables lines 8036, 8602); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Source = "i486 PRM (1992), 486prm.txt: /6 not listed (ch26 lines 32250, 32838; App E line 35342); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 3, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8621")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 2, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32838; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpShift_C1_Rm16_Imm8(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte imm = MemoryAccess.FetchByte(ref cpu);
            uint count = (uint)(imm & 0x1F);
            if (cpu.OperandSize == 4)
            {
                DispatchShiftDword(ref cpu, in m, count);
                return;
            }
            DispatchShiftWord(ref cpu, in m, count);
        }

        // ── Sub-op dispatch ────────────────────────────────────────────

        /// <summary>
        /// Dispatch the byte-form Group-2 sub-op selected by the ModR/M reg
        /// field. reg=6 (SETMO) is the undocumented set-minus-one variant.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void DispatchShiftByte(ref CpuState8086 cpu, in DecodedModRm m, uint count)
        {
            byte v = Operand.ReadRm8(ref cpu, in m);
            byte r;
            switch (m.Reg)
            {
                case 0: r = Rol8(ref cpu, v, count); break;
                case 1: r = Ror8(ref cpu, v, count); break;
                case 2: r = Rcl8(ref cpu, v, count); break;
                case 3: r = Rcr8(ref cpu, v, count); break;
                case 4: r = Shl8(ref cpu, v, count); break;
                case 5: r = Shr8(ref cpu, v, count); break;
                case 6:
                    // reg=6 splits by silicon (cpu.ShiftReg6IsSal, latched per
                    // CpuLevel): on 80186+ it is SAL — an exact alias of SHL
                    // (reg=4); on 8086 / 8088 it is the undocumented SETMO /
                    // SETMOC. Verified against SingleStepTests/80286 (C0.6 / D0.6
                    // / D2.6 etc.) and SingleStepTests/8088 (SETMO path).
                    if (cpu.ShiftReg6IsSal)
                    {
                        r = Shl8(ref cpu, v, count);
                        break;
                    }
                    // SETMO (D0/D1, count==1 always) / SETMOC (D2/D3/C0, count==CL or imm8) —
                    // undocumented 8088 opcode. When count==0 it is a complete NO-OP:
                    // operand AND flags unchanged. When count!=0 it sets the operand to
                    // 0xFF and flags as if OR r/m, 0xFF (CF=0, OF=0, SF=1, ZF=0,
                    // PF=set, AF=0). Verified against SingleStepTests/8088: the
                    // count==0 case appears on D2.6 / D3.6 (CL==0) and was
                    // previously broken — the unconditional write produced 76 of
                    // 78 failures on those two opcodes.
                    if (count == 0) return;
                    r = 0xFF;
                    cpu.CF = false;
                    cpu.OF = false;
                    cpu.SF = true;
                    cpu.ZF = false;
                    cpu.AF = false;
                    cpu.PF = FlagCompute.ParityLut[0xFF];
                    break;
                default: /* 7 */ r = Sar8(ref cpu, v, count); break;
            }
            Operand.WriteRm8(ref cpu, in m, r);
        }

        /// <summary>
        /// Dword counterpart to <see cref="DispatchShiftWord"/> (32-bit operand
        /// size, 80386+). reg=6 is SAL (= SHL) — the 8086/8088 SETMO path never
        /// applies here because a 32-bit operand size only exists on 80386+.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void DispatchShiftDword(ref CpuState8086 cpu, in DecodedModRm m, uint count)
        {
            uint v = Operand.ReadRm32(ref cpu, in m);
            uint r;
            switch (m.Reg)
            {
                case 0: r = Rol32(ref cpu, v, count); break;
                case 1: r = Ror32(ref cpu, v, count); break;
                case 2: r = Rcl32(ref cpu, v, count); break;
                case 3: r = Rcr32(ref cpu, v, count); break;
                case 4: r = Shl32(ref cpu, v, count); break;
                case 5: r = Shr32(ref cpu, v, count); break;
                case 6: r = Shl32(ref cpu, v, count); break;   // SAL = SHL (80386 has ShiftReg6IsSal)
                default: /* 7 */ r = Sar32(ref cpu, v, count); break;
            }
            Operand.WriteRm32(ref cpu, in m, r);
        }

        /// <summary>Word counterpart to <see cref="DispatchShiftByte"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void DispatchShiftWord(ref CpuState8086 cpu, in DecodedModRm m, uint count)
        {
            ushort v = Operand.ReadRm16(ref cpu, in m);
            ushort r;
            switch (m.Reg)
            {
                case 0: r = Rol16(ref cpu, v, count); break;
                case 1: r = Ror16(ref cpu, v, count); break;
                case 2: r = Rcl16(ref cpu, v, count); break;
                case 3: r = Rcr16(ref cpu, v, count); break;
                case 4: r = Shl16(ref cpu, v, count); break;
                case 5: r = Shr16(ref cpu, v, count); break;
                case 6:
                    // reg=6 splits by silicon (see DispatchShiftByte): SAL (= SHL)
                    // on 80186+, SETMO / SETMOC on 8086 / 8088.
                    if (cpu.ShiftReg6IsSal)
                    {
                        r = Shl16(ref cpu, v, count);
                        break;
                    }
                    // SETMO/SETMOC 16-bit — see byte-form notes above. Count==0 is a no-op.
                    if (count == 0) return;
                    r = 0xFFFF;
                    cpu.CF = false;
                    cpu.OF = false;
                    cpu.SF = true;
                    cpu.ZF = false;
                    cpu.AF = false;
                    cpu.PF = FlagCompute.ParityLut[0xFF];
                    break;
                default: /* 7 */ r = Sar16(ref cpu, v, count); break;
            }
            Operand.WriteRm16(ref cpu, in m, r);
        }

        // ── ROL ─────────────────────────────────────────────────────────

        /// <summary>Rotate-left 8-bit. CF = bit0 of result; OF = bit7 XOR CF (count!=0).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte Rol8(ref CpuState8086 cpu, byte value, uint count)
        {
            if (count == 0) return value;
            uint c = count & 0x07u;
            byte r = c == 0 ? value : (byte)((value << (int)c) | (value >> (8 - (int)c)));
            cpu.CF = (r & 0x01) != 0;
            cpu.OF = ((r & 0x80) != 0) != cpu.CF;
            return r;
        }

        /// <summary>Rotate-left 16-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort Rol16(ref CpuState8086 cpu, ushort value, uint count)
        {
            if (count == 0) return value;
            uint c = count & 0x0Fu;
            ushort r = c == 0 ? value : (ushort)((value << (int)c) | (value >> (16 - (int)c)));
            cpu.CF = (r & 0x0001) != 0;
            cpu.OF = ((r & 0x8000) != 0) != cpu.CF;
            return r;
        }

        // ── ROR ─────────────────────────────────────────────────────────

        /// <summary>Rotate-right 8-bit. CF = bit7 of result (which came from bit0); OF = bit7 XOR bit6.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte Ror8(ref CpuState8086 cpu, byte value, uint count)
        {
            if (count == 0) return value;
            uint c = count & 0x07u;
            byte r = c == 0 ? value : (byte)((value >> (int)c) | (value << (8 - (int)c)));
            cpu.CF = (r & 0x80) != 0;
            cpu.OF = ((r & 0x80) != 0) != ((r & 0x40) != 0);
            return r;
        }

        /// <summary>Rotate-right 16-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort Ror16(ref CpuState8086 cpu, ushort value, uint count)
        {
            if (count == 0) return value;
            uint c = count & 0x0Fu;
            ushort r = c == 0 ? value : (ushort)((value >> (int)c) | (value << (16 - (int)c)));
            cpu.CF = (r & 0x8000) != 0;
            cpu.OF = ((r & 0x8000) != 0) != ((r & 0x4000) != 0);
            return r;
        }

        // ── RCL — rotate-left through carry (9-bit / 17-bit cycle) ──────

        /// <summary>Rotate-left through carry 8-bit. 9-bit rotation cycle.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte Rcl8(ref CpuState8086 cpu, byte value, uint count)
        {
            if (count == 0) return value;
            uint c = count % 9u;
            for (uint i = 0; i < c; i++)
            {
                bool old = cpu.CF;
                cpu.CF = (value & 0x80) != 0;
                value = (byte)((value << 1) | (old ? 1 : 0));
            }
            cpu.OF = ((value & 0x80) != 0) != cpu.CF;
            return value;
        }

        /// <summary>Rotate-left through carry 16-bit. 17-bit rotation cycle.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort Rcl16(ref CpuState8086 cpu, ushort value, uint count)
        {
            if (count == 0) return value;
            uint c = count % 17u;
            for (uint i = 0; i < c; i++)
            {
                bool old = cpu.CF;
                cpu.CF = (value & 0x8000) != 0;
                value = (ushort)((value << 1) | (old ? 1 : 0));
            }
            cpu.OF = ((value & 0x8000) != 0) != cpu.CF;
            return value;
        }

        // ── RCR — rotate-right through carry ────────────────────────────

        /// <summary>Rotate-right through carry 8-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte Rcr8(ref CpuState8086 cpu, byte value, uint count)
        {
            if (count == 0) return value;
            uint c = count % 9u;
            for (uint i = 0; i < c; i++)
            {
                bool old = cpu.CF;
                cpu.CF = (value & 0x01) != 0;
                value = (byte)((value >> 1) | (old ? 0x80 : 0));
            }
            cpu.OF = ((value & 0x80) != 0) != ((value & 0x40) != 0);
            return value;
        }

        /// <summary>Rotate-right through carry 16-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort Rcr16(ref CpuState8086 cpu, ushort value, uint count)
        {
            if (count == 0) return value;
            uint c = count % 17u;
            for (uint i = 0; i < c; i++)
            {
                bool old = cpu.CF;
                cpu.CF = (value & 0x0001) != 0;
                value = (ushort)((value >> 1) | (old ? 0x8000 : 0));
            }
            cpu.OF = ((value & 0x8000) != 0) != ((value & 0x4000) != 0);
            return value;
        }

        // ── SHL / SAL ───────────────────────────────────────────────────

        /// <summary>Shift-left logical / arithmetic 8-bit. SF/ZF/PF from result, CF = last bit shifted out of MSB.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte Shl8(ref CpuState8086 cpu, byte value, uint count)
        {
            if (count == 0) return value;
            byte original = value;
            byte r = count >= 8 ? (byte)0 : (byte)(value << (int)count);
            // CF = last bit shifted out of MSB (bit 7 of original << (count-1)).
            if (count <= 8)
            {
                cpu.CF = ((original << (int)(count - 1)) & 0x80) != 0;
            }
            else
            {
                cpu.CF = CarryOfWholeTurns(in cpu, count) && (original & 0x01) != 0;
            }
            // RCA 2026-05-17: SHL AF = bit 3 of original for count==1 only
            // (real-silicon behaviour per AMD D8088 trace -- Intel spec marks
            // AF as undefined, but the bit-3->bit-4 carry on the SINGLE left
            // shift sets AF in hardware). For count > 1 the 8088 silicon
            // CLEARS AF -- SingleStepTests/8088 D2.4 failures (~50%) traced
            // 2026-05-18 to AF differing between count=1 and count>1.
            // Legacy reference: Emulated.HW/Intel/CPU/IX86/InstructionSet.Shift.cs:542.
            cpu.AF = count == 1 && (original & 0x08) != 0;
            // OF = MSB-of-result XOR CF, for ALL counts.
            cpu.OF = ((r & 0x80) != 0) != cpu.CF;
            FlagCompute.SetSzp8(ref cpu, r);
            return r;
        }

        /// <summary>Shift-left logical / arithmetic 16-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort Shl16(ref CpuState8086 cpu, ushort value, uint count)
        {
            if (count == 0) return value;
            ushort original = value;
            ushort r = count >= 16 ? (ushort)0 : (ushort)(value << (int)count);
            if (count <= 16)
            {
                cpu.CF = ((original << (int)(count - 1)) & 0x8000) != 0;
            }
            else
            {
                cpu.CF = false;
            }
            // RCA 2026-05-18: see Shl8 -- AF = bit3 only for count==1.
            cpu.AF = count == 1 && (original & 0x0008) != 0;
            cpu.OF = ((r & 0x8000) != 0) != cpu.CF;
            FlagCompute.SetSzp16(ref cpu, r);
            return r;
        }

        // ── SHR ─────────────────────────────────────────────────────────

        /// <summary>
        /// True when a byte shifted more than 8 places leaves the carry of an 8-place shift: 16 and 24
        /// places on the 80386 and later.
        /// </summary>
        /// <remarks>
        /// Measured on an 80386EX (SingleStepTests/80386, files C0 and D2); on the 8088 and the 80286 the
        /// carry is 0. The 80486 is taken to do as the 80386, not measured.
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="count">The count, more than 8.</param>
        /// <returns>
        /// True when the carry is that of 8 places.
        /// </returns>
        private static bool CarryOfWholeTurns(in CpuState8086 cpu, uint count)
        {
            return (count & 7) == 0 && cpu.Level >= (byte)CpuLevel.Intel80386;
        }

        /// <summary>Shift-right logical 8-bit. CF = last bit out of LSB; OF (count=1) = MSB of original.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte Shr8(ref CpuState8086 cpu, byte value, uint count)
        {
            if (count == 0) return value;
            byte original = value;
            byte r = count >= 8 ? (byte)0 : (byte)(value >> (int)count);
            if (count <= 8)
            {
                cpu.CF = ((original >> (int)(count - 1)) & 1) != 0;
            }
            else
            {
                cpu.CF = CarryOfWholeTurns(in cpu, count) && (original & 0x80) != 0;
            }
            // RCA 2026-05-17: SHL/SHR/SAR clear AF per 8088 silicon trace
            // (Intel spec says undefined; SingleStepTests/8088 always shows
            // AF=0). Legacy clears it too (ShiftRotate.cs:335 / 353).
            cpu.AF = false;
            // OF: count=1 → MSB of original; count>1 → cleared (per legacy + 8086tiny).
            if (count == 1) cpu.OF = (original & 0x80) != 0;
            else cpu.OF = false;
            FlagCompute.SetSzp8(ref cpu, r);
            return r;
        }

        /// <summary>Shift-right logical 16-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort Shr16(ref CpuState8086 cpu, ushort value, uint count)
        {
            if (count == 0) return value;
            ushort original = value;
            ushort r = count >= 16 ? (ushort)0 : (ushort)(value >> (int)count);
            if (count <= 16)
            {
                cpu.CF = ((original >> (int)(count - 1)) & 1) != 0;
            }
            else
            {
                cpu.CF = false;
            }
            // RCA 2026-05-17: SHL/SHR/SAR clear AF per 8088 silicon trace
            // (Intel spec says undefined; SingleStepTests/8088 always shows
            // AF=0). Legacy clears it too (ShiftRotate.cs:335 / 353).
            cpu.AF = false;
            if (count == 1) cpu.OF = (original & 0x8000) != 0;
            else cpu.OF = false;
            FlagCompute.SetSzp16(ref cpu, r);
            return r;
        }

        // ── SAR — arithmetic right shift preserves sign ─────────────────

        /// <summary>Shift-right arithmetic 8-bit. CF = last bit out of LSB; OF always 0 for count=1.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte Sar8(ref CpuState8086 cpu, byte value, uint count)
        {
            if (count == 0) return value;
            byte original = value;
            byte r;
            if (count >= 8)
            {
                r = (byte)((original & 0x80) != 0 ? 0xFF : 0x00);
            }
            else
            {
                r = (byte)((sbyte)value >> (int)count);
            }
            if (count <= 8)
            {
                cpu.CF = ((original >> (int)(count - 1)) & 1) != 0;
            }
            else
            {
                // SAR with count >= 8: CF = sign bit of original.
                cpu.CF = (original & 0x80) != 0;
            }
            // RCA 2026-05-17: SHL/SHR/SAR clear AF per 8088 silicon trace
            // (Intel spec says undefined; SingleStepTests/8088 always shows
            // AF=0). Legacy clears it too (ShiftRotate.cs:335 / 353).
            cpu.AF = false;
            // OF cleared on count=1 (arithmetic shift never overflows that way);
            // also cleared on count>1 per legacy.
            cpu.OF = false;
            FlagCompute.SetSzp8(ref cpu, r);
            return r;
        }

        /// <summary>Shift-right arithmetic 16-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort Sar16(ref CpuState8086 cpu, ushort value, uint count)
        {
            if (count == 0) return value;
            ushort original = value;
            ushort r;
            if (count >= 16)
            {
                r = (ushort)((original & 0x8000) != 0 ? 0xFFFF : 0x0000);
            }
            else
            {
                r = (ushort)((short)value >> (int)count);
            }
            if (count <= 16)
            {
                cpu.CF = ((original >> (int)(count - 1)) & 1) != 0;
            }
            else
            {
                cpu.CF = (original & 0x8000) != 0;
            }
            // RCA 2026-05-17: SHL/SHR/SAR clear AF per 8088 silicon trace
            // (Intel spec says undefined; SingleStepTests/8088 always shows
            // AF=0). Legacy clears it too (ShiftRotate.cs:335 / 353).
            cpu.AF = false;
            cpu.OF = false;
            FlagCompute.SetSzp16(ref cpu, r);
            return r;
        }

        // ── 32-bit shift / rotate (80386+, OperandSize==4) ──────────────
        //
        // Mirror the 16-bit helpers with a 32-bit width. The shift count is
        // already masked to 5 bits (0..31) by the caller, so the >= 32 guards
        // are defensive only. SF/ZF (and PF over the low byte) come from the
        // 32-bit result via FlagCompute.SetSzp32.

        /// <summary>Rotate-left 32-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Rol32(ref CpuState8086 cpu, uint value, uint count)
        {
            if (count == 0) return value;
            int c = (int)(count & 0x1Fu);
            uint r = c == 0 ? value : (value << c) | (value >> (32 - c));
            cpu.CF = (r & 0x1u) != 0;
            cpu.OF = ((r & 0x80000000u) != 0) != cpu.CF;
            return r;
        }

        /// <summary>Rotate-right 32-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Ror32(ref CpuState8086 cpu, uint value, uint count)
        {
            if (count == 0) return value;
            int c = (int)(count & 0x1Fu);
            uint r = c == 0 ? value : (value >> c) | (value << (32 - c));
            cpu.CF = (r & 0x80000000u) != 0;
            cpu.OF = ((r & 0x80000000u) != 0) != ((r & 0x40000000u) != 0);
            return r;
        }

        /// <summary>Rotate-left through carry 32-bit (33-bit rotation cycle).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Rcl32(ref CpuState8086 cpu, uint value, uint count)
        {
            if (count == 0) return value;
            uint c = count % 33u;
            for (uint i = 0; i < c; i++)
            {
                bool old = cpu.CF;
                cpu.CF = (value & 0x80000000u) != 0;
                value = (value << 1) | (old ? 1u : 0u);
            }
            cpu.OF = ((value & 0x80000000u) != 0) != cpu.CF;
            return value;
        }

        /// <summary>Rotate-right through carry 32-bit (33-bit rotation cycle).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Rcr32(ref CpuState8086 cpu, uint value, uint count)
        {
            if (count == 0) return value;
            uint c = count % 33u;
            for (uint i = 0; i < c; i++)
            {
                bool old = cpu.CF;
                cpu.CF = (value & 0x1u) != 0;
                value = (value >> 1) | (old ? 0x80000000u : 0u);
            }
            cpu.OF = ((value & 0x80000000u) != 0) != ((value & 0x40000000u) != 0);
            return value;
        }

        /// <summary>Shift-left logical / arithmetic 32-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Shl32(ref CpuState8086 cpu, uint value, uint count)
        {
            if (count == 0) return value;
            uint original = value;
            uint r = count >= 32 ? 0u : (value << (int)count);
            cpu.CF = count <= 32 && ((original << (int)(count - 1)) & 0x80000000u) != 0;
            cpu.AF = count == 1 && (original & 0x08u) != 0;
            cpu.OF = ((r & 0x80000000u) != 0) != cpu.CF;
            FlagCompute.SetSzp32(ref cpu, r);
            return r;
        }

        /// <summary>Shift-right logical 32-bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Shr32(ref CpuState8086 cpu, uint value, uint count)
        {
            if (count == 0) return value;
            uint original = value;
            uint r = count >= 32 ? 0u : (value >> (int)count);
            cpu.CF = count <= 32 && ((original >> (int)(count - 1)) & 1u) != 0;
            cpu.AF = false;
            cpu.OF = count == 1 && (original & 0x80000000u) != 0;
            FlagCompute.SetSzp32(ref cpu, r);
            return r;
        }

        /// <summary>Shift-right arithmetic 32-bit (sign-preserving).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Sar32(ref CpuState8086 cpu, uint value, uint count)
        {
            if (count == 0) return value;
            uint original = value;
            uint r = count >= 32
                ? ((original & 0x80000000u) != 0 ? 0xFFFFFFFFu : 0u)
                : (uint)((int)value >> (int)count);
            cpu.CF = count <= 32
                ? ((original >> (int)(count - 1)) & 1u) != 0
                : (original & 0x80000000u) != 0;
            cpu.AF = false;
            cpu.OF = false;
            FlagCompute.SetSzp32(ref cpu, r);
            return r;
        }
    }
}
