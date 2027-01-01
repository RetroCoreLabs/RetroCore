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
    /// Stack instruction family for the Intel 8086 / 8088 — PUSH and POP for
    /// register, segment-register, and memory operands. Also hosts the
    /// shared <see cref="PushWord"/> / <see cref="PopWord"/> primitives used
    /// by PUSHF / POPF in <c>InstructionsFlags.cs</c> and by the Group-5
    /// <c>PUSH r/m16</c> sub-opcode in <c>InstructionsArithmetic.cs</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage:</b>
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0x50..0x57</c> — PUSH r16 (AX/CX/DX/BX/SP/BP/SI/DI).</description></item>
    ///   <item><description><c>0x58..0x5F</c> — POP r16, same order.</description></item>
    ///   <item><description><c>0x06 / 0x0E / 0x16 / 0x1E</c> — PUSH ES / CS / SS / DS.</description></item>
    ///   <item><description><c>0x07 / 0x17 / 0x1F</c> — POP ES / SS / DS. <b>POP CS (0x0F)</b> is reserved / undefined on 8086 silicon — left wired as <c>OpInvalid</c> via the Phase 2 default.</description></item>
    ///   <item><description><c>0x8F</c> — POP r/m16 (Group 1A — only reg=0 valid).</description></item>
    /// </list>
    /// <para>
    /// <b>8086 PUSH SP quirk (Intel manual erratum):</b> the 8086 / 8088
    /// silicon decrements SP <i>before</i> reading the source operand when
    /// the source is SP itself, so <c>PUSH SP</c> pushes the <i>new</i>
    /// (post-decrement) SP value. The 80286 fixed this to push the original
    /// value. SingleStepTests/8088 enforces the 8086 behaviour. Both
    /// encodings (single-byte <c>0x54</c> and Group-5 <c>0xFF /6</c> with
    /// MOD=11 RM=4) honour the quirk — see the legacy
    /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/PUSH.cs</c> commentary.
    /// </para>
    /// <para>
    /// <b>POP SS interrupt inhibit:</b> per Intel manual §2.7.5 the 8086
    /// inhibits interrupts for one instruction after POP SS, identical to
    /// the MOV-to-SS errata. The shared <see cref="Operand.WriteSeg"/> path
    /// already sets <see cref="CpuState8086.InterruptInhibit"/> when index
    /// 2 (SS) is written; POP SS uses the same writer.
    /// </para>
    /// <para>
    /// <b>80186+ opcodes (Wave 4.5b.2):</b> <c>0x68</c> (PUSH imm16),
    /// <c>0x6A</c> (PUSH imm8 sign-extended), <c>0x60</c> PUSHA, and
    /// <c>0x61</c> POPA are wired conditionally by <see cref="DispatchTable"/>
    /// when the requested <see cref="CpuLevel"/> is 80186 or later — on
    /// 8086 / 8088 silicon those byte slots alias other instructions
    /// (Jcc rel8 at 0x60..0x6F) and the per-instance dispatch table keeps
    /// the Jcc handlers in place for those CPUs.
    /// </para>
    /// <para>
    /// <b>PUSH SP CpuLevel dispatch:</b> from Wave 4.5b.2 the 8086 PUSH SP
    /// quirk is honoured branch-free via
    /// <see cref="CpuState8086.PushSpAdjust"/> (2 on 8086 / 8088, 0 on
    /// 80186+). The handler computes <c>(ushort)(SP - PushSpAdjust - 2)</c>
    /// after the implicit SP decrement so the right value is pushed on
    /// every silicon variant without a hot-path CpuLevel test.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── Shared stack primitives ─────────────────────────────────────

        /// <summary>
        /// Push a 16-bit word onto the SS:SP stack. Decrements SP by 2 first
        /// (8086 stack grows downward), then writes the value at SS:SP in
        /// little-endian order. <see cref="CpuState8086.ActiveSegment"/> is
        /// set to SS so the memory-access translator sees the correct side
        /// channel.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void PushWord(ref CpuState8086 cpu, ushort value)
        {
            // Phase 4.2 (mode-handling fix): a 32-bit "big" stack (SS.B = 1 in
            // 80386+ protected mode) uses the full 32-bit ESP + a 32-bit offset.
            // The 16-bit path below is byte-identical to before — SS.B is never
            // set by real-mode / 16-bit-PM code, so existing tests are
            // unaffected. 80386 PRM section 16.1: the B bit picks ESP or SP.
            if (StackBig(in cpu))
            {
                cpu.ESP -= 2;
                Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
                MemoryAccess.WriteWord32(ref cpu, cpu.ESP, value);
                return;
            }
            cpu.SP = (ushort)(cpu.SP - 2);
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
            MemoryAccess.WriteWord(ref cpu, cpu.SP, value);
        }

        /// <summary>
        /// True when the stack segment is a 32-bit ("big") stack — the SS
        /// descriptor's B bit (high-byte bit 2 of the shadow access word) is set
        /// in protected mode. Always false in real mode and for 16-bit
        /// protected-mode stacks, so the 16-bit push/pop path is the default.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <returns><c>true</c> for a 32-bit stack.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool StackBig(in CpuState8086 cpu)
        {
            return cpu.Pmode && ((cpu.SsAccess >> 8) & 0x04) != 0;
        }

        /// <summary>
        /// Pop a 16-bit word from the SS:SP stack. Reads from SS:SP first,
        /// then increments SP by 2. (ESP-wide on a 32-bit stack.)
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ushort PopWord(ref CpuState8086 cpu)
        {
            if (StackBig(in cpu))
            {
                Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
                ushort big = MemoryAccess.ReadWord32(ref cpu, cpu.ESP);
                cpu.ESP += 2;
                return big;
            }
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
            ushort v = MemoryAccess.ReadWord(ref cpu, cpu.SP);
            cpu.SP = (ushort)(cpu.SP + 2);
            return v;
        }

        /// <summary>
        /// Phase C-10 (2026-05-18) — push a 32-bit dword onto the stack
        /// (SP -= 4, [SS:SP] = value). Used by 32-bit gate INT delivery
        /// to push EFLAGS/CS/EIP dwords. SP is still 16-bit; ESP is the
        /// 32-bit twin via the FieldOffset alias. The dword is ONE
        /// access: with SP = FFFEh the 80386 raises interrupt 12 (measured,
        /// SingleStepTests/80386), where two words would wrap to 0.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void PushDword(ref CpuState8086 cpu, uint value)
        {
            if (StackBig(in cpu))
            {
                cpu.ESP -= 4;
                Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
                MemoryAccess.WriteDword32(ref cpu, cpu.ESP, value);
                return;
            }
            cpu.SP = (ushort)(cpu.SP - 4);
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
            MemoryAccess.WriteDword(ref cpu, cpu.SP, value);
        }

        /// <summary>
        /// Phase C-10 — pop a 32-bit dword from SS:SP and advance SP by 4.
        /// (ESP-wide on a 32-bit stack.)
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint PopDword(ref CpuState8086 cpu)
        {
            if (StackBig(in cpu))
            {
                Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
                uint big = MemoryAccess.ReadDword32(ref cpu, cpu.ESP);
                cpu.ESP += 4;
                return big;
            }
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
            uint value = MemoryAccess.ReadDword(ref cpu, cpu.SP);
            cpu.SP = (ushort)(cpu.SP + 4);
            return value;
        }

        /// <summary>
        /// Push a segment-register selector, honouring the current operand
        /// size. With a 16-bit operand size the 16-bit selector is pushed
        /// (the 8086..80286 behaviour, and the 16-bit form on 80386+). With a
        /// 32-bit operand size (80386+, <c>0x66</c> prefix) the selector is
        /// zero-extended to 32 bits and pushed as a dword, so ESP decrements
        /// by 4. (Verified against the SingleStepTests 80386 corpus — the
        /// <c>66 06</c>/<c>66 0E</c>/… PUSH-seg forms decrement ESP by 4 and
        /// store the selector in the low word with a zero high word.)
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="selector">The 16-bit segment selector to push.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void PushSeg(ref CpuState8086 cpu, ushort selector)
        {
            if (cpu.OperandSize == 4)
            {
                // 32-bit operand size — selector zero-extended into a dword.
                PushDword(ref cpu, selector);
                return;
            }
            PushWord(ref cpu, selector);
        }

        /// <summary>
        /// Pop a segment-register selector, honouring the current operand
        /// size. With a 16-bit operand size a word is popped (ESP += 2). With
        /// a 32-bit operand size (80386+) ESP moves by 4, but only the word of the selector is
        /// read: at SP = FFFEh there is no fault (measured, SingleStepTests/80386, 66 07 and the like).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <returns>The 16-bit selector to load into the segment register.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ushort PopSeg(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Ss);
                ushort selector = StackBig(in cpu)
                    ? MemoryAccess.ReadWord32(ref cpu, cpu.ESP)
                    : MemoryAccess.ReadWord(ref cpu, cpu.SP);
                AddToStackPointer(ref cpu, 4);
                return selector;
            }
            return PopWord(ref cpu);
        }

        // ── 0x50..0x57 — PUSH r16 ───────────────────────────────────────

        /// <summary>
        /// <c>0x50..0x57</c> — PUSH r16. Register index is the low three bits
        /// of the opcode. The 8086 / 8088 PUSH SP quirk applies when the
        /// register index is 4 (SP): the value pushed is the post-decrement
        /// SP on 8086 / 8088 silicon, but the original SP on 80186+ (silicon
        /// fixed the quirk). The branch on register index is unavoidable
        /// (only PUSH SP differs); the CpuLevel branch is folded into the
        /// pre-computed <see cref="CpuState8086.PushSpAdjust"/> latch so the
        /// hot path stays branch-free on the silicon-variant axis.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 11, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63")]
        [Cycles(CpuLevel.Intel80186, Reg = 10, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-133, printed as 11(10); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-87")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7859")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 32045; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpPush_50_R16(ref CpuState8086 cpu)
        {
            int regIndex = cpu.CurrentOpcode & 0x07;
            if (cpu.OperandSize == 4)
            {
                // PUSH r32 (80386+). The 8086 PUSH-SP quirk never applied on
                // the 80386, so PUSH ESP pushes the original ESP value.
                PushDword(ref cpu, Operand.ReadReg32(in cpu, regIndex));
                return;
            }
            ushort value;
            if (regIndex == 4)
            {
                // PUSH SP — silicon-variant-dependent. PushSpAdjust is 2 on
                // 8086 / 8088 (post-decrement SP gets pushed, so the source
                // is SP - 2), and 0 on 80186+ (original SP gets pushed).
                // The SP decrement happens INSIDE PushWord below.
                value = (ushort)(cpu.SP - cpu.PushSpAdjust);
            }
            else
            {
                value = Operand.ReadReg16(in cpu, regIndex);
            }
            PushWord(ref cpu, value);
        }

        // ── 0x58..0x5F — POP r16 ────────────────────────────────────────

        /// <summary>
        /// <c>0x58..0x5F</c> — POP r16. Register index in the low three bits
        /// of the opcode. POP SP loads the popped value into SP <i>after</i>
        /// the read-from-stack and increment — there's no SP-quirk on POP.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-62")]
        [Cycles(CpuLevel.Intel80186, Reg = 10, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-128, printed as 8(10); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Source = "80286 PRM (210498-005, 1987), page B-83")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 7625")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), App E 486prm.txt line 35113 (page E-3, PDF p.815); ch26 486prm.txt line 31773 prints 4")]
        internal static void OpPop_58_R16(ref CpuState8086 cpu)
        {
            int regIndex = cpu.CurrentOpcode & 0x07;
            if (cpu.OperandSize == 4)
            {
                // POP r32 (80386+).
                Operand.WriteReg32(ref cpu, regIndex, PopDword(ref cpu));
                return;
            }
            ushort v = PopWord(ref cpu);
            Operand.WriteReg16(ref cpu, regIndex, v);
        }

        // ── 0x06 / 0x0E / 0x16 / 0x1E — PUSH seg ────────────────────────

        /// <summary><c>0x06</c> — PUSH ES (operand-size aware; PUSH dword on op32).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63")]
        [Cycles(CpuLevel.Intel80186, Reg = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-133, printed as 10(9); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-87")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7867")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 32053; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPush_06_Es(ref CpuState8086 cpu) => PushSeg(ref cpu, cpu.ES);

        /// <summary><c>0x0E</c> — PUSH CS (operand-size aware; PUSH dword on op32).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63")]
        [Cycles(CpuLevel.Intel80186, Reg = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-133, printed as 10(9); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-87")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7864")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 32050; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPush_0E_Cs(ref CpuState8086 cpu) => PushSeg(ref cpu, cpu.CS);

        /// <summary><c>0x16</c> — PUSH SS (operand-size aware; PUSH dword on op32).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63")]
        [Cycles(CpuLevel.Intel80186, Reg = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-133, printed as 10(9); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-87")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7865")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 32051; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPush_16_Ss(ref CpuState8086 cpu) => PushSeg(ref cpu, cpu.SS);

        /// <summary><c>0x1E</c> — PUSH DS (operand-size aware; PUSH dword on op32).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-63")]
        [Cycles(CpuLevel.Intel80186, Reg = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-133, printed as 10(9); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-87")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7866")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 32052; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPush_1E_Ds(ref CpuState8086 cpu) => PushSeg(ref cpu, cpu.DS);

        // ── 0x07 / 0x17 / 0x1F — POP seg (POP CS=0x0F undefined) ────────

        /// <summary><c>0x07</c> — POP ES.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-62")]
        [Cycles(CpuLevel.Intel80186, Reg = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-128, printed as 8(8); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Protected = 20, Source = "80286 PRM (210498-005, 1987), page B-83; printed as 5,pm=20")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 7628")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31776; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPop_07_Es(ref CpuState8086 cpu) => Operand.WriteSeg(ref cpu, 0, PopSeg(ref cpu));

        /// <summary>
        /// <c>0x17</c> — POP SS. Engages the 8086 one-instruction interrupt
        /// inhibit (errata §2.7.5) so the next instruction — usually
        /// <c>POP SP</c> or <c>MOV SP, imm</c> — completes atomically with
        /// the SS load. Routes through <see cref="Operand.WriteSeg"/> with
        /// segment index 2 to inherit the inhibit-latch logic.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-62")]
        [Cycles(CpuLevel.Intel80186, Reg = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-128, printed as 8(8); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Protected = 20, Source = "80286 PRM (210498-005, 1987), page B-83; printed as 5,pm=20")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 7629")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31777; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPop_17_Ss(ref CpuState8086 cpu)
        {
            ushort v = PopSeg(ref cpu);
            Operand.WriteSeg(ref cpu, 2, v);
            // POP SS holds off interrupts until the next instruction has run (i486 PRM
            // 1992, 486prm.txt lines 10087-10091).
            cpu.InterruptInhibit = true;
        }

        /// <summary><c>0x1F</c> — POP DS.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-62")]
        [Cycles(CpuLevel.Intel80186, Reg = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-128, printed as 8(8); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Protected = 20, Source = "80286 PRM (210498-005, 1987), page B-83; printed as 5,pm=20")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Source = "80386 PRM (1986), 386INTEL.PT2 line 7627")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Source = "i486 PRM (1992), ch26 486prm.txt line 31775; App E 486prm.txt line 35529 (page E-8, PDF p.820)")]
        internal static void OpPop_1F_Ds(ref CpuState8086 cpu) => Operand.WriteSeg(ref cpu, 3, PopSeg(ref cpu));

        // ── 0x8F — POP r/m16 (Group 1A) ─────────────────────────────────

        /// <summary>
        /// <c>0x8F</c> — POP r/m16 (Group 1A). Only ModR/M reg field 0 is
        /// valid; other values are reserved on 8086 silicon. The pop happens
        /// before the memory write, matching the canonical
        /// <c>SP-then-write</c> order so the popped value can land into the
        /// just-popped-from stack location without aliasing surprises.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Mem = 17, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-62; printed as 8 (register) and 17+EA (memory)")]
        [Cycles(CpuLevel.Intel80186, Reg = 10, Mem = 20, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-128, printed as 8(10) and 17(20)+EA, the EA for the 8086 only; iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Mem = 5, Source = "80286 PRM (210498-005, 1987), page B-83")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Mem = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 7623; one form not printed (BUGS.md, Intel x86 386/486 counts the manuals do not print)")]
        [Cycles(CpuLevel.Intel80486, Reg = 4, Mem = 5, Source = "i486 PRM (1992), App E 486prm.txt line 35113 (page E-3, PDF p.815); ch26 486prm.txt line 31771 prints 6 for m16")]
        internal static void OpPop_8F_RmWord(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            // Group-1A POP r/m16 — only reg field 0 is valid. The 80186+ raise
            // #UD for a non-zero reg field; the 8086/8088 tolerated it (popped).
            if (m.Reg != 0 && cpu.IllegalFormRaisesUd)
            {
                RaiseInvalidOpcode(ref cpu);
                return;
            }
            // Pop first — keeps the standard SP-increment ordering visible
            // to the write target if it is a stack-relative memory operand.
            // Intel SDM Vol. 2, POP: "If the ESP register is used as a base register for
            // addressing a destination operand in memory, the POP instruction computes the
            // effective address of the operand after it increments the ESP register." The
            // decode above used ESP from before the pop, so an ESP-based address is moved by
            // exactly what the pop added to ESP. Only 32-bit addressing can use ESP as a base
            // (through the SIB byte); the 16-bit forms have no SP-based address.
            // Seen 2026-11-06: Linux 2.0.30's printk does "pop dword [esp+0x10]" and the
            // flags landed on the saved EBP one slot too low, so pci_init returned through a
            // frame pointer of 0x7016 and the kernel oopsed.
            bool espBased = !m.IsRegister && m.Is32Bit && m.Sib.HasSib && m.Sib.Base == 4;
            uint espBefore = cpu.ESP;
            if (cpu.OperandSize == 4)
            {
                // POP r/m32 (80386+) — pop a dword (ESP += 4) and store it.
                uint v32 = PopDword(ref cpu);
                if (espBased)
                {
                    m = m.WithEffectiveAddress32(m.EffectiveAddress32 - espBefore + cpu.ESP);
                }
                Operand.WriteRm32(ref cpu, in m, v32);
                return;
            }
            ushort v = PopWord(ref cpu);
            if (espBased)
            {
                m = m.WithEffectiveAddress32(m.EffectiveAddress32 - espBefore + cpu.ESP);
            }
            Operand.WriteRm16(ref cpu, in m, v);
        }

        // ── 0x60 — PUSHA — 80186+ ───────────────────────────────────────

        /// <summary>
        /// <c>0x60</c> — PUSHA — Push All General Registers (80186+).
        /// Pushes AX, CX, DX, BX, original SP (the value before any of the
        /// PUSHA pushes happened), BP, SI, DI in that order. SP is the value
        /// LATCHED BEFORE the first push so POPA can correctly restore the
        /// stack frame. Flags unaffected.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Algorithm</b> (Intel Architecture Software Developer's Manual,
        /// Volume 2B; matches the legacy <c>Emulated.HW/Intel/CPU/IX86/
        /// Instructions/PUSHA.cs</c> body byte-for-byte):
        /// </para>
        /// <code>
        /// temp_SP = SP
        /// Push AX
        /// Push CX
        /// Push DX
        /// Push BX
        /// Push temp_SP    ; original SP — NOT the current post-push SP
        /// Push BP
        /// Push SI
        /// Push DI
        /// </code>
        /// <para>
        /// After PUSHA, SP has been decremented by 16 (8 registers × 2 bytes).
        /// The fifth push (the SP slot) is the PRE-PUSHA SP value — this is
        /// the key invariant that lets POPA discard the SP slot and end with
        /// SP back at the pre-PUSHA location.
        /// </para>
        /// <para>
        /// <b>Wired only on 80186+</b> dispatch tables. On 8086 / 8088 byte
        /// 0x60 aliases the Jcc rel8 family — see <see cref="DispatchTable"/>.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 36, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-135; iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 17, Source = "80286 PRM (210498-005, 1987), page B-88")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 18, Source = "80386 PRM (1986), 386INTEL.PT2 line 7931")]
        [Cycles(CpuLevel.Intel80486, Reg = 11, Source = "i486 PRM (1992), ch26 486prm.txt line 32143; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpPusha_60(ref CpuState8086 cpu)
        {
            // 32-bit operand size (80386+) — PUSHAD pushes the eight 32-bit
            // registers (EAX/ECX/EDX/EBX/original-ESP/EBP/ESI/EDI) as dwords.
            if (cpu.OperandSize == 4)
            {
                uint originalEsp = cpu.ESP;
                PushDword(ref cpu, cpu.EAX);
                PushDword(ref cpu, cpu.ECX);
                PushDword(ref cpu, cpu.EDX);
                PushDword(ref cpu, cpu.EBX);
                PushDword(ref cpu, originalEsp);
                PushDword(ref cpu, cpu.EBP);
                PushDword(ref cpu, cpu.ESI);
                PushDword(ref cpu, cpu.EDI);
                return;
            }

            // Latch the original SP — this is the value pushed in the SP slot.
            ushort originalSP = cpu.SP;

            PushWord(ref cpu, cpu.AX);     // 1. AX (deepest after PUSHA)
            PushWord(ref cpu, cpu.CX);     // 2. CX
            PushWord(ref cpu, cpu.DX);     // 3. DX
            PushWord(ref cpu, cpu.BX);     // 4. BX
            PushWord(ref cpu, originalSP); // 5. SP (pre-PUSHA value)
            PushWord(ref cpu, cpu.BP);     // 6. BP
            PushWord(ref cpu, cpu.SI);     // 7. SI
            PushWord(ref cpu, cpu.DI);     // 8. DI (topmost — first popped by POPA)

            // PUSHA does not affect any flags.
        }

        // ── 0x61 — POPA — 80186+ ────────────────────────────────────────

        /// <summary>
        /// <c>0x61</c> — POPA — Pop All General Registers (80186+). Pops in
        /// reverse PUSHA order: DI, SI, BP, then the saved-SP slot which is
        /// READ AND DISCARDED (SP is NOT restored from the stack — only the
        /// SP += 2 from the pop itself is kept), then BX, DX, CX, AX. Flags
        /// unaffected.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>Why SP is discarded:</b> the saved-SP slot held the pre-PUSHA
        /// SP value. The PUSHA pushed eight words (16 bytes) so the current
        /// SP after eight POPA pops is already exactly the pre-PUSHA SP —
        /// restoring the saved value would be a no-op AND would re-introduce
        /// the failure mode where a corrupted stack frame restores a bogus
        /// SP. Matches the legacy <c>Emulated.HW/Intel/CPU/IX86/Instructions/
        /// POPA.cs</c> body byte-for-byte.
        /// </para>
        /// <para>
        /// <b>Wired only on 80186+</b> dispatch tables. On 8086 / 8088 byte
        /// 0x61 aliases the Jcc rel8 family — see <see cref="DispatchTable"/>.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 51, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-130; iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 19, Source = "80286 PRM (210498-005, 1987), page B-85")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 24, Source = "80386 PRM (1986), 386INTEL.PT2 line 7745")]
        [Cycles(CpuLevel.Intel80486, Reg = 9, Source = "i486 PRM (1992), ch26 486prm.txt line 31929; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpPopa_61(ref CpuState8086 cpu)
        {
            // 32-bit operand size (80386+) — POPAD pops eight dwords.
            if (cpu.OperandSize == 4)
            {
                cpu.EDI = PopDword(ref cpu);
                cpu.ESI = PopDword(ref cpu);
                cpu.EBP = PopDword(ref cpu);
                // The architectural ESP slot is "skipped" — not loaded into ESP.
                // BUT on a 16-bit stack (real-mode SS.B=0) the pop still reads a
                // full dword, and the 80386 leaves ESP's UPPER half holding that
                // skipped dword's high word while SP (the low half) keeps
                // advancing through the remaining pops. The SST corpus captures
                // exactly this: final ESP[15:0] = SP arithmetic, ESP[31:16] =
                // the skipped slot's high word (verified against 6661).
                uint espSlot = PopDword(ref cpu);
                cpu.EBX = PopDword(ref cpu);
                cpu.EDX = PopDword(ref cpu);
                cpu.ECX = PopDword(ref cpu);
                cpu.EAX = PopDword(ref cpu);
                // Only on a 16-bit stack. On a 32-bit stack (SS.B = 1) the pops above moved
                // the whole ESP up by 32 and that is the result (80386 PRM, POPA/POPAD: ESP
                // "is incremented"). Until 2026-11-09 this merge ran for a 32-bit stack too
                // and replaced the top half of ESP; Windows 3.11 in 386 enhanced mode lost its
                // stack at 0028:80006D16 and went back to DOS (tests PopadBigStackTests).
                if (!StackBig(in cpu))
                {
                    cpu.ESP = (cpu.ESP & 0x0000FFFFu) | (espSlot & 0xFFFF0000u);
                }
                return;
            }

            cpu.DI = PopWord(ref cpu);      // 1. DI (was topmost after PUSHA)
            cpu.SI = PopWord(ref cpu);      // 2. SI
            cpu.BP = PopWord(ref cpu);      // 3. BP
            // 4. SP slot — popped to advance the stack pointer past it, then
            // the value is DISCARDED. We deliberately do not restore SP from
            // the stack; the cumulative SP += 2 from this pop is what counts.
            _ = PopWord(ref cpu);
            cpu.BX = PopWord(ref cpu);      // 5. BX
            cpu.DX = PopWord(ref cpu);      // 6. DX
            cpu.CX = PopWord(ref cpu);      // 7. CX
            cpu.AX = PopWord(ref cpu);      // 8. AX (was deepest — last popped)

            // POPA does not affect any flags.
        }

        // ── 0x68 — PUSH imm16 — 80186+ ──────────────────────────────────

        /// <summary>
        /// <c>0x68</c> — PUSH imm16 (80186+). Fetches the next two bytes at
        /// CS:IP as a little-endian 16-bit immediate and pushes the value
        /// onto the stack. Flags unaffected. Wired only on 80186+ dispatch
        /// tables; on 8086 / 8088 byte 0x68 falls in the Jcc-alias range.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 10, Source = "iAPX 186 data sheet (210451-002, Dec 1982) page 48 (PUSH immediate)")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-87")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7862")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 32048 (OCR rows shifted); App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpPush_68_Imm16(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                // PUSH imm32 (80386+).
                PushDword(ref cpu, MemoryAccess.FetchDword(ref cpu));
                return;
            }
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            PushWord(ref cpu, imm);
        }

        // ── 0x6A — PUSH imm8 (sign-extended) — 80186+ ───────────────────

        /// <summary>
        /// <c>0x6A</c> — PUSH imm8 (80186+). Fetches a single byte, SIGN-
        /// EXTENDS it to 16 bits, and pushes the result. This is the
        /// compact-encoding cousin of <see cref="OpPush_68_Imm16"/> —
        /// assemblers emit it whenever the immediate fits in <c>sbyte</c>
        /// range. Flags unaffected. Wired only on 80186+ dispatch tables.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 10, Source = "iAPX 186 data sheet (210451-002, Dec 1982) page 48 (PUSH immediate)")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-87")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 2, Source = "80386 PRM (1986), 386INTEL.PT2 line 7861")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 32047; App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpPush_6A_Imm8(ref CpuState8086 cpu)
        {
            byte imm8 = MemoryAccess.FetchByte(ref cpu);
            if (cpu.OperandSize == 4)
            {
                // PUSH imm8 sign-extended to a dword (80386+).
                PushDword(ref cpu, (uint)(int)(sbyte)imm8);
                return;
            }
            // Sign-extend byte -> word: cast via sbyte preserves the sign bit
            // before the widening to ushort. Matches the legacy
            // `(ushort)(sbyte)imm8` idiom in PUSH.cs.
            ushort imm = (ushort)(sbyte)imm8;
            PushWord(ref cpu, imm);
        }
    }
}
