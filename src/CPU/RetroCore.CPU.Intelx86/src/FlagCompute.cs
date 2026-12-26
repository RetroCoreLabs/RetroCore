//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// Branch-free, Musashi-style flag-bit computation helpers for the
    /// Intel 8086. Every helper is <see cref="MethodImplOptions.AggressiveInlining"/>
    /// so the JIT folds the computation into the caller's basic block.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Parity is the low byte only.</b> Even on 16-bit operations the
    /// 8086 PF is computed over the low 8 bits of the result — silicon
    /// quirk that all conformance suites (SingleStepTests/8088 included)
    /// enforce.
    /// </para>
    /// <para>
    /// <b>Auxiliary carry</b> tracks carry between bits 3 and 4. Computed as
    /// (a XOR b XOR result) AND 0x10; same formula for ADD/SUB because
    /// the borrow / carry chain has the same XOR structure.
    /// </para>
    /// <para>
    /// <b>Overflow</b> uses the signed-sign-mismatch trick: for ADD it's
    /// ((a XOR result) AND (b XOR result)) AND sign-bit; for SUB it's
    /// ((a XOR b) AND (a XOR result)) AND sign-bit.
    /// </para>
    /// </remarks>
    public static class FlagCompute
    {
        /// <summary>Parity-of-low-byte lookup table — true when the byte has an even number of 1 bits.</summary>
        public static readonly bool[] ParityLut = BuildParityLut();

        private static bool[] BuildParityLut()
        {
            var lut = new bool[256];
            for (int i = 0; i < 256; i++)
            {
                int x = i;
                x ^= x >> 4;
                x ^= x >> 2;
                x ^= x >> 1;
                lut[i] = (x & 1) == 0;
            }
            return lut;
        }

        // ── Common helpers ───────────────────────────────────────────────

        /// <summary>Set SF/ZF/PF from an 8-bit result (PF is over the same 8 bits).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetSzp8(ref CpuState8086 s, byte result)
        {
            s.SF = (result & 0x80) != 0;
            s.ZF = result == 0;
            s.PF = ParityLut[result];
        }

        /// <summary>Set SF/ZF/PF from a 16-bit result (PF is over the low byte only — 8086 quirk).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetSzp16(ref CpuState8086 s, ushort result)
        {
            s.SF = (result & 0x8000) != 0;
            s.ZF = result == 0;
            s.PF = ParityLut[result & 0xFF];
        }

        /// <summary>Set SF/ZF/PF from a 32-bit result (PF is over the low byte only — same 8086-derived quirk on the 80386).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetSzp32(ref CpuState8086 s, uint result)
        {
            s.SF = (result & 0x80000000u) != 0;
            s.ZF = result == 0;
            s.PF = ParityLut[result & 0xFF];
        }

        // ── ADD ─────────────────────────────────────────────────────────

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for an 8-bit ADD <c>a + b</c>; returns the 8-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Add8(ref CpuState8086 s, byte a, byte b)
        {
            int sum = a + b;
            byte r = (byte)sum;
            s.CF = sum > 0xFF;
            s.AF = ((a ^ b ^ r) & 0x10) != 0;
            s.OF = (((a ^ r) & (b ^ r) & 0x80) != 0);
            SetSzp8(ref s, r);
            return r;
        }

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for a 16-bit ADD <c>a + b</c>; returns the 16-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort Add16(ref CpuState8086 s, ushort a, ushort b)
        {
            int sum = a + b;
            ushort r = (ushort)sum;
            s.CF = sum > 0xFFFF;
            s.AF = ((a ^ b ^ r) & 0x10) != 0;
            s.OF = (((a ^ r) & (b ^ r) & 0x8000) != 0);
            SetSzp16(ref s, r);
            return r;
        }

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for a 32-bit ADD <c>a + b</c>; returns the 32-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Add32(ref CpuState8086 s, uint a, uint b)
        {
            ulong sum = (ulong)a + b;
            uint r = (uint)sum;
            s.CF = sum > 0xFFFFFFFFu;
            s.AF = ((a ^ b ^ r) & 0x10) != 0;
            s.OF = ((a ^ r) & (b ^ r) & 0x80000000u) != 0;
            SetSzp32(ref s, r);
            return r;
        }

        // ── SUB ─────────────────────────────────────────────────────────

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for an 8-bit SUB <c>a - b</c>; returns the 8-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Sub8(ref CpuState8086 s, byte a, byte b)
        {
            int diff = a - b;
            byte r = (byte)diff;
            s.CF = (diff & 0x100) != 0;
            s.AF = ((a ^ b ^ r) & 0x10) != 0;
            s.OF = (((a ^ b) & (a ^ r) & 0x80) != 0);
            SetSzp8(ref s, r);
            return r;
        }

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for a 16-bit SUB <c>a - b</c>; returns the 16-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort Sub16(ref CpuState8086 s, ushort a, ushort b)
        {
            int diff = a - b;
            ushort r = (ushort)diff;
            s.CF = (diff & 0x10000) != 0;
            s.AF = ((a ^ b ^ r) & 0x10) != 0;
            s.OF = (((a ^ b) & (a ^ r) & 0x8000) != 0);
            SetSzp16(ref s, r);
            return r;
        }

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for a 32-bit SUB <c>a - b</c>; returns the 32-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Sub32(ref CpuState8086 s, uint a, uint b)
        {
            long diff = (long)a - b;
            uint r = (uint)diff;
            s.CF = (diff & 0x100000000L) != 0;
            s.AF = ((a ^ b ^ r) & 0x10) != 0;
            s.OF = ((a ^ b) & (a ^ r) & 0x80000000u) != 0;
            SetSzp32(ref s, r);
            return r;
        }

        // ── ADC ─────────────────────────────────────────────────────────

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for an 8-bit ADC <c>a + b + cin</c>; returns the 8-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Adc8(ref CpuState8086 s, byte a, byte b, int cin)
        {
            int sum = a + b + cin;
            byte r = (byte)sum;
            s.CF = sum > 0xFF;
            s.AF = (((a ^ b ^ r) & 0x10) != 0);
            s.OF = (((a ^ r) & (b ^ r) & 0x80) != 0);
            SetSzp8(ref s, r);
            return r;
        }

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for a 16-bit ADC <c>a + b + cin</c>; returns the 16-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort Adc16(ref CpuState8086 s, ushort a, ushort b, int cin)
        {
            int sum = a + b + cin;
            ushort r = (ushort)sum;
            s.CF = sum > 0xFFFF;
            s.AF = (((a ^ b ^ r) & 0x10) != 0);
            s.OF = (((a ^ r) & (b ^ r) & 0x8000) != 0);
            SetSzp16(ref s, r);
            return r;
        }

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for a 32-bit ADC <c>a + b + cin</c>; returns the 32-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Adc32(ref CpuState8086 s, uint a, uint b, int cin)
        {
            ulong sum = (ulong)a + b + (uint)cin;
            uint r = (uint)sum;
            s.CF = sum > 0xFFFFFFFFu;
            s.AF = ((a ^ b ^ r) & 0x10) != 0;
            s.OF = ((a ^ r) & (b ^ r) & 0x80000000u) != 0;
            SetSzp32(ref s, r);
            return r;
        }

        // ── SBB ─────────────────────────────────────────────────────────

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for an 8-bit SBB <c>a - b - bin</c>; returns the 8-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Sbb8(ref CpuState8086 s, byte a, byte b, int bin)
        {
            int diff = a - b - bin;
            byte r = (byte)diff;
            s.CF = (diff & 0x100) != 0;
            s.AF = (((a ^ b ^ r) & 0x10) != 0);
            s.OF = (((a ^ b) & (a ^ r) & 0x80) != 0);
            SetSzp8(ref s, r);
            return r;
        }

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for a 16-bit SBB <c>a - b - bin</c>; returns the 16-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort Sbb16(ref CpuState8086 s, ushort a, ushort b, int bin)
        {
            int diff = a - b - bin;
            ushort r = (ushort)diff;
            s.CF = (diff & 0x10000) != 0;
            s.AF = (((a ^ b ^ r) & 0x10) != 0);
            s.OF = (((a ^ b) & (a ^ r) & 0x8000) != 0);
            SetSzp16(ref s, r);
            return r;
        }

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for a 32-bit SBB <c>a - b - bin</c>; returns the 32-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Sbb32(ref CpuState8086 s, uint a, uint b, int bin)
        {
            long diff = (long)a - b - bin;
            uint r = (uint)diff;
            s.CF = (diff & 0x100000000L) != 0;
            s.AF = ((a ^ b ^ r) & 0x10) != 0;
            s.OF = ((a ^ b) & (a ^ r) & 0x80000000u) != 0;
            SetSzp32(ref s, r);
            return r;
        }

        // ── INC / DEC — leave CF UNTOUCHED (8086 quirk per Intel manual) ─

        /// <summary>Compute OF, AF, SF, ZF, PF for an 8-bit INC <c>a + 1</c>; CF is explicitly NOT modified (8086 INC quirk). Returns the 8-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Inc8(ref CpuState8086 s, byte a)
        {
            byte r = (byte)(a + 1);
            // OF set when incrementing 0x7F → 0x80 (signed positive max → signed minimum).
            s.OF = a == 0x7F;
            s.AF = (a & 0x0F) == 0x0F;
            SetSzp8(ref s, r);
            return r;
        }

        /// <summary>Compute OF, AF, SF, ZF, PF for a 16-bit INC; CF unchanged. Returns the 16-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort Inc16(ref CpuState8086 s, ushort a)
        {
            ushort r = (ushort)(a + 1);
            s.OF = a == 0x7FFF;
            s.AF = (a & 0x000F) == 0x000F;
            SetSzp16(ref s, r);
            return r;
        }

        /// <summary>Compute OF, AF, SF, ZF, PF for an 8-bit DEC <c>a - 1</c>; CF NOT modified (8086 DEC quirk). Returns the 8-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Dec8(ref CpuState8086 s, byte a)
        {
            byte r = (byte)(a - 1);
            // OF set when decrementing 0x80 → 0x7F (signed minimum → signed positive max).
            s.OF = a == 0x80;
            s.AF = (a & 0x0F) == 0x00;
            SetSzp8(ref s, r);
            return r;
        }

        /// <summary>Compute OF, AF, SF, ZF, PF for a 16-bit DEC; CF unchanged. Returns the 16-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort Dec16(ref CpuState8086 s, ushort a)
        {
            ushort r = (ushort)(a - 1);
            s.OF = a == 0x8000;
            s.AF = (a & 0x000F) == 0x0000;
            SetSzp16(ref s, r);
            return r;
        }

        /// <summary>Compute OF, AF, SF, ZF, PF for a 32-bit INC; CF unchanged (INC quirk). Returns the 32-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Inc32(ref CpuState8086 s, uint a)
        {
            uint r = a + 1;
            s.OF = a == 0x7FFFFFFFu;
            s.AF = (a & 0x0000000Fu) == 0x0000000Fu;
            SetSzp32(ref s, r);
            return r;
        }

        /// <summary>Compute OF, AF, SF, ZF, PF for a 32-bit DEC; CF unchanged. Returns the 32-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Dec32(ref CpuState8086 s, uint a)
        {
            uint r = a - 1;
            s.OF = a == 0x80000000u;
            s.AF = (a & 0x0000000Fu) == 0x00000000u;
            SetSzp32(ref s, r);
            return r;
        }

        // ── NEG — 0 - a with CF=0 only when operand is 0 ─────────────────

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for an 8-bit NEG <c>0 - a</c>; CF=0 if <paramref name="a"/> is zero, else CF=1. OF set when <paramref name="a"/> is 0x80. Returns the 8-bit truncated result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte Neg8(ref CpuState8086 s, byte a)
        {
            byte r = (byte)(0 - a);
            s.CF = a != 0;
            s.OF = a == 0x80;
            s.AF = (a & 0x0F) != 0;
            SetSzp8(ref s, r);
            return r;
        }

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for a 16-bit NEG. CF=0 iff <paramref name="a"/> is zero; OF set when <paramref name="a"/> is 0x8000.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort Neg16(ref CpuState8086 s, ushort a)
        {
            ushort r = (ushort)(0 - a);
            s.CF = a != 0;
            s.OF = a == 0x8000;
            s.AF = (a & 0x000F) != 0;
            SetSzp16(ref s, r);
            return r;
        }

        /// <summary>Compute CF, OF, AF, SF, ZF, PF for a 32-bit NEG. CF=0 iff <paramref name="a"/> is zero; OF set when <paramref name="a"/> is 0x80000000.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Neg32(ref CpuState8086 s, uint a)
        {
            uint r = 0u - a;
            s.CF = a != 0;
            s.OF = a == 0x80000000u;
            s.AF = (a & 0x0000000Fu) != 0;
            SetSzp32(ref s, r);
            return r;
        }

        // ── Logical (AND / OR / XOR / TEST) — clears CF/OF, computes SF/ZF/PF ──

        /// <summary>SF/ZF/PF from an 8-bit logical-op result; CF, OF, AF are cleared.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Logical8(ref CpuState8086 s, byte r)
        {
            // RCA 2026-05-17: AF must be CLEARED after AND/OR/XOR/TEST.
            // SingleStepTests/8088 (real-silicon trace) encodes AF=0 across
            // the entire logical-op family; the original "AF is undefined"
            // pre-comment was wrong for 8088 hardware. Legacy reference:
            // Emulated.HW/Intel/CPU/IX86/Instructions/OR.cs:47, AND.cs and
            // XOR.cs follow the same pattern.
            s.CF = false;
            s.OF = false;
            s.AF = false;
            SetSzp8(ref s, r);
        }

        /// <summary>SF/ZF/PF from a 16-bit logical-op result; CF, OF, AF are cleared.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Logical16(ref CpuState8086 s, ushort r)
        {
            // RCA 2026-05-17: see Logical8 — AF cleared by 8088 silicon.
            s.CF = false;
            s.OF = false;
            s.AF = false;
            SetSzp16(ref s, r);
        }

        /// <summary>SF/ZF/PF from a 32-bit logical-op result; CF, OF, AF are cleared.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Logical32(ref CpuState8086 s, uint r)
        {
            s.CF = false;
            s.OF = false;
            s.AF = false;
            SetSzp32(ref s, r);
        }

        // ── FLAGS pack / unpack ─────────────────────────────────────────

        /// <summary>FLAGS bit constants — bit positions in the packed 16-bit FLAGS word.</summary>
        public const ushort F_CF = 1 << 0;
        /// <summary>Bit 1 — reserved, always 1 on 8086 silicon.</summary>
        public const ushort F_RES1 = 1 << 1;
        /// <summary>PF — Parity flag, bit 2.</summary>
        public const ushort F_PF = 1 << 2;
        /// <summary>AF — Auxiliary carry, bit 4.</summary>
        public const ushort F_AF = 1 << 4;
        /// <summary>ZF — Zero flag, bit 6.</summary>
        public const ushort F_ZF = 1 << 6;
        /// <summary>SF — Sign flag, bit 7.</summary>
        public const ushort F_SF = 1 << 7;
        /// <summary>TF — Trap flag, bit 8.</summary>
        public const ushort F_TF = 1 << 8;
        /// <summary>IF — Interrupt-enable flag, bit 9.</summary>
        public const ushort F_IF = 1 << 9;
        /// <summary>DF — Direction flag, bit 10.</summary>
        public const ushort F_DF = 1 << 10;
        /// <summary>OF — Overflow flag, bit 11.</summary>
        public const ushort F_OF = 1 << 11;

        /// <summary>
        /// 8086 FLAGS reserved-bit baseline: bit 1 is always 1, bits 12–15
        /// are always 1 on 8086 silicon (NT / IOPL / RF / VM are 80286+).
        /// SingleStepTests/8088 expects this baseline on every FLAGS read.
        /// </summary>
        public const ushort F_8086_BASELINE = 0xF002;

        // ── 80286+ system / 80386+ extended EFLAGS bit constants ──────────
        // These are the bits the 8086/80186 do not have (bits 12-15 are forced
        // 1 by the baseline on those parts). Phase 1 of the mode-handling fix
        // (docs/protected-mode.md) models them as typed fields on
        // CpuState8086 and packs/unpacks them here. dosbox-x reference:
        // include/regs.h FLAG_* / FMASK_* (lines 24-51).

        /// <summary>IOPL — I/O privilege level, bits 12-13 (80286+).</summary>
        public const uint F_IOPL = 0x3000u;
        /// <summary>NT — Nested-task flag, bit 14 (80286+).</summary>
        public const uint F_NT = 0x4000u;
        /// <summary>RF — Resume flag, bit 16 (80386+).</summary>
        public const uint F_RF = 1u << 16;
        /// <summary>VM — Virtual-8086 mode, bit 17 (80386+).</summary>
        public const uint F_VM = 1u << 17;
        /// <summary>AC — Alignment-check flag, bit 18 (80486+).</summary>
        public const uint F_AC = 1u << 18;
        /// <summary>VIF — Virtual interrupt flag, bit 19 (80486+/Pentium VME; stored only).</summary>
        public const uint F_VIF = 1u << 19;
        /// <summary>VIP — Virtual interrupt pending, bit 20 (80486+/Pentium VME; stored only).</summary>
        public const uint F_VIP = 1u << 20;
        /// <summary>ID — Identification flag, bit 21 (80486+; toggled to probe CPUID).</summary>
        public const uint F_ID = 1u << 21;

        // ── FLAGS write masks (dosbox-x include/regs.h:42-44) ─────────────
        // A masked write (POPF / IRET / task switch) only touches the bits in
        // the mask; the privilege ladder narrows the mask further by mode/CPL.

        /// <summary>Arithmetic/condition flags only: CF, PF, AF, ZF, SF, OF.</summary>
        public const uint FMASK_TEST = F_CF | F_PF | F_AF | F_ZF | F_SF | F_OF;
        /// <summary>All user-writable flags: FMASK_TEST plus DF, TF, IF.</summary>
        public const uint FMASK_NORMAL = FMASK_TEST | F_DF | F_TF | F_IF;
        /// <summary>FMASK_NORMAL plus the 80286+ system flags IOPL and NT.</summary>
        public const uint FMASK_ALL = FMASK_NORMAL | F_IOPL | F_NT;

        /// <summary>Pack the nine boolean flag fields into the 16-bit FLAGS word with the CPU-level reserved-bit baseline applied.</summary>
        /// <remarks>
        /// The reserved-bit baseline is taken from <see cref="CpuState8086.FlagsBaseline"/>
        /// (latched per CPU level): 8086 / 80186 force bits 12–15 to 1
        /// (<see cref="F_8086_BASELINE"/> = <c>0xF002</c>); 80286+ use
        /// <c>0x0002</c> so bit 15 stays 0 and IOPL / NT are not forced. A
        /// zero field means "unset" and falls back to the 8086 baseline so a
        /// raw <see cref="CpuState8086"/> built without a CPU behaves as before.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort PackFlags(ref CpuState8086 s)
        {
            // Low 16 bits of the full EFLAGS image. PackEFlags applies the
            // CPU-level reserved-bit baseline AND the 80286+ IOPL/NT fields, so
            // for an 8086/80186 (Iopl=0, Nt=false) this is byte-identical to the
            // historical PackFlags body — no SingleStepTests regression.
            return (ushort)PackEFlags(ref s);
        }

        /// <summary>
        /// Pack the full 32-bit EFLAGS image: the nine arithmetic bools, the
        /// CPU-level reserved-bit baseline, and the 80286+/80386+/80486+ system
        /// bits (IOPL, NT, RF, VM, AC) from their typed fields.
        /// </summary>
        /// <remarks>
        /// The low-16 result equals <see cref="PackFlags"/>. For an 8086/80186
        /// the <see cref="CpuState8086.FlagsBaseline"/> of <c>0xF002</c> forces
        /// bits 12-15 set and the system fields stay zero, so the image matches
        /// real silicon. dosbox-x reference: CPU_SetFlags read-back, cpu.cpp.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint PackEFlags(ref CpuState8086 s)
        {
            uint f = s.FlagsBaseline != 0 ? s.FlagsBaseline : F_8086_BASELINE;
            if (s.CF) f |= F_CF;
            if (s.PF) f |= F_PF;
            if (s.AF) f |= F_AF;
            if (s.ZF) f |= F_ZF;
            if (s.SF) f |= F_SF;
            if (s.TF) f |= F_TF;
            if (s.IF) f |= F_IF;
            if (s.DF) f |= F_DF;
            if (s.OF) f |= F_OF;
            // 80286+ system bits from their typed fields. On an 8086/80186 the
            // baseline already forced 12-15 set and these fields are zero.
            f |= (uint)(s.Iopl & 3) << 12;
            if (s.Nt) f |= F_NT;
            if (s.Rf) f |= F_RF;
            if (s.Vm) f |= F_VM;
            if (s.Ac) f |= F_AC;
            if (s.Vif) f |= F_VIF;
            if (s.Vip) f |= F_VIP;
            if (s.Id) f |= F_ID;
            return f;
        }

        /// <summary>Unpack a 16-bit FLAGS word into the nine boolean flag fields; reserved/system bits are ignored.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void UnpackFlags(ref CpuState8086 s, ushort flags)
        {
            s.CF = (flags & F_CF) != 0;
            s.PF = (flags & F_PF) != 0;
            s.AF = (flags & F_AF) != 0;
            s.ZF = (flags & F_ZF) != 0;
            s.SF = (flags & F_SF) != 0;
            s.TF = (flags & F_TF) != 0;
            s.IF = (flags & F_IF) != 0;
            s.DF = (flags & F_DF) != 0;
            s.OF = (flags & F_OF) != 0;
        }

        /// <summary>
        /// Unpack a full 32-bit EFLAGS image into the nine arithmetic bools AND
        /// the typed 80286+/80386+/80486+ system fields (IOPL, NT, RF, VM, AC).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void UnpackEFlags(ref CpuState8086 s, uint flags)
        {
            s.CF = (flags & F_CF) != 0;
            s.PF = (flags & F_PF) != 0;
            s.AF = (flags & F_AF) != 0;
            s.ZF = (flags & F_ZF) != 0;
            s.SF = (flags & F_SF) != 0;
            s.TF = (flags & F_TF) != 0;
            s.IF = (flags & F_IF) != 0;
            s.DF = (flags & F_DF) != 0;
            s.OF = (flags & F_OF) != 0;
            s.Iopl = (byte)((flags >> 12) & 3);
            s.Nt = (flags & F_NT) != 0;
            s.Rf = (flags & F_RF) != 0;
            s.Vm = (flags & F_VM) != 0;
            s.Ac = (flags & F_AC) != 0;
            s.Vif = (flags & F_VIF) != 0;
            s.Vip = (flags & F_VIP) != 0;
            s.Id = (flags & F_ID) != 0;
        }

        /// <summary>
        /// Central masked-write choke point for POPF / IRET / task switch:
        /// merges <paramref name="value"/> into the current EFLAGS image under
        /// <paramref name="mask"/>, then applies the generation reserved-bit
        /// rule before writing the fields back.
        /// </summary>
        /// <remarks>
        /// dosbox-x reference: <c>CPU_SetFlags</c> (cpu.cpp:721-748). The
        /// generation rule: the 8086/80186 have no IOPL/NT (forced 1 on read by
        /// the baseline, fields stay 0); the 80286 honours IOPL/NT only in
        /// protected mode (a real-mode POPF of <c>0x3000</c> must NOT set IOPL);
        /// the 80386+ allow IOPL/NT in real mode too. Callers pass the
        /// privilege-narrowed mask (e.g. POPF drops IOPL when CPL &gt; 0).
        /// </remarks>
        /// <param name="s">CPU state to update.</param>
        /// <param name="value">The new flag bits to merge in.</param>
        /// <param name="mask">Which bits of <paramref name="value"/> may be written.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetFlagsMasked(ref CpuState8086 s, uint value, uint mask)
        {
            uint cur = PackEFlags(ref s);
            uint merged = (cur & ~mask) | (value & mask);

            // Generation reserved-bit rule (dosbox CPU_SetFlags cpu.cpp:721-748).
            bool allowSystem = s.Level >= (byte)CpuLevel.Intel80386 ||
                               (s.Level == (byte)CpuLevel.Intel80286 && s.Pmode);
            if (!allowSystem)
                merged &= ~(F_IOPL | F_NT);

            UnpackEFlags(ref s, merged);
        }
    }
}
