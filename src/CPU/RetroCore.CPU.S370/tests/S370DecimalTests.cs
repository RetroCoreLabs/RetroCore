//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// Decimal instructions and the zoned/packed conversions (GA22-7000-4 pages 127-155).
    /// Operand 1 is at 0x400, operand 2 at 0x500, both with base 0.
    /// </summary>
    [TestFixture]
    public class S370DecimalTests
    {
        /// <summary>The CPU under test.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp() => (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);

        /// <summary>Run an SS instruction with two lengths: op1 at 0x400, op2 at 0x500.</summary>
        /// <param name="op">Operation code.</param>
        /// <param name="l1">First length in bytes.</param>
        /// <param name="l2">Second length in bytes.</param>
        private void Ss(byte op, int l1, int l2)
        {
            S370TestFixture.Load(_mem, 0x100, op, (byte)(((l1 - 1) << 4) | (l2 - 1)), 0x04, 0x00, 0x05, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
        }

        /// <summary>The bytes at an address.</summary>
        /// <param name="a">Address.</param>
        /// <param name="n">Count.</param>
        /// <returns>Hex text.</returns>
        private string Hex(int a, int n)
        {
            string s = "";
            for (int k = 0; k < n; k++) s += _mem[a + k].ToString("X2");
            return s;
        }

        [Test]
        public void AP_adds_and_uses_preferred_sign()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x12, 0x3F);
            S370TestFixture.Load(_mem, 0x500, 0x98, 0x7A);
            Ss(0xFA, 3, 2);
            Assert.That(Hex(0x400, 3), Is.EqualTo("01110C"), "123 + 987 = 1110, sign F and A read as plus, C written");
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        [Test]
        public void AP_mixed_signs_and_zero_result_is_positive()
        {
            S370TestFixture.Load(_mem, 0x400, 0x12, 0x3D);
            S370TestFixture.Load(_mem, 0x500, 0x12, 0x3C);
            Ss(0xFA, 2, 2);
            Assert.That(Hex(0x400, 2), Is.EqualTo("000C"));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void AP_overflow_keeps_low_digits_and_sets_CC3()
        {
            S370TestFixture.Load(_mem, 0x400, 0x99, 0x9C);
            S370TestFixture.Load(_mem, 0x500, 0x1C);
            Ss(0xFA, 2, 1);
            Assert.That(Hex(0x400, 2), Is.EqualTo("000C"), "999 + 1 loses the carry");
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE), "mask bit 37 off");
        }

        [Test]
        public void AP_overflow_with_mask_is_a_decimal_overflow_interruption()
        {
            R.ProgramMask = 0x4;
            S370TestFixture.Load(_mem, 0x400, 0x9C);
            S370TestFixture.Load(_mem, 0x500, 0x1C);
            Ss(0xFA, 1, 1);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.DecimalOverflow));
        }

        [Test]
        public void AP_invalid_digit_is_a_data_exception_and_changes_nothing()
        {
            S370TestFixture.Load(_mem, 0x400, 0x1A, 0x2C);
            S370TestFixture.Load(_mem, 0x500, 0x1C);
            Ss(0xFA, 2, 1);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            Assert.That(Hex(0x400, 2), Is.EqualTo("1A2C"));
        }

        [Test]
        public void AP_digit_in_sign_position_is_a_data_exception()
        {
            S370TestFixture.Load(_mem, 0x400, 0x12);
            S370TestFixture.Load(_mem, 0x500, 0x1C);
            Ss(0xFA, 1, 1);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
        }

        [Test]
        public void SP_of_a_field_with_itself_clears_it_to_plus_zero()
        {
            S370TestFixture.Load(_mem, 0x400, 0x45, 0x6D);
            S370TestFixture.Load(_mem, 0x100, 0xFB, 0x11, 0x04, 0x00, 0x04, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
            Assert.That(Hex(0x400, 2), Is.EqualTo("000C"));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void ZAP_checks_only_operand_2_and_overflow_zero_keeps_its_sign()
        {
            S370TestFixture.Load(_mem, 0x400, 0xFF);
            S370TestFixture.Load(_mem, 0x500, 0x00, 0x5D);
            Ss(0xF8, 1, 2);
            Assert.That(Hex(0x400, 1), Is.EqualTo("5D"));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            S370TestFixture.Load(_mem, 0x500, 0x10, 0x0D);
            Ss(0xF8, 1, 2);
            Assert.That(Hex(0x400, 1), Is.EqualTo("0D"), "zero after overflow has operand 2's minus sign");
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [TestCase(0x1C, 0x1C, 0)]
        [TestCase(0x0C, 0x0D, 0)]
        [TestCase(0x1D, 0x1C, 1)]
        [TestCase(0x2C, 0x1C, 2)]
        [TestCase(0x2D, 0x1D, 1)]
        public void CP_is_algebraic_and_plus_zero_equals_minus_zero(int a, int b, int cc)
        {
            _mem[0x400] = (byte)a;
            _mem[0x500] = (byte)b;
            Ss(0xF9, 1, 1);
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [Test]
        public void MP_multiplies_and_zero_product_keeps_algebraic_sign()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x00, 0x12, 0x3C);
            S370TestFixture.Load(_mem, 0x500, 0x45, 0x6D);
            Ss(0xFC, 4, 2);
            Assert.That(Hex(0x400, 4), Is.EqualTo("0056088D"), "123 x -456 = -56088");
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x00, 0x00, 0x0C);
            Ss(0xFC, 4, 2);
            Assert.That(Hex(0x400, 4), Is.EqualTo("0000000D"));
        }

        [Test]
        public void MP_without_enough_leading_zeros_is_a_data_exception()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x01, 0x23, 0x4C);
            S370TestFixture.Load(_mem, 0x500, 0x45, 0x6D);
            Ss(0xFC, 4, 2);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
        }

        [Test]
        public void MP_with_L2_not_below_L1_is_a_specification_exception()
        {
            Ss(0xFC, 2, 2);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void DP_quotient_left_remainder_right_with_dividend_sign()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x01, 0x23, 0x4D);
            S370TestFixture.Load(_mem, 0x500, 0x1C);
            Ss(0xFD, 4, 1);
            Assert.That(Hex(0x400, 3), Is.EqualTo("01234D"), "/1: quotient -1234 in the left 3 bytes");
            Assert.That(Hex(0x403, 1), Is.EqualTo("0D"), "remainder 0 keeps the dividend's minus sign");
        }

        [Test]
        public void DP_example_7_digits()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x00, 0x10, 0x0C);
            S370TestFixture.Load(_mem, 0x500, 0x00, 0x7C);
            Ss(0xFD, 4, 2);
            Assert.That(Hex(0x400, 4), Is.EqualTo("014C002C"), "100 / 7 = 14 remainder 2");
        }

        [Test]
        public void DP_by_zero_is_a_decimal_divide_exception()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x10, 0x0C);
            S370TestFixture.Load(_mem, 0x500, 0x0C);
            Ss(0xFD, 3, 1);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.DecimalDivide));
            Assert.That(Hex(0x400, 3), Is.EqualTo("00100C"));
        }

        [Test]
        public void DP_quotient_too_large_is_a_decimal_divide_exception()
        {
            S370TestFixture.Load(_mem, 0x400, 0x12, 0x34, 0x5C);
            S370TestFixture.Load(_mem, 0x500, 0x1C);
            Ss(0xFD, 3, 1);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.DecimalDivide), "no leading zero in the dividend");
        }

        /// <summary>SRP D1(L1,0),shift(0),round with op1 at 0x400.</summary>
        /// <param name="l1">Length in bytes.</param>
        /// <param name="shift">Six-bit shift value.</param>
        /// <param name="round">Rounding digit.</param>
        private void Srp(int l1, int shift, int round)
        {
            S370TestFixture.Load(_mem, 0x100, 0xF0, (byte)(((l1 - 1) << 4) | round), 0x04, 0x00, 0x00, (byte)(shift & 0x3F));
            R.PC = 0x100;
            _cpu.ExecuteOne();
        }

        [Test]
        public void SRP_right_shift_with_rounding()
        {
            S370TestFixture.Load(_mem, 0x400, 0x01, 0x23, 0x45, 0x6C);
            Srp(4, -2, 5);
            Assert.That(Hex(0x400, 4), Is.EqualTo("0001235C"), "123456 shifted right 2 rounded = 1235");
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        [Test]
        public void SRP_left_shift_overflow()
        {
            S370TestFixture.Load(_mem, 0x400, 0x12, 0x3D);
            Srp(2, 1, 0);
            Assert.That(Hex(0x400, 2), Is.EqualTo("230D"));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void SRP_zero_shift_rewrites_the_preferred_sign()
        {
            S370TestFixture.Load(_mem, 0x400, 0x12, 0x3F);
            Srp(2, 0, 0);
            Assert.That(Hex(0x400, 2), Is.EqualTo("123C"));
        }

        [Test]
        public void SRP_invalid_rounding_digit_is_a_data_exception()
        {
            S370TestFixture.Load(_mem, 0x400, 0x12, 0x3C);
            Srp(2, -1, 0xA);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
        }

        [Test]
        public void PACK_and_UNPK_round_trip()
        {
            S370TestFixture.Load(_mem, 0x500, 0xF1, 0xF2, 0xF3, 0xC4);
            Ss(0xF2, 3, 4);
            Assert.That(Hex(0x400, 3), Is.EqualTo("01234C"));
            S370TestFixture.Load(_mem, 0x500, 0x01, 0x23, 0x4C);
            Ss(0xF3, 5, 3);
            Assert.That(Hex(0x400, 5), Is.EqualTo("F0F1F2F3C4"));
        }

        [Test]
        public void PACK_same_address_swaps_the_halves_of_one_byte()
        {
            _mem[0x400] = 0x5A;
            S370TestFixture.Load(_mem, 0x100, 0xF2, 0x00, 0x04, 0x00, 0x04, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
            Assert.That(_mem[0x400], Is.EqualTo(0xA5));
        }

        [Test]
        public void MVO_offsets_by_one_digit_and_keeps_the_sign_digit()
        {
            S370TestFixture.Load(_mem, 0x400, 0x77, 0x88, 0x9C);
            S370TestFixture.Load(_mem, 0x500, 0x12, 0x34);
            Ss(0xF1, 3, 2);
            Assert.That(Hex(0x400, 3), Is.EqualTo("01234C"));
        }

        [Test]
        public void CVD_and_CVB()
        {
            R.SetGeneral(1, unchecked((uint)-1234567));
            S370TestFixture.Load(_mem, 0x100, 0x4E, 0x10, 0x04, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
            Assert.That(Hex(0x400, 8), Is.EqualTo("000000001234567D"));
            S370TestFixture.Load(_mem, 0x100, 0x4F, 0x20, 0x04, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
            Assert.That((int)R.GetGeneral(2), Is.EqualTo(-1234567));
        }

        [Test]
        public void CVB_out_of_range_stores_low_bits_then_fixed_point_divide()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x00, 0x02, 0x14, 0x74, 0x83, 0x64, 0x8C);
            S370TestFixture.Load(_mem, 0x100, 0x4F, 0x20, 0x04, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x80000000u), "2147483648 low 32 bits");
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.FixedPointDivide));
        }

        /// <summary>The pattern "fill, d, d, comma, d, starter, d, point, d, d" (EBCDIC punctuation).</summary>
        private static readonly byte[] Pattern = { 0x40, 0x20, 0x20, 0x6B, 0x20, 0x21, 0x20, 0x4B, 0x20, 0x20 };

        [Test]
        public void ED_suppresses_leading_zeros_and_punctuates()
        {
            S370TestFixture.Load(_mem, 0x400, Pattern);
            S370TestFixture.Load(_mem, 0x500, 0x00, 0x12, 0x34, 0x5C);
            S370TestFixture.Load(_mem, 0x100, 0xDE, 0x09, 0x04, 0x00, 0x05, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
            Assert.That(Hex(0x400, 10), Is.EqualTo("40404040F1F2F34BF4F5"), "    123.45");
            Assert.That(R.ConditionCode, Is.EqualTo(2), "plus sign turned significance off");
        }

        [Test]
        public void ED_zero_value_blanks_up_to_the_significance_starter()
        {
            S370TestFixture.Load(_mem, 0x400, Pattern);
            S370TestFixture.Load(_mem, 0x500, 0x00, 0x00, 0x00, 0x0D);
            S370TestFixture.Load(_mem, 0x100, 0xDE, 0x09, 0x04, 0x00, 0x05, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
            // Traced by the rules of page 151: the starter's own digit (0) is not significant, so
            // it gets the fill; significance turns on after it, so the rest are digits and the point.
            Assert.That(Hex(0x400, 10), Is.EqualTo("404040404040F04BF0F0"), "      0.00");
            Assert.That(R.ConditionCode, Is.EqualTo(0), "all source digits zero");
        }

        [Test]
        public void EDMK_marks_the_first_significant_digit_and_minus_gives_CC1()
        {
            S370TestFixture.Load(_mem, 0x400, Pattern);
            S370TestFixture.Load(_mem, 0x500, 0x00, 0x12, 0x34, 0x5D);
            R.SetGeneral(1, 0xAB000000);
            S370TestFixture.Load(_mem, 0x100, 0xDF, 0x09, 0x04, 0x00, 0x05, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xAB000404u));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }
    }
}
