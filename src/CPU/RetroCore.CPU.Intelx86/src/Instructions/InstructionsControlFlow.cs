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
    /// Control-flow instruction family for the Intel 8086 / 8088 — JMP, CALL,
    /// RET, IRET, the sixteen conditional Jcc opcodes, LOOP / LOOPE / LOOPNE /
    /// JCXZ, and the Group-5 (<c>0xFF</c>) indirect CALL / JMP sub-ops.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage:</b>
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0xE9</c> — JMP near rel16.</description></item>
    ///   <item><description><c>0xEB</c> — JMP short rel8.</description></item>
    ///   <item><description><c>0xEA</c> — JMP far (seg:off direct).</description></item>
    ///   <item><description><c>0xE8</c> — CALL near rel16.</description></item>
    ///   <item><description><c>0x9A</c> — CALL far (seg:off direct).</description></item>
    ///   <item><description><c>0xC3</c> — RET near; <c>0xC2</c> — RET near + imm16 SP adjust.</description></item>
    ///   <item><description><c>0xCB</c> — RET far; <c>0xCA</c> — RET far + imm16 SP adjust.</description></item>
    ///   <item><description><c>0xCF</c> — IRET (pop IP, CS, FLAGS).</description></item>
    ///   <item><description><c>0x70..0x7F</c> — sixteen Jcc rel8 conditionals.</description></item>
    ///   <item><description><c>0xE0</c> — LOOPNZ rel8; <c>0xE1</c> — LOOPZ rel8; <c>0xE2</c> — LOOP rel8; <c>0xE3</c> — JCXZ rel8.</description></item>
    ///   <item><description><c>0xFF</c> reg=2..5 — CALL near indirect / CALL far m16:16 / JMP near indirect / JMP far m16:16 — these complete the Phase 3 placeholders.</description></item>
    ///   <item><description><c>0xC8</c> — ENTER imm16, imm8 (80186+): make stack frame for high-level-language procedure with locals + optional display chain.</description></item>
    ///   <item><description><c>0xC9</c> — LEAVE (80186+): undo ENTER (<c>SP=BP; POP BP</c>).</description></item>
    ///   <item><description><c>0x62</c> — BOUND r16, m32 (80186+): signed bounds check; raises INT 5 if out of range.</description></item>
    /// </list>
    /// <para>
    /// <b>Legacy semantic reference:</b>
    /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/{CallReturn,JMP,ConditionalJumps,JC,JNC,JO,JNO,JCXZ,LOOP,LOOPZ,LOOPNZ,IRET}.cs</c>.
    /// IP-relative targets sign-extend the displacement and add it to the IP
    /// value <i>after</i> the displacement byte(s) are consumed — i.e. to
    /// the offset of the next instruction.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        /// <summary>
        /// Apply a relative branch displacement to EIP with the operand-size
        /// wrap rule of Intel SDM Vol 2A "JMP" / "Jcc" / "LOOP": under a
        /// 32-bit operand size the target is <c>EIP + rel</c> modulo 2^32;
        /// under a 16-bit operand size the target is <c>(EIP + rel) AND
        /// 0000FFFFh</c> — IP wraps at 64 KB and the upper half is cleared.
        /// Real mode, V86 and 16-bit protected code always take the 16-bit
        /// arm (EIP's high half is already zero there, so this is the
        /// 8086/286 wrap the SingleStep corpus locks); flat 32-bit code takes
        /// the 32-bit arm and may cross a 64 KB boundary. dosbox-x keeps the
        /// same split: <c>JumpCond16_*</c> adds to <c>reg_ip</c>,
        /// <c>JumpCond32_*</c> to <c>reg_eip</c> (core_normal/support.h).
        /// The displacement is already sign-extended by the caller.
        /// </summary>
        /// <param name="cpu">CPU state whose EIP is redirected.</param>
        /// <param name="rel">Sign-extended displacement (rel8 / rel16 / rel32).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void BranchRelative(ref CpuState8086 cpu, int rel)
        {
            uint target = (uint)((int)cpu.EIP + rel);
            if (cpu.OperandSize == 4) GuardRealModeTarget(ref cpu, target);
            else target &= CpuState8086.EipMask16;
            cpu.EIP = target;
            MemoryAccess.DropFetchBlock(ref cpu);
        }

        /// <summary>
        /// Raises interrupt 13 when a jump, call or return with a 32-bit target goes past the end of the
        /// code segment in real or virtual-8086 mode. The instruction is abandoned.
        /// </summary>
        /// <remarks>
        /// Measured on an 80386EX (SingleStepTests/80386, 66 C2, 66 C3, 66 CA, 66 CB, 66 CF). Protected mode has
        /// its own checks against the descriptor. A code segment that kept a larger limit from
        /// protected mode has the wide EIP mask and is let through.
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="target">The new EIP.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void GuardRealModeTarget(ref CpuState8086 cpu, uint target)
        {
            if ((target & ~(CpuState8086.EipMask16 | cpu.EipMaskHigh)) != 0 && (!cpu.Pmode || cpu.Vm))
            {
                ThrowTargetPastSegment();
            }
        }

        private static void ThrowTargetPastSegment()
        {
            throw new Cpu8086FaultException(VectorGeneralProtection, errorCode: 0, hasErrorCode: true);
        }

        // ── 0xE9 / 0xEB — JMP near / JMP short ──────────────────────────

        /// <summary>
        /// <c>0xE9</c> — JMP near. Sign-extended rel16 from the next IP, or
        /// rel32 from the next EIP under a 32-bit operand size (80386+ with the
        /// 0x66 prefix in 16-bit mode, or default 32-bit code).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 15, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-58")]
        [Cycles(CpuLevel.Intel80186, Reg = 13, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-97, printed as 15(13); iAPX 186 data sheet (210451-002, Dec 1982) page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 7, Source = "80286 PRM (210498-005, 1987), page B-56; one clock for each byte of the next instruction is not charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Taken = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 5765; printed as 7+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 29785; App E 486prm.txt line 35437 (page E-7, PDF p.819)")]
        internal static void OpJmp_E9_NearRel16(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                int rel = (int)MemoryAccess.FetchDword(ref cpu);
                BranchRelative(ref cpu, rel);
                return;
            }
            short rel16 = (short)MemoryAccess.FetchWord(ref cpu);
            BranchRelative(ref cpu, rel16);
        }

        /// <summary><c>0xEB</c> — JMP short rel8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 15, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-58")]
        [Cycles(CpuLevel.Intel80186, Reg = 13, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-97, printed as 15(13); iAPX 186 data sheet (210451-002, Dec 1982) page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 7, Source = "80286 PRM (210498-005, 1987), page B-56; one clock for each byte of the next instruction is not charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Taken = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 5764; printed as 7+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 29784; App E 486prm.txt line 35437 (page E-7, PDF p.819)")]
        internal static void OpJmp_EB_ShortRel8(ref CpuState8086 cpu)
        {
            sbyte rel = (sbyte)MemoryAccess.FetchByte(ref cpu);
            BranchRelative(ref cpu, rel);
        }

        // ── 0xEA — JMP far direct (seg:off) ─────────────────────────────

        /// <summary>
        /// <c>0xEA</c> — JMP far direct. The pointer is <c>ptr16:16</c>
        /// (imm16 offset + imm16 segment) under a 16-bit operand size, or
        /// <c>ptr16:32</c> (imm32 offset + imm16 segment) under a 32-bit
        /// operand size (80386+). The offset is fetched first, then the
        /// selector, in both widths.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 15, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-58")]
        [Cycles(CpuLevel.Intel80186, Reg = 13, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-97, printed as 15(13); iAPX 186 data sheet (210451-002, Dec 1982) page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 11, Protected = 23, Source = "80286 PRM (210498-005, 1987), page B-56; printed as 11,pm=23; one clock for each byte of the next instruction is not charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 12, Taken = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 5768; printed as 12+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 17, Source = "i486 PRM (1992), ch26 486prm.txt line 29788 prints 17pm=19; App E 486prm.txt line 35617 (page E-9, PDF p.821)")]
        internal static void OpJmp_EA_FarDirect(ref CpuState8086 cpu)
        {
            uint off = cpu.OperandSize == 4
                ? MemoryAccess.FetchDword(ref cpu)
                : MemoryAccess.FetchWord(ref cpu);
            ushort seg = MemoryAccess.FetchWord(ref cpu);
            // Phase 3: far JMP through a call gate transfers control without a
            // return and may not change privilege (handled inside TryDispatch).
            if (Translation.CallGate.TryDispatch(ref cpu, seg, cpu.EIP, isCall: false))
            {
                return;
            }
            // Phase C-16 — far JMP through a TSS or task gate
            // selector triggers a hardware task switch (no
            // back-link, clears old TSS busy bit).
            if (Translation.TaskSwitch.TryDispatchFar(ref cpu, seg, isCall: false, callerCs: cpu.CS, callerEip: cpu.EIP))
            {
                return;
            }
            // Phase 3: validate the plain far-JMP target (present/type/privilege)
            // before committing the transfer.
            if (!ValidateFarCode(ref cpu, seg, out ushort loadSel))
            {
                return;
            }
            // 32-bit form loads the full EIP; 16-bit form loads a 16-bit IP
            // (upper EIP bits cleared so a later 32-bit read sees 0).
            GuardRealModeTarget(ref cpu, off);
            cpu.EIP = cpu.OperandSize == 4 ? off : (off & 0xFFFFu);
            MemoryAccess.DropFetchBlock(ref cpu);
            // Phase C-4: route CS through SegmentLoader so the CsBase /
            // CsLimit / CsAccess shadow stays in sync for the Phase C-5
            // protected-mode segmenter. Real-mode shadow = seg<<4 / 0xFFFF.
            Translation.SegmentLoader.Load(ref cpu, 1, loadSel);
        }

        // ── 0xE8 — CALL near rel16 ──────────────────────────────────────

        /// <summary>
        /// <c>0xE8</c> — CALL near. Pushes the return address, then adds the
        /// sign-extended relative displacement. Under a 16-bit operand size it
        /// reads rel16, pushes IP, and adds to IP; under a 32-bit operand size
        /// (80386+) it reads rel32, pushes the return EIP as a dword, and adds
        /// to EIP.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 19, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-52")]
        [Cycles(CpuLevel.Intel80186, Reg = 14, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-56, printed as 19(14); iAPX 186 data sheet (210451-002, Dec 1982) page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 7, Source = "80286 PRM (210498-005, 1987), page B-23; one clock for each byte of the next instruction is not charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Taken = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 3586; printed as 7+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 24528; App E 486prm.txt line 35437 (page E-7, PDF p.819)")]
        internal static void OpCall_E8_NearRel16(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                int rel = (int)MemoryAccess.FetchDword(ref cpu);
                PushDword(ref cpu, cpu.EIP);    // return-EIP = EIP after the rel32.
                BranchRelative(ref cpu, rel);
                return;
            }
            short rel16 = (short)MemoryAccess.FetchWord(ref cpu);
            PushWord(ref cpu, cpu.IP);          // return-IP = IP of instruction following the displacement.
            BranchRelative(ref cpu, rel16);
        }

        // ── 0x9A — CALL far direct (seg:off) ────────────────────────────

        /// <summary><c>0x9A</c> — CALL far direct: push CS, push IP, load new CS:IP.</summary>
        /// <remarks>
        /// Phase C-14 (2026-05-19) — in protected mode the selector
        /// may name a call gate (system descriptor with type 0x4 or
        /// 0xC). <see cref="Translation.CallGate.TryDispatch"/> handles
        /// gate dispatch in full (privilege checks, TSS-based stack
        /// switch on CPL drop, parameter copy, push of return CS:IP);
        /// for plain code segments it returns false and we fall
        /// through to the legacy push-CS / push-IP / load-CS path.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 28, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-52")]
        [Cycles(CpuLevel.Intel80186, Reg = 23, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-56, printed as 28(23); iAPX 186 data sheet (210451-002, Dec 1982) page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 13, Protected = 26, Source = "80286 PRM (210498-005, 1987), page B-23; printed as 13,pm=26; one clock for each byte of the next instruction is not charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 17, Taken = 17, Source = "80386 PRM (1986), 386INTEL.PT2 line 3590; printed as 17+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 18, Source = "i486 PRM (1992), ch26 486prm.txt line 24530; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpCall_9A_FarDirect(ref CpuState8086 cpu)
        {
            // ptr16:16 under a 16-bit operand size, ptr16:32 under a 32-bit
            // operand size (80386+). Offset is fetched first, then the selector.
            bool op32 = cpu.OperandSize == 4;
            uint off = op32 ? MemoryAccess.FetchDword(ref cpu) : MemoryAccess.FetchWord(ref cpu);
            ushort seg = MemoryAccess.FetchWord(ref cpu);
            if (Translation.CallGate.TryDispatch(ref cpu, seg, cpu.EIP))
            {
                return;
            }
            // Phase C-16 — far CALL through a TSS or task gate
            // selector triggers a hardware task switch.
            if (Translation.TaskSwitch.TryDispatchFar(ref cpu, seg, isCall: true, callerCs: cpu.CS, callerEip: cpu.EIP))
            {
                return;
            }
            // Phase 3: validate the plain far-CALL target BEFORE pushing the
            // return CS:IP, so a faulting transfer leaves no partial stack state.
            if (!ValidateFarCode(ref cpu, seg, out ushort loadSel))
            {
                return;
            }
            GuardRealModeTarget(ref cpu, off);
            // 32-bit form pushes CS and the return EIP as dwords; 16-bit form
            // pushes CS and IP as words.
            if (op32)
            {
                PushDword(ref cpu, cpu.CS);
                PushDword(ref cpu, cpu.EIP);
            }
            else
            {
                PushWord(ref cpu, cpu.CS);
                PushWord(ref cpu, cpu.IP);
            }
            Translation.SegmentLoader.Load(ref cpu, 1, loadSel);
            cpu.EIP = op32 ? off : (off & 0xFFFFu);
            MemoryAccess.DropFetchBlock(ref cpu);
        }

        // ── RET variants ────────────────────────────────────────────────

        /// <summary>
        /// <c>0xC3</c> — RET near. Pops a 16-bit IP, or (under a 32-bit operand
        /// size, 80386+) a 32-bit EIP.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 16, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-64; printed as 8. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-144 and iAPX 86,88,186,188 User's Manual (210912-001, 1985) Table 1-16 page 1-37 print 16; measured on a real 8088 (SingleStepTests hardware recordings) it takes 20, which is 16 plus the 8088's 4 clocks for each word read")]
        [Cycles(CpuLevel.Intel80186, Reg = 16, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-144, printed as 16(16); iAPX 186 data sheet (210451-002, Dec 1982) page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 11, Source = "80286 PRM (210498-005, 1987), page B-94; one clock for each byte of the next instruction is not charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 10, Taken = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8372; printed as 10+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 32578; App E 486prm.txt line 35437 (page E-7, PDF p.819)")]
        internal static void OpRet_C3_Near(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                uint target = PopDword(ref cpu);
                GuardRealModeTarget(ref cpu, target);
                cpu.EIP = target;
                MemoryAccess.DropFetchBlock(ref cpu);
                return;
            }
            // Intel SDM Vol 2B "RET", op16 near: EIP <- tempEIP AND 0000FFFFh —
            // the zero-extending dword store clears the high half.
            cpu.EIP = PopWord(ref cpu);
            MemoryAccess.DropFetchBlock(ref cpu);
        }

        /// <summary>
        /// <c>0xC2</c> — RET near + imm16 SP adjust. The popped return address
        /// is a dword under a 32-bit operand size; the imm16 stack adjustment
        /// is always a 16-bit immediate.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 20, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-64; printed as 12. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-144 and iAPX 86,88,186,188 User's Manual (210912-001, 1985) Table 1-16 page 1-37 print 20; measured on a real 8088 (SingleStepTests hardware recordings) it takes 25, which is 20 and 1 plus the 8088's 4 clocks for each word read")]
        [Cycles(CpuLevel.Intel80186, Reg = 18, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-144, printed as 20(18); iAPX 186 data sheet (210451-002, Dec 1982) page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 11, Source = "80286 PRM (210498-005, 1987), page B-94; one clock for each byte of the next instruction is not charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 10, Taken = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 8377; printed as 10+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 32581; App E 486prm.txt line 35437 (page E-7, PDF p.819)")]
        internal static void OpRet_C2_NearImm16(ref CpuState8086 cpu)
        {
            ushort adj = MemoryAccess.FetchWord(ref cpu);
            if (cpu.OperandSize == 4)
            {
                uint target = PopDword(ref cpu);
                GuardRealModeTarget(ref cpu, target);
                cpu.EIP = target;
                MemoryAccess.DropFetchBlock(ref cpu);
            }
            else
            {
                cpu.EIP = PopWord(ref cpu);   // op16: EIP AND 0000FFFFh (SDM "RET")
                MemoryAccess.DropFetchBlock(ref cpu);
            }
            // The release goes in the stack's own width: ESP on a 32-bit stack (SS B bit set),
            // SP on a 16-bit one (i486 PRM 1992, RET: "IF StackAddressSize = 16 THEN SP <- SP +
            // imm16 ELSE ESP <- ESP + imm16"). Until 2026-11-19 SP alone was added, so a RET 8 at
            // ESP 801BFFF8 under Windows 95 left 801B0004 instead of 801C0004 and the next push
            // faulted (BUGS.md "PC/AT Cirrus: Windows 95 fatal exception 0E").
            AddToStackPointer(ref cpu, adj);
        }

        /// <summary>
        /// <c>0xCB</c> — RET far: pop the return offset, then the code segment.
        /// 32-bit operand size pops them as dwords (EIP, then CS-as-dword);
        /// 16-bit pops them as words.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 26, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-64; printed as 18. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-144 and iAPX 86,88,186,188 User's Manual (210912-001, 1985) Table 1-16 page 1-37 print 26; measured on a real 8088 (SingleStepTests hardware recordings) it takes 34, which is 26 plus the 8088's 4 clocks for each word read")]
        [Cycles(CpuLevel.Intel80186, Reg = 22, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-144, printed as 26(22); iAPX 186 data sheet (210451-002, Dec 1982) page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 15, Protected = 25, Source = "80286 PRM (210498-005, 1987), page B-94; printed as 15,pm=25; one clock for each byte of the next instruction is not charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 18, Taken = 18, Source = "80386 PRM (1986), 386INTEL.PT2 line 8373; printed as 18+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 13, Source = "i486 PRM (1992), App E 486prm.txt line 35529 (page E-8, PDF p.820); ch26 486prm.txt line 32579 (PDF p.745)")]
        internal static void OpRet_CB_Far(ref CpuState8086 cpu)
        {
            FarReturn(ref cpu, 0);
        }

        /// <summary>
        /// <c>0xCA</c> — RET far + imm16 SP adjust. Same dword-vs-word pop rule
        /// as <see cref="OpRet_CB_Far"/>; the imm16 adjustment is always 16-bit.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 25, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-64; printed as 17. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-144 and iAPX 86,88,186,188 User's Manual (210912-001, 1985) Table 1-16 page 1-37 print 25; measured on a real 8088 (SingleStepTests hardware recordings) it takes 36, which is 25 and 3 plus the 8088's 4 clocks for each word read")]
        [Cycles(CpuLevel.Intel80186, Reg = 25, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-144, printed as 25(25); iAPX 186 data sheet (210451-002, Dec 1982) page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 15, Protected = 25, Source = "80286 PRM (210498-005, 1987), page B-94; printed as 15,pm=25; one clock for each byte of the next instruction is not charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 18, Taken = 18, Source = "80386 PRM (1986), 386INTEL.PT2 line 8379; printed as 18+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 14, Source = "i486 PRM (1992), App E 486prm.txt line 35529 (page E-8, PDF p.820); ch26 486prm.txt line 32582 (PDF p.745)")]
        internal static void OpRet_CA_FarImm16(ref CpuState8086 cpu)
        {
            ushort adj = MemoryAccess.FetchWord(ref cpu);
            FarReturn(ref cpu, adj);
        }

        /// <summary>
        /// Phase 3 (mode-handling fix, Finding 3) — validate the target of a
        /// plain far CALL/JMP (NOT a call gate or task switch — those are
        /// dispatched earlier) and compute the selector to load. In protected
        /// mode the target must be a present code segment whose privilege allows
        /// the transfer: a conforming target needs <c>DPL &lt;= CPL</c>; a
        /// non-conforming target needs <c>RPL &lt;= CPL</c> and <c>DPL == CPL</c>
        /// (a far branch cannot change privilege — only a gate can). The loaded
        /// CS RPL is forced to the (unchanged) CPL. On a violation the matching
        /// fault is raised and <c>false</c> is returned so the caller aborts
        /// BEFORE any stack push. Real mode passes the selector through verbatim.
        /// dosbox-x reference: CPU_JMP / CPU_CALL (cpu.cpp:1804-2002).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="seg">The target code selector.</param>
        /// <param name="loadSelector">The selector to actually load into CS (RPL forced to CPL in PM).</param>
        /// <returns><c>true</c> when the transfer is permitted; <c>false</c> when a fault was raised.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ValidateFarCode(ref CpuState8086 cpu, ushort seg, out ushort loadSelector)
        {
            loadSelector = seg;
            // Virtual-8086 mode: the segment value is not a selector; CS loads the
            // real-mode way (80386 PRM section 15.1.2). Until 2026-11-09 only CR0.PE was
            // tested here, so a far JMP or CALL in DOS under Windows 3.11 enhanced mode
            // looked the segment up as a descriptor and faulted (tests V86FarTransferTests).
            if (!cpu.Pmode || cpu.Vm)
            {
                return true;   // real mode — base = seg<<4, no descriptor rules
            }

            ushort errSel = (ushort)(seg & 0xFFFC);
            if ((seg & 0xFFFCu) == 0)
            {
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0);
                return false;
            }
            if (!Translation.DescriptorReader.TryRead(ref cpu, seg, out Translation.SegmentDescriptor d) || !d.IsCode)
            {
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, errSel);
                return false;
            }

            int dpl = (d.AccessByte >> 5) & 0x3;
            int cpl = CurrentCpl(ref cpu);
            int rpl = seg & 0x3;
            bool conforming = (d.AccessByte & 0x04) != 0;
            bool privilegeOk = conforming ? (dpl <= cpl) : (rpl <= cpl && dpl == cpl);
            if (!privilegeOk)
            {
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, errSel);
                return false;
            }
            if (!d.Present)
            {
                RaiseFaultOnInstruction(ref cpu, VectorSegmentNotPresent, errSel);
                return false;
            }

            // A far branch keeps the current CPL; the visible CS RPL reflects it.
            loadSelector = (ushort)((seg & 0xFFFC) | cpl);
            return true;
        }

        /// <summary>
        /// Phase 6 (mode-handling fix) — enter virtual-8086 mode from a 32-bit
        /// IRET at CPL 0 with VM = 1 in the popped EFLAGS. Pops the extended V86
        /// frame (ESP, SS, ES, DS, FS, GS as dwords), sets VM, loads all six
        /// segment registers real-mode-style (base = selector &lt;&lt; 4), pins the
        /// effective CPL to 3, and restores the V86 EFLAGS. The linear address is
        /// still paged. dosbox-x reference: cpu.cpp:1599-1635.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="newEip">The V86 entry offset (low 16 bits used as IP).</param>
        /// <param name="newCs">The V86 code selector.</param>
        /// <param name="newFlags">The popped EFLAGS image (VM bit set).</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void EnterV86(ref CpuState8086 cpu, uint newEip, ushort newCs, uint newFlags)
        {
            uint newEsp = PopDword(ref cpu);
            ushort newSs = (ushort)PopDword(ref cpu);
            ushort newEs = (ushort)PopDword(ref cpu);
            ushort newDs = (ushort)PopDword(ref cpu);
            ushort newFs = (ushort)PopDword(ref cpu);
            ushort newGs = (ushort)PopDword(ref cpu);

            // Set VM before the segment loads so SegmentLoader installs the
            // real-mode-style bases. SetFlagsMasked also restores VM from
            // newFlags (mask includes F_VM), plus IOPL/NT/the arithmetic flags.
            cpu.Vm = true;
            FlagCompute.SetFlagsMasked(ref cpu, newFlags, FlagCompute.FMASK_ALL | FlagCompute.F_VM);

            cpu.EIP = newEip & 0xFFFFu;
            MemoryAccess.DropFetchBlock(ref cpu);
            Translation.SegmentLoader.Load(ref cpu, 1, newCs);
            Translation.SegmentLoader.Load(ref cpu, 2, newSs);
            Translation.SegmentLoader.Load(ref cpu, 0, newEs);
            Translation.SegmentLoader.Load(ref cpu, 3, newDs);
            Translation.SegmentLoader.Load(ref cpu, 4, newFs);
            Translation.SegmentLoader.Load(ref cpu, 5, newGs);
            cpu.ESP = newEsp;
            cpu.InterruptInhibit = false;
            if (cpu.FaultDepth > 0)
            {
                cpu.FaultDepth--;
            }
        }

        /// <summary>
        /// After a return to a less privileged level, clears each of ES, FS, GS and DS that the
        /// new level may not use.
        /// </summary>
        /// <remarks>
        /// <para>IRET and RET, RETURN-OUTER-LEVEL (i486 Programmer's Reference Manual (1992),
        /// 486prm.txt lines 29540-29549, and the 80386 manual, whose scan is cleaner): "FOR each
        /// of ES, FS, GS, and DS DO; IF the current value of the register is not valid for the
        /// outer level; THEN zero the register and clear the valid flag". Valid means:</para>
        ///  - "Selector index must be within descriptor table limits".
        ///  - "AR byte must indicate data or readable code segment".
        ///  - "IF segment is data or non-conforming code, THEN DPL must be >= CPL, or DPL must be
        ///    >= RPL".
        /// <para>OUR READING, not a quote: the "or DPL must be >= RPL" half is not used. Taken
        /// alone it would keep a level 0 data segment loaded with an RPL 0 selector after a
        /// return to level 3, which is what the block exists to prevent; Intel's later manuals
        /// write the same step as "IF segment register points to data or non-conforming code
        /// segment AND CPL > segment descriptor DPL THEN SegmentSelector := 0". The descriptor
        /// checked is the one held in the register ("the current value of the register"), and
        /// CPL is the new level.</para>
        /// <para>A register that is already null is left alone.</para>
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="newCpl">The level being returned to.</param>
        private static void ClearSegmentsInvalidForOuterLevel(ref CpuState8086 cpu, int newCpl)
        {
            ClearIfInvalidForOuterLevel(ref cpu, 0, cpu.ES, cpu.EsAccess, newCpl);
            ClearIfInvalidForOuterLevel(ref cpu, 4, cpu.FS, cpu.FsAccess, newCpl);
            ClearIfInvalidForOuterLevel(ref cpu, 5, cpu.GS, cpu.GsAccess, newCpl);
            ClearIfInvalidForOuterLevel(ref cpu, 3, cpu.DS, cpu.DsAccess, newCpl);
        }

        /// <summary>
        /// Clears one data segment register when it fails the outer-level test of
        /// <see cref="ClearSegmentsInvalidForOuterLevel"/>.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="segIndex">The register (0 ES, 3 DS, 4 FS, 5 GS).</param>
        /// <param name="selector">Its selector.</param>
        /// <param name="access">Its cached access rights (low byte = the descriptor's AR byte).</param>
        /// <param name="newCpl">The level being returned to.</param>
        private static void ClearIfInvalidForOuterLevel(ref CpuState8086 cpu, int segIndex, ushort selector, ushort access, int newCpl)
        {
            if ((selector & 0xFFFC) == 0)
            {
                return;
            }
            uint tableLimit = (selector & 0x4) != 0 ? cpu.LdtrLimit : cpu.GdtrLimit;
            bool valid = (uint)(selector | 0x7) <= tableLimit;
            // AR byte: bit 4 = code or data, bit 3 = code, bit 2 = conforming (code), bit 1 =
            // readable (code), bits 5-6 = DPL.
            bool isSegment = (access & 0x10) != 0;
            bool isCode = (access & 0x08) != 0;
            bool readable = (access & 0x02) != 0;
            bool conforming = isCode && (access & 0x04) != 0;
            if (!isSegment || (isCode && !readable))
            {
                valid = false;
            }
            int dpl = (access >> 5) & 0x3;
            if (!conforming && dpl < newCpl)
            {
                valid = false;
            }
            if (!valid)
            {
                Translation.SegmentLoader.Load(ref cpu, segIndex, 0);
            }
        }

        /// <summary>
        /// Shared far-RET core (RETF / RETF imm16). Pops the return offset and
        /// code selector, then — Phase 3 (mode-handling fix, Finding 3) — handles
        /// the inter-privilege (outer-ring) return: when the popped CS's RPL is
        /// numerically greater than the current CPL, the call gate's stack switch
        /// is unwound by additionally popping the caller's SS:SP from the same
        /// frame and switching to it. The imm16 release adjusts the destination
        /// (outer) stack on an outer return, or the current stack on a same-level
        /// return. dosbox-x reference: CPU_RET (cpu.cpp:2244-2421).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="adj">imm16 stack-release byte count (0 for plain RETF).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void FarReturn(ref CpuState8086 cpu, ushort adj)
        {
            bool op32 = cpu.OperandSize == 4;
            uint newIp = op32 ? PopDword(ref cpu) : PopWord(ref cpu);
            ushort newCs = op32 ? (ushort)PopDword(ref cpu) : PopWord(ref cpu);

            byte oldCpl = (byte)CurrentCpl(ref cpu);
            byte newRpl = (byte)(newCs & 0x3);
            bool outerReturn = cpu.Pmode && newRpl > oldCpl;

            if (outerReturn)
            {
                // The call-gate entry pushed the caller's SS:SP on this (inner) stack, then
                // the copied parameters, then the return CS:IP. "Increment eSP by 8 plus the
                // immediate offset if it exists; Load SS:eSP from stack" (i486 Programmer's
                // Reference Manual, RET, 486prm.txt lines 32710-32714; 4 plus the offset for a
                // 16-bit return): the immediate skips the parameters first. Until 2026-11-10
                // SS:ESP was read from the parameters.
                AddToStackPointer(ref cpu, adj);
                uint retSp = op32 ? PopDword(ref cpu) : PopWord(ref cpu);
                ushort retSs = op32 ? (ushort)PopDword(ref cpu) : PopWord(ref cpu);

                CheckReturnSelectors(ref cpu, newCs, op32 ? newIp : (newIp & 0xFFFFu), true, retSs);
                cpu.EIP = op32 ? newIp : (newIp & 0xFFFFu);
                MemoryAccess.DropFetchBlock(ref cpu);
                Translation.SegmentLoader.Load(ref cpu, 1, newCs);
                Translation.SegmentLoader.Load(ref cpu, 2, retSs);
                if (op32)
                {
                    cpu.ESP = retSp;
                }
                else
                {
                    cpu.SP = (ushort)retSp;
                }
                // The caller's own copy of the parameters is released too. The 80386 and i486
                // pseudo-code do not print this step; Intel's later manuals do ("Release
                // parameters from calling procedure's stack"), and the core did it before.
                AddToStackPointer(ref cpu, adj);
                ClearSegmentsInvalidForOuterLevel(ref cpu, newRpl);
                return;
            }

            CheckReturnSelectors(ref cpu, newCs, op32 ? newIp : (newIp & 0xFFFFu), false, 0);
            cpu.EIP = op32 ? newIp : (newIp & 0xFFFFu);
            MemoryAccess.DropFetchBlock(ref cpu);
            Translation.SegmentLoader.Load(ref cpu, 1, newCs);
            // "IF instruction has immediate operand THEN eSP <- eSP + imm16" (RET): ESP on a
            // 32-bit stack, SP on a 16-bit one. Until 2026-11-10 only SP moved.
            AddToStackPointer(ref cpu, adj);
        }

        /// <summary>
        /// In protected mode, checks the code selector (and, for a return to an outer level,
        /// the stack selector) a far RET or IRET returns to, in the order the manual lists, and
        /// faults before anything is loaded.
        /// </summary>
        /// <remarks>
        /// <para>The order, from the i486 Programmer's Reference Manual (1992): RET
        /// RETURN-TO-SAME-PRIVILEGE-LEVEL and RETURN-TO-OUTER-PRIVILEGE-LEVEL (486prm.txt lines
        /// 32640-32725) and IRET RETURN-SAME-LEVEL and RETURN-OUTER-LEVEL (lines 29425-29530):</para>
        ///  - the return selector RPL must not be below CPL, else #GP(selector).
        ///  - the return selector must not be null, else #GP(0).
        ///  - it must be within its descriptor table, else #GP(selector).
        ///  - its descriptor must be a code segment, else #GP(selector).
        ///  - non-conforming code must have DPL equal to the return RPL, conforming code DPL
        ///    not above it, else #GP(selector). On a same-level return the RPL is CPL.
        ///  - the code segment must be present, else #NP(selector).
        ///  - outer level only, the return SS: not null, else #GP(0); within its table, RPL
        ///    equal to the return CS RPL, a writable data segment, DPL equal to the return CS
        ///    RPL, each else #GP(SS selector); present, else #NP(SS selector).
        ///  - the return offset must be within the code segment limit, else #GP(0).
        /// <para>Presence comes before the limit. Windows in standard mode discards code
        /// segments and marks them not present; the #NP that a return into one raises is how
        /// it loads the segment again. Until 2026-11-10 only the limit was checked, a #GP(0)
        /// came in place of that #NP, and Windows 95 Setup stopped with "SUWIN caused a General
        /// Protection Fault in module SETUPX.DLL at 0002:2126", a RETF 8.</para>
        /// <para>Each fault is thrown, and <see cref="Cpu8086.ExecuteOne"/> puts EIP, ESP and
        /// the registers back to the start of the instruction (a fault restores the state,
        /// section 9.2). The checks that the return stack words lie within the stack limits
        /// (#SS(0)) are not made yet (BUGS.md).</para>
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="cs">The return code selector.</param>
        /// <param name="offset">The return offset, cut to the operand size.</param>
        /// <param name="outer">
        /// <c>true</c> for a return to an outer (less privileged) level, which also loads SS.
        /// </param>
        /// <param name="ss">The return stack selector; used only when <paramref name="outer"/> is set.</param>
        private static void CheckReturnSelectors(ref CpuState8086 cpu, ushort cs, uint offset, bool outer, ushort ss)
        {
            if (!cpu.Pmode || cpu.Vm)
            {
                GuardRealModeTarget(ref cpu, offset);
                return;
            }
            ushort csError = (ushort)(cs & 0xFFFC);
            int rpl = cs & 0x3;
            if (rpl < CurrentCpl(ref cpu))
            {
                throw new Cpu8086FaultException(VectorGeneralProtection, csError, hasErrorCode: true);
            }
            if (csError == 0)
            {
                throw new Cpu8086FaultException(VectorGeneralProtection, 0, hasErrorCode: true);
            }
            if (!Translation.DescriptorReader.TryRead(ref cpu, cs, out Translation.SegmentDescriptor code)
                || !code.IsCode)
            {
                throw new Cpu8086FaultException(VectorGeneralProtection, csError, hasErrorCode: true);
            }
            if (code.IsConforming ? code.Dpl > rpl : code.Dpl != rpl)
            {
                throw new Cpu8086FaultException(VectorGeneralProtection, csError, hasErrorCode: true);
            }
            if (!code.Present)
            {
                throw new Cpu8086FaultException(VectorSegmentNotPresent, csError, hasErrorCode: true);
            }
            if (outer)
            {
                ushort ssError = (ushort)(ss & 0xFFFC);
                if (ssError == 0)
                {
                    throw new Cpu8086FaultException(VectorGeneralProtection, 0, hasErrorCode: true);
                }
                if (!Translation.DescriptorReader.TryRead(ref cpu, ss, out Translation.SegmentDescriptor stack)
                    || (ss & 0x3) != rpl
                    || !stack.IsData
                    || !stack.Writable
                    || stack.Dpl != rpl)
                {
                    throw new Cpu8086FaultException(VectorGeneralProtection, ssError, hasErrorCode: true);
                }
                if (!stack.Present)
                {
                    throw new Cpu8086FaultException(VectorSegmentNotPresent, ssError, hasErrorCode: true);
                }
            }
            if (offset > code.Limit)
            {
                throw new Cpu8086FaultException(VectorGeneralProtection, 0, hasErrorCode: true);
            }
        }

        /// <summary>
        /// Adds to the stack pointer in the stack's own width: ESP for a 32-bit stack (SS B
        /// bit set), SP for a 16-bit one.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="count">The bytes to add.</param>
        private static void AddToStackPointer(ref CpuState8086 cpu, ushort count)
        {
            if (StackBig(in cpu))
            {
                cpu.ESP += count;
            }
            else
            {
                cpu.SP = (ushort)(cpu.SP + count);
            }
        }

        // ── 0xCF — IRET ─────────────────────────────────────────────────

        /// <summary>
        /// <c>0xCF</c> — IRET: pop IP, pop CS, pop FLAGS. Restores the full
        /// architectural state including IF / TF the interrupt entry cleared.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Phase C-11 (2026-05-19) — 32-bit IRET dword pop:</b> with a
        /// 32-bit operand size (a 32-bit code segment without a 66 prefix, or
        /// a 16-bit one with it) IRET pops three dwords (EIP, CS-as-dword,
        /// EFLAGS) instead of three words. Mirrors the 32-bit gate push in
        /// <see cref="Instructions.RaiseProtectedInterrupt(ref CpuState8086, byte, ushort, bool, bool, bool, bool)"/>.
        /// </para>
        /// <para>
        /// <b>Phase C-12 (2026-05-19) — CPL restore:</b> if the popped
        /// CS's RPL (low two bits) is numerically greater than the
        /// current CPL the handler is returning to a less-privileged
        /// ring; we then additionally pop ESP/SS (or SP/SS as words on
        /// 16-bit IRET) from the same stack frame and switch SS via
        /// <see cref="Translation.SegmentLoader.Load"/>. Same-CPL IRET
        /// leaves SS:SP untouched.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 32, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-56; printed as 24. iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-84 and iAPX 86,88,186,188 User's Manual (210912-001, 1985) Table 1-16 print 32; measured on a real 8088 (SingleStepTests hardware recordings) it takes 44, which is 32 plus the 8088's 4 clocks for each of three words read")]
        [Cycles(CpuLevel.Intel80186, Reg = 28, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-84, printed as 32(28); iAPX 186 data sheet (210451-002, Dec 1982) page 52")]
        [Cycles(CpuLevel.Intel80286, Reg = 17, Protected = 31, Source = "80286 PRM (210498-005, 1987), page B-51; printed as 17,pm=31; one clock for each byte of the next instruction is not charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 22, Source = "80386 PRM (1986), 386INTEL.PT2 line 5320")]
        [Cycles(CpuLevel.Intel80486, Reg = 15, Source = "i486 PRM (1992), ch26 486prm.txt line 29311; App E 486prm.txt line 35952 (page E-13, PDF p.825)")]
        internal static void OpIret_CF(ref CpuState8086 cpu)
        {
            // Phase C-16 (2026-05-19) — IRET with EFLAGS.NT=1 is a
            // task return (Intel SDM Vol 3A §7.4). Short-circuit
            // before the normal pop path so the C-11/C-12 logic
            // stays byte-for-byte unchanged when NT=0.
            // Phase 1 (mode-handling fix): NT is now a typed field
            // (cpu.Nt) — the old key read the dead EFLAGS shadow which
            // nothing ever wrote, so this branch never fired.
            // Not in virtual-8086 mode: "IF VM = 1 THEN #GP(0) ELSE IF NT = 1 THEN GOTO
            // TASK-RETURN" (i486 PRM 1992, IRET, Operation, 486prm.txt lines 29340-29352). In
            // virtual-8086 mode IRET is the IOPL-checked 8086 IRET below whatever NT says.
            // Until 2026-11-10 NT was checked first, so a virtual-8086 IRET at IOPL 3 with NT
            // set made a task switch (V86TrapRestartTests).
            if (cpu.Pmode && !cpu.Vm && cpu.Nt)
            {
                Translation.TaskSwitch.TaskReturn(ref cpu);
                return;
            }

            // Phase 6 (mode-handling fix): IRET inside virtual-8086 mode is
            // IOPL-sensitive — at IOPL < 3 it raises #GP so the monitor can
            // virtualize the return; at IOPL == 3 it runs below as a normal
            // (16-bit) IRET that cannot alter IOPL/VM. dosbox-x: cpu.cpp:1556.
            if (cpu.Vm && cpu.Iopl < 3)
            {
                // A fault: the saved CS:EIP names the IRET (V86TrapRestartTests).
                RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0);
                return;
            }

            bool pe = cpu.Pmode;
            // The operand size selects the IRET frame width: "IF OperandSize = 32
            // (* Instruction = IRETD *)" (i486 Programmer's Reference Manual, IRET,
            // 486prm.txt lines 29334 and 29343). OperandSize is already the code
            // segment's default (its D bit) flipped by a 66 prefix (Cpu8086.ExecuteOne).
            // Until 2026-11-10 the D bit was tested here as well, so 66 CF in a 32-bit
            // segment popped a 32-bit frame (IretOperandSizeTests).
            bool iret32 = cpu.OperandSize == 4;

            uint newEip;
            ushort newCs;
            uint newFlags;
            if (iret32)
            {
                newEip = PopDword(ref cpu);
                newCs = (ushort)PopDword(ref cpu);  // CS pushed as dword; low 16 = selector
                newFlags = PopDword(ref cpu);
            }
            else
            {
                newEip = PopWord(ref cpu);
                newCs = PopWord(ref cpu);
                newFlags = PopWord(ref cpu);
            }

            // Phase 6 (mode-handling fix): return INTO virtual-8086 mode — a
            // 32-bit IRET executed at CPL 0 whose popped EFLAGS has VM = 1. Pops
            // the extended V86 frame (ESP, SS, ES, DS, FS, GS) and switches the
            // CPU to V86. dosbox-x: CPU_IRET return-to-v86 (cpu.cpp:1599-1635).
            if (iret32 && pe && !cpu.Vm && CurrentCpl(ref cpu) == 0
                && (newFlags & FlagCompute.F_VM) != 0)
            {
                EnterV86(ref cpu, newEip, newCs, newFlags);
                return;
            }

            // Phase C-12 — detect privilege return BEFORE loading the new
            // CS (we still need the OLD CPL for the comparison).
            byte oldCpl = (byte)CurrentCpl(ref cpu);
            byte newRpl = (byte)(newCs & 0x3);
            bool cplRestore = pe && newRpl > oldCpl;

            uint returnEsp = 0;
            ushort returnSs = 0;
            if (cplRestore)
            {
                // The interrupt entry pushed old SS:SP on the new (more
                // privileged) stack; mirror the pop here.
                if (iret32)
                {
                    returnEsp = PopDword(ref cpu);
                    returnSs = (ushort)PopDword(ref cpu);
                }
                else
                {
                    returnEsp = PopWord(ref cpu);
                    returnSs = PopWord(ref cpu);
                }
            }

            CheckReturnSelectors(ref cpu, newCs, iret32 ? newEip : (newEip & 0xFFFFu), cplRestore, returnSs);
            cpu.EIP = iret32 ? newEip : (newEip & 0xFFFFu);
            MemoryAccess.DropFetchBlock(ref cpu);
            Translation.SegmentLoader.Load(ref cpu, 1, newCs);

            if (cplRestore)
            {
                Translation.SegmentLoader.Load(ref cpu, 2, returnSs);
                if (iret32)
                {
                    cpu.ESP = returnEsp;
                }
                else
                {
                    cpu.SP = (ushort)returnEsp;
                }
                ClearSegmentsInvalidForOuterLevel(ref cpu, newRpl);
            }

            // FLAGS restore — Phase 1 mask ladder (dosbox CPU_IRET
            // cpu.cpp:1700-1753). The privilege level that EXECUTED the IRET
            // (oldCpl) decides which bits may change:
            //  - CPL 0 may restore everything (FMASK_ALL incl. IOPL + NT);
            //  - CPL > 0 may restore the normal flags + NT but NOT IOPL;
            //  - IOPL < CPL freezes IF too.
            // Real mode (CPL effectively 0) restores all low-16 bits.
            int effCpl = pe ? oldCpl : 0;
            uint flagMask = effCpl != 0
                ? (FlagCompute.FMASK_NORMAL | FlagCompute.F_NT)
                : FlagCompute.FMASK_ALL;
            if (pe && cpu.Iopl < effCpl)
            {
                flagMask &= ~(uint)FlagCompute.F_IF;
            }
            // Phase 6: an IRET executed WITHIN virtual-8086 mode (reached here
            // only at IOPL == 3 — IOPL < 3 trapped to the monitor above) must not
            // let the V86 task change IOPL or VM, so restore only the normal
            // flags. dosbox-x in-V86 IRET mask FMASK_NORMAL|NT (cpu.cpp:1560,1572).
            if (cpu.Vm)
            {
                flagMask = FlagCompute.FMASK_NORMAL | FlagCompute.F_NT;
            }
            else if (iret32)
            {
                // IRETD may restore the ID flag (80386+) and AC (80486+).
                // The ID flag (bit 21) can only be changed on a processor with CPUID, and neither
                // the 80386 nor the early i486 has one: programs flip ID to find out whether
                // CPUID exists, then run it. Until 2026-11-10 ID was writable from the 80386 on
                // (Early486Tests).
                if (cpu.Level >= (byte)CpuLevel.Intel80486) flagMask |= FlagCompute.F_AC;
                // The later 486 DX has CPUID, and with it a writable ID flag: "Support of this
                // instruction is indicated by the presence of a user-modifiable bit in position
                // EFLAGS.21, referred to as the EFLAGS.ID bit" (SL Enhanced Intel486 data sheet
                // addendum, 241696-002, November 1993, section 5.4.1, page 2-755).
                if (cpu.Level >= (byte)CpuLevel.Intel80486DX) flagMask |= FlagCompute.F_ID;
            }
            if (!iret32)
            {
                flagMask &= 0xFFFFu;
            }
            FlagCompute.SetFlagsMasked(ref cpu, newFlags, flagMask);

            // Phase C-8 (2026-05-18) — IRET unwinds one level of fault
            // delivery so the #DF detection in RaiseFault can correctly
            // distinguish "new fault during fault" from "new fault after
            // handler returned".
            if (cpu.FaultDepth > 0)
            {
                cpu.FaultDepth--;
            }
        }

        // ── 0x70..0x7F — sixteen Jcc rel8 conditionals ──────────────────

        /// <summary>
        /// <c>0x70..0x7F</c> — conditional short jump. The condition selector
        /// is the low 4 bits of the opcode:
        /// 0=JO, 1=JNO, 2=JB/JC/JNAE, 3=JNB/JNC/JAE, 4=JE/JZ, 5=JNE/JNZ,
        /// 6=JBE/JNA, 7=JA/JNBE, 8=JS, 9=JNS, A=JP/JPE, B=JNP/JPO,
        /// C=JL/JNGE, D=JNL/JGE, E=JLE/JNG, F=JG/JNLE.
        /// One handler covers all 16 codes — branch decision derived inline.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Taken = 16, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-56 to 2-59, the same for every condition; printed as 16 or 4 (taken, not taken)")]
        [Cycles(CpuLevel.Intel80186, Reg = 4, Taken = 13, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-85 to 3-105, printed as 16 or 4 (13 or 4); iAPX 186 data sheet (210451-002, Dec 1982) page 52, printed as 4/13")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Taken = 7, Source = "80286 PRM (210498-005, 1987), page B-54; printed as 7,noj=3")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Taken = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 5591; printed as 7+m,3 (taken, not taken)")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Taken = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 29614; App E 486prm.txt line 35437 (page E-7, PDF p.819); printed as 3,1 (taken, not taken)")]
        internal static void OpJcc_70_Rel8(ref CpuState8086 cpu)
        {
            sbyte rel = (sbyte)MemoryAccess.FetchByte(ref cpu);
            bool take = EvaluateJccCondition(in cpu, (byte)(cpu.CurrentOpcode & 0x0F));
            if (take)
            {
                cpu.BranchTaken = 1;
                BranchRelative(ref cpu, rel);
            }
        }

        /// <summary>Evaluate the 4-bit condition selector to a take / not-take decision.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool EvaluateJccCondition(in CpuState8086 cpu, byte cond)
        {
            switch (cond)
            {
                case 0x0: return cpu.OF;                                    // JO
                case 0x1: return !cpu.OF;                                   // JNO
                case 0x2: return cpu.CF;                                    // JB / JC
                case 0x3: return !cpu.CF;                                   // JNB / JNC
                case 0x4: return cpu.ZF;                                    // JE / JZ
                case 0x5: return !cpu.ZF;                                   // JNE / JNZ
                case 0x6: return cpu.CF || cpu.ZF;                          // JBE / JNA
                case 0x7: return !cpu.CF && !cpu.ZF;                        // JA / JNBE
                case 0x8: return cpu.SF;                                    // JS
                case 0x9: return !cpu.SF;                                   // JNS
                case 0xA: return cpu.PF;                                    // JP / JPE
                case 0xB: return !cpu.PF;                                   // JNP / JPO
                case 0xC: return cpu.SF != cpu.OF;                          // JL  / JNGE
                case 0xD: return cpu.SF == cpu.OF;                          // JNL / JGE
                case 0xE: return cpu.ZF || (cpu.SF != cpu.OF);              // JLE / JNG
                default: /* 0xF */ return !cpu.ZF && (cpu.SF == cpu.OF);    // JG  / JNLE
            }
        }

        // ── 0xE0..0xE3 — LOOP family + JCXZ ─────────────────────────────

        /// <summary><c>0xE0</c> — LOOPNZ rel8: decrement CX; if CX is nonzero and ZF==0 then branch.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 5, Taken = 19, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-60; printed as 19 or 5 (taken, not taken)")]
        [Cycles(CpuLevel.Intel80186, Reg = 6, Taken = 16, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-115, printed as 19 or 5 (16 or 5); iAPX 186 data sheet (210451-002, Dec 1982) page 52, printed as 6/16; 80C186XL data sheet (272431-005, 2002) page 46 also prints 6/16, and the two data sheets are followed")]
        [Cycles(CpuLevel.Intel80286, Reg = 4, Taken = 8, Source = "80286 PRM (210498-005, 1987), page B-70; printed as 8,noj=4")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 11, Taken = 11, Source = "80386 PRM (1986), 386INTEL.PT2 line 6687; printed as 11+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 6, Taken = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 30755; App E 486prm.txt line 35437 (page E-7, PDF p.819); printed as 9,6 (taken, not taken)")]
        internal static void OpLoopnz_E0(ref CpuState8086 cpu)
        {
            sbyte rel = (sbyte)MemoryAccess.FetchByte(ref cpu);
            if (DecrementLoopCount(ref cpu) != 0 && !cpu.ZF)
            {
                cpu.BranchTaken = 1;
                BranchRelative(ref cpu, rel);
            }
        }

        /// <summary><c>0xE1</c> — LOOPZ rel8: decrement CX; if CX is nonzero and ZF==1 then branch.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 6, Taken = 18, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-60; printed as 18 or 6 (taken, not taken)")]
        [Cycles(CpuLevel.Intel80186, Reg = 6, Taken = 16, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-114, printed as 18 or 6 (16 or 6); iAPX 186 data sheet (210451-002, Dec 1982) page 52, printed as 6/16")]
        [Cycles(CpuLevel.Intel80286, Reg = 4, Taken = 8, Source = "80286 PRM (210498-005, 1987), page B-70; printed as 8,noj=4")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 11, Taken = 11, Source = "80386 PRM (1986), 386INTEL.PT2 line 6685; printed as 11+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 6, Taken = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 30753; App E 486prm.txt line 35437 (page E-7, PDF p.819); printed as 9,6 (taken, not taken)")]
        internal static void OpLoopz_E1(ref CpuState8086 cpu)
        {
            sbyte rel = (sbyte)MemoryAccess.FetchByte(ref cpu);
            if (DecrementLoopCount(ref cpu) != 0 && cpu.ZF)
            {
                cpu.BranchTaken = 1;
                BranchRelative(ref cpu, rel);
            }
        }

        /// <summary><c>0xE2</c> — LOOP rel8: <c>--CX; if CX!=0 branch</c>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 5, Taken = 17, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-60; printed as 17/5 (taken, not taken)")]
        [Cycles(CpuLevel.Intel80186, Reg = 5, Taken = 15, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-113, printed as 17 or 5 (15 or 5); iAPX 186 data sheet (210451-002, Dec 1982) page 52, printed as 5/15")]
        [Cycles(CpuLevel.Intel80286, Reg = 4, Taken = 8, Source = "80286 PRM (210498-005, 1987), page B-70; printed as 8,noj=4")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 11, Taken = 11, Source = "80386 PRM (1986), 386INTEL.PT2 line 6684; printed as 11+m, the +m (parts of the next instruction) is not charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 6, Taken = 7, Source = "i486 PRM (1992), App E 486prm.txt line 35437 (page E-7, PDF p.819); ch26 486prm.txt line 30752 prints 2,6 (PDF p.703 also shows 2,6); printed as 7,6 (taken, not taken)")]
        internal static void OpLoop_E2(ref CpuState8086 cpu)
        {
            sbyte rel = (sbyte)MemoryAccess.FetchByte(ref cpu);
            if (DecrementLoopCount(ref cpu) != 0)
            {
                cpu.BranchTaken = 1;
                BranchRelative(ref cpu, rel);
            }
        }

        /// <summary><c>0xE3</c> — JCXZ rel8: branch if CX==0. CX is NOT modified.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 6, Taken = 18, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-57; printed as 18 or 6 (taken, not taken)")]
        [Cycles(CpuLevel.Intel80186, Reg = 5, Taken = 16, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-90, printed as 18 or 6 (16 or 5); iAPX 186 data sheet (210451-002, Dec 1982) page 52, printed as 16 (taken) and 5 (not taken)")]
        [Cycles(CpuLevel.Intel80286, Reg = 4, Taken = 8, Source = "80286 PRM (210498-005, 1987), page B-54; printed as 8,noj=4")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 5, Taken = 9, Source = "80386 PRM (1986), 386INTEL.PT2 line 5599; printed as 9+m,5 (taken, not taken)")]
        [Cycles(CpuLevel.Intel80486, Reg = 5, Taken = 8, Source = "i486 PRM (1992), ch26 486prm.txt line 29619; App E 486prm.txt line 35437 (page E-7, PDF p.819); printed as 8,5 (taken, not taken)")]
        internal static void OpJcxz_E3(ref CpuState8086 cpu)
        {
            sbyte rel = (sbyte)MemoryAccess.FetchByte(ref cpu);
            // 80386 PRM, JCXZ/JECXZ: with a 32-bit address size the opcode is JECXZ and tests
            // all of ECX; with a 16-bit address size it tests CX only.
            uint count = cpu.AddressSize == 4 ? cpu.ECX : cpu.CX;
            if (count == 0)
            {
                cpu.BranchTaken = 1;
                BranchRelative(ref cpu, rel);
            }
        }

        /// <summary>
        /// Decrement the count register of LOOP, LOOPE and LOOPNE and return its new value.
        /// </summary>
        /// <remarks>
        /// 80386 Programmer's Reference Manual (1986), LOOP/LOOPcond: "IF AddressSize = 16 THEN
        /// CountReg is CX ELSE CountReg is ECX". With a 16-bit address size the high half of ECX
        /// is left as it is. The 8086 to 80286 always have a 16-bit address size.
        /// </remarks>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <returns>
        /// The count register after the decrement.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint DecrementLoopCount(ref CpuState8086 cpu)
        {
            if (cpu.AddressSize == 4)
            {
                cpu.ECX = cpu.ECX - 1;
                return cpu.ECX;
            }
            cpu.CX = (ushort)(cpu.CX - 1);
            return cpu.CX;
        }

        // ── 80186+ high-level-language support: ENTER / LEAVE / BOUND ───
        //
        // These three opcodes arrived on the 80186 (1982) to support compiled
        // high-level languages with nested procedures (Pascal, Ada) and
        // automatic array-bounds checking. ENTER builds the stack frame and
        // display chain; LEAVE undoes it; BOUND raises INT 5 if an index
        // is outside [lo, hi]. They are wired into the DispatchTable
        // only when CpuLevel is at least Intel80186 — pre-80186 silicon uses
        // the same opcode bytes for RET aliases (0xC8/0xC9) or undefined (0x62).
        //
        // Legacy semantic reference:
        //   Emulated.HW/Intel/CPU/IX86/Instructions/{ENTER,LEAVE,BOUND}.cs
        // Intel 80186 Programmer's Reference Manual.

        // ── 0xC8 — ENTER imm16, imm8 (80186+) ───────────────────────────

        /// <summary>
        /// <c>0xC8</c> — ENTER imm16, imm8 (80186+): make stack frame for a
        /// procedure that uses stack-based local variables. Allocates space
        /// for locals and sets up the display chain for nested procedures.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Algorithm (Intel 80186 Programmer's Reference Manual):
        /// </para>
        /// <code>
        /// Push BP;                         // Save current frame pointer
        /// Frame_Pointer = SP;              // Set new frame pointer
        /// IF nesting_level > 0 THEN
        ///     FOR i = 1 TO nesting_level-1 DO
        ///         BP = BP - 2;
        ///         Push [BP];               // Push static link from outer frame
        ///     DONE;
        ///     Push Frame_Pointer;          // Push current frame pointer
        /// FI;
        /// BP = Frame_Pointer;              // Set BP to new frame base
        /// SP = SP - local_storage_bytes;   // Allocate local storage
        /// </code>
        /// <para>
        /// Operands: first imm16 is bytes-to-allocate for locals; second imm8
        /// is the nesting level (masked to 5 bits — 0..31, but typically 0..1).
        /// No flags are affected.
        /// </para>
        /// <para>
        /// Static-link walks read words from the OLD frame via SS:BP after
        /// the BP push but before BP is reassigned to Frame_Pointer — exactly
        /// matching the legacy semantics in <c>Emulated.HW/Intel/CPU/IX86/Instructions/ENTER.cs</c>.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 15, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-72, printed as 15 (level 0), 25 (level 1), 22+16(n-1) (above); iAPX 186 data sheet (210451-002, Dec 1982) page 52, the same; the level 0 count is charged")]
        [Cycles(CpuLevel.Intel80286, Reg = 11, Source = "80286 PRM (210498-005, 1987), page B-40; printed as 11 (level 0), 15 (level 1), 12+4*level (above), the level 0 count is charged")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 4571")]
        [Cycles(CpuLevel.Intel80486, Reg = 14, Source = "i486 PRM (1992), ch26 486prm.txt line 25657; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpEnter_C8(ref CpuState8086 cpu)
        {
            // Get the two immediate operands
            // First operand: 16-bit immediate (bytes to allocate for locals)
            // Second operand: 8-bit immediate (nesting level)
            ushort localStorageBytes = MemoryAccess.FetchWord(ref cpu);
            byte nestingLevel = (byte)(MemoryAccess.FetchByte(ref cpu) & 0x1F); // Mask to 5 bits (0-31)

            // Before anything changes, check the write at the FINAL stack pointer: "#PF(fault-code)
            // If a page fault occurs or if a write using the final value of the stack pointer
            // (within the current stack segment) would cause a page fault"; "#SS(0) If the new
            // value of the SP or ESP register is outside the stack segment limit" (Intel SDM vol. 2,
            // ENTER; the i486 PRM 1992, 486prm.txt line 25726, says #SS(0) "if the SP or ESP value
            // would exceed the stack limit at any point during instruction execution"). Done first,
            // so a fault leaves ESP and EBP as they were and the restart runs ENTER again from the
            // start. The pushes are the frame pointer, then level - 1 copies and the new frame
            // pointer when the level is not 0. Until 2026-11-10 ENTER made no such check
            // (test386.asm test 1Ah, ENTER 1,0 at ESP = 1004 into a supervisor-only page).
            if (cpu.Pmode)
            {
                uint pushes = nestingLevel == 0 ? 1u : (uint)nestingLevel + 1u;
                uint drop = pushes * (cpu.OperandSize == 4 ? 4u : 2u) + localStorageBytes;
                uint finalSp = StackBig(in cpu) ? cpu.ESP - drop : (ushort)(cpu.SP - drop);
                MemoryAccess.ProbeStackWrite(ref cpu, finalSp);
            }

            // A 32-bit stack (SS.B = 1, 80386 protected mode): the frame pointer is the
            // whole ESP and the locals come off the whole ESP. 80386 Programmer's
            // Reference Manual, ENTER:
            //   IF OperandSize = 16 THEN Push(BP) ELSE Push(EBP) FI;
            //   frame-ptr := eSP;                         (ESP when StackAddrSize = 32)
            //   IF level > 0 THEN
            //     FOR i := 1 TO level - 1 DO
            //       IF OperandSize = 16 THEN BP := BP - 2; Push[BP]
            //       ELSE EBP := EBP - 4; Push[EBP] FI;
            //     OD;
            //     Push(frame-ptr);                        (word or dword by operand size)
            //   FI;
            //   IF OperandSize = 16 THEN BP := frame-ptr ELSE EBP := frame-ptr FI;
            //   IF StackAddrSize = 16 THEN SP := SP - imm16 ELSE ESP := ESP - ZeroExtend(imm16) FI;
            // The display reads [BP] / [EBP] are stack reads, so on a 32-bit stack they use
            // a 32-bit offset (a 16-bit BP is zero-extended into it).
            // Measured 2026-11-03 on QNX 4.0: the old code below kept only SP, so with
            // ESP = 0F7C0F48 it left EBP = 00000F58, the next [EBP-4] read hit an
            // unmapped page, and QNX stopped with "Proc fault 1 ... fault e+6".
            if (StackBig(in cpu))
            {
                if (cpu.OperandSize == 4)
                {
                    PushDword(ref cpu, cpu.EBP);
                }
                else
                {
                    PushWord(ref cpu, cpu.BP);
                }
                uint frame32 = cpu.ESP;
                if (nestingLevel > 0)
                {
                    for (int i = 1; i < nestingLevel; i++)
                    {
                        Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
                        if (cpu.OperandSize == 4)
                        {
                            cpu.EBP -= 4;
                            PushDword(ref cpu, MemoryAccess.ReadDword32(ref cpu, cpu.EBP));
                        }
                        else
                        {
                            cpu.BP -= 2;
                            PushWord(ref cpu, MemoryAccess.ReadWord32(ref cpu, cpu.BP));
                        }
                    }
                    if (cpu.OperandSize == 4)
                    {
                        PushDword(ref cpu, frame32);
                    }
                    else
                    {
                        PushWord(ref cpu, (ushort)frame32);
                    }
                }
                if (cpu.OperandSize == 4)
                {
                    cpu.EBP = frame32;
                }
                else
                {
                    cpu.BP = (ushort)frame32;
                }
                cpu.ESP -= localStorageBytes;
                return;
            }

            // 32-bit operand size (80386+) on a 16-bit stack: the pushed saves are dwords
            // and the destination is EBP. The pushes move SP only (wrapping at 16 bits),
            // but the frame pointer is the WHOLE ESP: "frame-ptr <- eSP ... IF OperandSize
            // = 16 THEN BP <- frame-ptr ELSE EBP <- frame-ptr" (i486 PRM 1992, ENTER,
            // 486prm.txt lines 25662-25685). So the upper half of ESP reaches EBP and the
            // pushed frame pointer. Until 2026-11-10 SP alone was zero-extended into EBP
            // (test386.asm test 1Ah: ESP = 00010000 must leave EBP = 0001FFFC).
            if (cpu.OperandSize == 4)
            {
                PushDword(ref cpu, cpu.EBP);
                uint framePtr = cpu.ESP;
                if (nestingLevel > 0)
                {
                    for (int i = 1; i < nestingLevel; i++)
                    {
                        cpu.BP -= 4;
                        Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
                        PushDword(ref cpu, MemoryAccess.ReadDword(ref cpu, cpu.BP));
                    }
                    PushDword(ref cpu, framePtr);
                }
                cpu.EBP = framePtr;
                cpu.SP = (ushort)(cpu.SP - localStorageBytes);
                return;
            }

            // Step 1: Save current frame pointer (BP)
            PushWord(ref cpu, cpu.BP);

            // Step 2: Set frame pointer to current stack pointer
            ushort framePointer = cpu.SP;

            // Step 3: Handle static links for nested procedures
            if (nestingLevel > 0)
            {
                // Create display (static link chain) for nested scoping
                for (int i = 1; i < nestingLevel; i++)
                {
                    // Walk back through the static link chain
                    cpu.BP = (ushort)(cpu.BP - 2);
                    Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
                    ushort staticLink = MemoryAccess.ReadWord(ref cpu, cpu.BP);
                    PushWord(ref cpu, staticLink);
                }

                // Push the current frame pointer as part of display
                PushWord(ref cpu, framePointer);
            }

            // Step 4: Set BP to the new frame base
            cpu.BP = framePointer;

            // Step 5: Allocate space for local variables
            cpu.SP = (ushort)(cpu.SP - localStorageBytes);

            // The stack frame is now established:
            // - BP points to the frame base (where old BP was saved)
            // - SP points to the top of allocated local storage
            // - Static links are established for nested procedure access
            // - Local variables can be accessed via [BP-offset]
            // - Parameters can be accessed via [BP+offset]

            // ENTER does not affect any flags
        }

        // ── 0xC9 — LEAVE (80186+) ───────────────────────────────────────

        /// <summary>
        /// <c>0xC9</c> — LEAVE (80186+): high-level procedure exit. Reverses
        /// the stack-frame setup made by ENTER. Equivalent to <c>MOV SP, BP</c>
        /// followed by <c>POP BP</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Algorithm:
        /// </para>
        /// <code>
        /// SP = BP;          // Deallocate local variables and static links
        /// BP = Pop();       // Restore previous frame pointer
        /// </code>
        /// <para>
        /// No flags are affected.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-109; iAPX 186 data sheet (210451-002, Dec 1982) page 52")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Source = "80286 PRM (210498-005, 1987), page B-64")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 6203")]
        [Cycles(CpuLevel.Intel80486, Reg = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 30260; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpLeave_C9(ref CpuState8086 cpu)
        {
            // LEAVE is the complement to ENTER and efficiently undoes
            // the stack frame setup that ENTER created.

            // A 32-bit stack (SS.B = 1): 80386 Programmer's Reference Manual, LEAVE:
            //   IF StackAddrSize = 16 THEN SP := BP ELSE ESP := EBP FI;
            //   IF OperandSize = 16 THEN BP := Pop() ELSE EBP := Pop() FI;
            if (StackBig(in cpu))
            {
                cpu.ESP = cpu.EBP;
                if (cpu.OperandSize == 4)
                {
                    cpu.EBP = PopDword(ref cpu);
                }
                else
                {
                    cpu.BP = PopWord(ref cpu);
                }
                return;
            }

            // 32-bit operand size (80386+): SP = BP (stack-address size is 16 in
            // real mode, so ESP's upper half is left intact), then pop a dword EBP.
            if (cpu.OperandSize == 4)
            {
                cpu.SP = cpu.BP;
                cpu.EBP = PopDword(ref cpu);
                return;
            }

            // Step 1: Deallocate local variables and static links
            // Set SP to BP, which discards all local storage and any
            // static links that were pushed by ENTER
            cpu.SP = cpu.BP;

            // Step 2: Restore the previous frame pointer
            // Pop the old BP value that was saved by ENTER
            cpu.BP = PopWord(ref cpu);

            // After these two operations:
            // - All local variables are deallocated (SP adjusted)
            // - Static links from nested procedures are removed
            // - Previous frame pointer is restored
            // - Stack pointer points just below return address
            // - Ready for RET instruction to complete procedure exit

            // LEAVE does not affect any flags
        }

        // ── 0x62 — BOUND r16, m32 (80186+) ──────────────────────────────

        /// <summary>
        /// <c>0x62</c> — BOUND r16, m32 (80186+): array-index bounds check.
        /// Compares the register value (signed 16-bit) against the lower bound
        /// at <c>[m]</c> and the upper bound at <c>[m+2]</c>. If the value is
        /// outside the range <c>[lo, hi]</c>, raises interrupt vector 5
        /// (bounds-check exception).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Algorithm (Intel 80186 Programmer's Reference Manual):
        /// </para>
        /// <code>
        /// IF (register below [memory]) OR (register above [memory+2]) THEN
        ///     Generate_Interrupt_5();  // Bounds check exception
        /// FI;
        /// </code>
        /// <para>
        /// Comparison is SIGNED 16-bit. The memory operand must be a memory
        /// reference (mod != 11); register form is undefined on real silicon.
        /// We follow the legacy behaviour and treat the register-form encoding
        /// as a memory access through the resolved EA in case any code uses
        /// it (the m.EffectiveAddress is meaningful only when m.IsRegister
        /// is false; for register form we log and skip — see below).
        /// </para>
        /// <para>
        /// No flags are affected by the in-range case. Exception path goes
        /// through <see cref="Instructions.RaiseInterrupt(ref CpuState8086, byte)"/> which performs the canonical
        /// push-FLAGS / push-CS / push-IP / clear-IF/TF / load-IVT-vector-5
        /// sequence — matching legacy semantics in
        /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/BOUND.cs</c>.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Mem = 33, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-54, printed as 35; iAPX 186 data sheet (210451-002, Dec 1982) page 52, printed as the range 33-35, the low end is charged")]
        [Cycles(CpuLevel.Intel80286, Mem = 13, Source = "80286 PRM (210498-005, 1987), page B-22; printed as noj=13")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Mem = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 3116")]
        [Cycles(CpuLevel.Intel80486, Mem = 7, Source = "i486 PRM (1992), ch26 486prm.txt line 24001; App E 486prm.txt line 35952 (page E-13, PDF p.825)")]
        internal static void OpBound_62(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);

            // BOUND requires a memory operand for the bounds structure.
            // Register-form (mod=11) is an INVALID encoding and the 80186+
            // raises #UD (invalid opcode, INT 6) — verified against
            // SingleStepTests/80286 (the register-form 0x62 cases load CS:IP
            // from the INT 6 vector, they do NOT silently fall through).
            // #UD is a fault: it pushes the address of the BOUND instruction
            // itself, so restore IP to the instruction start before vectoring.
            if (m.IsRegister)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }

            // 32-bit operand size (80386+): the index and both bounds are 32-bit
            // signed, the upper bound sits at [m+4]. Same #BR-fault semantics.
            if (cpu.OperandSize == 4)
            {
                int idx32 = (int)Operand.ReadReg32(in cpu, m.Reg);
                Translation.SegmentRegisterIndex.Use(ref cpu, in m);
                // Address-size-32: the 8-byte bounds structure must fit within
                // the real-mode segment limit; fault before reading otherwise.
                int lo32;
                int hi32;
                if (m.Is32Bit)
                {
                    // 32-bit addressing: the bounds are at the full 32-bit offset, not at its
                    // low 16 bits.
                    MemoryAccess.GuardEa32(ref cpu, m.EffectiveAddress32, 8);
                    lo32 = (int)MemoryAccess.ReadDword32(ref cpu, m.EffectiveAddress32);
                    Translation.SegmentRegisterIndex.Use(ref cpu, in m);
                    hi32 = (int)MemoryAccess.ReadDword32(ref cpu, m.EffectiveAddress32 + 4u);
                }
                else
                {
                    lo32 = (int)MemoryAccess.ReadDword(ref cpu, m.EffectiveAddress);
                    Translation.SegmentRegisterIndex.Use(ref cpu, in m);
                    hi32 = (int)MemoryAccess.ReadDword(ref cpu, (ushort)(m.EffectiveAddress + 4));
                }
                if (idx32 < lo32 || idx32 > hi32)
                {
                    cpu.EIP = cpu.InstructionStartEip;   // full 32-bit fault rewind
                    MemoryAccess.DropFetchBlock(ref cpu);
                    cpu.FaultRaisedThisInstruction = true;   // a fault: no single-step trap follows
                    RaiseInterrupt(ref cpu, 5);
                }
                return;
            }

            // Get the register to check (first operand)
            ushort registerValue = Operand.ReadReg16(in cpu, m.Reg);
            short signedRegisterValue = (short)registerValue;

            // Load bounds from memory:
            // [boundsAddress]   : Lower bound (16-bit signed)
            // [boundsAddress+2] : Upper bound (16-bit signed)
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            // Address-size-32 (the 0x67-only form): guard the 4-byte structure.
            ushort lowerBoundRaw;
            ushort upperBoundRaw;
            if (m.Is32Bit)
            {
                // 32-bit addressing (the 0x67 form): the bounds are at the full 32-bit offset.
                MemoryAccess.GuardEa32(ref cpu, m.EffectiveAddress32, 4);
                lowerBoundRaw = MemoryAccess.ReadWord32(ref cpu, m.EffectiveAddress32);
                Translation.SegmentRegisterIndex.Use(ref cpu, in m);
                upperBoundRaw = MemoryAccess.ReadWord32(ref cpu, m.EffectiveAddress32 + 2u);
            }
            else
            {
                lowerBoundRaw = MemoryAccess.ReadWord(ref cpu, m.EffectiveAddress);
                Translation.SegmentRegisterIndex.Use(ref cpu, in m);
                upperBoundRaw = MemoryAccess.ReadWord(ref cpu, (ushort)(m.EffectiveAddress + 2));
            }

            // Treat bounds as signed 16-bit integers
            short lowerBound = (short)lowerBoundRaw;
            short upperBound = (short)upperBoundRaw;

            // Perform bounds check using signed comparison
            bool outOfBounds = (signedRegisterValue < lowerBound) || (signedRegisterValue > upperBound);

            if (outOfBounds)
            {
                // Out of range → #BR bounds-check exception (INT 5). #BR is a
                // FAULT, not a trap: the saved CS:IP must point at the BOUND
                // instruction itself (so a handler can re-run it), NOT the
                // following instruction. Restore IP to the instruction start
                // before the push so the stacked return frame matches silicon.
                // RaiseInterrupt then does the full entry sequence: push FLAGS,
                // push CS, push IP, clear IF + TF, load CS:IP from IVT[5*4].
                cpu.EIP = cpu.InstructionStartEip;   // full 32-bit fault rewind
                MemoryAccess.DropFetchBlock(ref cpu);
                cpu.FaultRaisedThisInstruction = true;   // a fault: no single-step trap follows
                RaiseInterrupt(ref cpu, 5);
            }

            // If bounds check succeeds, execution continues normally.
            // BOUND does not affect any flags in normal operation.
        }

        // ── Group 5 indirect CALL / JMP (reg=2..5) ──────────────────────

        /// <summary>
        /// Group-5 sub-op handler for reg=2..5 — CALL near indirect, CALL far
        /// (m16:16 or, under a 32-bit operand size, m16:32 memory pointer),
        /// JMP near indirect, JMP far (same pointer forms). Called from
        /// the existing Group 5 entry handler in InstructionsArithmetic.cs;
        /// Phase 3 left these slots logging "pending Phase 4".
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Group5_CallJmp(ref CpuState8086 cpu, in DecodedModRm m)
        {
            switch (m.Reg)
            {
                case 2:
                    {
                        // CALL near indirect — target IP from r/m16, or under a
                        // 32-bit operand size (FF /2 in flat 32-bit code, or 66 FF /2)
                        // target EIP from r/m32 with a dword return push
                        // (Intel SDM Vol 2A "CALL", near indirect, op32).
                        if (cpu.OperandSize == 4)
                        {
                            uint target32 = Operand.ReadRm32(ref cpu, in m);
                            GuardRealModeTarget(ref cpu, target32);
                            PushDword(ref cpu, cpu.EIP);
                            cpu.EIP = target32;
                            MemoryAccess.DropFetchBlock(ref cpu);
                            break;
                        }
                        ushort target = Operand.ReadRm16(ref cpu, in m);
                        PushWord(ref cpu, cpu.IP);
                        cpu.EIP = target;   // op16: EIP <- target AND 0000FFFFh (zero-extend)
                        MemoryAccess.DropFetchBlock(ref cpu);
                        break;
                    }
                case 3:
                    {
                        // CALL far m16:16 — pointer in memory. A register
                        // operand (mod=11) is illegal: the 80186+ raise #UD,
                        // the 8086/8088 (no #UD) treated it as an undefined NOP.
                        if (m.IsRegister)
                        {
                            if (cpu.IllegalFormRaisesUd)
                            {
                                RaiseInvalidOpcode(ref cpu);
                                break;
                            }
                            RetroCore.Common.Logger.Log(
                                "[8086] CALL far via register operand is undefined (Group 5 reg=3 mod=11)",
                                RetroCore.Common.Logger.LogLevel.CPU);
                            break;
                        }
                        // m16:16 under a 16-bit operand size, m16:32 under a 32-bit one
                        // (80386 PRM "CALL"); see Operand.ReadFarPointer.
                        bool callOp32 = cpu.OperandSize == 4;
                        Operand.ReadFarPointer(ref cpu, in m, out uint newIp, out ushort newCs);
                        // Phase C-14 — try call gate dispatch first. The return offset is
                        // the full EIP (its high half is 0 in 16-bit code).
                        if (Translation.CallGate.TryDispatch(ref cpu, newCs, cpu.EIP))
                        {
                            break;
                        }
                        // Phase C-16 — TSS / task gate triggers task switch.
                        if (Translation.TaskSwitch.TryDispatchFar(ref cpu, newCs, isCall: true, callerCs: cpu.CS, callerEip: cpu.EIP))
                        {
                            break;
                        }
                        // Phase 3: validate the plain far-CALL target before push.
                        if (!ValidateFarCode(ref cpu, newCs, out ushort callSel))
                        {
                            break;
                        }
                        GuardRealModeTarget(ref cpu, newIp);
                        // 32-bit form pushes CS and the return EIP as dwords; 16-bit form
                        // pushes CS and IP as words (same rule as 0x9A).
                        if (callOp32)
                        {
                            PushDword(ref cpu, cpu.CS);
                            PushDword(ref cpu, cpu.EIP);
                        }
                        else
                        {
                            PushWord(ref cpu, cpu.CS);
                            PushWord(ref cpu, cpu.IP);
                        }
                        Translation.SegmentLoader.Load(ref cpu, 1, callSel);
                        cpu.EIP = callOp32 ? newIp : (newIp & 0xFFFFu);
                        MemoryAccess.DropFetchBlock(ref cpu);
                        break;
                    }
                case 4:
                    {
                        // JMP near indirect. Under a 32-bit operand size the
                        // target is r/m32 → full EIP (Intel SDM Vol 2A "JMP").
                        if (cpu.OperandSize == 4)
                        {
                            uint target32 = Operand.ReadRm32(ref cpu, in m);
                            GuardRealModeTarget(ref cpu, target32);
                            cpu.EIP = target32;
                            MemoryAccess.DropFetchBlock(ref cpu);
                            break;
                        }
                        ushort target = Operand.ReadRm16(ref cpu, in m);
                        cpu.EIP = target;   // op16: EIP <- target AND 0000FFFFh (zero-extend)
                        MemoryAccess.DropFetchBlock(ref cpu);
                        break;
                    }
                case 5:
                    {
                        // JMP far m16:16. Register operand (mod=11) is illegal:
                        // #UD on 80186+, undefined NOP on the 8086/8088.
                        if (m.IsRegister)
                        {
                            if (cpu.IllegalFormRaisesUd)
                            {
                                RaiseInvalidOpcode(ref cpu);
                                break;
                            }
                            RetroCore.Common.Logger.Log(
                                "[8086] JMP far via register operand is undefined (Group 5 reg=5 mod=11)",
                                RetroCore.Common.Logger.LogLevel.CPU);
                            break;
                        }
                        // m16:16 / m16:32 by operand size (80386 PRM "JMP").
                        bool jmpOp32 = cpu.OperandSize == 4;
                        Operand.ReadFarPointer(ref cpu, in m, out uint newIp, out ushort newCs);
                        // Phase 3: far JMP through a call gate (no return, no priv change).
                        if (Translation.CallGate.TryDispatch(ref cpu, newCs, cpu.EIP, isCall: false))
                        {
                            break;
                        }
                        // Phase C-16 — TSS / task gate triggers task switch (no back-link).
                        if (Translation.TaskSwitch.TryDispatchFar(ref cpu, newCs, isCall: false, callerCs: cpu.CS, callerEip: cpu.EIP))
                        {
                            break;
                        }
                        // Phase 3: validate the plain far-JMP target.
                        if (!ValidateFarCode(ref cpu, newCs, out ushort jmpSel))
                        {
                            break;
                        }
                        GuardRealModeTarget(ref cpu, newIp);
                        Translation.SegmentLoader.Load(ref cpu, 1, jmpSel);
                        cpu.EIP = jmpOp32 ? newIp : (newIp & 0xFFFFu);
                        MemoryAccess.DropFetchBlock(ref cpu);
                        break;
                    }
            }
        }
    }
}
