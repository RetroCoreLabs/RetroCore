//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Common;
using RetroCore.CPU.Intelx86.CycleTiming;
using RetroCore.CPU.Intelx86.Decode;

namespace RetroCore.CPU.Intelx86.Instructions
{
    /// <summary>
    /// 80286+ system and descriptor-table instructions: Group 6 at <c>0x0F 0x00</c> (SLDT, STR,
    /// LLDT, LTR, VERR, VERW), Group 7 at <c>0x0F 0x01</c> (SGDT, SIDT, LGDT, LIDT, SMSW, LMSW
    /// and the 80486's INVLPG), LAR (<c>0x0F 0x02</c>), LSL (<c>0x0F 0x03</c>), CLTS
    /// (<c>0x0F 0x06</c>) and ARPL (<c>0x63</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage</b> (all reach Secondary[0x00] from the
    /// <see cref="DispatchTable.OpTwoByteEscape"/>; the ModR/M.reg field
    /// selects which member of Group 6 runs):
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0x0F 0x00 /0</c> — SLDT r/m16: store Local Descriptor Table register.</description></item>
    ///   <item><description><c>0x0F 0x00 /1</c> — STR r/m16: store Task Register.</description></item>
    ///   <item><description><c>0x0F 0x00 /2</c> — LLDT r/m16: load Local Descriptor Table register.</description></item>
    ///   <item><description><c>0x0F 0x00 /3</c> — LTR r/m16: load Task Register.</description></item>
    ///   <item><description><c>0x0F 0x00 /4</c> — VERR r/m16: verify segment readable.</description></item>
    ///   <item><description><c>0x0F 0x00 /5</c> — VERW r/m16: verify segment writable.</description></item>
    /// </list>
    /// <para>
    /// All six exist only in protected mode: the Group 6 handler raises #UD in real and
    /// virtual-8086 mode before it decodes the ModR/M byte. In protected mode SLDT and STR
    /// store the selector held in LDTR / TR. LLDT and LTR check the descriptor the selector
    /// names in the GDT and load the selector, base, limit and access rights; LTR also marks
    /// the TSS busy. VERR and VERW read the descriptor and set ZF when the segment is
    /// readable / writable and visible at the current privilege level, and clear it otherwise.
    /// </para>
    /// <para>
    /// <b>Group-6 sub-dispatch design.</b> A single primary handler
    /// (<see cref="OpGroup6_0F00_Rm16"/>) is wired into
    /// <c>DispatchTable.Secondary[0x00]</c> for CpuLevel ≥ Intel80286. The
    /// handler decodes the ModR/M byte once and switches on
    /// <c>m.Reg</c> — exactly the same pattern Group 1 / 3 / 4 / 5 already
    /// use in the existing arithmetic / shift / unary handlers. Cheaper
    /// than a second 8-entry indirect-dispatch table because the switch
    /// folds into a jump table the JIT can branch-predict.
    /// </para>
    /// <para>
    /// On pre-80286 silicon (8086 / 8088 / 80186) the
    /// <c>DispatchTable.Primary[0x0F]</c> slot stays at
    /// <see cref="DispatchTable.OpInvalid"/> (the silicon-correct stub for
    /// the 8086 POP CS encoding which no production code uses) so
    /// <c>OpTwoByteEscape</c> never runs and these handlers are unreachable
    /// — the per-CpuLevel filter happens at table-construction time, not
    /// at dispatch time.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // CR0 bit 31 (PG, paging) and bit 0 (PE, protected mode): a write that changes either empties the TLB
        // (see StoreCr0).
        private const uint Cr0PgAndPe = 0x80000001u;

        // PG alone: paging switched on, bit 31 of CR0.
        private const uint Cr0Pg = 0x80000000u;

        /// <summary>
        /// System and gate descriptor types LAR accepts, one bit per type (bit n set = type n
        /// valid): 1, 2, 3, 4, 5, 6, 7, 9, B, C, E and F.
        /// </summary>
        /// <remarks>
        /// 80386 Programmer's Reference Manual (1986), LAR (page 325): "All code and data
        /// segment descriptors are valid for LAR." Its table of special segment and gate types:
        /// 0 Invalid, 1 available 80286 TSS, 2 LDT, 3 busy 80286 TSS, 4 80286 call gate,
        /// 5 task gate, 6 80286 trap gate, 7 80286 interrupt gate valid; 8 invalid; 9 available
        /// 80386 TSS valid; A invalid; B busy 80386 TSS, C 80386 call gate valid; D invalid;
        /// E 80386 trap gate, F 80386 interrupt gate valid.
        /// </remarks>
        private const ushort LarValidSystemTypes = 0xDAFE;

        /// <summary>
        /// System descriptor types LSL accepts, one bit per type: 1, 2, 3, 9 and B (the TSSs
        /// and the LDT; no gate).
        /// </summary>
        /// <remarks>
        /// 80386 Programmer's Reference Manual (1986), LSL (page 342): "Code and data segment
        /// descriptors are valid for LSL", and its table marks types 1, 2, 3, 9 and B valid and
        /// every gate type invalid. The same table's row for type 8 reads "8 Invalid Valid",
        /// with the name column and the answer column disagreeing. Table 6-4 "Valid Descriptor
        /// Types for LSL" in §6.3.6 (page 125) gives "8 (invalid) NO", and §6.3.6 (page 124)
        /// says LSL works only "for segments (data, code, task state, and local descriptor
        /// tables); gate descriptors are inaccessible", so type 8 is taken as invalid.
        /// </remarks>
        private const ushort LslValidSystemTypes = 0x0A0E;

        /// <summary>
        /// Returns true and raises #GP(0) when the
        /// current execution privilege level is non-zero in protected
        /// mode. Privileged instructions (LGDT, LIDT, LLDT, LTR, MOV CR,
        /// MOV DR, INVLPG, CLTS, HLT) call this as their first action.
        /// In real mode (PE=0) returns false without faulting because
        /// silicon has no concept of CPL there.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool RaiseGpIfCplNonZero(ref CpuState8086 cpu)
        {
            if ((cpu.CR0 & 0x1u) == 0) return false;       // real mode — no CPL
            if (CurrentCpl(ref cpu) == 0) return false;     // CPL = 0, OK
            // A fault: the saved CS:EIP names the privileged instruction (i486 PRM 1992,
            // section 9.1). Until 2026-11-09 it named the next one (V86TrapRestartTests).
            RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0);
            return true;
        }


        // ── 0x0F 0x00 — Group 6 sub-dispatch on ModR/M.reg ───────────────

        /// <summary>
        /// <c>0x0F 0x00 /reg</c> — Group 6 entry point. Decodes the ModR/M
        /// byte and dispatches to the per-reg-field operation.
        /// </summary>
        /// <remarks>
        /// The reg-field switch covers 0x00..0x05. Reg-field 6 / 7 are empty in the opcode map and
        /// raise #UD.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80286, SubOp = 0, Reg = 2, Mem = 3, Source = "80286 PRM (210498-005, 1987), page B-102 (SLDT); printed as 2,mem=3")]
        [Cycles(CpuLevel.Intel80286, SubOp = 1, Reg = 2, Mem = 3, Source = "80286 PRM (210498-005, 1987), page B-108 (STR); printed as 2,mem=3")]
        [Cycles(CpuLevel.Intel80286, SubOp = 2, Reg = 17, Mem = 19, Source = "80286 PRM (210498-005, 1987), page B-66 (LLDT); printed as 17,mem=19")]
        [Cycles(CpuLevel.Intel80286, SubOp = 3, Reg = 17, Mem = 19, Source = "80286 PRM (210498-005, 1987), page B-72 (LTR); printed as 17,mem=19")]
        [Cycles(CpuLevel.Intel80286, SubOp = 4, Reg = 14, Mem = 16, Source = "80286 PRM (210498-005, 1987), page B-111 (VERR); printed as 14,mem=16")]
        [Cycles(CpuLevel.Intel80286, SubOp = 5, Reg = 14, Mem = 16, Source = "80286 PRM (210498-005, 1987), page B-111 (VERW); printed as 14,mem=16")]
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Reg = 2, Mem = 2, Protected = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 9210; printed as pm=2 (protected mode only)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Reg = 2, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33497; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Reg = 23, Mem = 27, Protected = 23, Source = "80386 PRM (1986), 386INTEL.PT2 line 9497; printed as pm=23 (protected mode only); printed as pm=27 (protected mode only)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Reg = 2, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33787; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Reg = 20, Mem = 20, Source = "80386 PRM (1986), 386INTEL.PT2 line 6436")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Reg = 11, Mem = 11, Source = "i486 PRM (1992), ch26 486prm.txt line 30514; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Reg = 23, Mem = 27, Protected = 23, Source = "80386 PRM (1986), 386INTEL.PT2 line 6825; printed as pm=23 (protected mode only); printed as pm=27 (protected mode only)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Reg = 20, Mem = 20, Source = "i486 PRM (1992), ch26 486prm.txt line 30925; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 10, Mem = 11, Protected = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 9652; printed as pm=10 (protected mode only); printed as pm=11 (protected mode only)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 11, Mem = 11, Source = "i486 PRM (1992), ch26 486prm.txt line 33939; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 5, Reg = 15, Mem = 16, Protected = 15, Source = "80386 PRM (1986), 386INTEL.PT2 line 9654; printed as pm=15 (protected mode only); printed as pm=16 (protected mode only)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 5, Reg = 11, Mem = 11, Source = "i486 PRM (1992), ch26 486prm.txt line 33940; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        internal static void OpGroup6_0F00_Rm16(ref CpuState8086 cpu)
        {
            // SLDT, STR, LLDT, LTR, VERR and VERW exist only in protected mode: "Interrupt 6;
            // the ... instruction is not recognized in Real Address Mode", and in virtual-8086
            // mode "Same exceptions as in Real Address Mode (because the instruction is not
            // recognized, it will not execute or perform a memory reference)" (i486 PRM 1992,
            // 486prm.txt lines 30548-30552, 30948, 33522, 33809, 34000). The check comes before
            // the ModRM is decoded, so no operand is read. Until 2026-11-10 all six ran in both
            // modes (SystemInstructionsOutsideProtectedModeTests).
            if (!cpu.Pmode || cpu.Vm)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            DecodedModRm m = ModRm.Decode(ref cpu);
            switch (m.Reg)
            {
                case 0: SldtImpl(ref cpu, in m); break;
                case 1: StrImpl(ref cpu, in m); break;
                case 2: LldtImpl(ref cpu, in m); break;
                case 3: LtrImpl(ref cpu, in m); break;
                case 4: VerrImpl(ref cpu, in m); break;
                case 5: VerwImpl(ref cpu, in m); break;
                default:
                    // /6 and /7 are empty in the opcode map (i486 PRM 1992, 486prm.txt lines
                    // 34712-34723) and not on Table 9-3's list of reserved opcodes that do not
                    // raise interrupt 6 (lines 10619-10668), so they are invalid opcodes. Until
                    // 2026-11-10 they were logged and skipped (ReservedGroupEncodingTests).
                    RaiseInvalidOpcode(ref cpu);
                    break;
            }
        }

        // ── /0 — SLDT r/m16 ───────────────────────────────────────────────

        /// <summary>
        /// <c>0x0F 0x00 /0</c> — SLDT r/m16. Store the LDTR selector.
        /// Protected mode only (the group 6 handler raises #UD in real and
        /// virtual-8086 mode). No flags affected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SldtImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            // Reads back the stored LDT selector.
            // After reset LdtrSelector == 0;
            // after LLDT writes it, SLDT round-trips that value.
            Operand.WriteRm16(ref cpu, in m, cpu.LdtrSelector);
        }

        // ── /1 — STR r/m16 ────────────────────────────────────────────────

        /// <summary>
        /// <c>0x0F 0x00 /1</c> — STR r/m16. Store the Task Register selector.
        /// Protected mode only (the group 6 handler raises #UD in real and
        /// virtual-8086 mode). No flags affected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StrImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            // STR stores the TR selector that LTR loaded.
            Operand.WriteRm16(ref cpu, in m, cpu.TrSelector);
        }

        // ── /2 — LLDT r/m16 ───────────────────────────────────────────────

        /// <summary>
        /// <c>0x0F 0x00 /2</c> — LLDT r/m16. Load the LDTR from the selector in r/m16: the
        /// selector, and the base, limit and access rights of the LDT descriptor it names in
        /// the GDT. No flags affected.
        /// </summary>
        /// <remarks>
        /// <para>Protected mode, per the Intel 80386 Programmer's Reference Manual, LLDT:</para>
        /// The checks:
        ///  - CPL other than 0: #GP(0).
        ///  - A null selector (bits 2-15 zero): the LDTR is marked invalid (base and limit 0)
        ///    and the instruction completes; a later use of an LDT selector then faults.
        ///  - A selector with the TI bit set (it would name the LDT itself): #GP(selector).
        ///  - An index past the GDT limit: #GP(selector).
        ///  - A descriptor that is not an LDT (system type 2): #GP(selector).
        ///  - A descriptor that is not present: #NP(selector).
        /// <para>Real and virtual-8086 mode: #UD, raised by the group 6 handler before this
        /// runs. Until 2026-11-10 real mode stored the selector.</para>
        /// <para>Before 2026-11-02 only the selector was stored in protected mode too, so every
        /// LDT selector failed its limit check against a zero LDT limit: MINIX 2.0.4 took a
        /// general protection fault at its first return to a user process (POP ES of an LDT
        /// selector) and panicked.</para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LldtImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            if (RaiseGpIfCplNonZero(ref cpu)) return;
            ushort selector = Operand.ReadRm16(ref cpu, in m);

            if ((selector & 0xFFFC) == 0)
            {
                // Null selector: LDTR marked invalid.
                cpu.LdtrSelector = selector;
                cpu.LdtrBase = 0;
                cpu.LdtrLimit = 0;
                cpu.LdtrAccess = 0;
                return;
            }

            // Each fault below is on the LLDT: the saved EIP names it (i486 PRM 1992, section
            // 9.1). Until 2026-11-10 they saved the next instruction's address (LldtFaultTests).
            ushort errSel = (ushort)(selector & 0xFFFC);
            uint slot = (uint)(selector & 0xFFF8);
            if ((selector & 0x4) != 0 || slot + 7u > cpu.GdtrLimit)
            {
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, errSel);
                return;
            }
            if (!Translation.DescriptorReader.TryRead(ref cpu, selector, out Translation.SegmentDescriptor d)
                || d.IsCodeOrData || d.Type != 0x2)
            {
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, errSel);
                return;
            }
            if (!d.Present)
            {
                RaiseFaultOnInstruction(ref cpu, VectorSegmentNotPresent, errSel);
                return;
            }
            cpu.LdtrSelector = selector;
            cpu.LdtrBase = d.Base;
            cpu.LdtrLimit = d.Limit;
            cpu.LdtrAccess = d.PackAccess();
        }

        // ── /3 — LTR r/m16 ────────────────────────────────────────────────

        /// <summary>
        /// <c>0x0F 0x00 /3</c> — LTR r/m16. Load the Task Register from
        /// r/m16 and mark that TSS descriptor busy. Protected mode only (the
        /// group 6 handler raises #UD in real and virtual-8086 mode). No flags
        /// affected.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LtrImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            if (RaiseGpIfCplNonZero(ref cpu)) return;
            ushort selector = Operand.ReadRm16(ref cpu, in m);
            // i486 PRM 1992, LTR (486prm.txt lines 30929-30944): "The loaded TSS is marked
            // busy"; "#GP(selector) if the object named by the source selector is not a TSS or
            // is already busy; #NP(selector) if the TSS is marked not present". The descriptor
            // must be in the GDT: "TSS descriptors only may reside in the GDT" (line 8952), and
            // the operand "must index to a TSS descriptor in the GDT" (line 8974). A null
            // selector names no TSS, so it is #GP with error code 0. Each fault is on the LTR
            // (the saved EIP names it) and TR is left as it was. Until 2026-11-10 LTR never set
            // the busy bit, returned with no fault for a null selector, and loaded any present
            // descriptor, or only the selector when the descriptor could not be read (LtrTests).
            ushort errSel = (ushort)(selector & 0xFFFC);
            uint slot = (uint)(selector & 0xFFF8);
            if (errSel == 0 || (selector & 0x4) != 0 || slot + 7u > cpu.GdtrLimit)
            {
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, errSel);
                return;
            }
            uint descAddr = cpu.GdtrBase + slot;
            byte access = Translation.SystemMemory.ReadByte(ref cpu, descAddr + 5u);
            // An available TSS: a system descriptor (S, bit 4, clear) of type 1 (80286 TSS) or
            // 9 (80386 / i486 TSS). Types 3 and B are the busy forms of the same two. Type 9 is
            // a TSS on the 80386 and later only; an 80286 does not know it (TaskSwitch.IsTssType
            // gives the place in the 80286 manual) and raises the same #GP(selector): "if the
            // object named by the source selector is not a TSS" (80286 manual of 1987, page B-72).
            byte type = (byte)(access & 0x1F);
            if ((type != 0x01 && type != 0x09) || !Translation.TaskSwitch.IsTssType(ref cpu, type))
            {
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, errSel);
                return;
            }
            if ((access & 0x80) == 0)
            {
                RaiseFaultOnInstruction(ref cpu, VectorSegmentNotPresent, errSel);
                return;
            }
            if (!Translation.DescriptorReader.TryRead(ref cpu, selector, out Translation.SegmentDescriptor d))
            {
                // The checks above are the ones TryRead makes (null, table limit), so this
                // cannot be reached; it fails loudly rather than loading a half-read TSS.
                throw new System.InvalidOperationException(
                    $"LTR {selector:X4}: the TSS descriptor passed the limit and type checks but could not be read");
            }
            Translation.SystemMemory.WriteByte(ref cpu, descAddr + 5u, (byte)(access | 0x02));
            cpu.TrSelector = selector;
            cpu.TrBase = d.Base;
            cpu.TrLimit = d.Limit;
            cpu.TrAccess = (ushort)(d.PackAccess() | 0x02);
        }

        // ── /4 — VERR r/m16 ───────────────────────────────────────────────

        /// <summary>
        /// <c>0x0F 0x00 /4</c> — VERR r/m16. Verify segment selector is
        /// readable. Protected mode only (the group 6 handler raises #UD in
        /// real and virtual-8086 mode). Other flags unchanged.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void VerrImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            ushort selector = Operand.ReadRm16(ref cpu, in m);
            // ZF=1 iff the descriptor is readable.
            cpu.ZF = Translation.DescriptorReader.TryRead(ref cpu, selector, out Translation.SegmentDescriptor d)
                && d.Present
                && (d.IsData || (d.IsCode && d.Readable))
                && SelectorVisibleAtCpl(ref cpu, selector, in d);
        }

        /// <summary>
        /// Privilege visibility used by LAR / LSL /
        /// VERR / VERW: a non-conforming code or data descriptor is only visible
        /// when its DPL is numerically &gt;= the more-privileged of the current
        /// CPL and the selector's RPL. Conforming code segments are always
        /// visible. 80386 PRM section 6.3.6 (the LAR/LSL/VERR/VERW family
        /// shares this DPL / RPL / CPL gate).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="selector">The selector being probed.</param>
        /// <param name="d">The parsed descriptor.</param>
        /// <returns><c>true</c> when the descriptor is visible at the current privilege level.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool SelectorVisibleAtCpl(ref CpuState8086 cpu, ushort selector, in Translation.SegmentDescriptor d)
        {
            bool conforming = d.IsCode && (d.AccessByte & 0x04) != 0;
            if (conforming)
            {
                return true;
            }
            int dpl = (d.AccessByte >> 5) & 0x3;
            int rpl = selector & 0x3;
            int cpl = CurrentCpl(ref cpu);
            int effective = rpl > cpl ? rpl : cpl;
            return dpl >= effective;
        }

        // ── /5 — VERW r/m16 ───────────────────────────────────────────────

        /// <summary>
        /// <c>0x0F 0x00 /5</c> — VERW r/m16. Verify segment selector is
        /// writable. Protected mode only (the group 6 handler raises #UD in
        /// real and virtual-8086 mode). Other flags unchanged.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void VerwImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            ushort selector = Operand.ReadRm16(ref cpu, in m);
            // ZF=1 iff the descriptor is a writable data segment.
            cpu.ZF = Translation.DescriptorReader.TryRead(ref cpu, selector, out Translation.SegmentDescriptor d)
                && d.Present
                && d.IsData
                && d.Writable
                && SelectorVisibleAtCpl(ref cpu, selector, in d);
        }

        // ── Group 7 — 0x0F 0x01 — SGDT/SIDT/LGDT/LIDT/SMSW/LMSW ─────────
        //
        // 80286+ descriptor-table management. ModR/M.reg-field sub-dispatch:
        //   /0 = SGDT m48  — Store GDT register: writes 2-byte limit + 4-byte
        //                    base to a 6-byte memory operand.
        //   /1 = SIDT m48  — Store IDT register (same shape as SGDT).
        //   /2 = LGDT m48  — Load GDT register: reads 6 bytes from memory.
        //   /3 = LIDT m48  — Load IDT register (same shape as LGDT).
        //   /4 = SMSW r/m16 — Store Machine Status Word (CR0 low 16 bits).
        //   /5 reserved.
        //   /6 = LMSW r/m16 — Load Machine Status Word (CR0 low 16 bits).
        //   /7 reserved on 80286 / 80386; INVLPG m on 80486+ (gated separately).
        //
        // SGDT/SIDT store and LGDT/LIDT load GdtrBase / GdtrLimit and IdtrBase /
        // IdtrLimit of the CPU state, with the 80286's 24-bit base and 0xFF 6th
        // byte - see WriteDescriptorTableRegister. SMSW stores the low 16 bits of
        // CR0 (the whole of CR0 into a 32-bit register). LMSW writes bits 0..3 of
        // CR0 and cannot clear PE.

        /// <summary><c>0x0F 0x01</c> — Group 7 primary handler; ModR/M.reg sub-dispatch.</summary>
        /// <remarks>
        /// <c>/7</c> is INVLPG, an 80486 instruction. The dispatch table wires this handler from
        /// the 80286 on, so <c>/7</c> reaches <see cref="InvlpgImpl"/> on every level; that
        /// method raises #UD below the 80486 and for a register operand. <c>/5</c> raises #UD on
        /// every level.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80286, SubOp = 0, Mem = 11, Source = "80286 PRM (210498-005, 1987), page B-101 (SGDT)")]
        [Cycles(CpuLevel.Intel80286, SubOp = 1, Mem = 12, Source = "80286 PRM (210498-005, 1987), page B-101 (SIDT)")]
        [Cycles(CpuLevel.Intel80286, SubOp = 2, Mem = 11, Source = "80286 PRM (210498-005, 1987), page B-65 (LGDT)")]
        [Cycles(CpuLevel.Intel80286, SubOp = 3, Mem = 12, Source = "80286 PRM (210498-005, 1987), page B-65 (LIDT)")]
        [Cycles(CpuLevel.Intel80286, SubOp = 4, Reg = 2, Mem = 3, Source = "80286 PRM (210498-005, 1987), page B-103 (SMSW); printed as 2,mem=3")]
        [Cycles(CpuLevel.Intel80286, SubOp = 6, Reg = 3, Mem = 6, Source = "80286 PRM (210498-005, 1987), page B-67 (LMSW); printed as 3,mem=6")]
        [Cycles(CpuLevel.Intel80386, SubOp = 0, Mem = 9, Source = "80386 PRM (1986), 386INTEL.PT2 line 8991")]
        [Cycles(CpuLevel.Intel80486, SubOp = 0, Mem = 10, Source = "i486 PRM (1992), ch26 486prm.txt line 33250; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 1, Mem = 9, Source = "80386 PRM (1986), 386INTEL.PT2 line 8992")]
        [Cycles(CpuLevel.Intel80486, SubOp = 1, Mem = 10, Source = "i486 PRM (1992), ch26 486prm.txt line 33251; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 2, Mem = 11, Source = "80386 PRM (1986), 386INTEL.PT2 line 6254")]
        [Cycles(CpuLevel.Intel80486, SubOp = 2, Mem = 12, Source = "i486 PRM (1992), App E 486prm.txt line 35871 (page E-12, PDF p.824); ch26 486prm.txt line 30317 prints 11")]
        [Cycles(CpuLevel.Intel80386, SubOp = 3, Mem = 11, Source = "80386 PRM (1986), 386INTEL.PT2 line 6255")]
        [Cycles(CpuLevel.Intel80486, SubOp = 3, Mem = 12, Source = "i486 PRM (1992), App E 486prm.txt line 35871 (page E-12, PDF p.824); ch26 486prm.txt line 30318 prints 11")]
        [Cycles(CpuLevel.Intel80386, SubOp = 4, Reg = 2, Mem = 3, Source = "80386 PRM (1986), 386INTEL.PT2 line 9255")]
        [Cycles(CpuLevel.Intel80486, SubOp = 4, Reg = 2, Mem = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 33539; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        [Cycles(CpuLevel.Intel80386, SubOp = 6, Reg = 10, Mem = 13, Source = "80386 PRM (1986), 386INTEL.PT2 line 6490")]
        [Cycles(CpuLevel.Intel80486, SubOp = 6, Reg = 13, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 30567; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        [Cycles(CpuLevel.Intel80486, SubOp = 7, Mem = 12, Source = "i486 PRM (1992), ch26 486prm.txt line 29274 prints '12 for hit'; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpGroup7_0F01_Rm(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            switch (m.Reg)
            {
                case 0: SgdtImpl(ref cpu, in m); break;
                case 1: SidtImpl(ref cpu, in m); break;
                case 2: LgdtImpl(ref cpu, in m); break;
                case 3: LidtImpl(ref cpu, in m); break;
                case 4: SmswImpl(ref cpu, in m); break;
                case 6: LmswImpl(ref cpu, in m); break;
                case 7: InvlpgImpl(ref cpu, in m); break;     // 80486+ TLB invalidate
                default:
                    // /5 is empty in the opcode map (i486 PRM 1992, 486prm.txt lines
                    // 34712-34723) and not on Table 9-3's list of reserved opcodes that do not
                    // raise interrupt 6 (lines 10619-10668), so it is an invalid opcode. Until
                    // 2026-11-10 it was logged and skipped (ReservedGroupEncodingTests).
                    RaiseInvalidOpcode(ref cpu);
                    break;
            }
        }

        // ── 0x0F 0x02 / 0x03 / 0x06 / 0x63 — LAR, LSL, CLTS, ARPL ──
        //
        // LAR, LSL and ARPL exist only in protected mode: they raise #UD in
        // real and virtual-8086 mode. CLTS clears CR0.TS in every mode, after
        // the privilege check of RaiseGpIfCplNonZero.

        /// <summary><c>0x0F 0x02</c> — LAR r16, r/m16 / LAR r32, r/m32. Load the access rights of the descriptor the selector names.</summary>
        /// <remarks>
        /// 80386 Programmer's Reference Manual (1986), LAR: "r16 := r/m16 masked by FF00",
        /// "r32 := r/m32 masked by 00FxFF00": the destination gets the descriptor's second
        /// doubleword masked; under a 32-bit operand size the whole 32-bit value is loaded, so
        /// bits 20-23 carry the G, B (D), 0 and AVL bits of descriptor byte 6. Software reads the
        /// B bit there to learn whether a stack segment is 32-bit: the QNX 4 kernel tests bit 22
        /// of <c>LAR EDX, EDX</c> on its caller's SS and, when it is clear, cuts ESP down to SP.
        /// The emulator used to return only the 16-bit form, so on a 32-bit stack with ESP =
        /// 0F7C0F44 the kernel cut ESP to 0F44 and its next push faulted on an unmapped page
        /// ("Proc fault 1 ... fault e+2 cs:eip=e1:1a83b ss:esp=d:f40", 2026-11-04).
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80286, Reg = 14, Mem = 16, Source = "80286 PRM (210498-005, 1987), page B-60; printed as 14,mem=16")]
        [Cycles(CpuLevel.Intel80386, Reg = 15, Mem = 16, Protected = 15, Source = "80386 PRM (1986), 386INTEL.PT2 line 6061; printed as pm=15 (protected mode only); printed as pm=16 (protected mode only)")]
        [Cycles(CpuLevel.Intel80486, Reg = 11, Mem = 11, Source = "i486 PRM (1992), ch26 486prm.txt line 30119; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        internal static void OpLar_0F02(ref CpuState8086 cpu)
        {
            // "Interrupt 6; the LAR instruction is unrecognized in Real Address Mode", and the
            // same in virtual-8086 mode (i486 PRM 1992, 486prm.txt line 30174). Until 2026-11-10
            // real mode cleared ZF and went on, and virtual-8086 mode ran LAR
            // (SystemInstructionsOutsideProtectedModeTests).
            if (!cpu.Pmode || cpu.Vm)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            DecodedModRm m = ModRm.Decode(ref cpu);
            ushort selector = Operand.ReadRm16(ref cpu, in m);
            // The descriptor type must be one LAR accepts (LarAcceptsType: every code and data
            // descriptor, and the system and gate types of the manual's LAR table). There is NO
            // present check: the 80386 manual's LAR page clears ZF only "If the selector is
            // invisible or of the wrong type", and chapter 6 (pointer validation) lists the
            // failures as RPL or CPL above DPL, or a selector outside the table limit. A
            // not-present descriptor is answered like any other. Windows 3.1 depends on this:
            // KRNL386 runs LAR on the handle of a segment not yet loaded from disk (its
            // descriptor is marked not present), and when LAR refused it the kernel never loaded
            // the segment and called into zeros ("Standard Mode: Fault outside of MS-DOS
            // Extender", CS=0387 IP=2AC0).
            if (!Translation.DescriptorReader.TryRead(ref cpu, selector, out Translation.SegmentDescriptor d)
                || !LarAcceptsType(in d)
                || !SelectorVisibleAtCpl(ref cpu, selector, in d))
            {
                cpu.ZF = false;
                return;
            }
            cpu.ZF = true;
            // LAR returns bits 8..23 of the descriptor's second dword:
            // byte 5 (access) in bits 0..7 of the result low byte, byte 6
            // (flags+limit high) in the high byte. Per Intel SDM Vol 2A
            // LAR, the loaded value has bits 0..7 forced to zero and the
            // type field is masked — we follow the canonical formulation:
            //   result_low = access & 0x00      (cleared)
            //   result_high_byte = access       (the AR byte)
            // Common assemblers and disassemblers document LAR as "load
            // descriptor's access-rights byte into bits 8..15", which
            // matches a 16-bit destination as result = (access << 8).
            if (cpu.OperandSize == 4)
            {
                // 00FxFF00: byte 6's flags nibble in bits 20-23, the access byte in 8-15.
                // The manual calls bits 16-19 ("x", the limit's top four bits) undefined; this
                // model passes the descriptor's own bits through (an assumption: what a real
                // 80386 leaves there has not been measured).
                uint rawLimitHigh = d.Granular ? (d.Limit >> 28) & 0xFu : (d.Limit >> 16) & 0xFu;
                uint result32 = ((uint)d.Flags << 20) | (rawLimitHigh << 16) | ((uint)d.AccessByte << 8);
                Operand.WriteReg32(ref cpu, m.Reg, result32);
                return;
            }
            ushort result = (ushort)(d.AccessByte << 8);
            Operand.WriteReg16(ref cpu, m.Reg, result);
        }

        /// <summary><c>0x0F 0x03</c> — LSL r16, r/m16 / LSL r32, r/m32. Load the byte-granular segment limit of the descriptor the selector names.</summary>
        /// <remarks>
        /// 80386 Programmer's Reference Manual (1986), LSL: the limit is loaded as a byte-granular
        /// value (a page-granular limit is shifted left 12 and ORed with 0FFFh first), and the
        /// 32-bit form stores the whole 32-bit limit. The 16-bit form keeps the low 16 bits.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80286, Reg = 14, Mem = 16, Source = "80286 PRM (210498-005, 1987), page B-71; printed as 14,mem=16")]
        [Cycles(CpuLevel.Intel80386, Reg = 20, Mem = 21, Protected = 20, Source = "80386 PRM (1986), 386INTEL.PT2 line 6754; printed as pm=20 (protected mode only); printed as pm=21 (protected mode only)")]
        [Cycles(CpuLevel.Intel80486, Reg = 10, Mem = 10, Source = "i486 PRM (1992), ch26 486prm.txt line 30837; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        internal static void OpLsl_0F03(ref CpuState8086 cpu)
        {
            // "Interrupt 6; the LSL instruction is not recognized in Real Address Mode", and the
            // same in virtual-8086 mode (i486 PRM 1992, 486prm.txt line 30914). Until 2026-11-10
            // real mode cleared ZF and went on, and virtual-8086 mode ran LSL
            // (SystemInstructionsOutsideProtectedModeTests).
            if (!cpu.Pmode || cpu.Vm)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            DecodedModRm m = ModRm.Decode(ref cpu);
            ushort selector = Operand.ReadRm16(ref cpu, in m);
            // The descriptor type must be one LSL accepts (LslAcceptsType: code and data
            // descriptors, TSSs and LDTs; never a gate). No present check, as for LAR above: the
            // 80386 manual's LSL page sets ZF "provided that the source selector is visible at
            // the CPL weakened by RPL, and that the descriptor is a type accepted by LSL".
            if (!Translation.DescriptorReader.TryRead(ref cpu, selector, out Translation.SegmentDescriptor d)
                || !LslAcceptsType(in d)
                || !SelectorVisibleAtCpl(ref cpu, selector, in d))
            {
                cpu.ZF = false;
                return;
            }
            // The descriptor passed the type check (LslAcceptsType) and the privilege check
            // (SelectorVisibleAtCpl) above; gates and the invalid types 0, 8, A and D cleared
            // ZF there.
            cpu.ZF = true;
            // LSL loads the descriptor's effective (G-bit-expanded) limit:
            // all 32 bits into r32, the low 16 into r16.
            if (cpu.OperandSize == 4)
            {
                Operand.WriteReg32(ref cpu, m.Reg, d.Limit);
                return;
            }
            Operand.WriteReg16(ref cpu, m.Reg, (ushort)d.Limit);
        }

        /// <summary>
        /// True when LAR accepts the descriptor's type: any code or data descriptor, or a
        /// system or gate descriptor whose type is in <see cref="LarValidSystemTypes"/>.
        /// </summary>
        /// <remarks>
        /// The table is the 80386 one and is used for every processor level. NOT VERIFIED for
        /// the 80286: its manual (LAR, page 8-57) names no types, and types 8 to F do not exist
        /// on it, so what an 80286 does with a descriptor of type 0 or 8 to F is not known from
        /// the manuals here.
        /// </remarks>
        /// <param name="d">The descriptor.</param>
        /// <returns>True when the type is valid for LAR.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool LarAcceptsType(in Translation.SegmentDescriptor d)
        {
            return d.IsCodeOrData || ((LarValidSystemTypes >> d.Type) & 1) != 0;
        }

        /// <summary>
        /// True when LSL accepts the descriptor's type: any code or data descriptor, or a TSS
        /// or LDT descriptor (<see cref="LslValidSystemTypes"/>).
        /// </summary>
        /// <remarks>
        /// The 80286 manual agrees for the types it has: LSL "returns only the limit field of
        /// segments, task state segments, and local descriptor tables" (LSL, page 8-68).
        /// </remarks>
        /// <param name="d">The descriptor.</param>
        /// <returns>True when the type is valid for LSL.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool LslAcceptsType(in Translation.SegmentDescriptor d)
        {
            return d.IsCodeOrData || ((LslValidSystemTypes >> d.Type) & 1) != 0;
        }

        /// <summary>
        /// <c>0x0F 0x06</c> — CLTS. Clear the Task-Switch (TS) bit in CR0 (bit 3).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-31")]
        [Cycles(CpuLevel.Intel80386, Reg = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 4066")]
        [Cycles(CpuLevel.Intel80486, Reg = 7, Source = "i486 PRM (1992), ch26 486prm.txt line 25053; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpClts_0F06(ref CpuState8086 cpu)
        {
            if (RaiseGpIfCplNonZero(ref cpu)) return;
            // Intel SDM Vol 2A: CLTS clears CR0.TS (bit 3).
            cpu.CR0 &= ~(uint)0x00000008;
        }

        /// <summary><c>0x63</c> — ARPL r/m16, r16. Adjust Requested Privilege Level. Protected mode only: #UD in real and virtual-8086 mode.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80286, Reg = 10, Mem = 11, Source = "80286 PRM (210498-005, 1987), page B-21; printed as 10,mem=11")]
        [Cycles(CpuLevel.Intel80386, Reg = 20, Mem = 21, Protected = 20, Source = "80386 PRM (1986), 386INTEL.PT2 line 3062; printed as pm=20 (protected mode only); printed as pm=21 (protected mode only)")]
        [Cycles(CpuLevel.Intel80486, Reg = 9, Mem = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 23941 prints pm=9/9; App E 486prm.txt line 35871 (page E-12, PDF p.824)")]
        internal static void OpArpl_63(ref CpuState8086 cpu)
        {
            // ARPL exists only in protected mode. 80386 Programmer's Reference Manual (1986),
            // ARPL, 386INTEL.PT2 lines 3103-3109: "Real Address Mode Exceptions: Interrupt 6;
            // ARPL is not recognized in Real Address Mode" and "Virtual 8086 Mode Exceptions:
            // Same exceptions as in Real Address Mode". The recorded 80286 and 80386 test data
            // (SingleStep) has no opcode 63 file for that reason. Windows 3.x in 386 enhanced
            // mode relies on it: it finds a 63h byte in the BIOS ROM and jumps virtual-8086
            // code there to get back to its own code through the invalid-opcode fault. Until
            // 2026-11-09 ARPL ran in both modes, the jump ran on past the 63h byte, and
            // Windows went back to DOS (tests V86ArplTests).
            if (!cpu.Pmode || cpu.Vm)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            DecodedModRm m = ModRm.Decode(ref cpu);
            ushort dst = Operand.ReadRm16(ref cpu, in m);
            ushort src = Operand.ReadReg16(in cpu, m.Reg);
            // ARPL per Intel SDM
            // Vol 2A: if RPL of dst < RPL of src, set RPL of dst to that
            // of src and set ZF=1. Otherwise ZF=0, dst unchanged. No
            // descriptor walk is needed: it operates purely on selector RPL
            // bits. (Protected mode only; see the check above.)
            if ((dst & 0x3) < (src & 0x3))
            {
                ushort adjusted = (ushort)((dst & ~0x3) | (src & 0x3));
                Operand.WriteRm16(ref cpu, in m, adjusted);
                cpu.ZF = true;
            }
            else
            {
                cpu.ZF = false;
            }
        }

        /// <summary>
        /// <c>0x0F 0x01 /7</c> — INVLPG m (80486+). Drops the TLB entry of the page the memory
        /// operand names, through <see cref="Cpu8086.InvalidatePage"/>; the byte there is not read.
        /// Raises #UD below the 80486 and for a register operand, and #GP(0) when the privilege
        /// level is not 0.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void InvlpgImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            // An invalid opcode before the 486 and with a register operand: "This instruction is
            // not supported on Intel386 processors", and "An invalid-opcode exception is generated
            // when used with a register operand" (i486 PRM 1992, INVLPG, 486prm.txt lines
            // 29271-29300; the page lists the register case for protected and virtual-8086 mode,
            // and Intel SDM vol. 2, INVLPG, gives it for real mode too). Until 2026-11-10 the 286
            // and 386 ran it and the register form was logged and skipped.
            if (cpu.Level < (byte)CpuLevel.Intel80486 || m.IsRegister)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            if (RaiseGpIfCplNonZero(ref cpu)) return;
            {
                // The operand specifies a linear
                // address whose TLB entry to invalidate. Resolve through
                // the active segment (the EA is segmented like any other
                // memory operand) to a linear address, then ask the
                // segmenter to drop the matching TLB entry. Per Intel
                // SDM Vol 2A INVLPG does NOT read the byte; only the
                // address is consumed.
                Translation.SegmentRegisterIndex.Use(ref cpu, in m);
                // Compute the linear address inline. We can't go through
                // MemoryAccess.ReadByte (that would fault if the page
                // isn't present, which INVLPG is supposed to clean up).
                uint linear;
                if ((cpu.CR0 & 0x1u) != 0)
                {
                    // Protected mode: linear = the operand's segment register's
                    // cached base + offset. The register the operand names, not
                    // the first register that holds the same selector value
                    // (see Translation.SegmentRegisterIndex).
                    byte segReg = Translation.SegmentRegisterIndex.FromSideChannel(ref cpu,
                        m.SegmentReg == Translation.SegmentRegisterIndex.None
                            ? m.Segment
                            : Translation.SegmentRegisterIndex.Tag(m.Segment, m.SegmentReg));
                    uint segBase = 0u;
                    if (segReg != Translation.SegmentRegisterIndex.None)
                    {
                        Translation.SegmentRegisterIndex.Shadow(ref cpu, segReg, out segBase, out _, out _);
                    }
                    // 32-bit addressing names the full 32-bit offset; the 16-bit one only
                    // the low 16 bits (cutting a 32-bit offset invalidated another page).
                    linear = segBase + (m.Is32Bit ? m.EffectiveAddress32 : m.EffectiveAddress);
                }
                else
                {
                    // Real mode: (segment << 4) + offset, truncated to the
                    // CPU's physical address-bus width (20/24/32-bit by level).
                    uint rmMask = cpu.RealModeAddressMask != 0 ? cpu.RealModeAddressMask : 0x000FFFFFu;
                    linear = (uint)((m.Segment << 4) + m.EffectiveAddress) & rmMask;
                }
                cpu.OwningCpu?.InvalidatePage(linear);
            }
        }

        /// <summary>SGDT m48 — write the current GDTR (limit:2 + base:4) to memory.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SgdtImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            // Stores CpuState.GdtrBase / GdtrLimit: the values LGDT
            // loaded, or base 0 and limit 0xFFFF after reset.
            WriteDescriptorTableRegister(ref cpu, in m, limit: cpu.GdtrLimit, baseAddr: cpu.GdtrBase);
        }

        /// <summary>SIDT m48 — write the current IDTR (limit:2 + base:4) to memory.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SidtImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            WriteDescriptorTableRegister(ref cpu, in m, limit: cpu.IdtrLimit, baseAddr: cpu.IdtrBase);
        }

        /// <summary>LGDT m48 — load the GDTR (limit:2 + base:4) from memory.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LgdtImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            if (RaiseIfDescriptorTableOperandIsARegister(ref cpu, in m)) return;
            if (RaiseGpIfCplNonZero(ref cpu)) return;
            ReadDescriptorTableRegister(ref cpu, in m, out ushort limit, out uint baseAddr);
            // With a 16-bit operand the base is 24 bits and the 6th byte of
            // the operand is not used (80386 Programmer's Reference Manual,
            // LGDT/LIDT: with a 16-bit operand "the high-order eight bits of
            // the six-byte data operand are not used"). That is every LGDT
            // on the 80286, which has no other form and 24 address lines,
            // and every LGDT without the 66h prefix in 16-bit code on the
            // 80386 and later. Only a 32-bit operand loads all 32 bits.
            // Before 2026-11-02 the 80386 kept the 6th byte with a 16-bit
            // operand: the SCO Xenix 386 2.3.4 boot loader has 0x92 there,
            // got a GDT base of 0x9209BE1A instead of 0x0009BE1A, and its
            // first far jump in protected mode triple-faulted the machine.
            if (cpu.Level < (byte)CpuLevel.Intel80386 || cpu.OperandSize != 4) baseAddr &= 0x00FFFFFFu;
            cpu.GdtrLimit = limit;
            cpu.GdtrBase = baseAddr;
        }

        /// <summary>LIDT m48 — load the IDTR (limit:2 + base:4) from memory.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LidtImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            if (RaiseIfDescriptorTableOperandIsARegister(ref cpu, in m)) return;
            if (RaiseGpIfCplNonZero(ref cpu)) return;
            ReadDescriptorTableRegister(ref cpu, in m, out ushort limit, out uint baseAddr);
            // 24-bit base with a 16-bit operand, as for LGDT above.
            if (cpu.Level < (byte)CpuLevel.Intel80386 || cpu.OperandSize != 4) baseAddr &= 0x00FFFFFFu;
            cpu.IdtrLimit = limit;
            cpu.IdtrBase = baseAddr;
        }

        /// <summary><c>0x0F 0x01 /4</c> — SMSW r/m16. Returns the low 16 bits of CR0 (the Machine Status Word).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SmswImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            // Stores the low 16 bits of CR0, so a value written by LMSW
            // (or by MOV CR0,r on 80386+) is read back.
            // SMSW into a 32-bit register: Intel leaves the upper half "undefined" (SDM vol. 2,
            // SMSW; the i486 PRM 1992 documents only r/m16, 486prm.txt line 33536). No Intel document
            // found for what silicon puts there. Other projects report that the whole of CR0 is stored,
            // on later processors and on a 486DX, and that is done here.
            // NOT VERIFIED on a 486 here: those are reports, not a measurement we made.
            // Until 2026-11-10 only the low 16 bits were written
            // and the upper half of the register was left as it was (test386.asm test 22h
            // compares SMSW EAX with MOV EBX,CR0). A memory destination stays a word.
            if (m.IsRegister && cpu.OperandSize == 4)
            {
                Operand.WriteRm32(ref cpu, in m, cpu.CR0);
                return;
            }
            Operand.WriteRm16(ref cpu, in m, (ushort)cpu.CR0);
        }

        /// <summary><c>0x0F 0x01 /6</c> — LMSW r/m16. Writes the low 4 bits of r/m16 into CR0 (PE/MP/EM/TS) while preserving the upper bits and the silicon "PE cannot be cleared" rule.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LmswImpl(ref CpuState8086 cpu, in DecodedModRm m)
        {
            // LMSW writes bits 0..3 of CR0
            // (PE / MP / EM / TS), preserving bits 4..31. Per Intel SDM
            // Vol 2A: "LMSW cannot be used to clear bit 0 of CR0 — that
            // requires MOV CR0, r32." A write of 0 to PE is silently
            // ignored; the other three bits are still updated.
            // Privileged: "#GP(0) if the current privilege level is not 0", in protected and
            // virtual-8086 mode (i486 PRM 1992, LMSW, 486prm.txt lines 30588 and 30601). Until
            // 2026-11-09 it wrote CR0 at any privilege (V86TrapRestartTests).
            if (RaiseGpIfCplNonZero(ref cpu))
            {
                return;
            }
            ushort msw = Operand.ReadRm16(ref cpu, in m);
            uint newLow4 = (uint)(msw & 0x000Fu);
            uint oldPe = cpu.CR0 & 0x1u;
            // Force PE bit to (oldPe | newPe) — LMSW can set PE but not clear.
            newLow4 = (newLow4 & 0xFFFFFFFEu) | (oldPe | (newLow4 & 0x1u));
            StoreCr0(ref cpu, (cpu.CR0 & 0xFFFFFFF0u) | newLow4);
        }

        /// <summary>
        /// Writes CR0 for MOV CR0 and LMSW: stores the value, lets the processor object follow the PE bit, and
        /// empties the TLB when PG (bit 31) or PE (bit 0) changed.
        /// </summary>
        /// <remarks>
        /// <para>
        /// "The following operations invalidate all TLB entries, irrespective of the setting of the G flag: ...
        /// Writing to control register CR0 to modify the PG or PE flag" (Intel Architecture Software Developer's
        /// Manual, Volume 3: System Programming Guide, 1997, order number 243192-001, section 9.9, page 9-16).
        /// That chapter is about the P6 family, the Pentium and the Intel486 processors (section 9.1, page 9-1),
        /// and the entries of the list that hold for one family only are marked so; this one is not.
        /// </para>
        /// <para>
        /// The 80386: its manuals name only the load of CR3 ("The TLB is flushed when the CR3 register is
        /// loaded", 386 DX Programmer's Reference Manual, 1990, section 5.3.5, page 5-22) and say nothing about
        /// CR0. CHOSEN, not read in a manual: the 80386 does as the 80486. An emptied TLB only makes the
        /// processor read the page tables again, which is right whatever the real chip keeps.
        /// </para>
        /// <para>
        /// Until this routine was written a program that switched paging off, changed its page tables and
        /// switched paging on again without loading CR3 went on with the old translations.
        /// </para>
        /// </remarks>
        /// <param name="cpu">
        /// CPU state.
        /// </param>
        /// <param name="value">
        /// The new CR0, with the bits a processor fixes already in place.
        /// </param>
        internal static void StoreCr0(ref CpuState8086 cpu, uint value)
        {
            uint changed = cpu.CR0 ^ value;
            cpu.CR0 = value;
            // The PE bit decides between the real-mode and the protected-mode segmenter.
            cpu.OwningCpu?.OnCr0Changed();
            if ((changed & Cr0PgAndPe) != 0)
            {
                cpu.OwningCpu?.OnPagingOrProtectionSwitched();
            }
        }

        /// <summary>
        /// Helper: write a 6-byte pseudo-descriptor-table register (limit:2 + base:4 little-endian) at the memory address resolved by <paramref name="m"/>. Used by SGDT and SIDT.
        /// </summary>
        /// <remarks>
        /// <para>
        /// On the 80286 the 6th byte is stored as 0xFF. The 80386 Programmer's Reference
        /// Manual, SGDT/SIDT compatibility note: "The 80286 stores 1's in these upper bits,
        /// whereas the 80386 stores 0's if the operand-size attribute is 16 bits." The iAPX
        /// 286 Programmer's Reference Manual calls the byte undefined.
        /// </para>
        /// <para>
        /// Software tells a 286 from a 386 by this byte. MINIX 2.0's getprocessor()
        /// (lib/i86/misc/getprocessor.s) runs SIDT and treats 0xFF in the top byte as "286";
        /// when the byte was 0x00 here, the MINIX boot monitor took the 286 for a 386, ran a
        /// 32-bit PUSHFD, and looped for ever on the invalid-opcode exception.
        /// </para>
        /// <para>
        /// 80386+: the full 32-bit base is stored. The manual's "stores 0's" for a 16-bit
        /// operand is disputed (the OS/2 Museum, "SGDT/SIDT Fiction and Reality", reports
        /// that real 386 and later CPUs store all 32 bits whatever the operand size), and
        /// this CPU does not apply the operand-size prefix here, so that case is unchanged.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteDescriptorTableRegister(ref CpuState8086 cpu, in DecodedModRm m, ushort limit, uint baseAddr)
        {
            // A register operand is an invalid opcode: "Interrupt 6 if the destination operand
            // is a register" (i486 PRM 1992, SGDT/SIDT, 486prm.txt lines 33275 and 33283).
            // Until 2026-11-10 the instruction did nothing.
            if (m.IsRegister)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (cpu.Level < (byte)CpuLevel.Intel80386)
            {
                // 80286: base bits 16-23, then 0xFF in the 6th byte (see remarks). Three word
                // stores; the 80286 has no doubleword store.
                ushort high286 = (ushort)(0xFF00 | ((baseAddr >> 16) & 0x00FF));
                ushort off286 = m.EffectiveAddress;
                MemoryAccess.WriteWord(ref cpu, off286, limit);
                MemoryAccess.WriteWord(ref cpu, (ushort)(off286 + 2), (ushort)(baseAddr & 0xFFFF));
                MemoryAccess.WriteWord(ref cpu, (ushort)(off286 + 4), high286);
                return;
            }
            // 80386 and later: the limit as a word, then the base as a doubleword. The i486 PRM
            // says so where it explains why storing it at privilege 3 can raise an
            // alignment-check fault: at an address that is 2 MOD 4 "the processor [stores] an
            // aligned word, followed by an aligned doubleword" (486prm.txt lines 6936-6944 and
            // 11108-11112). So at a multiple of 4 the doubleword is unaligned and faults. Until
            // 2026-11-10 three words were stored, which never fault.
            if (m.Is32Bit)
            {
                // 32-bit addressing: the operand is at the full 32-bit offset. Cutting it to
                // 16 bits wrote the 6 bytes 64 KB-multiples away from where the program asked.
                uint ea = m.EffectiveAddress32;
                MemoryAccess.GuardEa32(ref cpu, ea, 6);
                MemoryAccess.WriteWord32(ref cpu, ea, limit);
                MemoryAccess.WriteDword32(ref cpu, ea + 2u, baseAddr);
                return;
            }
            ushort off = m.EffectiveAddress;
            MemoryAccess.WriteWord(ref cpu, off, limit);
            MemoryAccess.WriteDword(ref cpu, (ushort)(off + 2), baseAddr);
        }

        // LGDT and LIDT with a register operand: "#UD if the source operand is a register"
        // (i486 PRM 1992, LGDT/LIDT, protected mode; "Interrupt 6 if the source operand is a
        // register" in real mode, 486prm.txt lines 30368-30375). Checked before the privilege
        // check, as an encoding fault. Until 2026-11-10 the register form loaded a zero base
        // and limit into the table register.
        private static bool RaiseIfDescriptorTableOperandIsARegister(ref CpuState8086 cpu, in DecodedModRm m)
        {
            if (!m.IsRegister)
            {
                return false;
            }
            RaiseInvalidOpcode(ref cpu);
            return true;
        }

        /// <summary>Helper: read a 6-byte pseudo-descriptor-table register (limit:2 + base:4) from the memory address resolved by <paramref name="m"/>. Used by LGDT and LIDT.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ReadDescriptorTableRegister(ref CpuState8086 cpu, in DecodedModRm m, out ushort limit, out uint baseAddr)
        {
            limit = 0;
            baseAddr = 0;
            if (m.IsRegister) return;
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit)
            {
                // 32-bit addressing: the operand is at the full 32-bit offset. Measured
                // 2026-11-06 on Slackware 3.3 (Linux 2.0.30): head.S runs "lgdt 0x106862" with
                // paging just turned on; the offset cut to 0x6862 loaded a GDTR of
                // E9B5A13C/D4C6 from low memory instead of C0106870/203F, and the far jump
                // that follows shut the CPU down (triple fault).
                uint ea = m.EffectiveAddress32;
                MemoryAccess.GuardEa32(ref cpu, ea, 6);
                limit = MemoryAccess.ReadWord32(ref cpu, ea);
                ushort lo32 = MemoryAccess.ReadWord32(ref cpu, ea + 2u);
                ushort hi32 = MemoryAccess.ReadWord32(ref cpu, ea + 4u);
                baseAddr = ((uint)hi32 << 16) | lo32;
                return;
            }
            ushort off = m.EffectiveAddress;
            limit = MemoryAccess.ReadWord(ref cpu, off);
            ushort baseLo = MemoryAccess.ReadWord(ref cpu, (ushort)(off + 2));
            ushort baseHi = MemoryAccess.ReadWord(ref cpu, (ushort)(off + 4));
            baseAddr = ((uint)baseHi << 16) | baseLo;
        }
    }
}
