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
    /// Arithmetic instruction family for the Intel 8086 / 8088 — ADD, ADC,
    /// SUB, SBB, CMP, INC, DEC, NEG. Every variant from the Intel 8086 Family
    /// User's Manual (October 1979) Appendix A is covered here, including the
    /// Group-1 immediate-arithmetic ModR/M dispatch (<c>0x80..0x83</c>) and
    /// the Group-4 / Group-5 byte / word INC and DEC variants
    /// (<c>0xFE</c> reg=0/1, <c>0xFF</c> reg=0/1).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage:</b>
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0x00..0x05</c> — ADD (r/m,r byte/word; r,r/m byte/word; AL,imm8; AX,imm16).</description></item>
    ///   <item><description><c>0x10..0x15</c> — ADC (six-variant — same shape as ADD, uses CF as carry-in).</description></item>
    ///   <item><description><c>0x28..0x2D</c> — SUB (six-variant).</description></item>
    ///   <item><description><c>0x18..0x1D</c> — SBB (six-variant, uses CF as borrow-in).</description></item>
    ///   <item><description><c>0x38..0x3D</c> — CMP (six-variant — performs SUB without writeback).</description></item>
    ///   <item><description><c>0x40..0x47</c> — INC r16 (AX/CX/DX/BX/SP/BP/SI/DI). <b>CF unchanged</b> (Intel manual §3.7.2).</description></item>
    ///   <item><description><c>0x48..0x4F</c> — DEC r16, same set. <b>CF unchanged</b>.</description></item>
    ///   <item><description><c>0x80..0x83</c> — Group 1: ADD / OR / ADC / SBB / AND / SUB / XOR / CMP <c>r/m, imm</c>. ModR/M reg field selects the sub-opcode (0..7). 0x83 sign-extends an imm8 to imm16.</description></item>
    ///   <item><description><c>0xFE</c> — Group 4: <c>INC r/m8</c> (reg=0), <c>DEC r/m8</c> (reg=1). Other reg values are illegal and remain <c>OpInvalid</c>.</description></item>
    ///   <item><description><c>0xFF</c> — Group 5: <c>INC r/m16</c> (reg=0), <c>DEC r/m16</c> (reg=1). reg=2..5 (CALL/JMP variants) + reg=6 (PUSH r/m16) land in Phase 4 / Phase 3 stack file.</description></item>
    /// </list>
    /// <para>
    /// <b>Legacy semantic reference:</b> the legacy lives at
    /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/{ADD,ADC,SUB,SBB,CMP,INC,DEC,NEG}.cs</c>.
    /// Branch-free flag computation here matches the Musashi-style helpers
    /// already in <see cref="FlagCompute"/>; semantics match the legacy
    /// per-flag-bit pattern and the SingleStepTests/8088 conformance suite.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── 0x00..0x05 — ADD ────────────────────────────────────────────

        /// <summary><c>0x00</c> — ADD r/m8, r8.  reg = source.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 2961")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23820 (ADD table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdd_00_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            byte r = FlagCompute.Add8(ref cpu, dst, src);
            Operand.WriteRm8(ref cpu, in m, r);
        }

        /// <summary><c>0x01</c> — ADD r/m16, r16 (or r/m32, r32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 2962")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23820 (ADD table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdd_01_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint d32 = Operand.ReadRm32(ref cpu, in m);
                uint s32 = Operand.ReadReg32(in cpu, m.Reg);
                Operand.WriteRm32(ref cpu, in m, FlagCompute.Add32(ref cpu, d32, s32));
                return;
            }
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            ushort r = FlagCompute.Add16(ref cpu, dst, src);
            Operand.WriteRm16(ref cpu, in m, r);
        }

        /// <summary><c>0x02</c> — ADD r8, r/m8. reg = destination.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 2964")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 23820 (ADD table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdd_02_RRm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadReg8(in cpu, m.Reg);
            byte src = Operand.ReadRm8(ref cpu, in m);
            byte r = FlagCompute.Add8(ref cpu, dst, src);
            Operand.WriteReg8(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x03</c> — ADD r16, r/m16 (or r32, r/m32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 2965")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 23820 (ADD table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdd_03_RRm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint d32 = Operand.ReadReg32(in cpu, m.Reg);
                uint s32 = Operand.ReadRm32(ref cpu, in m);
                Operand.WriteReg32(ref cpu, m.Reg, FlagCompute.Add32(ref cpu, d32, s32));
                return;
            }
            ushort dst = Operand.ReadReg16(in cpu, m.Reg);
            ushort src = Operand.ReadRm16(ref cpu, in m);
            ushort r = FlagCompute.Add16(ref cpu, dst, src);
            Operand.WriteReg16(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x04</c> — ADD AL, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 2951")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 23820 (ADD table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdd_04_AlImm(ref CpuState8086 cpu)
        {
            byte imm = MemoryAccess.FetchByte(ref cpu);
            byte al = (byte)(cpu.AX & 0xFF);
            byte r = FlagCompute.Add8(ref cpu, al, imm);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | r);
        }

        /// <summary><c>0x05</c> — ADD AX, imm16 (or EAX, imm32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 2952")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 23820 (ADD table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdd_05_AxImm(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                uint imm32 = MemoryAccess.FetchDword(ref cpu);
                cpu.EAX = FlagCompute.Add32(ref cpu, cpu.EAX, imm32);
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            cpu.AX = FlagCompute.Add16(ref cpu, cpu.AX, imm);
        }

        // ── 0x10..0x15 — ADC ────────────────────────────────────────────

        /// <summary><c>0x10</c> — ADC r/m8, r8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 2901")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23744 (ADC table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdc_10_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            byte r = FlagCompute.Adc8(ref cpu, dst, src, cpu.CF ? 1 : 0);
            Operand.WriteRm8(ref cpu, in m, r);
        }

        /// <summary><c>0x11</c> — ADC r/m16, r16 (or r/m32, r32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 2903")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23744 (ADC table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdc_11_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint d32 = Operand.ReadRm32(ref cpu, in m);
                uint s32 = Operand.ReadReg32(in cpu, m.Reg);
                Operand.WriteRm32(ref cpu, in m, FlagCompute.Adc32(ref cpu, d32, s32, cpu.CF ? 1 : 0));
                return;
            }
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            ushort r = FlagCompute.Adc16(ref cpu, dst, src, cpu.CF ? 1 : 0);
            Operand.WriteRm16(ref cpu, in m, r);
        }

        /// <summary><c>0x12</c> — ADC r8, r/m8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 2906")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 23744 (ADC table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdc_12_RRm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadReg8(in cpu, m.Reg);
            byte src = Operand.ReadRm8(ref cpu, in m);
            byte r = FlagCompute.Adc8(ref cpu, dst, src, cpu.CF ? 1 : 0);
            Operand.WriteReg8(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x13</c> — ADC r16, r/m16 (or r32, r/m32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 2908")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 23744 (ADC table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdc_13_RRm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint d32 = Operand.ReadReg32(in cpu, m.Reg);
                uint s32 = Operand.ReadRm32(ref cpu, in m);
                Operand.WriteReg32(ref cpu, m.Reg, FlagCompute.Adc32(ref cpu, d32, s32, cpu.CF ? 1 : 0));
                return;
            }
            ushort dst = Operand.ReadReg16(in cpu, m.Reg);
            ushort src = Operand.ReadRm16(ref cpu, in m);
            ushort r = FlagCompute.Adc16(ref cpu, dst, src, cpu.CF ? 1 : 0);
            Operand.WriteReg16(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x14</c> — ADC AL, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 2888")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 23744 (ADC table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdc_14_AlImm(ref CpuState8086 cpu)
        {
            byte imm = MemoryAccess.FetchByte(ref cpu);
            byte al = (byte)(cpu.AX & 0xFF);
            byte r = FlagCompute.Adc8(ref cpu, al, imm, cpu.CF ? 1 : 0);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | r);
        }

        /// <summary><c>0x15</c> — ADC AX, imm16 (or EAX, imm32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 2889")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 23744 (ADC table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpAdc_15_AxImm(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                uint imm32 = MemoryAccess.FetchDword(ref cpu);
                cpu.EAX = FlagCompute.Adc32(ref cpu, cpu.EAX, imm32, cpu.CF ? 1 : 0);
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            cpu.AX = FlagCompute.Adc16(ref cpu, cpu.AX, imm, cpu.CF ? 1 : 0);
        }

        // ── 0x28..0x2D — SUB ────────────────────────────────────────────

        /// <summary><c>0x28</c> — SUB r/m8, r8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 9551")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33822 (SUB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSub_28_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            byte r = FlagCompute.Sub8(ref cpu, dst, src);
            Operand.WriteRm8(ref cpu, in m, r);
        }

        /// <summary><c>0x29</c> — SUB r/m16, r16 (or r/m32, r32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 9552")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33822 (SUB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSub_29_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint d32 = Operand.ReadRm32(ref cpu, in m);
                uint s32 = Operand.ReadReg32(in cpu, m.Reg);
                Operand.WriteRm32(ref cpu, in m, FlagCompute.Sub32(ref cpu, d32, s32));
                return;
            }
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            ushort r = FlagCompute.Sub16(ref cpu, dst, src);
            Operand.WriteRm16(ref cpu, in m, r);
        }

        /// <summary><c>0x2A</c> — SUB r8, r/m8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9555")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 33822 (SUB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSub_2A_RRm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadReg8(in cpu, m.Reg);
            byte src = Operand.ReadRm8(ref cpu, in m);
            byte r = FlagCompute.Sub8(ref cpu, dst, src);
            Operand.WriteReg8(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x2B</c> — SUB r16, r/m16 (or r32, r/m32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9556")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 33822 (SUB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSub_2B_RRm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint d32 = Operand.ReadReg32(in cpu, m.Reg);
                uint s32 = Operand.ReadRm32(ref cpu, in m);
                Operand.WriteReg32(ref cpu, m.Reg, FlagCompute.Sub32(ref cpu, d32, s32));
                return;
            }
            ushort dst = Operand.ReadReg16(in cpu, m.Reg);
            ushort src = Operand.ReadRm16(ref cpu, in m);
            ushort r = FlagCompute.Sub16(ref cpu, dst, src);
            Operand.WriteReg16(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x2C</c> — SUB AL, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 9540")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 33822 (SUB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSub_2C_AlImm(ref CpuState8086 cpu)
        {
            byte imm = MemoryAccess.FetchByte(ref cpu);
            byte al = (byte)(cpu.AX & 0xFF);
            byte r = FlagCompute.Sub8(ref cpu, al, imm);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | r);
        }

        /// <summary><c>0x2D</c> — SUB AX, imm16 (or EAX, imm32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 9541")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 33822 (SUB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSub_2D_AxImm(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                uint imm32 = MemoryAccess.FetchDword(ref cpu);
                cpu.EAX = FlagCompute.Sub32(ref cpu, cpu.EAX, imm32);
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            cpu.AX = FlagCompute.Sub16(ref cpu, cpu.AX, imm);
        }

        // ── 0x18..0x1D — SBB ────────────────────────────────────────────

        /// <summary><c>0x18</c> — SBB r/m8, r8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 8778")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33025 (SBB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSbb_18_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            byte r = FlagCompute.Sbb8(ref cpu, dst, src, cpu.CF ? 1 : 0);
            Operand.WriteRm8(ref cpu, in m, r);
        }

        /// <summary><c>0x19</c> — SBB r/m16, r16 (or r/m32, r32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 8780")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33025 (SBB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSbb_19_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint d32 = Operand.ReadRm32(ref cpu, in m);
                uint s32 = Operand.ReadReg32(in cpu, m.Reg);
                Operand.WriteRm32(ref cpu, in m, FlagCompute.Sbb32(ref cpu, d32, s32, cpu.CF ? 1 : 0));
                return;
            }
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            ushort r = FlagCompute.Sbb16(ref cpu, dst, src, cpu.CF ? 1 : 0);
            Operand.WriteRm16(ref cpu, in m, r);
        }

        /// <summary><c>0x1A</c> — SBB r8, r/m8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8784")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 33025 (SBB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSbb_1A_RRm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadReg8(in cpu, m.Reg);
            byte src = Operand.ReadRm8(ref cpu, in m);
            byte r = FlagCompute.Sbb8(ref cpu, dst, src, cpu.CF ? 1 : 0);
            Operand.WriteReg8(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x1B</c> — SBB r16, r/m16 (or r32, r/m32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8786")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 33025 (SBB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSbb_1B_RRm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint d32 = Operand.ReadReg32(in cpu, m.Reg);
                uint s32 = Operand.ReadRm32(ref cpu, in m);
                Operand.WriteReg32(ref cpu, m.Reg, FlagCompute.Sbb32(ref cpu, d32, s32, cpu.CF ? 1 : 0));
                return;
            }
            ushort dst = Operand.ReadReg16(in cpu, m.Reg);
            ushort src = Operand.ReadRm16(ref cpu, in m);
            ushort r = FlagCompute.Sbb16(ref cpu, dst, src, cpu.CF ? 1 : 0);
            Operand.WriteReg16(ref cpu, m.Reg, r);
        }

        /// <summary><c>0x1C</c> — SBB AL, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 8762")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 33025 (SBB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSbb_1C_AlImm(ref CpuState8086 cpu)
        {
            byte imm = MemoryAccess.FetchByte(ref cpu);
            byte al = (byte)(cpu.AX & 0xFF);
            byte r = FlagCompute.Sbb8(ref cpu, al, imm, cpu.CF ? 1 : 0);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | r);
        }

        /// <summary><c>0x1D</c> — SBB AX, imm16 (or EAX, imm32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 8764")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 33025 (SBB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpSbb_1D_AxImm(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                uint imm32 = MemoryAccess.FetchDword(ref cpu);
                cpu.EAX = FlagCompute.Sbb32(ref cpu, cpu.EAX, imm32, cpu.CF ? 1 : 0);
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            cpu.AX = FlagCompute.Sbb16(ref cpu, cpu.AX, imm, cpu.CF ? 1 : 0);
        }

        // ── 0x38..0x3D — CMP (SUB without writeback) ────────────────────

        /// <summary><c>0x38</c> — CMP r/m8, r8. Computes <c>r/m - r</c>, sets flags, discards result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 4160")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 25126 (CMP table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpCmp_38_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            _ = FlagCompute.Sub8(ref cpu, dst, src);
        }

        /// <summary><c>0x39</c> — CMP r/m16, r16 (or r/m32, r32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 4162")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 25126 (CMP table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpCmp_39_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint d32 = Operand.ReadRm32(ref cpu, in m);
                uint s32 = Operand.ReadReg32(in cpu, m.Reg);
                _ = FlagCompute.Sub32(ref cpu, d32, s32);
                return;
            }
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            _ = FlagCompute.Sub16(ref cpu, dst, src);
        }

        /// <summary><c>0x3A</c> — CMP r8, r/m8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 4166")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 25126 (CMP table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpCmp_3A_RRm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte dst = Operand.ReadReg8(in cpu, m.Reg);
            byte src = Operand.ReadRm8(ref cpu, in m);
            _ = FlagCompute.Sub8(ref cpu, dst, src);
        }

        /// <summary><c>0x3B</c> — CMP r16, r/m16 (or r32, r/m32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 4168")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 25126 (CMP table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpCmp_3B_RRm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint d32 = Operand.ReadReg32(in cpu, m.Reg);
                uint s32 = Operand.ReadRm32(ref cpu, in m);
                _ = FlagCompute.Sub32(ref cpu, d32, s32);
                return;
            }
            ushort dst = Operand.ReadReg16(in cpu, m.Reg);
            ushort src = Operand.ReadRm16(ref cpu, in m);
            _ = FlagCompute.Sub16(ref cpu, dst, src);
        }

        /// <summary><c>0x3C</c> — CMP AL, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 4147")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 25126 (CMP table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpCmp_3C_AlImm(ref CpuState8086 cpu)
        {
            byte imm = MemoryAccess.FetchByte(ref cpu);
            byte al = (byte)(cpu.AX & 0xFF);
            _ = FlagCompute.Sub8(ref cpu, al, imm);
        }

        /// <summary><c>0x3D</c> — CMP AX, imm16 (or EAX, imm32 under a 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 4148")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 25126 (CMP table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpCmp_3D_AxImm(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                uint imm32 = MemoryAccess.FetchDword(ref cpu);
                _ = FlagCompute.Sub32(ref cpu, cpu.EAX, imm32);
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            _ = FlagCompute.Sub16(ref cpu, cpu.AX, imm);
        }

        // ── 0x40..0x47 — INC r16 ────────────────────────────────────────

        /// <summary>
        /// <c>0x40..0x47</c> — INC r16 (AX/CX/DX/BX/SP/BP/SI/DI). One handler;
        /// the destination register index is the low three bits of the opcode
        /// captured in <see cref="CpuState8086.CurrentOpcode"/>. CF is
        /// <b>not</b> modified — 8086 INC quirk (Intel manual §3.7.2).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Source = "80386 PRM (1986), 386INTEL.PT2 line 4920 (INC table: Clocks column is blank); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 28753; App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpInc_40_R16(ref CpuState8086 cpu)
        {
            int regIndex = cpu.CurrentOpcode & 0x07;
            if (cpu.OperandSize == 4)
            {
                uint a32 = Operand.ReadReg32(in cpu, regIndex);
                Operand.WriteReg32(ref cpu, regIndex, FlagCompute.Inc32(ref cpu, a32));
                return;
            }
            ushort a = Operand.ReadReg16(in cpu, regIndex);
            ushort r = FlagCompute.Inc16(ref cpu, a);
            Operand.WriteReg16(ref cpu, regIndex, r);
        }

        // ── 0x48..0x4F — DEC r16 ────────────────────────────────────────

        /// <summary>
        /// <c>0x48..0x4F</c> — DEC r16. CF is <b>not</b> modified — 8086 DEC
        /// quirk. One handler; register index in opcode low 3 bits.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 4467")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 25540; App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpDec_48_R16(ref CpuState8086 cpu)
        {
            int regIndex = cpu.CurrentOpcode & 0x07;
            if (cpu.OperandSize == 4)
            {
                uint a32 = Operand.ReadReg32(in cpu, regIndex);
                Operand.WriteReg32(ref cpu, regIndex, FlagCompute.Dec32(ref cpu, a32));
                return;
            }
            ushort a = Operand.ReadReg16(in cpu, regIndex);
            ushort r = FlagCompute.Dec16(ref cpu, a);
            Operand.WriteReg16(ref cpu, regIndex, r);
        }

        // ── Group 1 — 0x80 / 0x81 / 0x82 / 0x83 — r/m, imm arithmetic ──

        /// <summary>
        /// <c>0x80</c> — Group 1, byte form: <c>OP r/m8, imm8</c> with the
        /// ModR/M reg field selecting the sub-opcode: 0=ADD, 1=OR, 2=ADC,
        /// 3=SBB, 4=AND, 5=SUB, 6=XOR, 7=CMP. OR/AND/XOR delegate into the
        /// logical-family helpers; the rest stay here.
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
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 2954")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23820 (ADD table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 7405")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31512 (OR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 2891")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23744 (ADC table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8768")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33025 (SBB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 3011")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23882 (AND table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9543")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33822 (SUB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9863")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 34266 (XOR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 2, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 4150")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 25126 (CMP table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpGroup1_80_RmImm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte imm = MemoryAccess.FetchByte(ref cpu);
            byte dst = Operand.ReadRm8(ref cpu, in m);
            byte r = ApplyGroup1Byte(ref cpu, m.Reg, dst, imm);
            // CMP (reg=7) discards the result.
            if (m.Reg != 7)
            {
                Operand.WriteRm8(ref cpu, in m, r);
            }
        }

        /// <summary>
        /// <c>0x81</c> — Group 1, word form: <c>OP r/m16, imm16</c>. Sub-op
        /// selected by ModR/M reg field — same eight choices as 0x80.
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
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 2955")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23820 (ADD table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 7406")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31512 (OR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 2893")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23744 (ADC table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8770")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33025 (SBB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 3012")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23882 (AND table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9544")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33822 (SUB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9865")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 34266 (XOR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 2, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 4152")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 25126 (CMP table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpGroup1_81_RmImm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint imm32 = MemoryAccess.FetchDword(ref cpu);
                uint d32 = Operand.ReadRm32(ref cpu, in m);
                uint r32 = ApplyGroup1Dword(ref cpu, m.Reg, d32, imm32);
                if (m.Reg != 7)
                {
                    Operand.WriteRm32(ref cpu, in m, r32);
                }
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort r = ApplyGroup1Word(ref cpu, m.Reg, dst, imm);
            if (m.Reg != 7)
            {
                Operand.WriteRm16(ref cpu, in m, r);
            }
        }

        /// <summary>
        /// <c>0x82</c> — On the 8086 this is an alias for <c>0x80</c> (same
        /// encoding, same semantics). Intel reserved the slot but real silicon
        /// dispatches identically. Treated as 0x80 here per legacy + SS-tests.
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
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Source = "80386 PRM (1986), 386INTEL.PT2: opcode 82 not listed (lines 2954-2957 list only 80/81/83); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 1, Mem = 3, Source = "i486 PRM (1992), App E 486prm.txt line 35186 (page E-4, PDF p.816) (bit pattern 100000sw covers 82h: s=1,w=0)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Source = "80386 PRM (1986), 386INTEL.PT2: opcode 82 not listed (lines 7405-7408 list only 80/81/83); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 1, Mem = 3, Source = "i486 PRM (1992), App E 486prm.txt line 35186 (page E-4, PDF p.816) (bit pattern 100000sw covers 82h: s=1,w=0)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Source = "80386 PRM (1986), 386INTEL.PT2: opcode 82 not listed (lines 2891-2897 list only 80/81/83); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 1, Mem = 3, Source = "i486 PRM (1992), App E 486prm.txt line 35186 (page E-4, PDF p.816) (bit pattern 100000sw covers 82h: s=1,w=0)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Source = "80386 PRM (1986), 386INTEL.PT2: opcode 82 not listed (lines 8768-8774 list only 80/81/83); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 1, Mem = 3, Source = "i486 PRM (1992), App E 486prm.txt line 35186 (page E-4, PDF p.816) (bit pattern 100000sw covers 82h: s=1,w=0)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Source = "80386 PRM (1986), 386INTEL.PT2: opcode 82 not listed (lines 3011-3014 list only 80/81/83); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 1, Mem = 3, Source = "i486 PRM (1992), App E 486prm.txt line 35186 (page E-4, PDF p.816) (bit pattern 100000sw covers 82h: s=1,w=0)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Source = "80386 PRM (1986), 386INTEL.PT2: opcode 82 not listed (lines 9543-9547 list only 80/81/83); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 1, Mem = 3, Source = "i486 PRM (1992), App E 486prm.txt line 35186 (page E-4, PDF p.816) (bit pattern 100000sw covers 82h: s=1,w=0)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Source = "80386 PRM (1986), 386INTEL.PT2: opcode 82 not listed (lines 9863-9869 list only 80/81/83); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Reg = 1, Mem = 3, Source = "i486 PRM (1992), App E 486prm.txt line 35186 (page E-4, PDF p.816) (bit pattern 100000sw covers 82h: s=1,w=0)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Source = "80386 PRM (1986), 386INTEL.PT2: opcode 82 not listed (lines 4150-4156 list only 80/81/83); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 1, Mem = 2, Source = "i486 PRM (1992), App E 486prm.txt line 35186 (page E-4, PDF p.816) (bit pattern 100000sw covers 82h: s=1,w=0)")]
        internal static void OpGroup1_82_RmImm_Byte_Alias(ref CpuState8086 cpu)
        {
            OpGroup1_80_RmImm_Byte(ref cpu);
        }

        /// <summary>
        /// <c>0x83</c> — Group 1, word form with <c>imm8</c> sign-extended
        /// to <c>imm16</c>. Saves a byte when the immediate fits in a signed byte;
        /// common in compilers' code generation for small constants.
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
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 2957")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23820 (ADD table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 7408")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31512 (OR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 2897")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23744 (ADC table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 8774")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33025 (SBB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 3014")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 23882 (AND table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9547")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33822 (SUB table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Reg = 2, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 9869")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 34266 (XOR table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 7, Reg = 2, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 4156")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Reg = 1, Mem = 2, Source = "i486 PRM (1992), ch26 486prm.txt line 25126 (CMP table); App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpGroup1_83_RmImm_WordSx(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            sbyte imm8s = (sbyte)MemoryAccess.FetchByte(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint imm32 = (uint)(int)imm8s;     // sign-extend imm8 → imm32
                uint d32 = Operand.ReadRm32(ref cpu, in m);
                uint r32 = ApplyGroup1Dword(ref cpu, m.Reg, d32, imm32);
                if (m.Reg != 7)
                {
                    Operand.WriteRm32(ref cpu, in m, r32);
                }
                return;
            }
            ushort imm = (ushort)imm8s;     // sign-extend
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort r = ApplyGroup1Word(ref cpu, m.Reg, dst, imm);
            if (m.Reg != 7)
            {
                Operand.WriteRm16(ref cpu, in m, r);
            }
        }

        // ── Group 4 / Group 5 — INC / DEC r/m ───────────────────────────

        /// <summary>
        /// <c>0xFE</c> — Group 4 dispatch: <c>INC r/m8</c> (reg=0),
        /// <c>DEC r/m8</c> (reg=1). Other reg values are illegal on real
        /// silicon — we log and treat as NOP.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Source = "80386 PRM (1986), 386INTEL.PT2 line 4917 (INC table: Clocks column is blank); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 28750; App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 4464")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 25537; App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        internal static void OpGroup4_FE_RmIncDec_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            switch (m.Reg)
            {
                case 0:
                    {
                        byte a = Operand.ReadRm8(ref cpu, in m);
                        byte r = FlagCompute.Inc8(ref cpu, a);
                        Operand.WriteRm8(ref cpu, in m, r);
                        break;
                    }
                case 1:
                    {
                        byte a = Operand.ReadRm8(ref cpu, in m);
                        byte r = FlagCompute.Dec8(ref cpu, a);
                        Operand.WriteRm8(ref cpu, in m, r);
                        break;
                    }
                default:
                    // Reserved / undefined on 8086 silicon.
                    RetroCore.Common.Logger.Log(
                        $"[8086] Group 4 (0xFE) reg={m.Reg} reserved — treated as NOP",
                        RetroCore.Common.Logger.LogLevel.CPU);
                    break;
            }
        }

        /// <summary>
        /// <c>0xFF</c> — Group 5 dispatch: <c>INC r/m16</c> (reg=0),
        /// <c>DEC r/m16</c> (reg=1). reg=2..5 (CALL near / CALL far / JMP
        /// near / JMP far) land in Phase 4; reg=6 (PUSH r/m16) lives in
        /// <c>InstructionsStack.cs</c> and is wired into the same dispatch
        /// from there. reg=7 is reserved.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU and ModR/M reg field (SubOp; see CyclesAttribute): Reg = register operand, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, SubOp = 0, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 1, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 2, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 3, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 4, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 5, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel8086, SubOp = 6, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 0, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 1, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 2, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 3, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 4, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 5, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80186, SubOp = 6, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 0, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 1, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 2, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 3, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 4, Reg = 0, Mem = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 5, Reg = 0, Source = "TODO")]
        [Cycles(CpuLevel.Intel80286, SubOp = 6, Reg = 0, Source = "TODO")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Source = "80386 PRM (1986), 386INTEL.PT2 line 4918 (INC table: Clocks column is blank); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 28751; App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 2, Mem = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 4465")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 1, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 25538; App E 486prm.txt line 35186 (page E-4, PDF p.816)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 7, Mem = 10, Taken = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 3588; printed as 7+m, the +m (parts of the next instruction) is not charged; printed as 10+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 5, Mem = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 24529; App E 486prm.txt line 35437 (page E-7, PDF p.819)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Mem = 22, Taken = 22, Source = "80386 PRM (1986), 386INTEL.PT2 line 3598; printed as 22+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Mem = 17, Source = "i486 PRM (1992), ch26 486prm.txt line 24535; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 7, Mem = 10, Taken = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 5767; printed as 7+m, the +m (parts of the next instruction) is not charged; printed as 10+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 5, Mem = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 29787; App E 486prm.txt line 35437 (page E-7, PDF p.819)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Mem = 43, Taken = 43, Source = "80386 PRM (1986), 386INTEL.PT2 line 5774; printed as 43+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 29792 (OCR rows shifted; value 13,pm=18); App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 7857; one form not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Reg = 4, Mem = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 32043; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpGroup5_FF_Rm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            bool op32 = cpu.OperandSize == 4;
            switch (m.Reg)
            {
                case 0:
                    {
                        if (op32)
                        {
                            Operand.WriteRm32(ref cpu, in m, FlagCompute.Inc32(ref cpu, Operand.ReadRm32(ref cpu, in m)));
                            break;
                        }
                        ushort a = Operand.ReadRm16(ref cpu, in m);
                        ushort r = FlagCompute.Inc16(ref cpu, a);
                        Operand.WriteRm16(ref cpu, in m, r);
                        break;
                    }
                case 1:
                    {
                        if (op32)
                        {
                            Operand.WriteRm32(ref cpu, in m, FlagCompute.Dec32(ref cpu, Operand.ReadRm32(ref cpu, in m)));
                            break;
                        }
                        ushort a = Operand.ReadRm16(ref cpu, in m);
                        ushort r = FlagCompute.Dec16(ref cpu, a);
                        Operand.WriteRm16(ref cpu, in m, r);
                        break;
                    }
                case 7:
                    // FF /7 is an UNDEFINED Group-5 form. On the 80186+ it is an
                    // invalid opcode and raises #UD (INT 6). This is load-bearing:
                    // the Award AT BIOS "TESTING PROCESSOR EXCEPTION INTERRUPTS"
                    // POST plants an `FF FF` (FF /7) immediately after the BOUND
                    // #BR to chain into the #UD sub-test — on a real 286 it faults
                    // INT 6; if we PUSH instead, the BIOS exception sweep breaks
                    // after one test and reports FAIL (traced 2026-06-26 via Ghidra
                    // disasm of the BIOS at 0008:23D6). On the 8086 / 8088 there is
                    // NO #UD and the silicon decodes FF /7 identically to FF /6
                    // (PUSH r/m16) — SingleStepTests/8088 traces proved SP must
                    // still decrement — so the 8088 path falls through to PUSH.
                    if (cpu.IllegalFormRaisesUd)   // true on 80186+, false on 8086/8088
                    {
                        RaiseInvalidOpcode(ref cpu);
                        break;
                    }
                    goto case 6;
                case 6:
                    {
                        // RCA 2026-05-17: reg=7 was previously treated as
                        // NOP. 8088 silicon decodes FF.7 identically to
                        // FF.6 (PUSH r/m16); SingleStepTests/8088 traces
                        // showed SP failing to decrement on the entire
                        // 0xFF.7 group (100 % fail) — see the FF /7 case above,
                        // which now falls through here only on the 8086 / 8088.
                        // PUSH r/m16 — pre-read the value, then push. The
                        // 8086 PUSH SP quirk is honoured by reading via
                        // ReadRm16 BEFORE the SP decrement when the operand
                        // is the SP register (register-direct mod=11 rm=4).
                        // PushWord lives in InstructionsStack.cs. Under a 32-bit
                        // operand size this is PUSH r/m32 → push a dword.
                        if (op32)
                        {
                            PushDword(ref cpu, Operand.ReadRm32(ref cpu, in m));
                            break;
                        }
                        ushort v = Operand.ReadRm16(ref cpu, in m);
                        if (m.IsRegister && m.Rm == 4)
                        {
                            // PUSH SP via Group-5 encoding (FF /6 with MOD=11 RM=4).
                            // Honours the same silicon-variant rule as the single-
                            // byte 0x54 encoding: 8086 / 8088 push the post-decrement
                            // SP (PushSpAdjust = 2), 80186+ push the original SP
                            // (PushSpAdjust = 0). Wave 4.5b.2.
                            v = (ushort)(cpu.SP - cpu.PushSpAdjust);
                        }
                        PushWord(ref cpu, v);
                        break;
                    }
                case 2:
                case 3:
                case 4:
                case 5:
                    // CALL / JMP variants — handler lives in InstructionsControlFlow.cs.
                    Group5_CallJmp(ref cpu, in m);
                    break;
            }
        }

        // ── Group 1 sub-dispatch helpers ────────────────────────────────

        /// <summary>
        /// Apply the Group-1 sub-operation selected by <paramref name="reg"/>
        /// (0=ADD, 1=OR, 2=ADC, 3=SBB, 4=AND, 5=SUB, 6=XOR, 7=CMP) on byte
        /// operands. Sets all flags per the chosen sub-op; the CALLER decides
        /// whether to write the result back (CMP discards). The logical
        /// sub-ops are inlined here rather than calling into the logical
        /// file to avoid a second dispatch level on the hot path.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte ApplyGroup1Byte(ref CpuState8086 cpu, byte reg, byte dst, byte imm)
        {
            switch (reg)
            {
                case 0: return FlagCompute.Add8(ref cpu, dst, imm);
                case 1: { byte r = (byte)(dst | imm); FlagCompute.Logical8(ref cpu, r); return r; }
                case 2: return FlagCompute.Adc8(ref cpu, dst, imm, cpu.CF ? 1 : 0);
                case 3: return FlagCompute.Sbb8(ref cpu, dst, imm, cpu.CF ? 1 : 0);
                case 4: { byte r = (byte)(dst & imm); FlagCompute.Logical8(ref cpu, r); return r; }
                case 5: return FlagCompute.Sub8(ref cpu, dst, imm);
                case 6: { byte r = (byte)(dst ^ imm); FlagCompute.Logical8(ref cpu, r); return r; }
                default: return FlagCompute.Sub8(ref cpu, dst, imm);   // CMP (reg=7) — same flags as SUB, caller discards result.
            }
        }

        /// <summary>Word counterpart to <see cref="ApplyGroup1Byte"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort ApplyGroup1Word(ref CpuState8086 cpu, byte reg, ushort dst, ushort imm)
        {
            switch (reg)
            {
                case 0: return FlagCompute.Add16(ref cpu, dst, imm);
                case 1: { ushort r = (ushort)(dst | imm); FlagCompute.Logical16(ref cpu, r); return r; }
                case 2: return FlagCompute.Adc16(ref cpu, dst, imm, cpu.CF ? 1 : 0);
                case 3: return FlagCompute.Sbb16(ref cpu, dst, imm, cpu.CF ? 1 : 0);
                case 4: { ushort r = (ushort)(dst & imm); FlagCompute.Logical16(ref cpu, r); return r; }
                case 5: return FlagCompute.Sub16(ref cpu, dst, imm);
                case 6: { ushort r = (ushort)(dst ^ imm); FlagCompute.Logical16(ref cpu, r); return r; }
                default: return FlagCompute.Sub16(ref cpu, dst, imm);   // CMP
            }
        }

        /// <summary>Dword counterpart to <see cref="ApplyGroup1Word"/> (32-bit operand size, 80386+).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ApplyGroup1Dword(ref CpuState8086 cpu, byte reg, uint dst, uint imm)
        {
            switch (reg)
            {
                case 0: return FlagCompute.Add32(ref cpu, dst, imm);
                case 1: { uint r = dst | imm; FlagCompute.Logical32(ref cpu, r); return r; }
                case 2: return FlagCompute.Adc32(ref cpu, dst, imm, cpu.CF ? 1 : 0);
                case 3: return FlagCompute.Sbb32(ref cpu, dst, imm, cpu.CF ? 1 : 0);
                case 4: { uint r = dst & imm; FlagCompute.Logical32(ref cpu, r); return r; }
                case 5: return FlagCompute.Sub32(ref cpu, dst, imm);
                case 6: { uint r = dst ^ imm; FlagCompute.Logical32(ref cpu, r); return r; }
                default: return FlagCompute.Sub32(ref cpu, dst, imm);   // CMP
            }
        }
    }
}
