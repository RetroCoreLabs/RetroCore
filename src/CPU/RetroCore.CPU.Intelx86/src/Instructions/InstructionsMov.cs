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
    /// MOV instruction family for the Intel 8086 / 8088 — every variant from
    /// the Intel 8086 Family User's Manual (October 1979) Appendix A. Flags
    /// are unaffected by every MOV variant (the spec is explicit on this).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage</b> (this file):
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0x88 / 0x89</c> — MOV r/m, r (byte / word) — reg field is the SOURCE.</description></item>
    ///   <item><description><c>0x8A / 0x8B</c> — MOV r, r/m (byte / word) — reg field is the DESTINATION.</description></item>
    ///   <item><description><c>0x8C</c> — MOV r/m16, sreg — segment register read.</description></item>
    ///   <item><description><c>0x8E</c> — MOV sreg, r/m16 — segment register load; writing SS sets the one-instruction interrupt inhibit per 8086 errata §2.7.5.</description></item>
    ///   <item><description><c>0xA0 / 0xA1</c> — MOV AL/AX, moffs — load accumulator from a direct 16-bit offset (default segment DS, override-aware).</description></item>
    ///   <item><description><c>0xA2 / 0xA3</c> — MOV moffs, AL/AX — store accumulator at a direct 16-bit offset.</description></item>
    ///   <item><description><c>0xB0..0xB7</c> — MOV r8, imm8 — eight immediate-byte loads (AL/CL/DL/BL/AH/CH/DH/BH).</description></item>
    ///   <item><description><c>0xB8..0xBF</c> — MOV r16, imm16 — eight immediate-word loads (AX/CX/DX/BX/SP/BP/SI/DI).</description></item>
    ///   <item><description><c>0xC6 / 0xC7</c> — MOV r/m, imm — Group 11 form; on real 8086 silicon the only legal reg-field value is 0, everything else is reserved.</description></item>
    /// </list>
    /// <para>
    /// <b>Legacy semantic reference:</b> <c>Emulated.HW/Intel/CPU/IX86/Instructions/MOV.cs</c>
    /// (the legacy InstructionSet.MOV() body). The legacy routes every variant
    /// through its operand framework (<c>GetOperand8/16</c> + <c>SetOperand8/16</c>);
    /// the new shape spreads the same semantics across one handler per opcode
    /// because the dispatch table indexes the opcode byte directly. Behaviour
    /// is identical.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── 0x88 / 0x89 — MOV r/m, r (reg = source) ──────────────────────

        /// <summary>
        /// <c>0x88</c> — MOV r/m8, r8. The ModR/M <c>reg</c> field names the
        /// source byte register; the <c>r/m</c> field selects the destination
        /// (register-direct or memory operand). Flags unaffected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Mem = 9, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 2 and 9+EA (memory, register)")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Mem = 12, Source = "iAPX 186 data sheet (210451-002, Dec 1982) page 48 and 80C186XL data sheet (272431-005, 2002) page 42, both printed as 2/12. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117 has the counts of load and store the other way round, 9(9)+EA; the two data sheets are followed")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Mem = 3, Source = "80286 PRM (210498-005, 1987), page B-73; printed as 2,mem=3")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6868")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30965; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_88_RmR_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte src = Operand.ReadReg8(in cpu, m.Reg);
            Operand.WriteRm8(ref cpu, in m, src);
        }

        /// <summary>
        /// <c>0x89</c> — MOV r/m16, r16. Word variant of <see cref="OpMov_88_RmR_Byte"/>;
        /// reg field is the source word register. Flags unaffected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Mem = 9, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 2 and 9+EA (memory, register)")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Mem = 12, Source = "iAPX 186 data sheet (210451-002, Dec 1982) page 48 and 80C186XL data sheet (272431-005, 2002) page 42, both printed as 2/12. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117 has the counts of load and store the other way round, 9(9)+EA; the two data sheets are followed")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Mem = 3, Source = "80286 PRM (210498-005, 1987), page B-73; printed as 2,mem=3")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6869")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30966; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_89_RmR_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                Operand.WriteRm32(ref cpu, in m, Operand.ReadReg32(in cpu, m.Reg));
                return;
            }
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            Operand.WriteRm16(ref cpu, in m, src);
        }

        // ── 0x8A / 0x8B — MOV r, r/m (reg = destination) ─────────────────

        /// <summary>
        /// <c>0x8A</c> — MOV r8, r/m8. The ModR/M <c>reg</c> field names the
        /// destination byte register; the <c>r/m</c> field selects the source.
        /// Flags unaffected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Mem = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 2 and 8+EA (register, memory)")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Mem = 9, Source = "iAPX 186 data sheet (210451-002, Dec 1982) page 48 and 80C186XL data sheet (272431-005, 2002) page 42, both printed as 2/9. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117 has the counts of load and store the other way round, 8(12)+EA; the two data sheets are followed")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Mem = 5, Source = "80286 PRM (210498-005, 1987), page B-73; printed as 2,mem=5")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 6871")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30968; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_8A_RRm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            byte src = Operand.ReadRm8(ref cpu, in m);
            Operand.WriteReg8(ref cpu, m.Reg, src);
        }

        /// <summary>
        /// <c>0x8B</c> — MOV r16, r/m16. Word variant of <see cref="OpMov_8A_RRm_Byte"/>.
        /// Flags unaffected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Mem = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 2 and 8+EA (register, memory)")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Mem = 9, Source = "iAPX 186 data sheet (210451-002, Dec 1982) page 48 and 80C186XL data sheet (272431-005, 2002) page 42, both printed as 2/9. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117 has the counts of load and store the other way round, 8(12)+EA; the two data sheets are followed")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Mem = 5, Source = "80286 PRM (210498-005, 1987), page B-73; printed as 2,mem=5")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 6872")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30969; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_8B_RRm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, Operand.ReadRm32(ref cpu, in m));
                return;
            }
            ushort src = Operand.ReadRm16(ref cpu, in m);
            Operand.WriteReg16(ref cpu, m.Reg, src);
        }

        // ── 0x8C — MOV r/m16, sreg ───────────────────────────────────────

        /// <summary>
        /// <c>0x8C</c> — MOV r/m16, sreg. The ModR/M <c>reg</c> field selects
        /// the source segment register (0=ES, 1=CS, 2=SS, 3=DS); the
        /// destination is a 16-bit r/m operand. Flags unaffected. The reg
        /// field's bit 2 is ignored before the 80286: only the low two bits select (measured on an 8088,
        /// SingleStepTests/8088, file 8C; the 80186 is taken to do the same, not measured).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Mem = 9, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 2 (reg16, seg-reg) and 9+EA (memory, seg-reg)")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Mem = 11, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117, printed as 2(2) and 9(11)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 48, printed as 2/11")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Mem = 3, Source = "80286 PRM (210498-005, 1987), page B-73; printed as 2,mem=3")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6874")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 30971; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpMov_8C_RmSeg(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            int sreg = m.Reg & 0x7;
            // Storing a segment register: reg 6/7 are not segment registers and
            // FS/GS (4/5) exist only on the 80386+. The 80286 raises #UD for
            // 4/5/6/7 (it has no FS/GS); the 80386+ accept 4/5 and #UD 6/7.
            // (Unlike the load form 0x8E, storing CS via reg 1 is legal.)
            if (cpu.MovToCsRaisesUd)
            {
                bool illegal = sreg == 6 || sreg == 7
                    || ((sreg == 4 || sreg == 5) && !cpu.HasFsGs);
                if (illegal)
                {
                    RaiseInvalidOpcode(ref cpu);
                    return;
                }
            }
            else
            {
                sreg &= 3;
            }
            ushort src = Operand.ReadSeg(in cpu, sreg);
            // MOV r32, Sreg (80386+ operand-size-32, register destination only):
            // the 16-bit selector is zero-extended into the full 32-bit register
            // — the upper half is cleared, not preserved. A MEMORY destination
            // always stores just the 16-bit selector regardless of operand size
            // (Intel SDM MOV), so the op32 widening applies only to a register.
            if (cpu.OperandSize == 4 && m.IsRegister)
            {
                Operand.WriteReg32(ref cpu, m.Rm, src);
                return;
            }
            Operand.WriteRm16(ref cpu, in m, src);
        }

        // ── 0x8E — MOV sreg, r/m16 ───────────────────────────────────────

        /// <summary>
        /// <c>0x8E</c> — MOV sreg, r/m16. Loads a segment register from a
        /// 16-bit r/m source. When the destination is SS, the 8086 sets the
        /// one-instruction interrupt-inhibit latch (errata §2.7.5) so the
        /// next instruction — typically a SP load — completes atomically with
        /// the SS change. <see cref="Operand.WriteSeg"/> applies the latch.
        /// Flags unaffected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Mem = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 2 (seg-reg, reg16) and 8+EA (seg-reg, mem16)")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Mem = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117, printed as 2(2) and 8(9)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 48, printed as 2/9")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Mem = 5, Protected = 17, Source = "80286 PRM (210498-005, 1987), page B-73; printed as 2,pm=17 (register) and 5,pm=19 (memory)")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 6875")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 30972 prints 3/9; App E 486prm.txt line 35529 (page E-8, PDF p.820) prints 3/9 RV/P for both reg and memory")]
        internal static void OpMov_8E_SegRm(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            int sreg = m.Reg & 0x7;
            // 80286+ segment-load #UD rules (Intel SDM MOV, "#UD if attempt is
            // made to load CS" + invalid segment-register encodings):
            //  - reg 1 (CS): #UD — was a valid undocumented CS load on the
            //    8086/8088 AND the 80186; Intel made it #UD on the 80286.
            //  - reg 6 / 7: not segment registers — always #UD on 80286+.
            //  - reg 4 (FS) / 5 (GS): exist only on the 80386+; on the 80286
            //    they are #UD, on the 80386+ they are the valid FS/GS loads.
            // The 8086/8088/80186 have no #UD here and look at the low two bits only.
            if (cpu.MovToCsRaisesUd)
            {
                bool illegal = sreg == 1 || sreg == 6 || sreg == 7
                    || ((sreg == 4 || sreg == 5) && !cpu.HasFsGs);
                if (illegal)
                {
                    RaiseInvalidOpcode(ref cpu);
                    return;
                }
            }
            else
            {
                sreg &= 3;
            }
            ushort src = Operand.ReadRm16(ref cpu, in m);
            Operand.WriteSeg(ref cpu, sreg, src);
            // MOV SS holds off interrupts until the next instruction has run (i486 PRM
            // 1992, 486prm.txt lines 10087-10091).
            if (sreg == 2)
            {
                cpu.InterruptInhibit = true;
            }
        }

        // ── 0xA0..0xA3 — MOV accumulator <-> moffs ───────────────────────

        /// <summary>
        /// <c>0xA0</c> — MOV AL, moffs8. Loads AL from <c>[seg:disp16]</c>
        /// where <c>seg</c> is DS by default and an override prefix wins.
        /// Flags unaffected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 10 (accumulator, memory), no EA")]
        [Cycles(CpuLevel.Intel80186, Reg = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117, printed as 10(8); 80C186XL data sheet (272431-005, 2002) page 42, the same. iAPX 186 data sheet (210451-002, Dec 1982) page 48 has load and store the other way round, 9")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Source = "80286 PRM (210498-005, 1987), page B-73")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 6876")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30973; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_A0_AlMoffs(ref CpuState8086 cpu)
        {
            // The moffs displacement width follows the ADDRESS size: a 16-bit
            // offset by default, a 32-bit offset under the 0x67 prefix (80386+).
            if (cpu.AddressSize == 4)
            {
                uint offset32 = MemoryAccess.FetchDword(ref cpu);
                Translation.SegmentRegisterIndex.Use(ref cpu, ResolveDataSegment(in cpu));
                cpu.AX = (ushort)((cpu.AX & 0xFF00) | MemoryAccess.ReadByte32(ref cpu, offset32));
                return;
            }
            ushort offset = MemoryAccess.FetchWord(ref cpu);
            Translation.SegmentRegisterIndex.Use(ref cpu, ResolveDataSegment(in cpu));
            byte v = MemoryAccess.ReadByte(ref cpu, offset);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | v);
        }

        /// <summary>
        /// <c>0xA1</c> — MOV AX, moffs16 (16-bit operand size) or
        /// MOV EAX, moffs32 (32-bit operand size, 80386+). Word/dword
        /// variant of <see cref="OpMov_A0_AlMoffs"/>. Flags unaffected.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>32-bit accumulator move (80386+ — Wave 4.5b.2):</b> when
        /// <see cref="CpuState8086.OperandSize"/> is 4 the instruction
        /// fetches a 32-bit value from <c>[seg:offset16]</c> into EAX. The
        /// offset itself is still a 16-bit displacement in 16-bit address
        /// mode; a 32-bit displacement only applies under the 0x67
        /// address-size override which 80386+ tables consume in the prefix
        /// loop. v1 supports 16-bit address-mode 32-bit-data form only —
        /// the most common case in 32-bit data on a 16-bit address-space
        /// 80386 program.
        /// </para>
        /// <para>
        /// The OperandSize branch is per-instruction; on 8086 / 80186 /
        /// 80286 silicon the prefix loop never sets OperandSize to 4 so
        /// the branch is always predicted false and folds out of the hot
        /// path. On 80386+ with 0x66 prefix the branch is taken — JIT
        /// inlining of <see cref="MemoryAccess.ReadDword"/> keeps the path
        /// tight.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 10 (accumulator, memory), no EA")]
        [Cycles(CpuLevel.Intel80186, Reg = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117, printed as 10(8); 80C186XL data sheet (272431-005, 2002) page 42, the same. iAPX 186 data sheet (210451-002, Dec 1982) page 48 has load and store the other way round, 9")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Source = "80286 PRM (210498-005, 1987), page B-73")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 6877")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30974; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_A1_AxMoffs(ref CpuState8086 cpu)
        {
            // Address size (0x67) selects the offset width; operand size (0x66)
            // selects the data width — the two axes are independent on 80386+.
            if (cpu.AddressSize == 4)
            {
                uint offset32 = MemoryAccess.FetchDword(ref cpu);
                Translation.SegmentRegisterIndex.Use(ref cpu, ResolveDataSegment(in cpu));
                if (cpu.OperandSize == 4)
                {
                    cpu.EAX = MemoryAccess.ReadDword32(ref cpu, offset32);
                }
                else
                {
                    cpu.AX = MemoryAccess.ReadWord32(ref cpu, offset32);
                }
                return;
            }
            ushort offset = MemoryAccess.FetchWord(ref cpu);
            Translation.SegmentRegisterIndex.Use(ref cpu, ResolveDataSegment(in cpu));
            if (cpu.OperandSize == 4)
            {
                // 80386+ — MOV EAX, moffs32.
                cpu.EAX = MemoryAccess.ReadDword(ref cpu, offset);
            }
            else
            {
                // 8086..80286 (and 80386+ default 16-bit mode) — MOV AX, moffs16.
                cpu.AX = MemoryAccess.ReadWord(ref cpu, offset);
            }
        }

        /// <summary>
        /// <c>0xA2</c> — MOV moffs8, AL. Stores AL at <c>[seg:disp16]</c>.
        /// Flags unaffected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 10 (memory, accumulator), no EA")]
        [Cycles(CpuLevel.Intel80186, Reg = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117, printed as 10(9); 80C186XL data sheet (272431-005, 2002) page 42, the same. iAPX 186 data sheet (210451-002, Dec 1982) page 48 has load and store the other way round, 8")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-73")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6879")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30976; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_A2_MoffsAl(ref CpuState8086 cpu)
        {
            // Offset width follows the ADDRESS size (0x67 → 32-bit offset).
            if (cpu.AddressSize == 4)
            {
                uint offset32 = MemoryAccess.FetchDword(ref cpu);
                Translation.SegmentRegisterIndex.Use(ref cpu, ResolveDataSegment(in cpu));
                MemoryAccess.WriteByte32(ref cpu, offset32, (byte)(cpu.AX & 0xFF));
                return;
            }
            ushort offset = MemoryAccess.FetchWord(ref cpu);
            Translation.SegmentRegisterIndex.Use(ref cpu, ResolveDataSegment(in cpu));
            MemoryAccess.WriteByte(ref cpu, offset, (byte)(cpu.AX & 0xFF));
        }

        /// <summary>
        /// <c>0xA3</c> — MOV moffs16, AX (16-bit operand size) or
        /// MOV moffs32, EAX (32-bit operand size, 80386+). Word/dword
        /// variant of <see cref="OpMov_A2_MoffsAl"/>. Flags unaffected.
        /// See <see cref="OpMov_A1_AxMoffs"/> for the 32-bit branch
        /// rationale.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 10 (memory, accumulator), no EA")]
        [Cycles(CpuLevel.Intel80186, Reg = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117, printed as 10(9); 80C186XL data sheet (272431-005, 2002) page 42, the same. iAPX 186 data sheet (210451-002, Dec 1982) page 48 has load and store the other way round, 8")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-73")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6880")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30977; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_A3_MoffsAx(ref CpuState8086 cpu)
        {
            // Address size (0x67) selects the offset width; operand size (0x66)
            // selects the data width — independent axes on 80386+.
            if (cpu.AddressSize == 4)
            {
                uint offset32 = MemoryAccess.FetchDword(ref cpu);
                Translation.SegmentRegisterIndex.Use(ref cpu, ResolveDataSegment(in cpu));
                if (cpu.OperandSize == 4)
                {
                    MemoryAccess.WriteDword32(ref cpu, offset32, cpu.EAX);
                }
                else
                {
                    MemoryAccess.WriteWord32(ref cpu, offset32, cpu.AX);
                }
                return;
            }
            ushort offset = MemoryAccess.FetchWord(ref cpu);
            Translation.SegmentRegisterIndex.Use(ref cpu, ResolveDataSegment(in cpu));
            if (cpu.OperandSize == 4)
            {
                // 80386+ — MOV moffs32, EAX.
                MemoryAccess.WriteDword(ref cpu, offset, cpu.EAX);
            }
            else
            {
                // 8086..80286 (and 80386+ default 16-bit mode) — MOV moffs16, AX.
                MemoryAccess.WriteWord(ref cpu, offset, cpu.AX);
            }
        }

        // ── 0xB0..0xB7 — MOV r8, imm8 ────────────────────────────────────

        /// <summary>
        /// <c>0xB0..0xB7</c> — MOV r8, imm8. The low three bits of the opcode
        /// select the destination byte register per the 8-bit reg encoding
        /// (AL/CL/DL/BL/AH/CH/DH/BH); the next byte at CS:IP is the immediate
        /// value. Flags unaffected. One handler covers all eight encodings —
        /// the dispatch wires the same handler at slots 0xB0..0xB7 and the
        /// handler recovers the register index from <see cref="CpuState8086.CurrentOpcode"/>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 4 (register, immediate)")]
        [Cycles(CpuLevel.Intel80186, Reg = 3, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117, printed as 4(3-4); iAPX 186 data sheet (210451-002, Dec 1982) page 48, printed as 3-4, 8/16-bit: this is the 8-bit form")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-73")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6882")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30979 (OCR rows shifted); App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_B0_R8_Imm(ref CpuState8086 cpu)
        {
            byte imm = MemoryAccess.FetchByte(ref cpu);
            int regIndex = cpu.CurrentOpcode & 0x07;
            Operand.WriteReg8(ref cpu, regIndex, imm);
        }

        // ── 0xB8..0xBF — MOV r16, imm16 ──────────────────────────────────

        /// <summary>
        /// <c>0xB8..0xBF</c> — MOV r16, imm16. The low three bits of the
        /// opcode select the destination word register per the 16-bit reg
        /// encoding (AX/CX/DX/BX/SP/BP/SI/DI); the next two bytes at CS:IP
        /// form the little-endian immediate. Flags unaffected. One handler
        /// covers all eight encodings.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 4 (register, immediate)")]
        [Cycles(CpuLevel.Intel80186, Reg = 4, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117, printed as 4(3-4); iAPX 186 data sheet (210451-002, Dec 1982) page 48, printed as 3-4, 8/16-bit: this is the 16-bit form")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-73")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6883")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30980 (OCR rows shifted); App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_B8_R16_Imm(ref CpuState8086 cpu)
        {
            int regIndex = cpu.CurrentOpcode & 0x07;
            if (cpu.OperandSize == 4)
            {
                // MOV r32, imm32 (80386+).
                Operand.WriteReg32(ref cpu, regIndex, MemoryAccess.FetchDword(ref cpu));
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            Operand.WriteReg16(ref cpu, regIndex, imm);
        }

        // ── 0xC6 / 0xC7 — MOV r/m, imm  (Group 11) ───────────────────────

        /// <summary>
        /// <c>0xC6</c> — MOV r/m8, imm8. Group-11 form: the ModR/M reg field
        /// must be 0 on real 8086 silicon (all other reg values are reserved
        /// and produce undefined behaviour). The immediate byte follows the
        /// ModR/M + any displacement bytes. Flags unaffected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Mem = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 4 (register, immediate) and 10+EA (memory, immediate)")]
        [Cycles(CpuLevel.Intel80186, Reg = 3, Mem = 12, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117, printed as 4(3-4) (register, immediate) and 10(12-13)+EA (memory, immediate), the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 48, printed as 12-13, 8/16-bit: this is the 8-bit form")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Mem = 3, Source = "80286 PRM (210498-005, 1987), page B-73; printed as 2,mem=3")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6885")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30982; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_C6_RmImm_Byte(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            // Group-11 MOV r/m,imm — only reg field 0 is valid. The 80186+
            // raise #UD for any non-zero reg field; the 8086/8088 tolerated it
            // (did the write). Gate so 8086/8088 behaviour is unchanged.
            if (m.Reg != 0 && cpu.IllegalFormRaisesUd)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            byte imm = MemoryAccess.FetchByte(ref cpu);
            Operand.WriteRm8(ref cpu, in m, imm);
        }

        /// <summary>
        /// <c>0xC7</c> — MOV r/m16, imm16. Word variant of
        /// <see cref="OpMov_C6_RmImm_Byte"/>. Flags unaffected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Mem = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 4 (register, immediate) and 10+EA (memory, immediate)")]
        [Cycles(CpuLevel.Intel80186, Reg = 4, Mem = 13, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-117, printed as 4(3-4) (register, immediate) and 10(12-13)+EA (memory, immediate), the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 48, printed as 12-13, 8/16-bit: this is the 16-bit form")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Mem = 3, Source = "80286 PRM (210498-005, 1987), page B-73; printed as 2,mem=3")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Mem = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 6886")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Mem = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 30983; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpMov_C7_RmImm_Word(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            // Only reg field 0 is valid (see OpMov_C6_RmImm_Byte) — #UD on 80186+.
            if (m.Reg != 0 && cpu.IllegalFormRaisesUd)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            if (cpu.OperandSize == 4)
            {
                // MOV r/m32, imm32 (80386+).
                Operand.WriteRm32(ref cpu, in m, MemoryAccess.FetchDword(ref cpu));
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            Operand.WriteRm16(ref cpu, in m, imm);
        }

        // ── helpers ───────────────────────────────────────────────────────

        /// <summary>
        /// Pick the effective segment for a data-only access that has no
        /// ModR/M (the moffs MOV variants). Default is DS; the segment-
        /// override prefix wins per the standard prefix priority encoding:
        /// 0=ES, 1=CS, 2=SS, 3=DS, 4=FS, 5=GS (FS/GS are 80386+).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte ResolveDataSegment(in CpuState8086 cpu)
        {
            // The result is the segment REGISTER (not its selector value), so the access
            // uses that register's own cached descriptor (see Translation.SegmentRegisterIndex).
            return Translation.SegmentRegisterIndex.Resolve(in cpu, Translation.SegmentRegisterIndex.Ds);
        }
    }
}
