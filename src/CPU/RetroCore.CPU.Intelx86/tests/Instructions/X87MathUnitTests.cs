//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common.SoftFloat;
using RetroCore.CPU.Intelx86.MathUnit;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// The i486 DX floating-point unit (<see cref="Cpu8086.FitMathUnit"/>) run through real
    /// instruction bytes: initialisation, loads and stores, arithmetic with rounding and
    /// precision control, compares, the constants, the transcendentals, stack faults and the
    /// error reporting (#MF with CR0.NE, FERR# and IGNNE# without it).
    /// </summary>
    /// <remarks>
    /// <para>Expected values: the 80-bit patterns of the constants, square roots, quotients and
    /// trigonometric results were computed to 80 decimal digits with Python's decimal module
    /// and rounded to 64 bits by hand (round to nearest even, or the named direction). The
    /// constants' patterns are also printed in the Intel 64 and IA-32 SDM vol. 1 section 8.3.8
    /// (pi = 4000 C90FDAA22168C235 rounded to nearest, C234 rounded down).</para>
    /// <para>Behaviour sources: i486 Programmer's Reference Manual (1992) chapters 15-16 and the
    /// instruction pages; i486 DX data sheet (October 1992) sections 6.5 (reset) and 7.2.14
    /// (FERR#/IGNNE#).</para>
    /// </remarks>
    [TestFixture]
    public class X87MathUnitTests
    {
        private const int CodeBase = 0x10000;
        private const int DataBase = 0x20100;
        private const uint Ne = 0x20u;

        [Test]
        public void Fitting_the_unit_gives_the_finit_state()
        {
            (Cpu8086 cpu, _) = MakeCpu();
            X87MathUnit fpu = cpu.FloatUnit!;
            Assert.That(fpu.ControlWord, Is.EqualTo((ushort)0x037F), "control word after reset (DS 6.5)");
            Assert.That(fpu.StatusWordWithTop, Is.EqualTo((ushort)0x0000), "status word");
            Assert.That(fpu.TagWord, Is.EqualTo((ushort)0xFFFF), "every register empty");
        }

        [Test]
        public void Fnstsw_ax_and_fnstcw_store_the_words()
        {
            // FNINIT; FNSTSW AX; FNSTCW [0100]
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xDB, 0xE3, 0xDF, 0xE0, 0xD9, 0x3E, 0x00, 0x01);
            cpu.Registers.AX = 0x1234;
            Step(cpu, 3);
            Assert.That(cpu.Registers.AX, Is.EqualTo((ushort)0x0000));
            Assert.That(ReadWord(bus, DataBase), Is.EqualTo((ushort)0x037F));
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)8));
        }

        [TestCase(0xEB, (ushort)0x4000, 0xC90FDAA22168C235UL, TestName = "Fldpi")]
        [TestCase(0xE9, (ushort)0x4000, 0xD49A784BCD1B8AFEUL, TestName = "Fldl2t")]
        [TestCase(0xEA, (ushort)0x3FFF, 0xB8AA3B295C17F0BCUL, TestName = "Fldl2e")]
        [TestCase(0xEC, (ushort)0x3FFD, 0x9A209A84FBCFF799UL, TestName = "Fldlg2")]
        [TestCase(0xED, (ushort)0x3FFE, 0xB17217F7D1CF79ACUL, TestName = "Fldln2")]
        [TestCase(0xE8, (ushort)0x3FFF, 0x8000000000000000UL, TestName = "Fld1")]
        [TestCase(0xEE, (ushort)0x0000, 0x0000000000000000UL, TestName = "Fldz")]
        public void Constants_round_to_nearest(int modrm, ushort signExp, ulong significand)
        {
            // D9 xx then FSTP m80 [0100]
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, (byte)modrm, 0xDB, 0x3E, 0x00, 0x01);
            Step(cpu, 2);
            AssertExtended(bus, DataBase, signExp, significand);
            Assert.That(cpu.FloatUnit!.StatusWordWithTop & 0x3F, Is.Zero, "no exception: constants do not raise PE");
        }

        [Test]
        public void Fldpi_rounded_down_ends_in_C234()
        {
            // FLDCW [0100] (077F = round down), FLDPI, FSTP m80 [0110]
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xD9, 0xEB, 0xDB, 0x3E, 0x10, 0x01);
            WriteWord(bus, DataBase, 0x077F);
            Step(cpu, 3);
            AssertExtended(bus, DataBase + 0x10, 0x4000, 0xC90FDAA22168C234UL);
        }

        [Test]
        public void One_third_rounds_to_nearest_at_64_bits()
        {
            // FLD m32 [0100] (3.0), FLD1, FDIV ST,ST(1), FSTP m80 [0110]
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x06, 0x00, 0x01, 0xD9, 0xE8, 0xD8, 0xF1, 0xDB, 0x3E, 0x10, 0x01);
            WriteDword(bus, DataBase, 0x40400000u);
            Step(cpu, 4);
            AssertExtended(bus, DataBase + 0x10, 0x3FFD, 0xAAAAAAAAAAAAAAABUL);
            ushort sw = cpu.FloatUnit!.StatusWordWithTop;
            Assert.That(sw & 0x20, Is.Not.Zero, "PE: the result is inexact");
            Assert.That(sw & 0x200, Is.Zero, "C1 is clear after the FSTP (stores clear it when nothing rounds up)");
        }

        [Test]
        public void One_third_with_24_bit_precision_control()
        {
            // FLDCW [0100] (007F = PC 24 bits), FLD m32 [0104] (3.0), FLD1, FDIV ST,ST(1), FSTP m80 [0110]
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xD9, 0x06, 0x04, 0x01, 0xD9, 0xE8, 0xD8, 0xF1, 0xDB, 0x3E, 0x10, 0x01);
            WriteWord(bus, DataBase, 0x007F);
            WriteDword(bus, DataBase + 4, 0x40400000u);
            Step(cpu, 5);
            AssertExtended(bus, DataBase + 0x10, 0x3FFD, 0xAAAAAB0000000000UL);
        }

        [Test]
        public void Square_root_of_two()
        {
            // FLD1, FLD1, FADDP ST(1),ST, FSQRT, FSTP m80 [0100]
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0xE8, 0xD9, 0xE8, 0xDE, 0xC1, 0xD9, 0xFA, 0xDB, 0x3E, 0x00, 0x01);
            Step(cpu, 5);
            AssertExtended(bus, DataBase, 0x3FFF, 0xB504F333F9DE6484UL);
        }

        [Test]
        public void Fdivp_divides_st_i_by_st0()
        {
            // FLD m32 [0100] (6.0), FLD m32 [0104] (2.0), FDIVP ST(1),ST, FSTP m32 [0110]
            // DE F9: ST(1) = ST(1) / ST(0) = 6 / 2 = 3 (Intel's FDIVP ST(i),ST(0) page).
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x06, 0x00, 0x01, 0xD9, 0x06, 0x04, 0x01, 0xDE, 0xF9, 0xD9, 0x1E, 0x10, 0x01);
            WriteDword(bus, DataBase, 0x40C00000u);
            WriteDword(bus, DataBase + 4, 0x40000000u);
            Step(cpu, 4);
            Assert.That(ReadDword(bus, DataBase + 0x10), Is.EqualTo(0x40400000u));
            Assert.That(cpu.FloatUnit!.TagWord, Is.EqualTo((ushort)0xFFFF), "the stack is empty again");
        }

        [Test]
        public void Fild_and_fistp_round_trip_a_negative_integer()
        {
            // FILD m16 [0100] (-5), FISTP m32 [0110]
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xDF, 0x06, 0x00, 0x01, 0xDB, 0x1E, 0x10, 0x01);
            WriteWord(bus, DataBase, 0xFFFB);
            Step(cpu, 2);
            Assert.That(ReadDword(bus, DataBase + 0x10), Is.EqualTo(0xFFFFFFFBu));
        }

        [Test]
        public void Fcom_sets_c0_when_st0_is_less()
        {
            // FLD1 (ST1 after next), FLDZ, FCOM ST(1), FNSTSW AX: 0 < 1 -> C3 C2 C0 = 0 0 1
            (Cpu8086 cpu, _) = MakeCpu(0xD9, 0xE8, 0xD9, 0xEE, 0xD8, 0xD1, 0xDF, 0xE0);
            Step(cpu, 4);
            Assert.That(cpu.Registers.AX & 0x4500, Is.EqualTo(0x0100));
        }

        [Test]
        public void Fxam_on_an_empty_register_reports_empty()
        {
            // FNINIT, FXAM, FNSTSW AX: empty = C3 C2 C0 = 1 0 1
            (Cpu8086 cpu, _) = MakeCpu(0xDB, 0xE3, 0xD9, 0xE5, 0xDF, 0xE0);
            Step(cpu, 3);
            Assert.That(cpu.Registers.AX & 0x4500, Is.EqualTo(0x4100));
        }

        [Test]
        public void Fprem_gives_remainder_and_quotient_bits()
        {
            // FLD m32 [0100] (3.0), FLD m32 [0104] (10.0), FPREM, FNSTSW AX, FSTP m32 [0110]
            // 10 = 3 * 3 + 1: remainder 1, quotient 3 = 011b -> C0 = 0, C3 = 1, C1 = 1; C2 = 0 (complete).
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x06, 0x00, 0x01, 0xD9, 0x06, 0x04, 0x01, 0xD9, 0xF8, 0xDF, 0xE0, 0xD9, 0x1E, 0x10, 0x01);
            WriteDword(bus, DataBase, 0x40400000u);
            WriteDword(bus, DataBase + 4, 0x41200000u);
            Step(cpu, 5);
            Assert.That(ReadDword(bus, DataBase + 0x10), Is.EqualTo(0x3F800000u), "remainder 1.0");
            Assert.That(cpu.Registers.AX & 0x4700, Is.EqualTo(0x4200), "C3 = 1, C2 = 0, C1 = 1, C0 = 0");
        }

        [Test]
        public void Fscale_multiplies_by_a_power_of_two()
        {
            // FLD m32 [0100] (3.0), FLD1, FSCALE, FSTP m32 [0110]: 1 * 2^3 = 8
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x06, 0x00, 0x01, 0xD9, 0xE8, 0xD9, 0xFD, 0xD9, 0x1E, 0x10, 0x01);
            WriteDword(bus, DataBase, 0x40400000u);
            Step(cpu, 4);
            Assert.That(ReadDword(bus, DataBase + 0x10), Is.EqualTo(0x41000000u));
        }

        [Test]
        public void Fsin_and_fcos_of_one()
        {
            // FLD1, FSIN, FSTP m80 [0100], FLD1, FCOS, FSTP m80 [0110]
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0xE8, 0xD9, 0xFE, 0xDB, 0x3E, 0x00, 0x01, 0xD9, 0xE8, 0xD9, 0xFF, 0xDB, 0x3E, 0x10, 0x01);
            Step(cpu, 6);
            AssertExtended(bus, DataBase, 0x3FFE, 0xD76AA47848677021UL);
            AssertExtended(bus, DataBase + 0x10, 0x3FFE, 0x8A51407DA8345C92UL);
        }

        [Test]
        public void Fpatan_of_one_over_one_is_a_quarter_pi()
        {
            // FLD1, FLD1, FPATAN, FSTP m80 [0100]
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0xE8, 0xD9, 0xE8, 0xD9, 0xF3, 0xDB, 0x3E, 0x00, 0x01);
            Step(cpu, 4);
            AssertExtended(bus, DataBase, 0x3FFE, 0xC90FDAA22168C235UL);
        }

        [Test]
        public void Ninth_push_is_a_masked_stack_overflow()
        {
            byte[] code = new byte[18];
            for (int i = 0; i < 9; i++)
            {
                code[i * 2] = 0xD9;
                code[i * 2 + 1] = 0xE8;   // FLD1
            }
            (Cpu8086 cpu, _) = MakeCpu(code);
            Step(cpu, 9);
            X87MathUnit fpu = cpu.FloatUnit!;
            Assert.That(fpu.StatusWordWithTop & 0x0241, Is.EqualTo(0x0241), "IE, SF and C1 (overflow)");
            Float80 st0 = fpu.ReadStack(0);
            Assert.That(st0.SignExp, Is.EqualTo((ushort)0xFFFF), "the indefinite is pushed");
            Assert.That(st0.Significand, Is.EqualTo(0xC000000000000000UL));
        }

        [Test]
        public void Unmasked_error_with_ne_raises_vector_16_at_the_next_instruction()
        {
            // FLDCW [0100] (037E: IM clear), FLDZ, FLDZ, FDIVP ST(1),ST (0/0 invalid), FNOP
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xD9, 0xEE, 0xD9, 0xEE, 0xDE, 0xF9, 0xD9, 0xD0);
            WriteWord(bus, DataBase, 0x037E);
            cpu.Registers.State.CR0 |= Ne;
            Step(cpu, 4);
            Assert.That(cpu.FloatUnit!.StatusWordWithTop & 0x81, Is.EqualTo(0x81), "IE and ES are set");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)10), "the faulting FDIVP itself completes");
            cpu.ExecuteOne();   // FNOP finds the pending error
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0x0600), "vector 16 handler");
            int sp = 0x30000 + cpu.Registers.SP;
            int ip = bus.Memory[sp] | (bus.Memory[sp + 1] << 8);
            Assert.That(ip, Is.EqualTo(10), "saved IP is the FNOP (a fault)");
        }

        [Test]
        public void Unmasked_error_without_ne_drives_ferr_and_waits_for_ignne()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xD9, 0xEE, 0xD9, 0xEE, 0xDE, 0xF9, 0xD9, 0xD0);
            WriteWord(bus, DataBase, 0x037E);
            X87MathUnit fpu = cpu.FloatUnit!;
            int changes = 0;
            fpu.OnMathErrorLineChanged = asserted => changes++;
            Step(cpu, 4);
            Assert.That(fpu.MathErrorLine, Is.False, "basic arithmetic defers FERR# to the next FP instruction (DS 7.2.14)");

            cpu.ExecuteOne();   // FNOP: FERR# goes active, the CPU waits (no IGNNE#)
            Assert.That(fpu.MathErrorLine, Is.True, "FERR# active");
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)10), "the CPU is frozen before the FNOP");

            fpu.IgnoreNumericError = true;   // the board's port F0h latch drives IGNNE#
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)12), "with IGNNE# the FNOP runs");
        }

        [Test]
        public void Fnclex_clears_ferr()
        {
            // FLDCW, FLDZ, FLDZ, FDIVP, FNCLEX
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xD9, 0xEE, 0xD9, 0xEE, 0xDE, 0xF9, 0xDB, 0xE2);
            WriteWord(bus, DataBase, 0x037E);
            Step(cpu, 5);
            X87MathUnit fpu = cpu.FloatUnit!;
            Assert.That(fpu.MathErrorLine, Is.False);
            Assert.That(fpu.StatusWordWithTop & 0x80FF, Is.Zero, "exceptions, ES and B cleared");
        }

        [Test]
        public void Fnstenv_in_real_mode_writes_the_16_bit_layout()
        {
            // FNINIT, FLD1, FNSTENV [0100] (D9 /6)
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xDB, 0xE3, 0xD9, 0xE8, 0xD9, 0x36, 0x00, 0x01);
            Step(cpu, 3);
            Assert.That(ReadWord(bus, DataBase), Is.EqualTo((ushort)0x037F), "control word");
            Assert.That(ReadWord(bus, DataBase + 2), Is.EqualTo((ushort)0x3800), "status word with TOP = 7");
            Assert.That(ReadWord(bus, DataBase + 4), Is.EqualTo((ushort)0x3FFF), "tag word: physical 7 valid (00), the rest empty (11)");
        }

        [Test]
        public void Without_the_unit_esc_is_skipped()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            Assert.That(cpu.FloatUnit, Is.Null, "the 486 SX by default");
        }

        [Test]
        public void Fitting_a_unit_to_a_386_is_refused()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            Assert.Throws<System.InvalidOperationException>(() => cpu.FitMathUnit(true));
        }

        [Test]
        public void Cpu_reset_keeps_the_unit_and_reinitialises_it()
        {
            (Cpu8086 cpu, _) = MakeCpu(0xD9, 0xE8);
            cpu.ExecuteOne();
            cpu.Reset();
            Assert.That(cpu.FloatUnit, Is.Not.Null);
            Assert.That(cpu.Registers.State.FloatUnit, Is.SameAs(cpu.FloatUnit), "the state's reference is set again");
            Assert.That(cpu.FloatUnit!.TagWord, Is.EqualTo((ushort)0xFFFF));
        }

        // ── Unmasked overflow and underflow with a register destination ─────────
        // i486 Programmer's Reference Manual (1992), 16.2.5.1 and 16.2.5.2: the true result is
        // divided (overflow) or multiplied (underflow) by 2^24576 = a biased exponent 6000h lower
        // or higher, rounded to the precision control's width for the instructions it governs;
        // C1 = 1 when the significand was rounded up; an unmasked underflow is signalled on a
        // tiny result even when exact; FSCALE results still out of range after the bias give the
        // masked round-to-nearest response (signed infinity or zero). ES and B are set, and the
        // fault comes at the next floating-point instruction.
        // Code: FLDCW [0100], FLD m80 [0110], FLD m80 [0120], then the operation.

        [Test]
        public void Unmasked_overflow_in_fmul_writes_the_result_divided_by_2_to_24576()
        {
            // 2^16383 * 2 = 2^16384: biased exponent 7FFF, minus 6000 = 1FFF. Exact.
            // FMULP ST(1),ST then FNOP, which takes the fault (NE = 1).
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xDB, 0x2E, 0x10, 0x01, 0xDB, 0x2E, 0x20, 0x01, 0xDE, 0xC9, 0xD9, 0xD0);
            WriteWord(bus, DataBase, 0x0377);   // OM clear
            WriteExtended(bus, DataBase + 0x10, 0x7FFE, 0x8000000000000000UL);
            WriteExtended(bus, DataBase + 0x20, 0x4000, 0x8000000000000000UL);
            cpu.Registers.State.CR0 |= Ne;
            Step(cpu, 4);
            X87MathUnit fpu = cpu.FloatUnit!;
            AssertStack(fpu, 0, 0x1FFF, 0x8000000000000000UL);
            Assert.That(fpu.StatusWordWithTop & 0x82FF, Is.EqualTo(0x8088), "OE, ES and B; no PE, C1 = 0 (exact)");
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0x0600), "the next FP instruction raises vector 16");
        }

        [Test]
        public void Unmasked_overflow_rounded_up_sets_c1()
        {
            // (2 - 2^-63) * 2^16383 * 1.5 = (1.5 - 0.75 * 2^-63) * 2^16384; rounded up (RC = 10)
            // the significand becomes C000000000000000. Exponent 7FFF - 6000 = 1FFF.
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xDB, 0x2E, 0x10, 0x01, 0xDB, 0x2E, 0x20, 0x01, 0xDE, 0xC9);
            WriteWord(bus, DataBase, 0x0B77);   // OM clear, round up
            WriteExtended(bus, DataBase + 0x10, 0x7FFE, 0xFFFFFFFFFFFFFFFFUL);
            WriteExtended(bus, DataBase + 0x20, 0x3FFF, 0xC000000000000000UL);
            Step(cpu, 4);
            X87MathUnit fpu = cpu.FloatUnit!;
            AssertStack(fpu, 0, 0x1FFF, 0xC000000000000000UL);
            Assert.That(fpu.StatusWordWithTop & 0x82FF, Is.EqualTo(0x82A8), "OE, PE, ES, B and C1 (rounded up)");
        }

        [Test]
        public void Unmasked_overflow_rounds_to_the_precision_control()
        {
            // PC = 00 (24 bits): (2^64 - 1) * 2^(16383 - 63) * 2 rounds to nearest up to 2^16385:
            // biased 8000, minus 6000 = 2000, significand 8000000000000000, C1 = 1.
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xDB, 0x2E, 0x10, 0x01, 0xDB, 0x2E, 0x20, 0x01, 0xDE, 0xC9);
            WriteWord(bus, DataBase, 0x0077);   // OM clear, PC 24 bits
            WriteExtended(bus, DataBase + 0x10, 0x7FFE, 0xFFFFFFFFFFFFFFFFUL);
            WriteExtended(bus, DataBase + 0x20, 0x4000, 0x8000000000000000UL);
            Step(cpu, 4);
            X87MathUnit fpu = cpu.FloatUnit!;
            AssertStack(fpu, 0, 0x2000, 0x8000000000000000UL);
            Assert.That(fpu.StatusWordWithTop & 0x02FF, Is.EqualTo(0x02A8), "OE, PE, ES and C1");
        }

        [Test]
        public void Unmasked_underflow_is_signalled_on_an_exact_tiny_result()
        {
            // 2^-16382 * 0.5 = 2^-16383: tiny but exact. Masked it would be a denormal with no
            // UE; unmasked UE is raised and the result is 2^-16383 * 2^24576: biased 0 + 6000.
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xDB, 0x2E, 0x10, 0x01, 0xDB, 0x2E, 0x20, 0x01, 0xDE, 0xC9);
            WriteWord(bus, DataBase, 0x036F);   // UM clear
            WriteExtended(bus, DataBase + 0x10, 0x0001, 0x8000000000000000UL);
            WriteExtended(bus, DataBase + 0x20, 0x3FFE, 0x8000000000000000UL);
            Step(cpu, 4);
            X87MathUnit fpu = cpu.FloatUnit!;
            AssertStack(fpu, 0, 0x6000, 0x8000000000000000UL);
            Assert.That(fpu.StatusWordWithTop & 0x82FF, Is.EqualTo(0x8090), "UE, ES and B; no PE");
        }

        [Test]
        public void Masked_underflow_of_an_exact_tiny_result_raises_nothing()
        {
            // The same product with UE masked: the denormal 2^-16383 and no flag (tiny AND
            // inexact is needed, 16.2.5.2).
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xDB, 0x2E, 0x10, 0x01, 0xDB, 0x2E, 0x20, 0x01, 0xDE, 0xC9);
            WriteWord(bus, DataBase, 0x037F);
            WriteExtended(bus, DataBase + 0x10, 0x0001, 0x8000000000000000UL);
            WriteExtended(bus, DataBase + 0x20, 0x3FFE, 0x8000000000000000UL);
            Step(cpu, 4);
            X87MathUnit fpu = cpu.FloatUnit!;
            AssertStack(fpu, 0, 0x0000, 0x4000000000000000UL);
            Assert.That(fpu.StatusWordWithTop & 0x80FF, Is.Zero);
        }

        [TestCase(40000, (ushort)0x7C3F, 0x8000000000000000UL, 0x88, TestName = "Fscale_unmasked_overflow_is_biased")]
        [TestCase(50000, (ushort)0x7FFF, 0x8000000000000000UL, 0xA8, TestName = "Fscale_overflow_past_the_bias_gives_infinity")]
        [TestCase(-20000, (ushort)0x51DF, 0x8000000000000000UL, 0x90, TestName = "Fscale_unmasked_underflow_is_biased")]
        [TestCase(-50000, (ushort)0x0000, 0x0000000000000000UL, 0xB0, TestName = "Fscale_underflow_past_the_bias_gives_zero")]
        public void Fscale_unmasked_range_response(int power, ushort signExp, ulong significand, int exceptionsAndEs)
        {
            // FLDCW [0100] (0367: OM and UM clear), FILD m32 [0110], FLD1, FSCALE.
            // 1.0 * 2^40000: biased 3FFF + 40000 = DC3F, minus 6000 = 7C3F. 2^50000: 1034F minus
            // 6000 = A34F, still too large. 2^-20000: -3617 + 6000 = 51DF. 2^-50000 still tiny.
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xDB, 0x06, 0x10, 0x01, 0xD9, 0xE8, 0xD9, 0xFD);
            WriteWord(bus, DataBase, 0x0367);
            WriteDword(bus, DataBase + 0x10, (uint)power);
            Step(cpu, 4);
            X87MathUnit fpu = cpu.FloatUnit!;
            AssertStack(fpu, 0, signExp, significand);
            Assert.That(fpu.StatusWordWithTop & 0xFF, Is.EqualTo(exceptionsAndEs));
        }

        [Test]
        public void Fyl2x_unmasked_overflow_is_biased()
        {
            // FYL2X: ST(1) * log2(ST(0)) = 2^16383 * log2(4) = 2^16384, biased 7FFF - 6000 = 1FFF.
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xDB, 0x2E, 0x10, 0x01, 0xDB, 0x2E, 0x20, 0x01, 0xD9, 0xF1);
            WriteWord(bus, DataBase, 0x0377);
            WriteExtended(bus, DataBase + 0x10, 0x7FFE, 0x8000000000000000UL);
            WriteExtended(bus, DataBase + 0x20, 0x4001, 0x8000000000000000UL);
            Step(cpu, 4);
            X87MathUnit fpu = cpu.FloatUnit!;
            AssertStack(fpu, 0, 0x1FFF, 0x8000000000000000UL);
            Assert.That(fpu.StatusWordWithTop & 0xFF, Is.EqualTo(0x88), "OE and ES, exact");
        }

        [Test]
        public void Fprem_unmasked_underflow_biases_a_tiny_remainder()
        {
            // 2^-16381 rem 1.5 * 2^-16382 = 0.5 * 2^-16382 = 2^-16383: tiny and exact. FPREM
            // lists U; unmasked, biased 0 + 6000. Quotient 1: C1 = 1.
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xD9, 0x2E, 0x00, 0x01, 0xDB, 0x2E, 0x10, 0x01, 0xDB, 0x2E, 0x20, 0x01, 0xD9, 0xF8);
            WriteWord(bus, DataBase, 0x036F);
            WriteExtended(bus, DataBase + 0x10, 0x0001, 0xC000000000000000UL);
            WriteExtended(bus, DataBase + 0x20, 0x0002, 0x8000000000000000UL);
            Step(cpu, 4);
            X87MathUnit fpu = cpu.FloatUnit!;
            AssertStack(fpu, 0, 0x6000, 0x8000000000000000UL);
            Assert.That(fpu.StatusWordWithTop & 0x47FF, Is.EqualTo(0x0290), "UE, ES, C1; C2 = 0 complete");
        }

        [Test]
        public void Fprem_partial_pass_reduces_by_32_plus_d_mod_32()
        {
            // ST(0) = 2^100, ST(1) = 3: D = 99, so N = 32 + (99 mod 32) = 35. The pass keeps
            // 2^98 mod (3 * 2^62) = 2^62 in units of 2^(100 - 35 - 63): the partial remainder is
            // 2^64 (403F 8000...). N = 63 would leave 2^36 instead. C2 = 1 (incomplete).
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0xDB, 0x2E, 0x10, 0x01, 0xDB, 0x2E, 0x20, 0x01, 0xD9, 0xF8);
            WriteExtended(bus, DataBase + 0x10, 0x4000, 0xC000000000000000UL);
            WriteExtended(bus, DataBase + 0x20, 0x4063, 0x8000000000000000UL);
            Step(cpu, 3);
            X87MathUnit fpu = cpu.FloatUnit!;
            AssertStack(fpu, 0, 0x403F, 0x8000000000000000UL);
            Assert.That(fpu.StatusWordWithTop & 0x0400, Is.EqualTo(0x0400), "C2: reduction incomplete");
        }

        private static void AssertStack(X87MathUnit fpu, int i, ushort signExp, ulong significand)
        {
            Float80 v = fpu.ReadStack(i);
            Assert.That(v.SignExp.ToString("X4") + " " + v.Significand.ToString("X16"), Is.EqualTo(signExp.ToString("X4") + " " + significand.ToString("X16")));
        }

        private static void WriteExtended(TestBus bus, int address, ushort signExp, ulong significand)
        {
            WriteDword(bus, address, (uint)significand);
            WriteDword(bus, address + 4, (uint)(significand >> 32));
            WriteWord(bus, address + 8, signExp);
        }

        private static void Step(Cpu8086 cpu, int count)
        {
            for (int i = 0; i < count; i++)
            {
                cpu.ExecuteOne();
            }
        }

        private static void AssertExtended(TestBus bus, int address, ushort signExp, ulong significand)
        {
            ulong low = ReadDword(bus, address) | ((ulong)ReadDword(bus, address + 4) << 32);
            ushort high = ReadWord(bus, address + 8);
            Assert.That(high.ToString("X4") + " " + low.ToString("X16"), Is.EqualTo(signExp.ToString("X4") + " " + significand.ToString("X16")));
        }

        private static ushort ReadWord(TestBus bus, int address)
        {
            return (ushort)(bus.Memory[address] | (bus.Memory[address + 1] << 8));
        }

        private static uint ReadDword(TestBus bus, int address)
        {
            return (uint)(ReadWord(bus, address) | (ReadWord(bus, address + 2) << 16));
        }

        private static void WriteWord(TestBus bus, int address, ushort value)
        {
            bus.Memory[address] = (byte)value;
            bus.Memory[address + 1] = (byte)(value >> 8);
        }

        private static void WriteDword(TestBus bus, int address, uint value)
        {
            WriteWord(bus, address, (ushort)value);
            WriteWord(bus, address + 2, (ushort)(value >> 16));
        }

        // A real-mode 486 DX with code at 1000:0000, DS = 2000, SS:SP = 3000:0100 and vector 16
        // pointing at 0600:0000.
        private static (Cpu8086 cpu, TestBus bus) MakeCpu(params byte[] code)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.FitMathUnit(true);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 1, 0x1000);
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 3, 0x2000);
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 2, 0x3000);
            cpu.Registers.State.InterruptInhibit = false;
            bus.Memory[16 * 4] = 0x00;
            bus.Memory[16 * 4 + 1] = 0x00;
            bus.Memory[16 * 4 + 2] = 0x00;
            bus.Memory[16 * 4 + 3] = 0x06;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }
    }
}
