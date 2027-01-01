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
    /// Miscellaneous Intel 8086 / 8088 opcodes that don't slot into the
    /// arithmetic / logical / shift / control-flow / string / I/O / mul-div /
    /// BCD families — XCHG, XLAT, LEA, LDS, LES, CBW, CWD, WAIT, ESC.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage:</b>
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0x86</c> — XCHG r/m8, r8.</description></item>
    ///   <item><description><c>0x87</c> — XCHG r/m16, r16.</description></item>
    ///   <item><description><c>0x91..0x97</c> — XCHG AX, r16 (CX/DX/BX/SP/BP/SI/DI). <c>0x90</c> is XCHG AX,AX = NOP and stays wired to <c>OpNop</c>.</description></item>
    ///   <item><description><c>0xD7</c> — XLAT: <c>AL = DS:[BX + AL]</c>.</description></item>
    ///   <item><description><c>0x8D</c> — LEA r16, m: <c>r16 ← effective address</c> (no memory dereference).</description></item>
    ///   <item><description><c>0xC5</c> — LDS r16, m: <c>r16 ← [m]</c>, <c>DS ← [m+2]</c>.</description></item>
    ///   <item><description><c>0xC4</c> — LES r16, m: <c>r16 ← [m]</c>, <c>ES ← [m+2]</c>.</description></item>
    ///   <item><description><c>0x9B</c> — WAIT: NOP on 8086 (waits for BUSY pin; we don't model the coprocessor).</description></item>
    ///   <item><description><c>0xD8..0xDF</c> — ESC: reserved for FPU coprocessor; on a bare 8086 it consumes the ModR/M but does nothing. We follow legacy.</description></item>
    ///   <item><description><c>0x98</c> — CBW: sign-extend AL into AX.</description></item>
    ///   <item><description><c>0x99</c> — CWD: sign-extend AX into DX:AX.</description></item>
    /// </list>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── 0x86 / 0x87 — XCHG r/m, r ───────────────────────────────────

        /// <summary><c>0x86</c> — XCHG r/m8, r8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Mem = 17, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-67; printed as 4 and 17+EA")]
        [Cycles(CpuLevel.Intel80186, Reg = 4, Mem = 17, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-167, printed as 4(4) and 17(17)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 48, printed as 4/17")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Mem = 5, Source = "80286 PRM (210498-005, 1987), page B-114; printed as 3,mem=5")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 9762 and line 9763")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 34154; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpXchg_86_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte a = Operand.ReadRm8(ref cpu, in m);
            byte b = Operand.ReadReg8(in cpu, m.Reg);
            Operand.WriteRm8(ref cpu, in m, b);
            Operand.WriteReg8(ref cpu, m.Reg, a);
        }

        /// <summary>
        /// <c>0x87</c> — XCHG r/m16, r16 (or r/m32, r32 with a 32-bit operand
        /// size on 80386+). The full register/memory width is exchanged — a
        /// 16-bit XCHG must NOT touch the upper half of the 32-bit twin.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Mem = 17, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-67; printed as 4 and 17+EA")]
        [Cycles(CpuLevel.Intel80186, Reg = 4, Mem = 17, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-167, printed as 4(4) and 17(17)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 48, printed as 4/17")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Mem = 5, Source = "80286 PRM (210498-005, 1987), page B-114; printed as 3,mem=5")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 9764 and line 9765")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 34156; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpXchg_87_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                // XCHG r/m32, r32 — exchange full 32-bit values.
                uint a32 = Operand.ReadRm32(ref cpu, in m);
                uint b32 = Operand.ReadReg32(in cpu, m.Reg);
                Operand.WriteRm32(ref cpu, in m, b32);
                Operand.WriteReg32(ref cpu, m.Reg, a32);
                return;
            }
            ushort a = Operand.ReadRm16(ref cpu, in m);
            ushort b = Operand.ReadReg16(in cpu, m.Reg);
            Operand.WriteRm16(ref cpu, in m, b);
            Operand.WriteReg16(ref cpu, m.Reg, a);
        }

        // ── 0x91..0x97 — XCHG AX, r16 (single-byte) ─────────────────────

        /// <summary>
        /// <c>0x91..0x97</c> — XCHG AX, r16 (CX/DX/BX/SP/BP/SI/DI), or
        /// XCHG EAX, r32 with a 32-bit operand size (80386+). Low 3 bits of the
        /// opcode index the partner register. (<c>0x90</c> = XCHG AX/EAX with
        /// itself = NOP, handled by the same swap.)
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 3, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-67")]
        [Cycles(CpuLevel.Intel80186, Reg = 3, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-167, printed as 3(3); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-114")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Source = "80386 PRM (1986), 386INTEL.PT2 line 9758")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 34150; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpXchg_90_AxR16(ref CpuState8086 cpu)
        {
            int regIndex = cpu.CurrentOpcode & 0x07;
            if (cpu.OperandSize == 4)
            {
                // XCHG EAX, r32 — exchange full 32-bit values.
                uint other32 = Operand.ReadReg32(in cpu, regIndex);
                Operand.WriteReg32(ref cpu, regIndex, cpu.EAX);
                cpu.EAX = other32;
                return;
            }
            ushort other = Operand.ReadReg16(in cpu, regIndex);
            Operand.WriteReg16(ref cpu, regIndex, cpu.AX);
            cpu.AX = other;
        }

        // ── 0xD7 — XLAT ────────────────────────────────────────────────

        /// <summary><c>0xD7</c> — XLAT: <c>AL = DS:[BX + AL]</c>, or <c>DS:[EBX + AL]</c> with a 32-bit address size. Segment-override prefix applies.</summary>
        /// <remarks>
        /// <para>Intel 80386 Programmer's Reference Manual (1986), XLAT: the table base is BX
        /// when the address size is 16 bits and EBX when it is 32 bits; AL, zero-extended, is
        /// added to it. The 16-bit sum wraps at 64 KB; the 32-bit one does not.</para>
        /// <para>Before 2026-11-05 the base was always BX. 32-bit code with its table above
        /// 64 KB read the wrong table: QNX 4's Photon maps every picture pixel to a screen
        /// colour with XLAT through a table at 2F388h, read F388h instead, and drew every
        /// picture in the wrong colours (green and magenta where grey belongs).</para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 11, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-67")]
        [Cycles(CpuLevel.Intel80186, Reg = 11, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-168, printed as 11(11); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Source = "80286 PRM (210498-005, 1987), page B-115")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 9807")]
        [Cycles(CpuLevel.Intel80486, Reg = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 34207; App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        internal static void OpXlat_D7(ref CpuState8086 cpu)
        {
            byte seg = ResolveSourceSegment(in cpu);
            Translation.SegmentRegisterIndex.Use(ref cpu, seg);
            byte v;
            if (cpu.AddressSize == 4)
            {
                uint offset32 = cpu.EBX + (uint)(cpu.AX & 0xFF);
                MemoryAccess.GuardEa32(ref cpu, offset32, 1);
                v = offset32 > 0xFFFFu ? MemoryAccess.ReadByte32(ref cpu, offset32) : MemoryAccess.ReadByte(ref cpu, (ushort)offset32);
            }
            else
            {
                ushort offset = (ushort)(cpu.BX + (cpu.AX & 0xFF));
                v = MemoryAccess.ReadByte(ref cpu, offset);
            }
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | v);
        }

        // ── 0x8D — LEA ─────────────────────────────────────────────────

        /// <summary>
        /// <c>0x8D</c> — LEA r16/r32, m: load the effective address (NOT the
        /// memory at it) into the destination register. The computed address is
        /// 16- or 32-bit per the ADDRESS size (the 0x67 prefix); it is then
        /// written at the OPERAND size (the 0x66 prefix) — a 32-bit destination
        /// takes the full address, a 16-bit destination its low 16 bits.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Mem = 2, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-59; printed as 2+EA")]
        [Cycles(CpuLevel.Intel80186, Mem = 6, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-108, printed as 2(6)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Mem = 3, Source = "80286 PRM (210498-005, 1987), page B-63")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6128")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30186 (clock blank in OCR; PDF p.688 shows 1); App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpLea_8D(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            // LEA requires a memory operand. With a register source (mod=11)
            // the 80186+ raise #UD; the 8086/8088 (no #UD) wrote whatever the
            // register held, so the gated branch preserves their behaviour.
            if (m.IsRegister)
            {
                if (cpu.IllegalFormRaisesUd)
                {
                    RaiseInvalidOpcode(ref cpu);
                    return;
                }
                // 8086/8088 legacy tolerance: write the register value through.
                Operand.WriteReg16(ref cpu, m.Reg, Operand.ReadReg16(in cpu, m.Rm));
                return;
            }
            uint ea = m.Is32Bit ? m.EffectiveAddress32 : m.EffectiveAddress;
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, ea);
            }
            else
            {
                Operand.WriteReg16(ref cpu, m.Reg, (ushort)ea);
            }
        }

        // ── 0xC5 / 0xC4 — LDS / LES ─────────────────────────────────────

        /// <summary><c>0xC5</c> — LDS r16, m: load r16 ← [m], DS ← [m+2].</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Mem = 16, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-59; printed as 16+EA")]
        [Cycles(CpuLevel.Intel80186, Mem = 18, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-107, printed as 16(18)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Mem = 7, Protected = 21, Source = "80286 PRM (210498-005, 1987), page B-61; printed as 7,pm=21")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 6329")]
        [Cycles(CpuLevel.Intel80486, Mem = 6, Source = "i486 PRM (1992), ch26 486prm.txt line 30391; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpLds_C5(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            // Source must be memory; a register source (mod=11) raises #UD on
            // the 80186+ (the 8086/8088 have no #UD and fell through).
            if (m.IsRegister && cpu.IllegalFormRaisesUd)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            // The far pointer: m16:16 (offset word, selector at +2) under a 16-bit operand size,
            // m32:16 (offset dword, selector at +4) under a 32-bit one, at a 16- or 32-bit EA
            // (Operand.ReadFarPointer; before 2026-11-04 a 32-bit EA above 64 KB was cut to 16 bits).
            Operand.ReadFarPointer(ref cpu, in m, out uint farOffset, out ushort farSelector);
            // Phase C-4: route through the segment loader so the DS shadow
            // descriptor (DsBase / DsLimit / DsAccess) stays in sync with the
            // visible selector. Phase 3: WriteSeg adds protected-mode descriptor
            // validation (#GP/#NP) for this explicit data-segment load.
            Operand.WriteSeg(ref cpu, 3, farSelector);
            // The segment register is loaded FIRST: a load that faults throws, so the
            // register below is not written and the restarted instruction finds it as
            // it was (80386 PRM section 9.1; Intel's LDS/LES/LFS/LGS/LSS pseudocode
            // checks and loads the segment before DEST is written).
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, farOffset);
            }
            else
            {
                Operand.WriteReg16(ref cpu, m.Reg, (ushort)farOffset);
            }
        }

        /// <summary><c>0xC4</c> — LES r16, m: load r16 ← [m], ES ← [m+2].</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Mem = 16, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-59; printed as 16+EA")]
        [Cycles(CpuLevel.Intel80186, Mem = 18, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-110, printed as 16(18)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Mem = 7, Protected = 21, Source = "80286 PRM (210498-005, 1987), page B-61; printed as 7,pm=21")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Mem = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 6333")]
        [Cycles(CpuLevel.Intel80486, Mem = 6, Source = "i486 PRM (1992), ch26 486prm.txt line 30395; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpLes_C4(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            // Register source (mod=11) → #UD on 80186+ (see OpLds_C5).
            if (m.IsRegister && cpu.IllegalFormRaisesUd)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            // The far pointer: m16:16 (offset word, selector at +2) under a 16-bit operand size,
            // m32:16 (offset dword, selector at +4) under a 32-bit one, at a 16- or 32-bit EA
            // (Operand.ReadFarPointer; before 2026-11-04 a 32-bit EA above 64 KB was cut to 16 bits).
            Operand.ReadFarPointer(ref cpu, in m, out uint farOffset, out ushort farSelector);
            Operand.WriteSeg(ref cpu, 0, farSelector);
            // The segment register is loaded FIRST: a load that faults throws, so the
            // register below is not written and the restarted instruction finds it as
            // it was (80386 PRM section 9.1; Intel's LDS/LES/LFS/LGS/LSS pseudocode
            // checks and loads the segment before DEST is written).
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, farOffset);
            }
            else
            {
                Operand.WriteReg16(ref cpu, m.Reg, (ushort)farOffset);
            }
        }

        // ── 0x98 / 0x99 — CBW / CWD ─────────────────────────────────────

        /// <summary>
        /// <c>0x98</c> — CBW / CWDE. With a 16-bit operand size (the default
        /// and the only form on 8086..80286) this is CBW: sign-extend AL into
        /// AX. With a 32-bit operand size (80386+, <c>0x66</c> prefix) it is
        /// CWDE: sign-extend AX into EAX (the full 32-bit register, so the
        /// upper half is overwritten with the sign of AX, not preserved).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-52")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-57, printed as 2(2); iAPX 186 data sheet (210451-002, Dec 1982) page 50")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-27")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Source = "80386 PRM (1986), 386INTEL.PT2 line 3919")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 24924; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpCbw_98(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                // CWDE — sign-extend the 16-bit AX into the 32-bit EAX.
                cpu.EAX = (uint)(int)(short)cpu.AX;
                return;
            }
            cpu.AX = (ushort)(sbyte)(cpu.AX & 0xFF);
        }

        /// <summary>
        /// <c>0x99</c> — CWD / CDQ. With a 16-bit operand size this is CWD:
        /// sign-extend AX into DX:AX (DX = 0xFFFF if AX is negative, else 0).
        /// With a 32-bit operand size (80386+, <c>0x66</c> prefix) it is CDQ:
        /// sign-extend EAX into EDX:EAX (EDX = 0xFFFFFFFF if EAX is negative,
        /// else 0 — the full EDX is written, upper half not preserved).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 5, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-54")]
        [Cycles(CpuLevel.Intel80186, Reg = 4, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-65, printed as 5(4); iAPX 186 data sheet (210451-002, Dec 1982) page 50")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-35")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 4326")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 25382; App E 486prm.txt line 35342 (page E-6, PDF p.818)")]
        internal static void OpCwd_99(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                // CDQ — sign-extend the 32-bit EAX into the 32-bit EDX.
                cpu.EDX = (cpu.EAX & 0x80000000u) != 0 ? 0xFFFFFFFFu : 0x00000000u;
                return;
            }
            cpu.DX = (cpu.AX & 0x8000) != 0 ? (ushort)0xFFFF : (ushort)0x0000;
        }

        // ── 0x9B — WAIT — NOP on 8086 ──────────────────────────────────

        /// <summary><c>0x9B</c> — WAIT: would wait for the FPU's BUSY pin; on our model it's a NOP.</summary>
        /// <remarks>
        /// On the 80286 and later, WAIT raises the device-not-available fault (#NM,
        /// vector 7) when CR0.MP and CR0.TS are both set (80386 Programmer's Reference
        /// Manual, WAIT: "#NM if both MP and TS in CR0 are set"; the 80286 MSW has the
        /// same MP and TS bits). That is how an OS saves the coprocessor state lazily
        /// after a task switch.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 3, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-67; printed as 3+5n, the wait of 5n is not charged. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-165 and iAPX 86,88,186,188 User's Manual (210912-001, 1985) Table 1-16 print 4+5n")]
        [Cycles(CpuLevel.Intel80186, Reg = 6, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-165, printed as 4+5n(6); 80C186XL data sheet (272431-005, 2002) page 47, printed as 6 if TEST = 0")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-113")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 9726; printed as 6 min.")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 34015; printed as the range 1-3, the low end is charged")]
        internal static void OpWait_9B(ref CpuState8086 cpu)
        {
            if (cpu.Level >= (byte)CpuLevel.Intel80286 && (cpu.CR0 & (Cr0Mp | Cr0Ts)) == (Cr0Mp | Cr0Ts))
            {
                cpu.EIP = cpu.InstructionStartEip;   // a fault: the saved CS:IP is the WAIT itself
                MemoryAccess.DropFetchBlock(ref cpu);
                cpu.FaultRaisedThisInstruction = true;   // a fault: no single-step trap follows
                RaiseInterrupt(ref cpu, 7);
                return;
            }

            // With a math unit fitted, WAIT reports a pending unmasked floating-point error
            // (#MF with CR0.NE set, or waiting for IGNNE# with NE clear).
            MathUnit.X87MathUnit? unit = cpu.FloatUnit;
            if (unit != null)
            {
                MathUnit.X87Instructions.Wait(ref cpu, unit);
            }
        }

        // CR0 (the 80286 MSW) coprocessor bits: MP = monitor coprocessor, EM = emulate
        // coprocessor, TS = task switched.
        private const uint Cr0Mp = 0x2u;
        private const uint Cr0Em = 0x4u;
        private const uint Cr0Ts = 0x8u;

        // ── 0xD8..0xDF — ESC — FPU coprocessor passthrough ──────────────

        /// <summary>
        /// <c>0xD8..0xDF</c> — ESC: 8087 FPU coprocessor opcode. On a bare
        /// 8086 (no FPU) this consumes the ModR/M byte (and any displacement)
        /// to keep the instruction stream aligned, then does nothing. The
        /// legacy <c>ESC.cs</c> follows the same approach.
        /// </summary>
        /// <remarks>
        /// <para>On the 80286 and later an ESC instruction raises the device-not-available
        /// fault (#NM, vector 7) when CR0.EM or CR0.TS is set (80386 Programmer's Reference
        /// Manual, chapter 9, interrupt 7: "the processor executes an ESC instruction and
        /// the EM bit of CR0 is set", or "an ESC instruction and the TS bit of CR0 is set").
        /// EM = 1 is how a system with no coprocessor emulates one in software: every ESC
        /// traps to the emulator, which reads the instruction at the saved CS:IP.</para>
        /// <para>Before 2026-11-02 ESC was skipped on every CPU, whatever CR0 said. QNX 4
        /// runs with EM = 1 and its floating-point code ran as if every ESC were not there;
        /// the demo floppy triple-faulted after its loader reached 100%.</para>
        /// <para>With EM = 0 and TS = 0 the fitted math unit runs the instruction
        /// (<see cref="MathUnit.X87Instructions"/>, the i486 DX). Without one the instruction is
        /// decoded and skipped as before.</para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Mem = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-54; printed as 2 (register) and 8+EA (memory)")]
        [Cycles(CpuLevel.Intel80186, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-73 prints 2 (register) and 6 (memory, address included); 80186/80188 data sheet (272430-002, Nov 1994) page 31 prints 6 for every form; not printed (BUGS.md, Intel x86 80186 and 80286 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80286, Reg = 15, Mem = 28, Source = "80286 PRM (210498-005, 1987): no ESC page in Appendix B; the M80C286 data sheet (271103-001, 1990) page 58 prints only a range, 9-20. Measured on a real 80286 (SingleStepTests hardware recordings, D8, every address form): 15 clocks for the register form and 28 plus the address cost for the memory form, against MOV (2,mem=5, page B-73) and TEST (2,mem=6, page B-110) of the same length. The time includes the processor's own I/O writes to the coprocessor ports 00F8h and 00FCh, answered without wait states")]
        [Cycles(CpuLevel.Intel80386, Source = "80386 PRM (1986), 386INTEL.PT2: no ESC timing row (coprocessor timing is in the 80387 manual, not supplied); not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, Source = "i486 PRM (1992), 486prm.txt App E Table 10.3 (line 36152 on, PDF p.828-832) and the ch26 F... pages give one time per floating-point instruction, not one ESC figure; not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        internal static void OpEsc_D8(ref CpuState8086 cpu)
        {
            if (cpu.Level >= (byte)CpuLevel.Intel80286 && (cpu.CR0 & (Cr0Em | Cr0Ts)) != 0)
            {
                cpu.EIP = cpu.InstructionStartEip;   // a fault: the saved CS:IP is the ESC itself
                MemoryAccess.DropFetchBlock(ref cpu);
                cpu.FaultRaisedThisInstruction = true;   // a fault: no single-step trap follows
                RaiseInterrupt(ref cpu, 7);
                return;
            }

            // A math unit is fitted (the i486 DX): it runs the instruction.
            MathUnit.X87MathUnit? unit = cpu.FloatUnit;
            if (unit != null)
            {
                MathUnit.X87Instructions.Execute(ref cpu, unit);
                return;
            }

            // Decode and discard — keeps IP aligned, allows for memory-operand
            // bus cycles the real coprocessor would observe.
            _ = ModRm.Decode(ref cpu);
        }

        // ── 0xD6 — SALC (undocumented) ─────────────────────────────────

        /// <summary>
        /// <c>0xD6</c> — SALC ("Set AL on Carry"): <c>AL = CF ? 0xFF : 0x00</c>;
        /// no flags changed. Undocumented on the original 8086/8088 but
        /// present in silicon and exercised by SingleStepTests/8088.
        /// RCA 2026-05-17: dispatch table previously mapped 0xD6 to
        /// OpInvalid; baseline showed 4 / 100 (4 %) pass — that 4 % was
        /// purely the cases where AL happened to already match the
        /// expected value by coincidence. Legacy reference: not
        /// implemented in Emulated.HW (legacy treats as illegal); the
        /// SingleStepTests/8088 trace is the authority here.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel8086, Reg = 3, Taken = 4, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 4-13 page 4-34 lists D6 as (not used), so no printed count; measured on a real 8086 and 8088 (SingleStepTests hardware recordings, D6): 3 clocks with carry clear, 4 with carry set (Taken); NOP 3 and CLC 2 measure as Intel prints them in the same recordings")]
        [Cycles(CpuLevel.Intel80186, Source = "80C186 User's Manual (272164-001, 1992), Table C.2 page C-14 lists D6 as (not used); not printed (BUGS.md, Intel x86 80186 and 80286 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80286, Reg = 4, Taken = 3, Source = "80286 PRM (210498-005, 1987), not in Appendix B, so no printed count; measured on a real 80286 (SingleStepTests hardware recordings, D6): 4 clocks with carry clear, 3 with carry set (Taken), against NOP (3, page B-78) and CLC (2, page B-28) in the same recordings")]
        [Cycles(CpuLevel.Intel80386, Source = "80386 PRM (1986), not in 386INTEL.PT2; not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, Source = "i486 PRM (1992), not in 486prm.txt; not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        internal static void OpSalc_D6(ref CpuState8086 cpu)
        {
            byte al = cpu.CF ? (byte)0xFF : (byte)0x00;
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | al);

            // The real chips take a different time with carry set (8086/8088: one clock more,
            // 80286: one clock less), so the carry path is charged the label's Taken count.
            if (cpu.CF)
            {
                cpu.BranchTaken = 1;
            }
        }
    }
}
