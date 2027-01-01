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
    /// String-primitive instruction family for the Intel 8086 / 8088 — MOVS,
    /// CMPS, SCAS, LODS, STOS in their byte and word forms, with REP / REPE /
    /// REPNE prefix handling baked into each handler.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage:</b>
    /// </para>
    ///   - <c>0xA4</c> / <c>0xA5</c> — MOVSB / MOVSW(D): <c>ES:DI ← seg:SI</c>; SI and DI step by element size.
    ///   - <c>0xA6</c> / <c>0xA7</c> — CMPSB / CMPSW(D): compare <c>seg:SI</c> with <c>ES:DI</c>; sets flags like CMP.
    ///   - <c>0xAA</c> / <c>0xAB</c> — STOSB / STOSW(D): <c>ES:DI ← AL / AX / EAX</c>.
    ///   - <c>0xAC</c> / <c>0xAD</c> — LODSB / LODSW(D): <c>AL / AX / EAX ← seg:SI</c>.
    ///   - <c>0xAE</c> / <c>0xAF</c> — SCASB / SCASW(D): compare <c>AL / AX / EAX</c> with <c>ES:DI</c>.
    /// <para>
    /// <b>REP semantics:</b>
    /// </para>
    ///   - <c>RepPrefix == 0xF3</c> (REP / REPE / REPZ): loop while the count is non-zero. For CMPS / SCAS additionally require <c>ZF == 1</c>.
    ///   - <c>RepPrefix == 0xF2</c> (REPNE / REPNZ): loop while the count is non-zero AND <c>ZF == 0</c> (only meaningful with CMPS / SCAS; on MOVS / STOS / LODS it degenerates to a plain count-only loop, matching the legacy <c>REPNE.cs</c>).
    ///   - Decrement the count before each iteration's condition check.
    ///   - One repetition per <see cref="Cpu8086.ExecuteOne"/> call: when more are left the
    ///     handler marks the instruction stopped (<see cref="StrRepeatPause"/>) and ExecuteOne
    ///     puts EIP back on its first prefix byte, so an interrupt can be taken between two
    ///     repetitions, as the 80386 PRM's REP description says (386INTEL.PT2 lines 8311-8331).
    ///     Until 2026-11-20 the whole string ran in one call and no interrupt got in.
    /// <para>
    /// <b>Operand size (the <c>0x66</c> prefix, 80386+):</b> selects the element
    /// width — byte / word / dword. <b>Address size (the <c>0x67</c> prefix,
    /// 80386+):</b> selects the index registers and the REP counter — SI/DI/CX
    /// (16-bit) or ESI/EDI/ECX (32-bit). The two are independent, so e.g.
    /// <c>66 67 A5</c> is MOVSD with 32-bit addressing.
    /// </para>
    /// <para>
    /// <b>Direction flag (DF):</b> the index registers increment when DF=0,
    /// decrement when DF=1, by the element size (1 / 2 / 4).
    /// </para>
    /// <para>
    /// <b>Segment-override prefix</b> affects the source operand only — per Intel
    /// spec the ES (destination) segment of MOVS / STOS / CMPS / SCAS cannot be
    /// overridden. <see cref="ResolveSourceSegment"/> picks the override if
    /// present (ES/CS/SS/DS/FS/GS), else DS.
    /// </para>
    /// <para>
    /// <b>Legacy semantic reference:</b>
    /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/{MOVS,CMPS,SCAS,LODS,STOS,REP,REPNE}.cs</c>.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── Shared helpers ──────────────────────────────────────────────

        /// <summary>Resolve the source-side segment REGISTER for string ops: override prefix wins (ES/CS/SS/DS/FS/GS), else DS.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte ResolveSourceSegment(in CpuState8086 cpu)
        {
            // DS by default; an override prefix (ES / CS / SS / DS, or FS / GS on the
            // 80386+) wins. The result is the segment REGISTER, so the access uses that
            // register's own cached descriptor (see Translation.SegmentRegisterIndex).
            return Translation.SegmentRegisterIndex.Resolve(in cpu, Translation.SegmentRegisterIndex.Ds);
        }

        /// <summary>Step delta for SI / DI on a byte string op: -1 if DF, else +1.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Step8(in CpuState8086 cpu) => cpu.DF ? -1 : 1;

        /// <summary>Step delta for SI / DI on a word string op: -2 if DF, else +2.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Step16(in CpuState8086 cpu) => cpu.DF ? -2 : 2;

        /// <summary>Step delta for SI / DI on a dword (32-bit operand) string op: -4 if DF, else +4.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Step32(in CpuState8086 cpu) => cpu.DF ? -4 : 4;

        // ── Address-size-aware index + counter helpers (0x67 → 32-bit) ────
        //
        // When the address size is 32 (80386+ with a 0x67 prefix in real mode,
        // or a 32-bit code segment), string ops index through ESI/EDI and count
        // with ECX; otherwise SI/DI/CX. A 32-bit index above 0xFFFF goes through
        // the 32-bit-offset accessors (StrRead / StrWrite below). In real mode
        // GuardEa32 first raises #GP/#SS for an index past the cached limit.
        // (Until 2026-11-02 this paragraph said the offset could stay 16 bits
        // because only real mode had to be handled. That was wrong for 32-bit
        // protected-mode segments, where an index past 64 KB is normal.)

        /// <summary>Current source index (ESI when 32-bit addressing, else SI).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint StrSrc(in CpuState8086 cpu, bool a32) => a32 ? cpu.ESI : cpu.SI;

        /// <summary>Current destination index (EDI when 32-bit addressing, else DI).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint StrDst(in CpuState8086 cpu, bool a32) => a32 ? cpu.EDI : cpu.DI;

        /// <summary>Advance the source index by <paramref name="delta"/>, honouring the address size.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StrStepSrc(ref CpuState8086 cpu, bool a32, int delta)
        {
            if (a32) cpu.ESI = (uint)(cpu.ESI + delta);
            else cpu.SI = (ushort)(cpu.SI + delta);
        }

        /// <summary>Advance the destination index by <paramref name="delta"/>, honouring the address size.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StrStepDst(ref CpuState8086 cpu, bool a32, int delta)
        {
            if (a32) cpu.EDI = (uint)(cpu.EDI + delta);
            else cpu.DI = (ushort)(cpu.DI + delta);
        }

        /// <summary>True when the REP counter (ECX or CX, per address size) is zero.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool StrCountZero(in CpuState8086 cpu, bool a32) => a32 ? cpu.ECX == 0 : cpu.CX == 0;

        /// <summary>Decrement the REP counter (ECX or CX, per address size).</summary>
        /// <remarks>
        /// Called once per repetition, so it also counts the repetitions for the cycle cost
        /// (<see cref="CpuState8086.RepeatCount"/>).
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StrCountDec(ref CpuState8086 cpu, bool a32)
        {
            cpu.RepeatCount++;
            if (a32) cpu.ECX--;
            else cpu.CX = (ushort)(cpu.CX - 1);
            // A repetition is complete: a fault in the next one keeps this one's work, with
            // "the registers set to execute the next iteration" (i486 PRM 1992, section 9.2),
            // so the restart copy moves up to here (CpuState8086.RestartEax).
            CpuState8086.SaveRestartState(ref cpu);
        }

        /// <summary>
        /// End of one repetition of a REP string instruction: if the count is not zero yet, stop
        /// the instruction here (<see cref="CpuState8086.RepPaused"/>) so it goes on in the next
        /// <see cref="Cpu8086.ExecuteOne"/> call, or is interrupted first.
        /// </summary>
        /// <remarks>
        /// 80386 PRM (1986), REP (386INTEL.PT2 lines 8311-8331): each iteration checks the
        /// count, then "Acknowledge any pending interrupts", then does the string operation
        /// once. The machine moves its chips on between two ExecuteOne calls only, so this is
        /// where a timer or disk interrupt can become pending in the middle of a long string.
        /// The handlers call it after <see cref="StrCountDec"/>, which has already saved the
        /// registers for the next repetition; a REPE / REPNE CMPS or SCAS whose condition
        /// failed returns before calling it, because the instruction is done.
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="a32">True for 32-bit addressing (ECX is the count), false for CX.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StrRepeatPause(ref CpuState8086 cpu, bool a32)
        {
            if (!StrCountZero(in cpu, a32))
            {
                cpu.RepPaused = true;
            }
        }

        /// <summary>Real-mode segment-limit guard for a 32-bit string index (no-op for 16-bit addressing).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StrGuard(ref CpuState8086 cpu, bool a32, uint index, int bytes)
        {
            if (a32) MemoryAccess.GuardEa32(ref cpu, index, bytes);
        }

        /// <summary>
        /// Read one string element of <paramref name="size"/> bytes (1 / 2 / 4) at
        /// <paramref name="index"/> in the active segment. With 32-bit addressing an index
        /// above 0xFFFF goes through the 32-bit-offset accessors, the same rule the ModR/M
        /// operand helpers use (<c>Operand.ReadRm32</c>).
        /// </summary>
        /// <remarks>
        /// Before 2026-11-02 the string instructions always cut the index to 16 bits. In a
        /// 32-bit protected-mode segment that sent every element past 64 KB to the wrong
        /// address: the SCO Xenix 386 2.3.4 kernel copies its boot information with MOVSD to
        /// EDI = 0x11624, the dword went to 0x1624 instead, the kernel then took 0 as the
        /// first free page, ran its destructive memory test over its own code, and returned
        /// into the middle of an instruction.
        /// </remarks>
        /// <param name="cpu">CPU state; <see cref="CpuState8086.ActiveSegment"/> is already set.</param>
        /// <param name="a32">True for 32-bit addressing.</param>
        /// <param name="index">The full index register value (ESI / EDI, or SI / DI).</param>
        /// <param name="size">Element size in bytes.</param>
        /// <returns>The element, zero-extended.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint StrRead(ref CpuState8086 cpu, bool a32, uint index, int size)
        {
            if (MemoryAccess.NeedsOffset32(a32, index, size))
            {
                return size switch
                {
                    1 => MemoryAccess.ReadByte32(ref cpu, index),
                    2 => MemoryAccess.ReadWord32(ref cpu, index),
                    _ => MemoryAccess.ReadDword32(ref cpu, index),
                };
            }
            ushort off = (ushort)index;
            return size switch
            {
                1 => MemoryAccess.ReadByte(ref cpu, off),
                2 => MemoryAccess.ReadWord(ref cpu, off),
                _ => MemoryAccess.ReadDword(ref cpu, off),
            };
        }

        /// <summary>
        /// Write one string element of <paramref name="size"/> bytes (1 / 2 / 4) at
        /// <paramref name="index"/> in the active segment; the twin of <see cref="StrRead"/>.
        /// </summary>
        /// <param name="cpu">CPU state; <see cref="CpuState8086.ActiveSegment"/> is already set.</param>
        /// <param name="a32">True for 32-bit addressing.</param>
        /// <param name="index">The full index register value (EDI, or DI).</param>
        /// <param name="size">Element size in bytes.</param>
        /// <param name="value">The element (low bytes used).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StrWrite(ref CpuState8086 cpu, bool a32, uint index, int size, uint value)
        {
            if (MemoryAccess.NeedsOffset32(a32, index, size))
            {
                switch (size)
                {
                    case 1: MemoryAccess.WriteByte32(ref cpu, index, (byte)value); break;
                    case 2: MemoryAccess.WriteWord32(ref cpu, index, (ushort)value); break;
                    default: MemoryAccess.WriteDword32(ref cpu, index, value); break;
                }
                return;
            }
            ushort off = (ushort)index;
            switch (size)
            {
                case 1: MemoryAccess.WriteByte(ref cpu, off, (byte)value); break;
                case 2: MemoryAccess.WriteWord(ref cpu, off, (ushort)value); break;
                default: MemoryAccess.WriteDword(ref cpu, off, value); break;
            }
        }

        // ── MOVS ─────────────────────────────────────────────────────────

        /// <summary><c>0xA4</c> — MOVSB: <c>ES:[DI] ← seg:[SI]</c>; SI++ / DI++ (or -- when DF=1). REP wraps the loop.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 18, Repeated = 9, PerRepeat = 17, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 18, and 9+17/rep with a repeat prefix")]
        [Cycles(CpuLevel.Intel80186, Reg = 14, Repeated = 8, PerRepeat = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-118, printed as 18(9) and (8+8/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 and 80C186XL data sheet (272431-005, 2002) page 45 print 14, and the two data sheets are followed; the repeated form is the same on page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Repeated = 5, PerRepeat = 4, Source = "80286 PRM (210498-005, 1987), page B-75; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 5+4*CX")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Repeated = 5, PerRepeat = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 7047; REP form: 386INTEL.PT2 line 8217, printed as 5+4*(E)CX")]
        [Cycles(CpuLevel.Intel80486, Reg = 7, Repeated = 12, PerRepeat = 3, RepeatedNone = 5, RepeatedOnce = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 31145; App E 486prm.txt line 35617 (page E-9, PDF p.821); REP form: App E 486prm.txt line 35725 (page E-10, PDF p.822), printed as 5 (C=0), 13 (C=1), 12+3c")]
        internal static void OpMovs_A4_Byte(ref CpuState8086 cpu)
        {
            byte srcSeg = ResolveSourceSegment(in cpu);
            bool a32 = cpu.AddressSize == 4;
            int delta = Step8(in cpu);
            if (cpu.RepPrefix == 0)
            {
                MovsOnce(ref cpu, srcSeg, delta, a32, 1);
                return;
            }
            if (!StrCountZero(in cpu, a32))
            {
                MovsOnce(ref cpu, srcSeg, delta, a32, 1);
                StrCountDec(ref cpu, a32);
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary><c>0xA5</c> — MOVSW / MOVSD (word or dword per operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 18, Repeated = 9, PerRepeat = 17, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-61; printed as 18, and 9+17/rep with a repeat prefix")]
        [Cycles(CpuLevel.Intel80186, Reg = 14, Repeated = 8, PerRepeat = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-118, printed as 18(9) and (8+8/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 and 80C186XL data sheet (272431-005, 2002) page 45 print 14, and the two data sheets are followed; the repeated form is the same on page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Repeated = 5, PerRepeat = 4, Source = "80286 PRM (210498-005, 1987), page B-75; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 5+4*CX")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Repeated = 5, PerRepeat = 4, Source = "80386 PRM (1986), 386INTEL.PT2 line 7048; REP form: 386INTEL.PT2 line 8219, printed as 5+4*(E)CX")]
        [Cycles(CpuLevel.Intel80486, Reg = 7, Repeated = 12, PerRepeat = 3, RepeatedNone = 5, RepeatedOnce = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 31146; App E 486prm.txt line 35617 (page E-9, PDF p.821); REP form: App E 486prm.txt line 35725 (page E-10, PDF p.822), printed as 5 (C=0), 13 (C=1), 12+3c")]
        internal static void OpMovs_A5_Word(ref CpuState8086 cpu)
        {
            byte srcSeg = ResolveSourceSegment(in cpu);
            bool a32 = cpu.AddressSize == 4;
            int size = cpu.OperandSize == 4 ? 4 : 2;
            int delta = size == 4 ? Step32(in cpu) : Step16(in cpu);
            if (cpu.RepPrefix == 0)
            {
                MovsOnce(ref cpu, srcSeg, delta, a32, size);
                return;
            }
            if (!StrCountZero(in cpu, a32))
            {
                MovsOnce(ref cpu, srcSeg, delta, a32, size);
                StrCountDec(ref cpu, a32);
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary>One MOVS iteration of <paramref name="size"/> bytes (1 / 2 / 4) honouring the address size.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void MovsOnce(ref CpuState8086 cpu, byte srcSeg, int delta, bool a32, int size)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, srcSeg);
            uint src = StrSrc(in cpu, a32);
            StrGuard(ref cpu, a32, src, size);
            uint v = StrRead(ref cpu, a32, src, size);
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Es);
            uint dst = StrDst(in cpu, a32);
            StrGuard(ref cpu, a32, dst, size);
            StrWrite(ref cpu, a32, dst, size, v);
            StrStepSrc(ref cpu, a32, delta);
            StrStepDst(ref cpu, a32, delta);
        }

        // ── CMPS ─────────────────────────────────────────────────────────

        /// <summary>
        /// <c>0xA6</c> — CMPSB: compare <c>seg:[SI]</c> with <c>ES:[DI]</c>;
        /// sets flags identically to <c>CMP</c>; SI / DI step. REP variants
        /// inspect ZF between iterations.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 22, Repeated = 9, PerRepeat = 22, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-53; printed as 22, and 9+22/rep with a repeat prefix")]
        [Cycles(CpuLevel.Intel80186, Reg = 22, Repeated = 5, PerRepeat = 22, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-64, printed as 22(22) and (5+22/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 (plain) and page 51 (repeated), the same")]
        [Cycles(CpuLevel.Intel80286, Reg = 8, Repeated = 5, PerRepeat = 9, Source = "80286 PRM (210498-005, 1987), page B-34; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 5+9*N, N the repetitions done")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 10, Repeated = 5, PerRepeat = 9, Source = "80386 PRM (1986), 386INTEL.PT2 line 4221; REP form: 386INTEL.PT2 line 8247, printed as 5+9*N, N the repetitions done")]
        [Cycles(CpuLevel.Intel80486, Reg = 8, Repeated = 7, PerRepeat = 7, RepeatedNone = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 25187; App E 486prm.txt line 35617 (page E-9, PDF p.821); REP form: App E 486prm.txt line 35705 (page E-10, PDF p.822), printed as 5 (C=0), 7+7c")]
        internal static void OpCmps_A6_Byte(ref CpuState8086 cpu)
        {
            byte srcSeg = ResolveSourceSegment(in cpu);
            bool a32 = cpu.AddressSize == 4;
            int delta = Step8(in cpu);
            byte rep = cpu.RepPrefix;
            if (rep == 0)
            {
                CmpsOnce(ref cpu, srcSeg, delta, a32, 1);
                return;
            }
            bool repe = rep == 0xF3;
            if (!StrCountZero(in cpu, a32))
            {
                CmpsOnce(ref cpu, srcSeg, delta, a32, 1);
                StrCountDec(ref cpu, a32);
                if (repe ? !cpu.ZF : cpu.ZF) return;
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary><c>0xA7</c> — CMPSW / CMPSD (word or dword per operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 22, Repeated = 9, PerRepeat = 22, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-53; printed as 22, and 9+22/rep with a repeat prefix")]
        [Cycles(CpuLevel.Intel80186, Reg = 22, Repeated = 5, PerRepeat = 22, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-64, printed as 22(22) and (5+22/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 (plain) and page 51 (repeated), the same")]
        [Cycles(CpuLevel.Intel80286, Reg = 8, Repeated = 5, PerRepeat = 9, Source = "80286 PRM (210498-005, 1987), page B-34; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 5+9*N, N the repetitions done")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 10, Repeated = 5, PerRepeat = 9, Source = "80386 PRM (1986), 386INTEL.PT2 line 4223; REP form: 386INTEL.PT2 line 8249, printed as 5+9*N, N the repetitions done")]
        [Cycles(CpuLevel.Intel80486, Reg = 8, Repeated = 7, PerRepeat = 7, RepeatedNone = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 25189; App E 486prm.txt line 35617 (page E-9, PDF p.821); REP form: App E 486prm.txt line 35705 (page E-10, PDF p.822), printed as 5 (C=0), 7+7c")]
        internal static void OpCmps_A7_Word(ref CpuState8086 cpu)
        {
            byte srcSeg = ResolveSourceSegment(in cpu);
            bool a32 = cpu.AddressSize == 4;
            int size = cpu.OperandSize == 4 ? 4 : 2;
            int delta = size == 4 ? Step32(in cpu) : Step16(in cpu);
            byte rep = cpu.RepPrefix;
            if (rep == 0)
            {
                CmpsOnce(ref cpu, srcSeg, delta, a32, size);
                return;
            }
            bool repe = rep == 0xF3;
            if (!StrCountZero(in cpu, a32))
            {
                CmpsOnce(ref cpu, srcSeg, delta, a32, size);
                StrCountDec(ref cpu, a32);
                if (repe ? !cpu.ZF : cpu.ZF) return;
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary>One CMPS iteration of <paramref name="size"/> bytes (1 / 2 / 4); sets CMP flags from <c>seg:[SI] - ES:[DI]</c>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void CmpsOnce(ref CpuState8086 cpu, byte srcSeg, int delta, bool a32, int size)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, srcSeg);
            uint src = StrSrc(in cpu, a32);
            StrGuard(ref cpu, a32, src, size);
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Es);
            uint dst = StrDst(in cpu, a32);
            StrGuard(ref cpu, a32, dst, size);
            Translation.SegmentRegisterIndex.Use(ref cpu, srcSeg);
            uint left = StrRead(ref cpu, a32, src, size);
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Es);
            uint right = StrRead(ref cpu, a32, dst, size);
            switch (size)
            {
                case 1: _ = FlagCompute.Sub8(ref cpu, (byte)left, (byte)right); break;
                case 2: _ = FlagCompute.Sub16(ref cpu, (ushort)left, (ushort)right); break;
                default: _ = FlagCompute.Sub32(ref cpu, left, right); break;
            }
            StrStepSrc(ref cpu, a32, delta);
            StrStepDst(ref cpu, a32, delta);
        }

        // ── STOS ─────────────────────────────────────────────────────────

        /// <summary><c>0xAA</c> — STOSB: <c>ES:[DI] ← AL</c>; DI++.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 11, Repeated = 9, PerRepeat = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-66; printed as 11, and 9+10/rep with a repeat prefix")]
        [Cycles(CpuLevel.Intel80186, Reg = 10, Repeated = 6, PerRepeat = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-160, printed as 11(10) and (6+9/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 (plain) and page 51 (repeated), the same")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Repeated = 4, PerRepeat = 3, Source = "80286 PRM (210498-005, 1987), page B-107; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 4+3*CX")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Repeated = 5, PerRepeat = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 9409; REP form: 386INTEL.PT2 line 8241, printed as 5+5*(E)CX")]
        [Cycles(CpuLevel.Intel80486, Reg = 5, Repeated = 7, PerRepeat = 4, RepeatedNone = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 33684; App E 486prm.txt line 35617 (page E-9, PDF p.821); REP form: App E 486prm.txt line 35747 (page E-10, PDF p.822), printed as 5 (C=0), 7+4c")]
        internal static void OpStos_AA_Byte(ref CpuState8086 cpu)
        {
            bool a32 = cpu.AddressSize == 4;
            int delta = Step8(in cpu);
            if (cpu.RepPrefix == 0)
            {
                StosOnce(ref cpu, delta, a32, 1);
                return;
            }
            if (!StrCountZero(in cpu, a32))
            {
                StosOnce(ref cpu, delta, a32, 1);
                StrCountDec(ref cpu, a32);
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary><c>0xAB</c> — STOSW / STOSD (AX or EAX per operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 11, Repeated = 9, PerRepeat = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-66; printed as 11, and 9+10/rep with a repeat prefix")]
        [Cycles(CpuLevel.Intel80186, Reg = 10, Repeated = 6, PerRepeat = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-160, printed as 11(10) and (6+9/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 (plain) and page 51 (repeated), the same")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Repeated = 4, PerRepeat = 3, Source = "80286 PRM (210498-005, 1987), page B-107; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 4+3*CX")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 4, Repeated = 5, PerRepeat = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 9410; REP form: 386INTEL.PT2 line 8243, printed as 5+5*(E)CX")]
        [Cycles(CpuLevel.Intel80486, Reg = 5, Repeated = 7, PerRepeat = 4, RepeatedNone = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 33685; App E 486prm.txt line 35617 (page E-9, PDF p.821); REP form: App E 486prm.txt line 35747 (page E-10, PDF p.822), printed as 5 (C=0), 7+4c")]
        internal static void OpStos_AB_Word(ref CpuState8086 cpu)
        {
            bool a32 = cpu.AddressSize == 4;
            int size = cpu.OperandSize == 4 ? 4 : 2;
            int delta = size == 4 ? Step32(in cpu) : Step16(in cpu);
            if (cpu.RepPrefix == 0)
            {
                StosOnce(ref cpu, delta, a32, size);
                return;
            }
            if (!StrCountZero(in cpu, a32))
            {
                StosOnce(ref cpu, delta, a32, size);
                StrCountDec(ref cpu, a32);
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary>One STOS iteration of <paramref name="size"/> bytes (1 / 2 / 4) from AL / AX / EAX.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StosOnce(ref CpuState8086 cpu, int delta, bool a32, int size)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Es);
            uint dst = StrDst(in cpu, a32);
            StrGuard(ref cpu, a32, dst, size);
            StrWrite(ref cpu, a32, dst, size, cpu.EAX);
            StrStepDst(ref cpu, a32, delta);
        }

        // ── LODS ─────────────────────────────────────────────────────────

        /// <summary><c>0xAC</c> — LODSB: <c>AL ← seg:[SI]</c>; SI++.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 12, Repeated = 9, PerRepeat = 13, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-60; printed as 12, and 9+13/rep with a repeat prefix")]
        [Cycles(CpuLevel.Intel80186, Reg = 12, Repeated = 6, PerRepeat = 11, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-112, printed as 12(10) and (6+11/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 and 80C186XL data sheet (272431-005, 2002) page 45 print 12, and the two data sheets are followed; the repeated form is the same on page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Repeated = 5, PerRepeat = 4, Source = "80286 PRM (210498-005, 1987), page B-69; REP form: 80286 data sheet in the iAPX 286 PRM (210498-001, 1983) page C-47, printed as 5+4n; the REP page B-92 does not list LODS")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 6610")]
        [Cycles(CpuLevel.Intel80486, Reg = 5, Repeated = 7, PerRepeat = 4, RepeatedNone = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 30671; App E 486prm.txt line 35617 (page E-9, PDF p.821); REP form: App E 486prm.txt line 35719 (page E-10, PDF p.822), printed as 5 (C=0), 7+4c")]
        internal static void OpLods_AC_Byte(ref CpuState8086 cpu)
        {
            byte srcSeg = ResolveSourceSegment(in cpu);
            bool a32 = cpu.AddressSize == 4;
            int delta = Step8(in cpu);
            if (cpu.RepPrefix == 0)
            {
                LodsOnce(ref cpu, srcSeg, delta, a32, 1);
                return;
            }
            // REP-prefixed LODS is rarely useful but legal — loop the count down.
            if (!StrCountZero(in cpu, a32))
            {
                LodsOnce(ref cpu, srcSeg, delta, a32, 1);
                StrCountDec(ref cpu, a32);
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary><c>0xAD</c> — LODSW / LODSD (AX or EAX per operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 12, Repeated = 9, PerRepeat = 13, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-60; printed as 12, and 9+13/rep with a repeat prefix")]
        [Cycles(CpuLevel.Intel80186, Reg = 12, Repeated = 6, PerRepeat = 11, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-112, printed as 12(10) and (6+11/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 and 80C186XL data sheet (272431-005, 2002) page 45 print 12, and the two data sheets are followed; the repeated form is the same on page 51")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Repeated = 5, PerRepeat = 4, Source = "80286 PRM (210498-005, 1987), page B-69; REP form: 80286 data sheet in the iAPX 286 PRM (210498-001, 1983) page C-47, printed as 5+4n; the REP page B-92 does not list LODS")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 6611")]
        [Cycles(CpuLevel.Intel80486, Reg = 5, Repeated = 7, PerRepeat = 4, RepeatedNone = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 30672; App E 486prm.txt line 35617 (page E-9, PDF p.821); REP form: App E 486prm.txt line 35719 (page E-10, PDF p.822), printed as 5 (C=0), 7+4c")]
        internal static void OpLods_AD_Word(ref CpuState8086 cpu)
        {
            byte srcSeg = ResolveSourceSegment(in cpu);
            bool a32 = cpu.AddressSize == 4;
            int size = cpu.OperandSize == 4 ? 4 : 2;
            int delta = size == 4 ? Step32(in cpu) : Step16(in cpu);
            if (cpu.RepPrefix == 0)
            {
                LodsOnce(ref cpu, srcSeg, delta, a32, size);
                return;
            }
            if (!StrCountZero(in cpu, a32))
            {
                LodsOnce(ref cpu, srcSeg, delta, a32, size);
                StrCountDec(ref cpu, a32);
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary>One LODS iteration of <paramref name="size"/> bytes (1 / 2 / 4) into AL / AX / EAX.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LodsOnce(ref CpuState8086 cpu, byte srcSeg, int delta, bool a32, int size)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, srcSeg);
            uint src = StrSrc(in cpu, a32);
            StrGuard(ref cpu, a32, src, size);
            uint v = StrRead(ref cpu, a32, src, size);
            switch (size)
            {
                case 1: cpu.AX = (ushort)((cpu.AX & 0xFF00) | (byte)v); break;
                case 2: cpu.AX = (ushort)v; break;
                default: cpu.EAX = v; break;
            }
            StrStepSrc(ref cpu, a32, delta);
        }

        // ── SCAS ─────────────────────────────────────────────────────────

        /// <summary><c>0xAE</c> — SCASB: compare AL with <c>ES:[DI]</c>; sets flags like CMP.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 15, Repeated = 9, PerRepeat = 15, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-65; printed as 15, and 9+15/rep with a repeat prefix")]
        [Cycles(CpuLevel.Intel80186, Reg = 15, Repeated = 5, PerRepeat = 15, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-154, printed as 15(15) and (5+15/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 (plain) and page 51 (repeated), the same")]
        [Cycles(CpuLevel.Intel80286, Reg = 7, Repeated = 5, PerRepeat = 8, Source = "80286 PRM (210498-005, 1987), page B-100; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 5+8*N, N the repetitions done")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Repeated = 5, PerRepeat = 8, Source = "80386 PRM (1986), 386INTEL.PT2 line 8837; REP form: 386INTEL.PT2 line 8253, printed as 5+8*N, N the repetitions done")]
        [Cycles(CpuLevel.Intel80486, Reg = 6, Repeated = 7, PerRepeat = 5, RepeatedNone = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 33092; App E 486prm.txt line 35617 (page E-9, PDF p.821); REP form: App E 486prm.txt line 35733 (page E-10, PDF p.822), printed as 5 (C=0), 7+5c")]
        internal static void OpScas_AE_Byte(ref CpuState8086 cpu)
        {
            bool a32 = cpu.AddressSize == 4;
            int delta = Step8(in cpu);
            byte rep = cpu.RepPrefix;
            if (rep == 0)
            {
                ScasOnce(ref cpu, delta, a32, 1);
                return;
            }
            bool repe = rep == 0xF3;
            if (!StrCountZero(in cpu, a32))
            {
                ScasOnce(ref cpu, delta, a32, 1);
                StrCountDec(ref cpu, a32);
                if (repe ? !cpu.ZF : cpu.ZF) return;
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary><c>0xAF</c> — SCASW / SCASD (AX or EAX per operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 15, Repeated = 9, PerRepeat = 15, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-65; printed as 15, and 9+15/rep with a repeat prefix")]
        [Cycles(CpuLevel.Intel80186, Reg = 15, Repeated = 5, PerRepeat = 15, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-154, printed as 15(15) and (5+15/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 (plain) and page 51 (repeated), the same")]
        [Cycles(CpuLevel.Intel80286, Reg = 7, Repeated = 5, PerRepeat = 8, Source = "80286 PRM (210498-005, 1987), page B-100; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 5+8*N, N the repetitions done")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 7, Repeated = 5, PerRepeat = 8, Source = "80386 PRM (1986), 386INTEL.PT2 line 8838; REP form: 386INTEL.PT2 line 8255, printed as 5+8*N, N the repetitions done")]
        [Cycles(CpuLevel.Intel80486, Reg = 6, Repeated = 7, PerRepeat = 5, RepeatedNone = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 33093; App E 486prm.txt line 35617 (page E-9, PDF p.821); REP form: App E 486prm.txt line 35733 (page E-10, PDF p.822), printed as 5 (C=0), 7+5c")]
        internal static void OpScas_AF_Word(ref CpuState8086 cpu)
        {
            bool a32 = cpu.AddressSize == 4;
            int size = cpu.OperandSize == 4 ? 4 : 2;
            int delta = size == 4 ? Step32(in cpu) : Step16(in cpu);
            byte rep = cpu.RepPrefix;
            if (rep == 0)
            {
                ScasOnce(ref cpu, delta, a32, size);
                return;
            }
            bool repe = rep == 0xF3;
            if (!StrCountZero(in cpu, a32))
            {
                ScasOnce(ref cpu, delta, a32, size);
                StrCountDec(ref cpu, a32);
                if (repe ? !cpu.ZF : cpu.ZF) return;
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary>One SCAS iteration of <paramref name="size"/> bytes (1 / 2 / 4); sets CMP flags from <c>AL/AX/EAX - ES:[DI]</c>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ScasOnce(ref CpuState8086 cpu, int delta, bool a32, int size)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Es);
            uint dst = StrDst(in cpu, a32);
            StrGuard(ref cpu, a32, dst, size);
            uint v = StrRead(ref cpu, a32, dst, size);
            switch (size)
            {
                case 1: _ = FlagCompute.Sub8(ref cpu, (byte)(cpu.AX & 0xFF), (byte)v); break;
                case 2: _ = FlagCompute.Sub16(ref cpu, cpu.AX, (ushort)v); break;
                default: _ = FlagCompute.Sub32(ref cpu, cpu.EAX, v); break;
            }
            StrStepDst(ref cpu, a32, delta);
        }
    }
}
