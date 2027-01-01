//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Intelx86.Decode;
using RetroCore.CPU.Intelx86.CycleTiming;

namespace RetroCore.CPU.Intelx86.Instructions
{
    /// <summary>
    /// MUL / IMUL / DIV / IDIV — the four Group-3 sub-ops at reg=4..7 of
    /// <c>0xF6</c> (byte) and <c>0xF7</c> (word). Phase 3 left placeholder
    /// log lines at these reg-field values; this file completes the wiring.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Destinations</b> (Intel 8086 manual §3.7.6):
    /// </para>
    /// <list type="bullet">
    ///   <item><description>8-bit MUL / IMUL: <c>AX = AL * r/m8</c>.</description></item>
    ///   <item><description>16-bit MUL / IMUL: <c>DX:AX = AX * r/m16</c>.</description></item>
    ///   <item><description>8-bit DIV / IDIV: <c>AX / r/m8 → AL=quotient, AH=remainder</c>.</description></item>
    ///   <item><description>16-bit DIV / IDIV: <c>DX:AX / r/m16 → AX=quotient, DX=remainder</c>.</description></item>
    /// </list>
    /// <para>
    /// <b>MUL / IMUL flag rules:</b> CF and OF reflect "upper-half-non-zero"
    /// (for MUL) or "upper half not a sign-extension of lower" (for IMUL).
    /// SF / ZF / AF / PF are spec-undefined; we leave them touched per legacy
    /// (matching the 8088 silicon-observed values that SingleStepTests/8088
    /// records — AF derived from AL bit 4 in legacy).
    /// </para>
    /// <para>
    /// <b>DIV / IDIV faults</b> (Intel 8086 manual §3.7.6): divide by zero
    /// and quotient overflow both raise INT 0 (#DE divide-error). The handler
    /// invokes <see cref="Instructions.RaiseInterrupt(ref CpuState8086, byte)"/>; the caller does not write back
    /// any quotient / remainder when the fault fires.
    /// </para>
    /// <para>
    /// <b>Legacy semantic reference:</b>
    /// <c>Emulated.HW/Intel/CPU/IX86/Instructions/{MUL,IMUL,DIV,IDIV}.cs</c>.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        /// <summary>Group-3 byte sub-op for MUL/IMUL/DIV/IDIV. Called from the Group-3 entry handler in InstructionsLogical.cs.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Group3_MulDiv_Byte(ref CpuState8086 cpu, in DecodedModRm m)
        {
            byte src = Operand.ReadRm8(ref cpu, in m);
            switch (m.Reg)
            {
                case 4: Mul8(ref cpu, src); break;
                case 5: Imul8(ref cpu, src); break;
                case 6: Div8(ref cpu, src); break;
                default: /* 7 */ Idiv8(ref cpu, src); break;
            }
        }

        /// <summary>Group-3 word sub-op for MUL/IMUL/DIV/IDIV. Routes to the 32-bit path under a 32-bit operand size (80386+).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Group3_MulDiv_Word(ref CpuState8086 cpu, in DecodedModRm m)
        {
            if (cpu.OperandSize == 4)
            {
                Group3_MulDiv_Dword(ref cpu, in m);
                return;
            }
            ushort src = Operand.ReadRm16(ref cpu, in m);
            switch (m.Reg)
            {
                case 4: Mul16(ref cpu, src); break;
                case 5: Imul16(ref cpu, src); break;
                case 6: Div16(ref cpu, src); break;
                default: /* 7 */ Idiv16(ref cpu, src); break;
            }
        }

        /// <summary>Group-3 dword sub-op for MUL/IMUL/DIV/IDIV (80386+, 32-bit operand size).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Group3_MulDiv_Dword(ref CpuState8086 cpu, in DecodedModRm m)
        {
            uint src = Operand.ReadRm32(ref cpu, in m);
            switch (m.Reg)
            {
                case 4: Mul32(ref cpu, src); break;
                case 5: Imul32(ref cpu, src); break;
                case 6: Div32(ref cpu, src); break;
                default: /* 7 */ Idiv32(ref cpu, src); break;
            }
        }

        // ── MUL ─────────────────────────────────────────────────────────
        //
        // Legacy semantic source: Emulated.HW/Intel/CPU/IX86/Instructions/MUL.cs.
        // Wave 4.5b.2 (2026-05-18) re-ported these to match the legacy flag rules
        // VERBATIM. Intel spec marks SF/ZF/AF/PF as undefined after MUL — but the
        // legacy chose specific silicon-observed values that the SingleStepTests/
        // 8088 dataset partially honours (F6.4 ~99%, F6.5 ~93%, F7.4 ~similar).
        // FINDING: SST occasionally records SF/ZF/PF differing from the legacy
        // rule (the 8086tiny rule "ZF based on upper-half == 0" diverges from
        // some SST traces that show ZF from the full result). Matching legacy
        // keeps existing Phase-6 boot regressions stable; SST refinement is a
        // later wave.

        /// <summary>
        /// 8-bit unsigned multiply: <c>AX = AL * r/m8</c>.
        /// Flag rules (legacy MUL.cs verbatim):
        /// CF/OF = (AH != 0); SF = false (cleared);
        /// ZF = (AH == 0) — INVERSE of CF, NOT (AX == 0);
        /// AF = AL bit 4; PF computed from AH (NOT AL).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Mul8(ref CpuState8086 cpu, byte src)
        {
            CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, src);
            byte al = (byte)(cpu.AX & 0xFF);
            ushort result = (ushort)(al * src);
            cpu.AX = result;

            // CF/OF set if AH is non-zero (significant bits carried into upper half).
            byte ah = (byte)(result >> 8);
            bool significantBits = ah != 0;
            cpu.CF = significantBits;
            cpu.OF = significantBits;

            // Legacy rule: SF cleared, ZF = !significantBits (inverse of CF).
            // FINDING: differs from "ZF = (full result == 0)" — legacy MUL.cs:79-80
            // chose the AH-based ZF to match silicon-observed 8088 traces.
            cpu.SF = false;
            cpu.ZF = !significantBits;

            // AF = AL bit 4 (legacy approximation per MUL.cs:84).
            cpu.AF = (cpu.AX & 0x10) != 0;

            // PF computed from AH (HIGH byte), not AL. Legacy MUL.cs:87-93.
            cpu.PF = FlagCompute.ParityLut[ah];
        }

        /// <summary>
        /// 16-bit unsigned multiply: <c>DX:AX = AX * r/m16</c>.
        /// Flag rules (legacy MUL.cs verbatim):
        /// CF/OF = (DX != 0); SF = false; ZF = (DX == 0); AF = AL bit 4;
        /// PF computed from AL (the low byte of the 32-bit result).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Mul16(ref CpuState8086 cpu, ushort src)
        {
            CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, src);
            uint result = (uint)cpu.AX * src;
            cpu.AX = (ushort)(result & 0xFFFF);
            cpu.DX = (ushort)(result >> 16);

            // CF/OF set if DX is non-zero.
            bool significantBits = cpu.DX != 0;
            cpu.CF = significantBits;
            cpu.OF = significantBits;

            // Legacy rule: SF cleared, ZF = !significantBits (inverse of CF).
            // FINDING: legacy MUL.cs:120-121 chose DX-based ZF, not full-result.
            cpu.SF = false;
            cpu.ZF = !significantBits;

            // AF = AL bit 4 (legacy MUL.cs:125 approximation).
            cpu.AF = (cpu.AX & 0x10) != 0;

            // PF computed from AL (low byte of DX:AX). Legacy MUL.cs:128-134.
            cpu.PF = FlagCompute.ParityLut[cpu.AX & 0xFF];
        }

        // ── IMUL ────────────────────────────────────────────────────────
        //
        // Legacy semantic source: Emulated.HW/Intel/CPU/IX86/Instructions/IMUL.cs.
        // SF/ZF/PF computed from the FULL result (per 8086tiny). AF = nibble-
        // multiply-overflow approximation (legacy IMUL.cs:125 / :149).

        /// <summary>
        /// 8-bit signed multiply: <c>AX = (sbyte)AL * (sbyte)r/m8</c>.
        /// Flag rules (legacy IMUL.cs verbatim):
        /// CF/OF = overflow out of signed 8-bit range;
        /// SF/ZF from full 16-bit result; PF from low byte of result;
        /// AF = nibble-multiply-overflow approximation.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Imul8(ref CpuState8086 cpu, byte src)
        {
            CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, (uint)Math.Abs((int)(sbyte)src));
            byte al = (byte)(cpu.AX & 0xFF);
            short result = (short)((sbyte)al * (sbyte)src);
            cpu.AX = (ushort)result;

            // Set overflow flags if result doesn't fit in signed 8-bit.
            bool overflow = result < -128 || result > 127;
            cpu.CF = overflow;
            cpu.OF = overflow;

            // SF/ZF computed from the FULL 16-bit result (per 8086tiny).
            cpu.SF = (result & 0x8000) != 0;
            cpu.ZF = result == 0;
            cpu.PF = FlagCompute.ParityLut[result & 0xFF];

            // AF nibble-multiply-overflow approximation (legacy IMUL.cs:125).
            // FINDING: not silicon-correct in all cases; Intel spec says
            // undefined and SST traces vary.
            cpu.AF = ((al & 0x0F) * (src & 0x0F)) > 0x0F;
        }

        /// <summary>
        /// 16-bit signed multiply: <c>DX:AX = (short)AX * (short)r/m16</c>.
        /// Flag rules (legacy IMUL.cs verbatim):
        /// CF/OF set if DX is not the sign-extension of AX;
        /// SF/ZF from full 32-bit result; PF from low byte; AF = nibble approx.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Imul16(ref CpuState8086 cpu, ushort src)
        {
            CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, (uint)Math.Abs((int)(short)src));
            ushort axBefore = cpu.AX;
            int result = (short)axBefore * (short)src;
            cpu.AX = (ushort)(result & 0xFFFF);
            cpu.DX = (ushort)((result >> 16) & 0xFFFF);

            // Overflow if DX is not the sign-extension of AX (legacy IMUL.cs:138).
            bool overflow = cpu.DX != (cpu.AX >= 0x8000 ? 0xFFFF : 0x0000);
            cpu.CF = overflow;
            cpu.OF = overflow;

            // SF/ZF from FULL 32-bit result.
            cpu.SF = (result & unchecked((int)0x80000000)) != 0;
            cpu.ZF = result == 0;
            cpu.PF = FlagCompute.ParityLut[result & 0xFF];

            // AF nibble-multiply-overflow approximation (legacy IMUL.cs:149).
            cpu.AF = ((axBefore & 0x0F) * (src & 0x0F)) > 0x0F;
        }

        // ── 32-bit MUL / IMUL / DIV / IDIV (80386+) ─────────────────────
        //
        // EDX:EAX form: MUL/IMUL produce a 64-bit product in EDX:EAX; DIV/IDIV
        // divide the 64-bit EDX:EAX by the 32-bit operand. CF/OF for MUL/IMUL
        // follow the same "upper half significant" rule as the 16-bit forms.
        // The officially-undefined SF/ZF/AF/PF after MUL/IMUL and the #DE flag
        // state for DIV/IDIV remain the documented undefined-flag backlog
        // (mirrors the 8/16-bit handlers above).

        /// <summary>32-bit unsigned multiply: <c>EDX:EAX = EAX * r/m32</c>. CF/OF set when EDX is non-zero.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Mul32(ref CpuState8086 cpu, uint src)
        {
            CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, src);
            ulong result = (ulong)cpu.EAX * src;
            cpu.EAX = (uint)result;
            cpu.EDX = (uint)(result >> 32);
            bool significantBits = cpu.EDX != 0;
            cpu.CF = significantBits;
            cpu.OF = significantBits;
            // SF/ZF/AF/PF undefined (kept consistent with the 16-bit Mul16 rules).
            cpu.SF = false;
            cpu.ZF = !significantBits;
            cpu.AF = (cpu.EAX & 0x10) != 0;
            cpu.PF = FlagCompute.ParityLut[cpu.EAX & 0xFF];
        }

        /// <summary>32-bit signed multiply: <c>EDX:EAX = (int)EAX * (int)r/m32</c>. CF/OF set when EDX is not the sign-extension of EAX.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Imul32(ref CpuState8086 cpu, uint src)
        {
            CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, (uint)Math.Abs((long)(int)src));
            long result = (long)(int)cpu.EAX * (int)src;
            cpu.EAX = (uint)(result & 0xFFFFFFFF);
            cpu.EDX = (uint)((ulong)result >> 32);
            bool overflow = cpu.EDX != ((cpu.EAX & 0x80000000u) != 0 ? 0xFFFFFFFFu : 0x00000000u);
            cpu.CF = overflow;
            cpu.OF = overflow;
            // SF/ZF/PF from the full 64-bit result (mirrors Imul16's full-result rule).
            cpu.SF = (result & unchecked((long)0x8000000000000000)) != 0;
            cpu.ZF = result == 0;
            cpu.PF = FlagCompute.ParityLut[cpu.EAX & 0xFF];
        }

        /// <summary>32-bit unsigned divide: <c>EDX:EAX / r/m32 → EAX=quotient, EDX=remainder</c>. #DE on divide-by-zero or quotient overflow.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Div32(ref CpuState8086 cpu, uint src)
        {
            if (src == 0)
            {
                RaiseDivideError(ref cpu);
                return;
            }
            ulong dividend = ((ulong)cpu.EDX << 32) | cpu.EAX;
            ulong quotient = dividend / src;
            ulong remainder = dividend % src;
            if (quotient > 0xFFFFFFFFu)
            {
                RaiseDivideError(ref cpu);
                return;
            }
            cpu.EAX = (uint)quotient;
            cpu.EDX = (uint)remainder;
            // Successful divide: the flags the chip's divide loop leaves (see SetDivFlags).
            SetDivFlags(ref cpu, (uint)quotient, (uint)remainder, src, 0xFFFFFFFFu, 0x80000000u);
        }

        /// <summary>32-bit signed divide: <c>EDX:EAX / r/m32 → EAX=quotient, EDX=remainder</c> (signed). #DE on divide-by-zero or quotient out of range.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Idiv32(ref CpuState8086 cpu, uint src)
        {
            if (src == 0)
            {
                ClearIdivFlags(ref cpu);
                RaiseDivideError(ref cpu);
                return;
            }
            long dividend = (long)(((ulong)cpu.EDX << 32) | cpu.EAX);
            int divisor = (int)src;
            long quotient = dividend / divisor;
            long remainder = dividend % divisor;
            if (quotient > int.MaxValue || quotient < int.MinValue)
            {
                ClearIdivFlags(ref cpu);
                RaiseDivideError(ref cpu);
                return;
            }
            cpu.EAX = (uint)quotient;
            cpu.EDX = (uint)remainder;
        }

        // ── 80186+ three-operand IMUL (Wave 4.5b.2) ─────────────────────
        //
        // The 80186 added immediate-multiplier forms of IMUL:
        //   0x69 — IMUL r16, r/m16, imm16
        //   0x6B — IMUL r16, r/m16, imm8 (sign-extended)
        // Result is truncated to 16 bits and written to the REG field
        // destination. CF/OF set if the full signed product would not fit in
        // signed 16-bit (i.e. truncated value would not sign-extend back to
        // the full product).
        //
        // FLAG FINDING (Wave 4.6): although the Intel manual marks SF/ZF/AF/PF
        // "undefined" for three-operand IMUL, the 80286 and 80386 silicon DO
        // set SF/ZF/PF from the truncated 16-bit destination result; only AF is
        // genuinely undefined. The earlier 8088 port left SF/ZF/PF untouched,
        // which is why 0x69/0x6B mismatched real silicon. We now compute
        // SF/ZF/PF from the result to match the chip; AF is left untouched
        // (undefined). No 80186 measurement exists, so the 186 inherits the
        // same SF/ZF/PF-from-result behaviour.

        /// <summary>
        /// <c>0x69</c> — <c>IMUL r16, r/m16, imm16</c> (80186+ only).
        /// Result truncated to 16 bits stored in REG field destination.
        /// CF/OF reflect signed-16-bit overflow.
        /// </summary>
        /// <remarks>
        /// Legacy reference: <c>Emulated.HW/Intel/CPU/IX86/Instructions/IMUL.cs</c>
        /// case 0x69 (three-operand path). The legacy also exposes a two-
        /// operand form (<c>IMUL r16, imm16</c>) on the same opcode; modern
        /// assemblers emit the three-operand form with REG==RM for that case,
        /// so a single code path suffices.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 29, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-77 (immed16) and iAPX 186 data sheet (210451-002, Dec 1982) page 49, printed as the range 29-32, the low end is charged; no separate count is printed for a memory operand")]
        [Cycles(CpuLevel.Intel80286, Reg = 21, Mem = 24, Source = "80286 PRM (210498-005, 1987), page B-44; printed as 21,mem=24")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 9, Mem = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 4777; printed as the range 9-22, the low end is charged; printed as the range 12-25, the low end is charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 13, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 28591; App E 486prm.txt line 35265 (page E-5, PDF p.817); printed as the range 13-26, the low end is charged")]
        internal static void OpImul_69_R16_Rm16_Imm16(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                // IMUL r32, r/m32, imm32 — 32-bit destination/source, imm32.
                uint src32 = Operand.ReadRm32(ref cpu, in m);
                uint imm32 = MemoryAccess.FetchDword(ref cpu);
                // The immediate is the multiplier: the 80386 manual prints 9-14 clocks for the form with
                // an 8-bit immediate, and the clocks go by the bits of the multiplier.
                CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, (uint)Math.Abs((long)(int)imm32));
                long result64 = (long)(int)src32 * (int)imm32;
                Operand.WriteReg32(ref cpu, m.Reg, (uint)result64);
                bool ovf32 = result64 < int.MinValue || result64 > int.MaxValue;
                cpu.CF = ovf32;
                cpu.OF = ovf32;
                // SF/ZF/PF from the HIGH dword of the 64-bit product.
                uint hi32 = (uint)((ulong)result64 >> 32);
                cpu.SF = (hi32 & 0x80000000u) != 0;
                cpu.ZF = hi32 == 0;
                cpu.PF = FlagCompute.ParityLut[hi32 & 0xFF];
                return;
            }
            ushort src = Operand.ReadRm16(ref cpu, in m);
            ushort imm = MemoryAccess.FetchWord(ref cpu);
            CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, (uint)Math.Abs((int)(short)imm));

            int result = (short)src * (short)imm;
            ushort truncated = (ushort)(result & 0xFFFF);
            Operand.WriteReg16(ref cpu, m.Reg, truncated);

            // CF/OF set if signed product overflows 16-bit (legacy IMUL.cs:175).
            bool overflow = result < -32768 || result > 32767;
            cpu.CF = overflow;
            cpu.OF = overflow;

            // 286/386 silicon ALSO sets SF/ZF/PF — from the HIGH word of the
            // 32-bit product (bits 16..31), NOT the truncated destination.
            ushort high = (ushort)((result >> 16) & 0xFFFF);
            cpu.SF = (high & 0x8000) != 0;
            cpu.ZF = high == 0;
            cpu.PF = FlagCompute.ParityLut[high & 0xFF];
            // AF intentionally NOT touched — genuinely undefined.
        }

        /// <summary>
        /// <c>0x6B</c> — <c>IMUL r16, r/m16, imm8</c> (80186+ only).
        /// imm8 is sign-extended to 16 bits before multiplication.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel80186, Reg = 22, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-77 (immed8) and iAPX 186 data sheet (210451-002, Dec 1982) page 49, printed as the range 22-25, the low end is charged; no separate count is printed for a memory operand")]
        [Cycles(CpuLevel.Intel80286, Reg = 21, Mem = 24, Source = "80286 PRM (210498-005, 1987), page B-44; printed as 21,mem=24")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 9, Mem = 12, Source = "80386 PRM (1986), 386INTEL.PT2 line 4767; printed as the range 9-14, the low end is charged; printed as the range 12-17, the low end is charged")]
        [Cycles(CpuLevel.Intel80486, Reg = 13, Mem = 13, Source = "i486 PRM (1992), ch26 486prm.txt line 28583; App E 486prm.txt line 35265 (page E-5, PDF p.817); printed as the range 13-26, the low end is charged")]
        internal static void OpImul_6B_R16_Rm16_Imm8(ref CpuState8086 cpu)
        {
            DecodedModRm m = ModRm.Decode(ref cpu);
            if (cpu.OperandSize == 4)
            {
                // IMUL r32, r/m32, imm8 (imm8 sign-extended to 32 bits).
                uint src32 = Operand.ReadRm32(ref cpu, in m);
                int imm32 = (sbyte)MemoryAccess.FetchByte(ref cpu);   // sign-extend
                CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, (uint)Math.Abs(imm32));
                long result64 = (long)(int)src32 * imm32;
                Operand.WriteReg32(ref cpu, m.Reg, (uint)result64);
                bool ovf32 = result64 < int.MinValue || result64 > int.MaxValue;
                cpu.CF = ovf32;
                cpu.OF = ovf32;
                uint hi32 = (uint)((ulong)result64 >> 32);
                cpu.SF = (hi32 & 0x80000000u) != 0;
                cpu.ZF = hi32 == 0;
                cpu.PF = FlagCompute.ParityLut[hi32 & 0xFF];
                return;
            }
            ushort src = Operand.ReadRm16(ref cpu, in m);
            sbyte imm = (sbyte)MemoryAccess.FetchByte(ref cpu);
            CycleTiming.ExtraClocks486.AddMultiplier(ref cpu, (uint)Math.Abs((int)imm));
            short signExtended = imm; // C# implicit widening sign-extends.

            int result = (short)src * signExtended;
            ushort truncated = (ushort)(result & 0xFFFF);
            Operand.WriteReg16(ref cpu, m.Reg, truncated);

            bool overflow = result < -32768 || result > 32767;
            cpu.CF = overflow;
            cpu.OF = overflow;

            // 286/386 silicon ALSO sets SF/ZF/PF — from the HIGH word of the
            // 32-bit product (bits 16..31), NOT the truncated destination.
            ushort high = (ushort)((result >> 16) & 0xFFFF);
            cpu.SF = (high & 0x8000) != 0;
            cpu.ZF = high == 0;
            cpu.PF = FlagCompute.ParityLut[high & 0xFF];
            // AF intentionally NOT touched — genuinely undefined.
        }

        // ── DIV — unsigned ──────────────────────────────────────────────
        //
        // Legacy semantic source: Emulated.HW/Intel/CPU/IX86/Instructions/DIV.cs.
        // Successful division: Intel documents the flags as undefined; the
        // chips' real values are set by SetDivFlags (see "DIV flags" below).
        // Quotient overflow (#DE): legacy sets SF/ZF/PF from the truncated
        // 8-/16-bit quotient and CLEARS CF/OF/AF before INT 0 (DIV.cs:93-101 /
        // :134-141). Divide-by-zero: legacy leaves flags untouched per 8086tiny.

        /// <summary>
        /// 8-bit unsigned divide: <c>AX / r/m8 → AL=quotient, AH=remainder</c>.
        /// On #DE (divisor==0 OR quotient > 0xFF) raises INT 0. The overflow
        /// path sets SF/ZF/PF from the truncated quotient and clears CF/OF/AF
        /// per legacy DIV.cs:93-101 (silicon-observed AMD 8088 behaviour).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Div8(ref CpuState8086 cpu, byte src)
        {
            if (src == 0)
            {
                // Legacy DIV.cs:79: flags left UNTOUCHED on divide-by-zero
                // (per 8086tiny). Just raise INT 0.
                RaiseDivideError(ref cpu);
                return;
            }
            uint dividend = cpu.AX;
            uint quotient = dividend / src;
            uint remainder = dividend % src;
            if (quotient > 0xFF)
            {
                // Quotient overflow — legacy DIV.cs:93-101 sets flags from
                // truncated quotient before INT 0.
                byte quotient8 = (byte)(quotient & 0xFF);
                cpu.SF = (quotient8 & 0x80) != 0;
                cpu.ZF = quotient8 == 0;
                cpu.PF = FlagCompute.ParityLut[quotient8];
                cpu.CF = false;
                cpu.OF = false;
                cpu.AF = false;
                RaiseDivideError(ref cpu);
                return;
            }
            cpu.AX = (ushort)((remainder << 8) | (quotient & 0xFF));
            // Successful divide: the flags the chip's divide loop leaves (see SetDivFlags).
            SetDivFlags(ref cpu, quotient, remainder, src, 0xFFu, 0x80u);
        }

        /// <summary>
        /// 16-bit unsigned divide: <c>DX:AX / r/m16 → AX=quotient, DX=remainder</c>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Div16(ref CpuState8086 cpu, ushort src)
        {
            if (src == 0)
            {
                // Flags untouched (legacy DIV.cs:120-122).
                RaiseDivideError(ref cpu);
                return;
            }
            uint dividend = ((uint)cpu.DX << 16) | cpu.AX;
            uint quotient = dividend / src;
            uint remainder = dividend % src;
            if (quotient > 0xFFFF)
            {
                // Quotient overflow — legacy DIV.cs:134-141.
                ushort quotient16 = (ushort)(quotient & 0xFFFF);
                cpu.SF = (quotient16 & 0x8000) != 0;
                cpu.ZF = quotient16 == 0;
                cpu.PF = FlagCompute.ParityLut[quotient16 & 0xFF];
                cpu.CF = false;
                cpu.OF = false;
                cpu.AF = false;
                RaiseDivideError(ref cpu);
                return;
            }
            cpu.AX = (ushort)quotient;
            cpu.DX = (ushort)remainder;
            // Successful divide: the flags the chip's divide loop leaves (see SetDivFlags).
            SetDivFlags(ref cpu, quotient, remainder, src, 0xFFFFu, 0x8000u);
        }

        // ── DIV flags ───────────────────────────────────────────────────
        //
        // Intel's manuals list CF/PF/AF/ZF/SF/OF as "undefined" after DIV, but
        // the chips set them in a fixed way, and software of the time tells an
        // Intel 486 from a Cyrix 486 by it (NetBSD 1.3.3 locore.s divides
        // 0x5555 by 2 after CLC and expects CF=1 on an Intel part; Cyrix parts
        // leave the flags as they were).
        //
        // The chips divide with a shift-and-subtract loop, one quotient bit
        // per step: the partial remainder is shifted left with the next
        // dividend bit, the divisor is subtracted from it in the ALU (at the
        // operand width), and the difference is kept only when it did not
        // borrow - that step's quotient bit is 1. The flags come from the
        // LAST trial subtraction, whose inputs are fixed by the results:
        //   * quotient bit 0 = 1: the subtraction was kept, so its result is
        //     the final remainder r and its left operand P was r + d, cut to
        //     the operand width (the ALU only sees that many bits);
        //   * quotient bit 0 = 0: it borrowed and was thrown away, so P = r
        //     and the ALU result was r - d.
        // So P - d is recomputed exactly from (quotient, remainder, divisor);
        // the host divide gives the same quotient and remainder as the loop.
        //
        // Measured against the hardware-captured SingleStepTests sets
        // (TestData/Moo80286 and TestData/Moo80386 in the RetroCore data folder):
        //   * 80386 (386EX, F6.6 + F7.6, 4832 successful DIVs): ALL six flags
        //     are the flags of SUB P, d - 0 mismatches.
        //   * 80286 (F6.6 + F7.6, 4785 successful DIVs): CF = OF = the borrow
        //     of P - d; SF/ZF/PF from the final remainder; AF always 1 -
        //     0 mismatches.
        // The 32-bit form (80386+) and the 80486 use the 80386 rule. The
        // test sets hold no 32-bit DIV and no 486 captures, so those two are
        // NOT measured; the 32-bit loop is the same loop at the wider width,
        // and NetBSD's 486 check (CF=1 for 0x5555/2) agrees with the rule.
        // 8086/8088/80186 keep the flags (rule 0): the 8088 captures fit
        // neither rule, open defect in Nuget/BUGS.md.

        /// <summary>
        /// Set the flags a successful DIV leaves, per the silicon level latched
        /// in <see cref="CpuState8086.DivFlagsRule"/>.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="quotient">Quotient as stored (fits the operand width).</param>
        /// <param name="remainder">Remainder as stored.</param>
        /// <param name="divisor">The divisor (non-zero).</param>
        /// <param name="mask">Operand-width mask (0xFF, 0xFFFF or 0xFFFFFFFF).</param>
        /// <param name="signBit">Operand-width sign bit.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetDivFlags(ref CpuState8086 cpu, uint quotient, uint remainder, uint divisor, uint mask, uint signBit)
        {
            byte rule = cpu.DivFlagsRule;
            if (rule == 0)
            {
                return;
            }
            // Left operand of the last trial subtraction (see the block comment above).
            uint p = (quotient & 1u) != 0 ? (remainder + divisor) & mask : remainder;
            uint diff = (p - divisor) & mask;
            bool borrow = p < divisor;
            if (rule == 2)
            {
                // 80386 / 80486: all six flags are those of SUB p, divisor.
                cpu.CF = borrow;
                cpu.ZF = diff == 0;
                cpu.SF = (diff & signBit) != 0;
                cpu.PF = FlagCompute.ParityLut[diff & 0xFF];
                cpu.AF = ((p ^ divisor ^ diff) & 0x10u) != 0;
                cpu.OF = ((p ^ divisor) & (p ^ diff) & signBit) != 0;
                return;
            }
            // 80286: CF and OF both carry the borrow of the last trial
            // subtraction, SF/ZF/PF come from the final remainder, AF is set.
            cpu.CF = borrow;
            cpu.OF = borrow;
            cpu.ZF = remainder == 0;
            cpu.SF = (remainder & signBit) != 0;
            cpu.PF = FlagCompute.ParityLut[remainder & 0xFF];
            cpu.AF = true;
        }

        // ── IDIV — signed ───────────────────────────────────────────────
        //
        // Legacy semantic source: Emulated.HW/Intel/CPU/IX86/Instructions/IDIV.cs.
        // BOTH divide-by-zero AND quotient overflow paths CLEAR all six
        // arithmetic flags (CF/PF/AF/ZF/SF/OF) before INT 0 — see
        // IDIV.cs:80-86 / :99-104 / :124-129 / :143-148. This is the "best
        // approach" the legacy committed to (39.31% SST pass rate vs 24.3%
        // for the leave-untouched approach). FINDING: the remaining ~60%
        // SST failures are undocumented silicon behaviour the legacy could
        // not match; we inherit the same limitation.

        /// <summary>
        /// 8-bit signed divide: <c>AX / r/m8 → AL=quotient, AH=remainder</c>
        /// (signed). On #DE (divisor==0 OR quotient outside -128..+127) raises
        /// INT 0 with all six arithmetic flags CLEARED per legacy IDIV.cs.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Idiv8(ref CpuState8086 cpu, byte src)
        {
            if (src == 0)
            {
                // Legacy IDIV.cs:80-86: clear all six arithmetic flags before
                // INT 0 (silicon-observed AMD 8088 behaviour).
                ClearIdivFlags(ref cpu);
                RaiseDivideError(ref cpu);
                return;
            }
            int dividend = (short)cpu.AX;
            int divisor = (sbyte)src;
            int quotient = dividend / divisor;
            int remainder = dividend % divisor;
            // Signed-quotient range for 8-bit IDIV: -128..127.
            if ((quotient > 127 || quotient < -128) && !SignedDivideSlips(ref cpu, dividend, divisor, 128, ref quotient, ref remainder))
            {
                // Legacy IDIV.cs:99-104.
                ClearIdivFlags(ref cpu);
                RaiseDivideError(ref cpu);
                return;
            }
            if (cpu.RepPrefix != 0) quotient = RepeatedQuotient(in cpu, quotient);
            cpu.AX = (ushort)(((remainder & 0xFF) << 8) | (quotient & 0xFF));
            // Successful divide: flags untouched per legacy IDIV.cs (undefined).
        }

        /// <summary>
        /// 16-bit signed divide: <c>DX:AX / r/m16 → AX=quotient, DX=remainder</c>
        /// (signed). Same #DE flag-clear discipline as <see cref="Idiv8"/>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Idiv16(ref CpuState8086 cpu, ushort src)
        {
            if (src == 0)
            {
                ClearIdivFlags(ref cpu);
                RaiseDivideError(ref cpu);
                return;
            }
            int dividend = (int)(((uint)cpu.DX << 16) | cpu.AX);
            int divisor = (short)src;
            int quotient = dividend / divisor;
            int remainder = dividend % divisor;
            if ((quotient > 32767 || quotient < -32768) && !SignedDivideSlips(ref cpu, dividend, divisor, 32768, ref quotient, ref remainder))
            {
                ClearIdivFlags(ref cpu);
                RaiseDivideError(ref cpu);
                return;
            }
            if (cpu.RepPrefix != 0) quotient = RepeatedQuotient(in cpu, quotient);
            cpu.AX = (ushort)quotient;
            cpu.DX = (ushort)remainder;
        }

        /// <summary>
        /// The quotient of an IDIV with a repeat prefix: its sign is turned on the 8086 and 8088, whose
        /// microcode keeps the sign of the result in the flag the prefix sets.
        /// </summary>
        /// <remarks>
        /// Measured on an 8088 (SingleStepTests/8088, files F6.7 and F7.7, 324 cases). The 80186 is not
        /// measured and left as it was; the 80286 and 80386 data show no such effect.
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="quotient">The quotient of the plain instruction.</param>
        /// <returns>
        /// The quotient the chip gives.
        /// </returns>
        private static int RepeatedQuotient(in CpuState8086 cpu, int quotient)
        {
            return cpu.Level < (byte)CpuLevel.Intel80186 ? -quotient : quotient;
        }

        /// <summary>
        /// True when an IDIV whose quotient does not fit gets through the check of the chip all the same;
        /// the quotient is then the most negative number.
        /// </summary>
        /// <remarks>
        /// The 80286 and 80386 test the sign of the finished quotient, and a first step that already
        /// overflows can end in exactly 80h. It happens when the signs differ and |dividend| lies in
        /// the one stretch below. The rule comes from the study in SingleStepTests/80286
        /// (286_DIVISION.md); it gives the measured result in all cases of files F6.7 and F7.7 for the
        /// 80286 and the 80386. The 80486 is not measured, so there the manual holds: a quotient that
        /// does not fit is interrupt 0.
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="dividend">The dividend.</param>
        /// <param name="divisor">The divisor, not 0.</param>
        /// <param name="limit">128 for a byte, 32768 for a word.</param>
        /// <param name="quotient">Receives the quotient the chip gives.</param>
        /// <param name="remainder">Receives the remainder the chip gives.</param>
        /// <returns>
        /// True when the chip gives a result, false when it raises the divide error.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SignedDivideSlips(ref CpuState8086 cpu, long dividend, long divisor, long limit, ref int quotient, ref int remainder)
        {
            bool negative = dividend < 0;
            long size = System.Math.Abs(divisor);
            long rest = System.Math.Abs(dividend) - (limit * limit + limit * size);
            bool measured = cpu.Level == (byte)CpuLevel.Intel80286 || cpu.Level == (byte)CpuLevel.Intel80386;
            if (!measured || negative == (divisor < 0) || rest < (negative ? 1 : 0) || rest >= size)
            {
                return false;
            }
            quotient = (int)-limit;
            remainder = (int)(negative ? -rest : rest);
            return true;
        }

        /// <summary>
        /// Shared helper: clear CF/PF/AF/ZF/SF/OF before raising INT 0 on
        /// IDIV divide-error. Mirrors legacy IDIV.cs which performs the same
        /// six-flag clear at every #DE call site.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ClearIdivFlags(ref CpuState8086 cpu)
        {
            cpu.CF = false;
            cpu.PF = false;
            cpu.AF = false;
            cpu.ZF = false;
            cpu.SF = false;
            cpu.OF = false;
        }
    }
}
