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
    /// Logical instruction family for the Intel 8086 / 8088 — AND, OR, XOR,
    /// NOT, TEST, and the unary Group-3 subset (TEST imm + NOT + NEG) that
    /// shares opcode space with MUL / IMUL / DIV / IDIV (those land in Phase
    /// 4).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage:</b>
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0x20..0x25</c> — AND, six-variant.</description></item>
    ///   <item><description><c>0x08..0x0D</c> — OR, six-variant.</description></item>
    ///   <item><description><c>0x30..0x35</c> — XOR, six-variant.</description></item>
    ///   <item><description><c>0x84 / 0x85</c> — TEST r/m, r byte / word — performs AND-style flag-set without writeback.</description></item>
    ///   <item><description><c>0xA8 / 0xA9</c> — TEST AL/AX, imm.</description></item>
    ///   <item><description><c>0xF6 / 0xF7</c> — Group 3 (partial here): reg=0 TEST <c>r/m, imm</c>, reg=2 NOT, reg=3 NEG. reg=4..7 (MUL / IMUL / DIV / IDIV) are Phase 4.</description></item>
    /// </list>
    /// <para>
    /// <b>Flag effects:</b> AND / OR / XOR / TEST clear CF and OF, compute SF
    /// / ZF / PF from the result, and leave AF undefined (silicon-observed —
    /// the legacy preserves AF, matching the SingleStepTests/8088 dataset).
    /// NOT touches <b>no flags</b> — the legacy <c>NOT.cs</c> is explicit on
    /// this. NEG computes flags per <see cref="FlagCompute.Neg8"/> /
    /// <see cref="FlagCompute.Neg16"/>.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── 0x20..0x25 — AND ────────────────────────────────────────────

        /// <summary><c>0x20</c> — AND r/m8, r8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 3018")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23882 (AND table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAnd_20_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            byte r = (byte)(dst & src);
            FlagCompute.Logical8(ref cpu, r);
            Operand.WriteRm8(ref cpu, in m, r);
        }

        /// <summary><c>0x21</c> — AND r/m16, r16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 3019")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23882 (AND table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAnd_21_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint r32 = Operand.ReadRm32(ref cpu, in m) & Operand.ReadReg32(in cpu, m.Reg);
                FlagCompute.Logical32(ref cpu, r32);
                Operand.WriteRm32(ref cpu, in m, r32);
                return;
            }
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            ushort r = (ushort)(dst & src);
            FlagCompute.Logical16(ref cpu, r);
            Operand.WriteRm16(ref cpu, in m, r);
        }

        /// <summary><c>0x22</c> — AND r8, r/m8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 3021")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 23882 (AND table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAnd_22_RRm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadReg8(in cpu, m.Reg);
            byte src = Operand.ReadRm8(ref cpu, in m);
            byte r = (byte)(dst & src);
            FlagCompute.Logical8(ref cpu, r);
            Operand.WriteReg8(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x23</c> — AND r16, r/m16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 3022")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 23882 (AND table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAnd_23_RRm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint r32 = Operand.ReadReg32(in cpu, m.Reg) & Operand.ReadRm32(ref cpu, in m);
                FlagCompute.Logical32(ref cpu, r32);
                Operand.WriteReg32(ref cpu, m.Reg, r32);
                return;
            }
            ushort dst = Operand.ReadReg16(in cpu, m.Reg);
            ushort src = Operand.ReadRm16(ref cpu, in m);
            ushort r = (ushort)(dst & src);
            FlagCompute.Logical16(ref cpu, r);
            Operand.WriteReg16(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x24</c> — AND AL, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 3008")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 23882 (AND table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAnd_24_AlImm(ref CpuState8086 cpu)
        {
            byte imm = MemoryAccess.FetchByte(ref cpu);
            byte al = (byte)(cpu.AX & 0xFF);
            byte r = (byte)(al & imm);
            FlagCompute.Logical8(ref cpu, r);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | r);
        }

        /// <summary><c>0x25</c> — AND AX, imm16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 3009")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 23882 (AND table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAnd_25_AxImm(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                uint r32 = cpu.EAX & MemoryAccess.FetchDword(ref cpu);
                FlagCompute.Logical32(ref cpu, r32);
                cpu.EAX = r32;
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            ushort r = (ushort)(cpu.AX & imm);
            FlagCompute.Logical16(ref cpu, r);
            cpu.AX = r;
        }

        // ── 0x08..0x0D — OR ─────────────────────────────────────────────

        /// <summary><c>0x08</c> — OR r/m8, r8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 7412")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31512 (OR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpOr_08_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            byte r = (byte)(dst | src);
            FlagCompute.Logical8(ref cpu, r);
            Operand.WriteRm8(ref cpu, in m, r);
        }

        /// <summary><c>0x09</c> — OR r/m16, r16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 7413")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31512 (OR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpOr_09_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint r32 = Operand.ReadRm32(ref cpu, in m) | Operand.ReadReg32(in cpu, m.Reg);
                FlagCompute.Logical32(ref cpu, r32);
                Operand.WriteRm32(ref cpu, in m, r32);
                return;
            }
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            ushort r = (ushort)(dst | src);
            FlagCompute.Logical16(ref cpu, r);
            Operand.WriteRm16(ref cpu, in m, r);
        }

        /// <summary><c>0x0A</c> — OR r8, r/m8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 7415")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 31512 (OR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpOr_0A_RRm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadReg8(in cpu, m.Reg);
            byte src = Operand.ReadRm8(ref cpu, in m);
            byte r = (byte)(dst | src);
            FlagCompute.Logical8(ref cpu, r);
            Operand.WriteReg8(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x0B</c> — OR r16, r/m16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 7416")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 31512 (OR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpOr_0B_RRm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint r32 = Operand.ReadReg32(in cpu, m.Reg) | Operand.ReadRm32(ref cpu, in m);
                FlagCompute.Logical32(ref cpu, r32);
                Operand.WriteReg32(ref cpu, m.Reg, r32);
                return;
            }
            ushort dst = Operand.ReadReg16(in cpu, m.Reg);
            ushort src = Operand.ReadRm16(ref cpu, in m);
            ushort r = (ushort)(dst | src);
            FlagCompute.Logical16(ref cpu, r);
            Operand.WriteReg16(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x0C</c> — OR AL, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7402")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 31512 (OR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpOr_0C_AlImm(ref CpuState8086 cpu)
        {
            byte imm = MemoryAccess.FetchByte(ref cpu);
            byte al = (byte)(cpu.AX & 0xFF);
            byte r = (byte)(al | imm);
            FlagCompute.Logical8(ref cpu, r);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | r);
        }

        /// <summary><c>0x0D</c> — OR AX, imm16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7403")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 31512 (OR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpOr_0D_AxImm(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                uint r32 = cpu.EAX | MemoryAccess.FetchDword(ref cpu);
                FlagCompute.Logical32(ref cpu, r32);
                cpu.EAX = r32;
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            ushort r = (ushort)(cpu.AX | imm);
            FlagCompute.Logical16(ref cpu, r);
            cpu.AX = r;
        }

        // ── 0x30..0x35 — XOR ────────────────────────────────────────────

        /// <summary><c>0x30</c> — XOR r/m8, r8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 9873")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 34266 (XOR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpXor_30_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            byte r = (byte)(dst ^ src);
            FlagCompute.Logical8(ref cpu, r);
            Operand.WriteRm8(ref cpu, in m, r);
        }

        /// <summary><c>0x31</c> — XOR r/m16, r16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 9875")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 34266 (XOR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpXor_31_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint r32 = Operand.ReadRm32(ref cpu, in m) ^ Operand.ReadReg32(in cpu, m.Reg);
                FlagCompute.Logical32(ref cpu, r32);
                Operand.WriteRm32(ref cpu, in m, r32);
                return;
            }
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            ushort r = (ushort)(dst ^ src);
            FlagCompute.Logical16(ref cpu, r);
            Operand.WriteRm16(ref cpu, in m, r);
        }

        /// <summary><c>0x32</c> — XOR r8, r/m8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9879")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 34266 (XOR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpXor_32_RRm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadReg8(in cpu, m.Reg);
            byte src = Operand.ReadRm8(ref cpu, in m);
            byte r = (byte)(dst ^ src);
            FlagCompute.Logical8(ref cpu, r);
            Operand.WriteReg8(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x33</c> — XOR r16, r/m16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9881")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 34266 (XOR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpXor_33_RRm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint r32 = Operand.ReadReg32(in cpu, m.Reg) ^ Operand.ReadRm32(ref cpu, in m);
                FlagCompute.Logical32(ref cpu, r32);
                Operand.WriteReg32(ref cpu, m.Reg, r32);
                return;
            }
            ushort dst = Operand.ReadReg16(in cpu, m.Reg);
            ushort src = Operand.ReadRm16(ref cpu, in m);
            ushort r = (ushort)(dst ^ src);
            FlagCompute.Logical16(ref cpu, r);
            Operand.WriteReg16(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x34</c> — XOR AL, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 9860")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 34266 (XOR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpXor_34_AlImm(ref CpuState8086 cpu)
        {
            byte imm = MemoryAccess.FetchByte(ref cpu);
            byte al = (byte)(cpu.AX & 0xFF);
            byte r = (byte)(al ^ imm);
            FlagCompute.Logical8(ref cpu, r);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | r);
        }

        /// <summary><c>0x35</c> — XOR AX, imm16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 9861")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 34266 (XOR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpXor_35_AxImm(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                uint r32 = cpu.EAX ^ MemoryAccess.FetchDword(ref cpu);
                FlagCompute.Logical32(ref cpu, r32);
                cpu.EAX = r32;
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            ushort r = (ushort)(cpu.AX ^ imm);
            FlagCompute.Logical16(ref cpu, r);
            cpu.AX = r;
        }

        // ── 0x84 / 0x85 — TEST r/m, r ───────────────────────────────────

        /// <summary><c>0x84</c> — TEST r/m8, r8. AND-style flag-set; no writeback.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 9609")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 33883 (TEST table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpTest_84_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            byte r = (byte)(dst & src);
            FlagCompute.Logical8(ref cpu, r);
        }

        /// <summary><c>0x85</c> — TEST r/m16, r16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 9610")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 33883 (TEST table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpTest_85_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint r32 = Operand.ReadRm32(ref cpu, in m) & Operand.ReadReg32(in cpu, m.Reg);
                FlagCompute.Logical32(ref cpu, r32);
                return;
            }
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            ushort r = (ushort)(dst & src);
            FlagCompute.Logical16(ref cpu, r);
        }

        // ── 0xA8 / 0xA9 — TEST AL/AX, imm ───────────────────────────────

        /// <summary><c>0xA8</c> — TEST AL, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 9603")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 33883 (TEST table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpTest_A8_AlImm(ref CpuState8086 cpu)
        {
            byte imm = MemoryAccess.FetchByte(ref cpu);
            byte al = (byte)(cpu.AX & 0xFF);
            FlagCompute.Logical8(ref cpu, (byte)(al & imm));
        }

        /// <summary><c>0xA9</c> — TEST AX, imm16.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 9604")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 33883 (TEST table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpTest_A9_AxImm(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                uint imm32 = MemoryAccess.FetchDword(ref cpu);
                FlagCompute.Logical32(ref cpu, cpu.EAX & imm32);
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            FlagCompute.Logical16(ref cpu, (ushort)(cpu.AX & imm));
        }

        // ── Group 3 — 0xF6 / 0xF7 — TEST imm + NOT + NEG (+ Phase 4 mul/div) ──

        /// <summary>
        /// <c>0xF6</c> — Group 3 byte dispatch: reg=0 TEST <c>r/m8, imm8</c>,
        /// reg=2 NOT, reg=3 NEG. reg=1 is an alias for reg=0 on real silicon
        /// (Intel encoded it as reserved but the decoder permits it). reg=4..7
        /// (MUL / IMUL / DIV / IDIV) are Phase 4; for now logged.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU and ModR/M reg field (SubOp; see CyclesAttribute): Reg = register operand, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, SubOp = 0, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 1, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 2, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 3, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 4, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 5, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 6, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 7, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 0, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 1, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 2, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 3, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 4, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 5, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 6, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 7, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 0, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 1, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 2, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 3, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 4, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 5, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 6, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 7, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 2, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 9606")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 33883 (TEST table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Source = "80386 PRM (1986), 386INTEL.PT2: /1 not listed (TEST table line 9601); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Source = "i486 PRM (1992), 486prm.txt: /1 not listed (ch26 line 33883, App E line 35186); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 7363")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31471 (NOT table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 7287")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31399 (NEG table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 9, Mem = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 7209; printed as the range 9-14, the low end is charged; printed as the range 12-17, the low end is charged")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 13, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 31319; App E 486prm.txt line 35265 (page E-5, PDF p.817); printed as the range 13-18, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 9, Mem = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 4760; printed as the range 9-14, the low end is charged; printed as the range 12-17, the low end is charged")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 13, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 28578; App E 486prm.txt line 35265 (page E-5, PDF p.817); printed as the range 13-18, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Reg = 14, Mem = 17, Source = "80386 PRM (1986), 386INTEL.PT2 line 4507")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Reg = 16, Mem = 16, Source = "i486 PRM (1992), ch26 486prm.txt line 25581; App E 486prm.txt line 35265 (page E-5, PDF p.817)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 19, Mem = 19, Source = "80386 PRM (1986), 386INTEL.PT2 line 4689")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 19, Mem = 20, Source = "i486 PRM (1992), ch26 486prm.txt line 28494; App E 486prm.txt line 35265 (page E-5, PDF p.817) and App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpGroup3_F6_Rm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            switch (m.Reg)
            {
                case 0:
                case 1:
                    {
                        // TEST r/m8, imm8 — flag-set only, no writeback.
                        byte imm = MemoryAccess.FetchByte(ref cpu);
                        byte dst = Operand.ReadRm8(ref cpu, in m);
                        FlagCompute.Logical8(ref cpu, (byte)(dst & imm));
                        break;
                    }
                case 2:
                    {
                        // NOT r/m8 — bitwise complement; NO FLAG EFFECTS (legacy NOT.cs).
                        byte v = Operand.ReadRm8(ref cpu, in m);
                        Operand.WriteRm8(ref cpu, in m, (byte)~v);
                        break;
                    }
                case 3:
                    {
                        // NEG r/m8 — uses the FlagCompute helper.
                        byte v = Operand.ReadRm8(ref cpu, in m);
                        byte r = FlagCompute.Neg8(ref cpu, v);
                        Operand.WriteRm8(ref cpu, in m, r);
                        break;
                    }
                case 4:
                case 5:
                case 6:
                case 7:
                    // MUL / IMUL / DIV / IDIV — handlers live in InstructionsMulDiv.cs.
                    Group3_MulDiv_Byte(ref cpu, in m);
                    break;
            }
        }

        /// <summary><c>0xF7</c> — Group 3 word dispatch. Same layout as 0xF6.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU and ModR/M reg field (SubOp; see CyclesAttribute): Reg = register operand, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, SubOp = 0, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 1, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 2, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 3, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 4, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 5, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 6, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 7, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 0, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 1, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 2, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 3, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 4, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 5, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 6, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 7, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 0, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 1, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 2, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 3, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 4, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 5, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 6, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 7, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 2, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 9607")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 33883 (TEST table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Source = "80386 PRM (1986), 386INTEL.PT2: /1 not listed (TEST table line 9601); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Source = "i486 PRM (1992), 486prm.txt: /1 not listed (ch26 line 33883, App E line 35186); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 7364")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31471 (NOT table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 7288")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31399 (NEG table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 9, Mem = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 7210; printed as the range 9-22, the low end is charged; printed as the range 12-25, the low end is charged")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 13, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 31319; App E 486prm.txt line 35265 (page E-5, PDF p.817); printed as the range 13-26, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 9, Mem = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 4761; printed as the range 9-22, the low end is charged; printed as the range 12-25, the low end is charged")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 13, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 28578; App E 486prm.txt line 35265 (page E-5, PDF p.817); printed as the range 13-26, the low end is charged")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Reg = 22, Mem = 25, Source = "80386 PRM (1986), 386INTEL.PT2 line 4509")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Reg = 24, Mem = 24, Source = "i486 PRM (1992), ch26 486prm.txt line 25581; App E 486prm.txt line 35265 (page E-5, PDF p.817)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 27, Mem = 27, Source = "80386 PRM (1986), 386INTEL.PT2 line 4691")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 27, Mem = 28, Source = "i486 PRM (1992), ch26 486prm.txt line 28494; App E 486prm.txt line 35265 (page E-5, PDF p.817) and App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpGroup3_F7_Rm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            bool op32 = cpu.OperandSize == 4;
            switch (m.Reg)
            {
                case 0:
                case 1:
                    {
                        // TEST r/m, imm — flag-set only, no writeback. The
                        // immediate width follows the operand size (imm32 under
                        // a 32-bit operand size).
                        if (op32)
                        {
                            uint imm32 = MemoryAccess.FetchDword(ref cpu);
                            uint d32 = Operand.ReadRm32(ref cpu, in m);
                            FlagCompute.Logical32(ref cpu, d32 & imm32);
                            break;
                        }
                        ushort imm = MemoryAccess.FetchWord(ref cpu);
                        ushort dst = Operand.ReadRm16(ref cpu, in m);
                        FlagCompute.Logical16(ref cpu, (ushort)(dst & imm));
                        break;
                    }
                case 2:
                    {
                        // NOT r/m — bitwise complement, no flag effects.
                        if (op32)
                        {
                            Operand.WriteRm32(ref cpu, in m, ~Operand.ReadRm32(ref cpu, in m));
                            break;
                        }
                        ushort v = Operand.ReadRm16(ref cpu, in m);
                        Operand.WriteRm16(ref cpu, in m, (ushort)~v);
                        break;
                    }
                case 3:
                    {
                        // NEG r/m.
                        if (op32)
                        {
                            Operand.WriteRm32(ref cpu, in m, FlagCompute.Neg32(ref cpu, Operand.ReadRm32(ref cpu, in m)));
                            break;
                        }
                        ushort v = Operand.ReadRm16(ref cpu, in m);
                        ushort r = FlagCompute.Neg16(ref cpu, v);
                        Operand.WriteRm16(ref cpu, in m, r);
                        break;
                    }
                case 4:
                case 5:
                case 6:
                case 7:
                    Group3_MulDiv_Word(ref cpu, in m);
                    break;
            }
        }
    }
}
