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
    /// I/O port access family for the Intel 8086 / 8088 — IN / OUT byte and
    /// word forms with both an immediate port number and the DX-indirect
    /// variant. Routes through <see cref="IOAccess"/> which wraps the system
    /// bus's <c>ReadIO</c> / <c>WriteIO</c> surface.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Opcode coverage:</b> <c>0xE4</c> IN AL,imm8; <c>0xE5</c> IN AX,imm8;
    /// <c>0xE6</c> OUT imm8,AL; <c>0xE7</c> OUT imm8,AX; <c>0xEC</c> IN AL,DX;
    /// <c>0xED</c> IN AX,DX; <c>0xEE</c> OUT DX,AL; <c>0xEF</c> OUT DX,AX.
    /// </para>
    /// <para>
    /// <b>80186+ block-I/O coverage:</b> <c>0x6C</c> INSB, <c>0x6D</c> INSW
    /// (transfer from port DX into <c>ES:[DI]</c>; DI auto-adjusts by
    /// element size based on DF); <c>0x6E</c> OUTSB, <c>0x6F</c> OUTSW
    /// (transfer <c>DS:[SI]</c> to port DX; SI auto-adjusts). These are
    /// REP-prefixable (REP only — REPE / REPNE degenerate to plain CX
    /// loops, matching the legacy <c>REPNE.cs</c> behaviour for non-CMPS /
    /// SCAS string ops). The <see cref="DispatchTable"/> wires these
    /// handlers ONLY when <see cref="CpuLevel"/> is at least <see cref="CpuLevel.Intel80186"/>;
    /// on 8086 / 8088 silicon those opcode bytes alias to Jcc rel8.
    /// </para>
    /// <para>
    /// <b>Legacy semantic reference:</b>
    /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/{IN,OUT,INS,OUTS}.cs</c>.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // A denied port access is a #GP(0) FAULT: the saved CS:EIP names the IN / OUT / INS /
        // OUTS itself (i486 PRM 1992, section 9.1), which is why every denial below goes
        // through RaiseFaultOnInstruction. A virtual-8086 monitor (Windows 3.x in 386
        // enhanced mode) reads the instruction at the saved address to emulate it; until
        // 2026-11-09 it was handed the next instruction's address instead
        // (tests V86TrapRestartTests).

        /// <summary><c>0xE4</c> — IN AL, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-55")]
        [Cycles(CpuLevel.Intel80186, Reg = 10, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-78, printed as 10(10); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Source = "80286 PRM (210498-005, 1987), page B-45")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 4856")]
        [Cycles(CpuLevel.Intel80486, Reg = 14, Source = "i486 PRM (1992), App E 486prm.txt line 36112 (page E-15, PDF p.827); ch26 486prm.txt line 28685 (PDF p.659)")]
        internal static void OpIn_E4_AlImm(ref CpuState8086 cpu)
        {
            byte port = MemoryAccess.FetchByte(ref cpu);
            if (IoAccessDenied(ref cpu, port, 1)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            byte v = IOAccess.ReadPort(ref cpu, port);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | v);
        }

        /// <summary><c>0xE5</c> — IN AX, imm8.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-55")]
        [Cycles(CpuLevel.Intel80186, Reg = 10, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-78, printed as 10(10); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Source = "80286 PRM (210498-005, 1987), page B-45")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 4858")]
        [Cycles(CpuLevel.Intel80486, Reg = 14, Source = "i486 PRM (1992), App E 486prm.txt line 36112 (page E-15, PDF p.827); ch26 486prm.txt line 28686")]
        internal static void OpIn_E5_AxImm(ref CpuState8086 cpu)
        {
            byte port = MemoryAccess.FetchByte(ref cpu);
            if (cpu.OperandSize == 4)
            {
                // IN EAX, imm8 (80386+) — 32-bit port read into the full EAX.
                if (IoAccessDenied(ref cpu, port, 4)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
                cpu.EAX = IOAccess.ReadPort32(ref cpu, port);
                return;
            }
            if (IoAccessDenied(ref cpu, port, 2)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            cpu.AX = IOAccess.ReadPort16(ref cpu, port);
        }

        /// <summary><c>0xE6</c> — OUT imm8, AL.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-62")]
        [Cycles(CpuLevel.Intel80186, Reg = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-125, printed as 10(9); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-81")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 7459")]
        [Cycles(CpuLevel.Intel80486, Reg = 16, Source = "i486 PRM (1992), App E 486prm.txt line 36112 (page E-15, PDF p.827); ch26 486prm.txt line 31579")]
        internal static void OpOut_E6_ImmAl(ref CpuState8086 cpu)
        {
            byte port = MemoryAccess.FetchByte(ref cpu);
            if (IoAccessDenied(ref cpu, port, 1)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            IOAccess.WritePort(ref cpu, port, (byte)(cpu.AX & 0xFF));
        }

        /// <summary><c>0xE7</c> — OUT imm8, AX.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 10, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-62")]
        [Cycles(CpuLevel.Intel80186, Reg = 9, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-125, printed as 10(9); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-81")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 10, Source = "80386 PRM (1986), 386INTEL.PT2 line 7461")]
        [Cycles(CpuLevel.Intel80486, Reg = 16, Source = "i486 PRM (1992), App E 486prm.txt line 36112 (page E-15, PDF p.827); ch26 486prm.txt line 31580")]
        internal static void OpOut_E7_ImmAx(ref CpuState8086 cpu)
        {
            byte port = MemoryAccess.FetchByte(ref cpu);
            if (cpu.OperandSize == 4)
            {
                // OUT imm8, EAX (80386+) — 32-bit port write from the full EAX.
                if (IoAccessDenied(ref cpu, port, 4)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
                IOAccess.WritePort32(ref cpu, port, cpu.EAX);
                return;
            }
            if (IoAccessDenied(ref cpu, port, 2)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            IOAccess.WritePort16(ref cpu, port, cpu.AX);
        }

        /// <summary><c>0xEC</c> — IN AL, DX.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-55")]
        [Cycles(CpuLevel.Intel80186, Reg = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-78, printed as 8(8); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Source = "80286 PRM (210498-005, 1987), page B-45")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 13, Source = "80386 PRM (1986), 386INTEL.PT2 line 4862")]
        [Cycles(CpuLevel.Intel80486, Reg = 14, Source = "i486 PRM (1992), App E 486prm.txt line 36112 (page E-15, PDF p.827); ch26 486prm.txt line 28688")]
        internal static void OpIn_EC_AlDx(ref CpuState8086 cpu)
        {
            if (IoAccessDenied(ref cpu, cpu.DX, 1)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            byte v = IOAccess.ReadPort(ref cpu, cpu.DX);
            cpu.AX = (ushort)((cpu.AX & 0xFF00) | v);
        }

        /// <summary><c>0xED</c> — IN AX, DX.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-55")]
        [Cycles(CpuLevel.Intel80186, Reg = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-78, printed as 8(8); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Source = "80286 PRM (210498-005, 1987), page B-45")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 13, Source = "80386 PRM (1986), 386INTEL.PT2 line 4863")]
        [Cycles(CpuLevel.Intel80486, Reg = 14, Source = "i486 PRM (1992), App E 486prm.txt line 36112 (page E-15, PDF p.827); ch26 486prm.txt line 28689")]
        internal static void OpIn_ED_AxDx(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                // IN EAX, DX (80386+) — 32-bit port read into the full EAX.
                if (IoAccessDenied(ref cpu, cpu.DX, 4)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
                cpu.EAX = IOAccess.ReadPort32(ref cpu, cpu.DX);
                return;
            }
            if (IoAccessDenied(ref cpu, cpu.DX, 2)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            cpu.AX = IOAccess.ReadPort16(ref cpu, cpu.DX);
        }

        /// <summary><c>0xEE</c> — OUT DX, AL.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-62")]
        [Cycles(CpuLevel.Intel80186, Reg = 7, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-125, printed as 8(7); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-81")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 11, Source = "80386 PRM (1986), 386INTEL.PT2 line 7465")]
        [Cycles(CpuLevel.Intel80486, Reg = 16, Source = "i486 PRM (1992), App E 486prm.txt line 36112 (page E-15, PDF p.827); ch26 486prm.txt line 31582")]
        internal static void OpOut_EE_DxAl(ref CpuState8086 cpu)
        {
            if (IoAccessDenied(ref cpu, cpu.DX, 1)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            IOAccess.WritePort(ref cpu, cpu.DX, (byte)(cpu.AX & 0xFF));
        }

        /// <summary><c>0xEF</c> — OUT DX, AX.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 8, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-62")]
        [Cycles(CpuLevel.Intel80186, Reg = 7, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-125, printed as 8(7); iAPX 186 data sheet (210451-002, Dec 1982) page 48")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987), page B-81")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 11, Source = "80386 PRM (1986), 386INTEL.PT2 line 7467")]
        [Cycles(CpuLevel.Intel80486, Reg = 16, Source = "i486 PRM (1992), App E 486prm.txt line 36112 (page E-15, PDF p.827); ch26 486prm.txt line 31583")]
        internal static void OpOut_EF_DxAx(ref CpuState8086 cpu)
        {
            if (cpu.OperandSize == 4)
            {
                // OUT DX, EAX (80386+) — 32-bit port write from the full EAX.
                if (IoAccessDenied(ref cpu, cpu.DX, 4)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
                IOAccess.WritePort32(ref cpu, cpu.DX, cpu.EAX);
                return;
            }
            if (IoAccessDenied(ref cpu, cpu.DX, 2)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            IOAccess.WritePort16(ref cpu, cpu.DX, cpu.AX);
        }

        // ── Phase 2 (mode-handling fix) — I/O privilege gate ─────────────
        // 80386 PRM sections 8.3.1 (IOPL) and 8.3.2 (I/O permission bit map).

        /// <summary>
        /// True when an IN / OUT / INS / OUTS to <paramref name="port"/> of
        /// <paramref name="size"/> bytes must raise #GP(0) at the current
        /// privilege level. Real mode always permits I/O. In protected mode with
        /// <c>IOPL &gt;= CPL</c> (and not V86) the access is permitted with no
        /// bitmap consultation. Otherwise the 80286 (no TSS I/O bitmap) raises
        /// #GP unconditionally, while the 80386+ consult the TSS I/O permission
        /// bitmap (80386 PRM section 8.3.2).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="port">Base I/O port number.</param>
        /// <param name="size">Access width in bytes (1 or 2).</param>
        /// <returns><c>true</c> when the access is not permitted (raise #GP).</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IoAccessDenied(ref CpuState8086 cpu, ushort port, int size)
        {
            if (!cpu.Pmode)
            {
                return false;
            }
            int cpl = CurrentCpl(ref cpu);
            if (!cpu.Vm && cpu.Iopl >= cpl)
            {
                return false;
            }
            // 80286 has no I/O permission bitmap — any IOPL<CPL access faults.
            if (cpu.Level < (byte)CpuLevel.Intel80386)
            {
                return true;
            }
            return !IoBitmapPermits(ref cpu, port, size);
        }

        /// <summary>
        /// Consult the 80386+ TSS I/O permission bitmap (base at TSS offset
        /// 0x66) for <paramref name="size"/> contiguous bits starting at
        /// <paramref name="port"/>. A set bit, a bitmap base beyond the TSS
        /// limit, or no TSS loaded all deny the access (80386 PRM section 8.3.2).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="port">Base I/O port number.</param>
        /// <param name="size">Access width in bytes (1 or 2).</param>
        /// <returns><c>true</c> when every consulted bit is clear (access permitted).</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IoBitmapPermits(ref CpuState8086 cpu, ushort port, int size)
        {
            // A TSS too small to hold the I/O-map base word denies all I/O.
            if (cpu.TrLimit < 0x67)
            {
                return false;
            }
            ushort mapBase = (ushort)(Translation.SystemMemory.ReadByte(ref cpu, cpu.TrBase + 0x66)
                | (Translation.SystemMemory.ReadByte(ref cpu, cpu.TrBase + 0x67) << 8));
            // The processor reads TWO map bytes for every access, starting at the byte that
            // holds the first port's bit: "the processor has been designed to read two bytes
            // for every access to an I/O port. To prevent exceptions from being generated when
            // the ports with the highest addresses are accessed, an extra byte needs to come
            // after the table ... and it must be within the segment limit" (i486 PRM 1992,
            // section 8.3.2, 486prm.txt lines 9849-9855). Both bytes past the limit, or either
            // one, deny the access. The tested bits (at most four, starting at bit 0-7 of the
            // first byte) always lie within those two bytes. Until 2026-11-10 only the bytes
            // holding the port's own bits were read (V86TrapRestartTests).
            uint byteOff = mapBase + ((uint)port >> 3);
            if (byteOff + 1u > cpu.TrLimit)
            {
                return false;
            }
            uint word = (uint)(Translation.SystemMemory.ReadByte(ref cpu, cpu.TrBase + byteOff)
                | (Translation.SystemMemory.ReadByte(ref cpu, cpu.TrBase + byteOff + 1u) << 8));
            uint mask = ((1u << size) - 1u) << (port & 7);
            return (word & mask) == 0;
        }

        // ── 80186+ block I/O — INSB / INSW / OUTSB / OUTSW ────────────────
        // INS / OUTS are REP-prefixable. Per the legacy REPNE.cs comment,
        // REPNE on non-CMPS / SCAS string ops degenerates to a plain CX
        // countdown — same shape as the MOVS / STOS / LODS handlers above.
        // The DispatchTable wires these slots ONLY on CpuLevel >= Intel80186;
        // on 8088 silicon 0x6C..0x6F alias to Jcc rel8.

        /// <summary>
        /// <c>0x6C</c> — INSB (80186+): <c>ES:[DI] ← Input_Byte(DX)</c>;
        /// DI auto-adjusts +1 (DF=0) or -1 (DF=1). REP wraps the loop.
        /// Flags: none affected. ES destination cannot be overridden.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 14, Repeated = 8, PerRepeat = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-80, printed as (14) and (8+8/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 and page 51, the same")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Repeated = 5, PerRepeat = 4, Source = "80286 PRM (210498-005, 1987), page B-47; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 5+4*CX")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 15, Repeated = 13, PerRepeat = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 4962; REP form: 386INTEL.PT2 line 8199, printed as 13+6*(E)CX")]
        [Cycles(CpuLevel.Intel80486, Reg = 17, Repeated = 16, PerRepeat = 8, Source = "i486 PRM (1992), ch26 486prm.txt line 28793; App E 486prm.txt line 36112 (page E-15, PDF p.827); REP form: App E 486prm.txt line 36140 (page E-15, PDF p.827), printed as 16+8c in real mode")]
        internal static void OpIns_6C_Byte(ref CpuState8086 cpu)
        {
            if (IoAccessDenied(ref cpu, cpu.DX, 1)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            int delta = Step8(in cpu);
            bool a32 = cpu.AddressSize == 4;
            byte rep = cpu.RepPrefix;
            if (rep == 0)
            {
                InsElement(ref cpu, a32, 1, delta);
                return;
            }
            if (!StrCountZero(in cpu, a32))
            {
                InsElement(ref cpu, a32, 1, delta);
                StrCountDec(ref cpu, a32);
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary>
        /// <c>0x6D</c> — INSW (80186+): <c>ES:[DI] ← Input_Word(DX)</c>;
        /// DI auto-adjusts +2 / -2.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 14, Repeated = 8, PerRepeat = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-80, printed as (14) and (8+8/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 and page 51, the same")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Repeated = 5, PerRepeat = 4, Source = "80286 PRM (210498-005, 1987), page B-47; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 5+4*CX")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 15, Repeated = 13, PerRepeat = 6, Source = "80386 PRM (1986), 386INTEL.PT2 line 4963; REP form: 386INTEL.PT2 line 8205, printed as 13+6*(E)CX")]
        [Cycles(CpuLevel.Intel80486, Reg = 17, Repeated = 16, PerRepeat = 8, Source = "i486 PRM (1992), ch26 486prm.txt line 28794; App E 486prm.txt line 36112 (page E-15, PDF p.827); REP form: App E 486prm.txt line 36140 (page E-15, PDF p.827), printed as 16+8c in real mode")]
        internal static void OpIns_6D_Word(ref CpuState8086 cpu)
        {
            // Operand-size-32 (80386+, 0x66) is INSD — a dword element; the
            // port access width and the DI step both grow to 4. The 16-bit
            // path (INSW) is unchanged for 8086..80286 and the default form.
            bool op32 = cpu.OperandSize == 4;
            if (IoAccessDenied(ref cpu, cpu.DX, op32 ? 4 : 2)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            int delta = op32 ? Step32(in cpu) : Step16(in cpu);
            int size = op32 ? 4 : 2;
            bool a32 = cpu.AddressSize == 4;
            byte rep = cpu.RepPrefix;
            if (rep == 0)
            {
                InsElement(ref cpu, a32, size, delta);
                return;
            }
            if (!StrCountZero(in cpu, a32))
            {
                InsElement(ref cpu, a32, size, delta);
                StrCountDec(ref cpu, a32);
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary>
        /// <c>0x6E</c> — OUTSB (80186+): <c>Output_Byte(DX, DS:[SI])</c>;
        /// SI auto-adjusts +1 / -1. DS source IS segment-overridable.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 14, Repeated = 8, PerRepeat = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-126, printed as (14) and (8+8/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 and page 51, the same")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Repeated = 5, PerRepeat = 4, Source = "80286 PRM (210498-005, 1987), page B-82; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 5+4*CX")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 14, Repeated = 5, PerRepeat = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 7524; REP form: 386INTEL.PT2 line 8223, printed as 5+12*(E)CX")]
        [Cycles(CpuLevel.Intel80486, Reg = 17, Repeated = 17, PerRepeat = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 31645 (PDF p.725); App E 486prm.txt line 36112 (page E-15, PDF p.827); REP form: App E 486prm.txt line 36144 (page E-15, PDF p.827), printed as 17+5c in real mode")]
        internal static void OpOuts_6E_Byte(ref CpuState8086 cpu)
        {
            if (IoAccessDenied(ref cpu, cpu.DX, 1)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            byte srcSeg = ResolveSourceSegment(in cpu);
            int delta = Step8(in cpu);
            bool a32 = cpu.AddressSize == 4;
            byte rep = cpu.RepPrefix;
            if (rep == 0)
            {
                OutsElement(ref cpu, srcSeg, a32, 1, delta);
                return;
            }
            if (!StrCountZero(in cpu, a32))
            {
                OutsElement(ref cpu, srcSeg, a32, 1, delta);
                StrCountDec(ref cpu, a32);
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary>
        /// <c>0x6F</c> — OUTSW (80186+): <c>Output_Word(DX, DS:[SI])</c>;
        /// SI auto-adjusts +2 / -2.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 14, Repeated = 8, PerRepeat = 8, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-126, printed as (14) and (8+8/rep) with a repeat prefix; iAPX 186 data sheet (210451-002, Dec 1982) page 50 and page 51, the same")]
        [Cycles(CpuLevel.Intel80286, Reg = 5, Repeated = 5, PerRepeat = 4, Source = "80286 PRM (210498-005, 1987), page B-82; REP form: 80286 PRM (210498-005, 1987), page B-92, printed as 5+4*CX")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 14, Repeated = 5, PerRepeat = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 7526; REP form: 386INTEL.PT2 line 8229, printed as 5+12*(E)CX")]
        [Cycles(CpuLevel.Intel80486, Reg = 17, Repeated = 17, PerRepeat = 5, Source = "i486 PRM (1992), ch26 486prm.txt line 31646; App E 486prm.txt line 36112 (page E-15, PDF p.827); REP form: App E 486prm.txt line 36144 (page E-15, PDF p.827), printed as 17+5c in real mode")]
        internal static void OpOuts_6F_Word(ref CpuState8086 cpu)
        {
            // Operand-size-32 (80386+, 0x66) is OUTSD — a dword element; the
            // port access width and the SI step both grow to 4.
            bool op32 = cpu.OperandSize == 4;
            if (IoAccessDenied(ref cpu, cpu.DX, op32 ? 4 : 2)) { RaiseFaultOnInstruction(ref cpu, VectorGeneralProtection, 0); return; }
            byte srcSeg = ResolveSourceSegment(in cpu);
            int delta = op32 ? Step32(in cpu) : Step16(in cpu);
            int size = op32 ? 4 : 2;
            bool a32 = cpu.AddressSize == 4;
            byte rep = cpu.RepPrefix;
            if (rep == 0)
            {
                OutsElement(ref cpu, srcSeg, a32, size, delta);
                return;
            }
            if (!StrCountZero(in cpu, a32))
            {
                OutsElement(ref cpu, srcSeg, a32, size, delta);
                StrCountDec(ref cpu, a32);
                StrRepeatPause(ref cpu, a32);
            }
        }

        /// <summary>
        /// One INS element of <paramref name="size"/> bytes (1 / 2 / 4): read the port in DX,
        /// store at ES:[DI] or ES:[EDI], step the index.
        /// </summary>
        /// <remarks>
        /// With 16-bit addressing this is the original per-size code (DI, and its 64 KB
        /// wrap), unchanged. With 32-bit addressing (a 32-bit code segment, or a 0x67 prefix)
        /// the index is EDI and the REP count ECX, as the 80386 manual gives for INS. Before
        /// 2026-11-02 INS and OUTS always used DI / SI / CX, so a 32-bit protected-mode
        /// kernel's REP INSB into a buffer past 64 KB (SCO Xenix 386 has exactly such a
        /// routine: EDI, ECX, EDX, then F3 6C) went to the wrong address.
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="a32">True for 32-bit addressing.</param>
        /// <param name="size">Element size in bytes.</param>
        /// <param name="delta">Index step (+size, or -size when DF is set).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void InsElement(ref CpuState8086 cpu, bool a32, int size, int delta)
        {
            if (!a32)
            {
                switch (size)
                {
                    case 1: InsByteOnce(ref cpu, delta); break;
                    case 2: InsWordOnce(ref cpu, delta); break;
                    default: InsDwordOnce(ref cpu, delta); break;
                }
                return;
            }
            uint v = size switch
            {
                1 => IOAccess.ReadPort(ref cpu, cpu.DX),
                2 => IOAccess.ReadPort16(ref cpu, cpu.DX),
                _ => IOAccess.ReadPort32(ref cpu, cpu.DX),
            };
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Es);
            uint dst = cpu.EDI;
            StrGuard(ref cpu, true, dst, size);
            StrWrite(ref cpu, true, dst, size, v);
            StrStepDst(ref cpu, true, delta);
        }

        /// <summary>
        /// One OUTS element of <paramref name="size"/> bytes (1 / 2 / 4): read seg:[SI] or
        /// seg:[ESI], write it to the port in DX, step the index. The twin of
        /// <see cref="InsElement"/>; the same 16-bit / 32-bit addressing rule.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="srcSeg">Source segment (DS, or the override).</param>
        /// <param name="a32">True for 32-bit addressing.</param>
        /// <param name="size">Element size in bytes.</param>
        /// <param name="delta">Index step (+size, or -size when DF is set).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void OutsElement(ref CpuState8086 cpu, byte srcSeg, bool a32, int size, int delta)
        {
            if (!a32)
            {
                switch (size)
                {
                    case 1: OutsByteOnce(ref cpu, srcSeg, delta); break;
                    case 2: OutsWordOnce(ref cpu, srcSeg, delta); break;
                    default: OutsDwordOnce(ref cpu, srcSeg, delta); break;
                }
                return;
            }
            Translation.SegmentRegisterIndex.Use(ref cpu, srcSeg);
            uint src = cpu.ESI;
            StrGuard(ref cpu, true, src, size);
            uint v = StrRead(ref cpu, true, src, size);
            switch (size)
            {
                case 1: IOAccess.WritePort(ref cpu, cpu.DX, (byte)v); break;
                case 2: IOAccess.WritePort16(ref cpu, cpu.DX, (ushort)v); break;
                default: IOAccess.WritePort32(ref cpu, cpu.DX, v); break;
            }
            StrStepSrc(ref cpu, true, delta);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void InsByteOnce(ref CpuState8086 cpu, int delta)
        {
            byte v = IOAccess.ReadPort(ref cpu, cpu.DX);
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Es);
            MemoryAccess.WriteByte(ref cpu, cpu.DI, v);
            cpu.DI = (ushort)(cpu.DI + delta);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void InsWordOnce(ref CpuState8086 cpu, int delta)
        {
            ushort v = IOAccess.ReadPort16(ref cpu, cpu.DX);
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Es);
            MemoryAccess.WriteWord(ref cpu, cpu.DI, v);
            cpu.DI = (ushort)(cpu.DI + delta);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void OutsByteOnce(ref CpuState8086 cpu, byte srcSeg, int delta)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, srcSeg);
            byte v = MemoryAccess.ReadByte(ref cpu, cpu.SI);
            IOAccess.WritePort(ref cpu, cpu.DX, v);
            cpu.SI = (ushort)(cpu.SI + delta);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void OutsWordOnce(ref CpuState8086 cpu, byte srcSeg, int delta)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, srcSeg);
            ushort v = MemoryAccess.ReadWord(ref cpu, cpu.SI);
            IOAccess.WritePort16(ref cpu, cpu.DX, v);
            cpu.SI = (ushort)(cpu.SI + delta);
        }

        /// <summary>
        /// INSD single element (80386+ operand-size-32): read a dword from the
        /// I/O port in DX and store it at ES:DI (16-bit address form), then
        /// advance DI by <paramref name="delta"/> (±4). The dword store is two
        /// word writes so the segment-end wrap at 0xFFFF is preserved.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void InsDwordOnce(ref CpuState8086 cpu, int delta)
        {
            uint v = IOAccess.ReadPort32(ref cpu, cpu.DX);
            Translation.SegmentRegisterIndex.Use(ref cpu, Translation.SegmentRegisterIndex.Es);
            MemoryAccess.WriteDword(ref cpu, cpu.DI, v);   // one access: past FFFFh it faults, two words would wrap
            cpu.DI = (ushort)(cpu.DI + delta);
        }

        /// <summary>
        /// OUTSD single element (80386+ operand-size-32): read a dword from
        /// the source segment at SI (16-bit address form), write it to the
        /// I/O port in DX, then advance SI by <paramref name="delta"/> (±4).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void OutsDwordOnce(ref CpuState8086 cpu, byte srcSeg, int delta)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, srcSeg);
            IOAccess.WritePort32(ref cpu, cpu.DX, MemoryAccess.ReadDword(ref cpu, cpu.SI));
            cpu.SI = (ushort)(cpu.SI + delta);
        }
    }
}
