//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// Hexadecimal floating point (GA22-7000-4 pages 157-170). Every expected value is worked
    /// out by hand from the manual's rules; the working is in each test.
    /// </summary>
    [TestFixture]
    public class S370FloatTests
    {
        /// <summary>The CPU under test.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp() => (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);

        /// <summary>Run an RR instruction.</summary>
        /// <param name="op">Operation code.</param>
        /// <param name="r1">R1.</param>
        /// <param name="r2">R2.</param>
        private void Rr(byte op, int r1, int r2)
        {
            S370TestFixture.Load(_mem, 0x100, op, (byte)((r1 << 4) | r2));
            R.PC = 0x100;
            _cpu.ExecuteOne();
        }

        /// <summary>Run an RX instruction with the operand at 0x400.</summary>
        /// <param name="op">Operation code.</param>
        /// <param name="r1">R1.</param>
        private void Rx(byte op, int r1)
        {
            S370TestFixture.Load(_mem, 0x100, op, (byte)(r1 << 4), 0x04, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
        }

        /// <summary>Set the left half of a register (short operand), right half given.</summary>
        /// <param name="r">Register.</param>
        /// <param name="value">Short value.</param>
        /// <param name="right">Right half.</param>
        private void Short(int r, uint value, uint right = 0) => R.SetFloating(r, ((ulong)value << 32) | right);

        [Test]
        public void AER_one_plus_one()
        {
            Short(0, 0x41100000);
            Short(2, 0x41100000);
            Rr(0x3A, 0, 2);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4120000000000000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        [Test]
        public void SER_uses_the_guard_digit()
        {
            // 1.0 - 0.FFFFFF: aligning 0.FFFFFF one digit right keeps its last F as the guard
            // digit, 1000000 - 0FFFFFF = 0000001, normalized 6 digits left: char 41-6 = 3B.
            // Without a guard digit the answer would be 3C100000.
            Short(0, 0x41100000);
            Short(2, 0x40FFFFFF);
            Rr(0x3B, 0, 2);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x3B100000u));
        }

        [Test]
        public void Short_result_keeps_the_right_half_of_the_register()
        {
            Short(0, 0x41100000, 0xCAFEBABE);
            Short(2, 0x41100000, 0x12345678);
            Rr(0x3A, 0, 2);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x41200000CAFEBABEul));
        }

        [Test]
        public void AER_zero_sum_without_significance_mask_is_true_zero()
        {
            Short(0, 0x41100000, 0x11111111);
            Short(2, 0xC1100000);
            Rr(0x3A, 0, 2);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x0000000011111111ul));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_cpu.LastProgramInterruption, Is.Not.EqualTo(S370ProgramInterruption.Significance));
        }

        [Test]
        public void AER_zero_sum_with_significance_mask_keeps_the_characteristic()
        {
            R.ProgramMask = 0x1;
            Short(0, 0x41100000);
            Short(2, 0xC1100000);
            Rr(0x3A, 0, 2);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x41000000u));
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Significance));
        }

        [Test]
        public void AUR_does_not_normalize()
        {
            Short(0, 0x42001000);
            Short(2, 0x42000100);
            Rr(0x3E, 0, 2);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x42001100u));
        }

        [Test]
        public void AER_exponent_overflow_stores_characteristic_128_less()
        {
            // 0.F x16^63 + 0.F x16^63 = 1.E -> carry, char 128 -> stored 0, fraction 1E0000.
            Short(0, 0x7FF00000);
            Short(2, 0x7FF00000);
            Rr(0x3A, 0, 2);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x001E0000u));
            Assert.That(S370TestFixture.Cc(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw)), Is.EqualTo(2), "condition code in the old PSW");
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.ExponentOverflow));
        }

        [Test]
        public void MER_two_times_three_gives_a_long_product()
        {
            Short(0, 0x41200000, 0xFFFFFFFF);
            Short(2, 0x41300000);
            Rr(0x3C, 0, 2);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4160000000000000ul));
        }

        [Test]
        public void MER_underflow_masked_off_gives_true_zero()
        {
            // 0.1x16^-63 squared: char 1+1-64 = -62, product 0.01, normalized char -63.
            Short(0, 0x01100000);
            Short(2, 0x01100000);
            Rr(0x3C, 0, 2);
            Assert.That(R.GetFloating(0), Is.EqualTo(0ul));
        }

        [Test]
        public void MER_underflow_with_mask_is_128_too_large()
        {
            R.ProgramMask = 0x2;
            Short(0, 0x01100000);
            Short(2, 0x01100000);
            Rr(0x3C, 0, 2);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4110000000000000ul), "-63 + 128 = 65 = 0x41");
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.ExponentUnderflow));
        }

        [Test]
        public void MDR_one_and_a_half_squared()
        {
            R.SetFloating(4, 0x4118000000000000);
            R.SetFloating(6, 0x4118000000000000);
            Rr(0x2C, 4, 6);
            Assert.That(R.GetFloating(4), Is.EqualTo(0x4124000000000000ul));
        }

        [Test]
        public void MXDR_gives_the_exact_28_digit_product()
        {
            // f = 0x10000000000001; f*f = 2^104 + 2^53 + 1 (27 digits); one leading zero digit,
            // so shift left: 1000000000000200000000000010, char 41+41-40-1 = 41.
            R.SetFloating(0, 0x4110000000000001);
            R.SetFloating(6, 0x4110000000000001);
            Rr(0x27, 0, 6);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4110000000000002ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x3300000000000010ul), "low part: same sign, char 41-14 = 33");
        }

        [Test]
        public void DER_one_third_truncates()
        {
            Short(0, 0x41100000);
            Short(2, 0x41300000);
            Rr(0x3D, 0, 2);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x40555555u));
        }

        [Test]
        public void DER_dividend_fraction_not_below_divisor_shifts_right()
        {
            Short(0, 0x41300000);
            Short(2, 0x41100000);
            Rr(0x3D, 0, 2);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x41300000u));
        }

        [Test]
        public void DE_by_zero_fraction_is_suppressed()
        {
            Short(0, 0x41300000, 0x77);
            S370TestFixture.Load(_mem, 0x400, 0x42, 0x00, 0x00, 0x00);
            Rx(0x7D, 0);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.FloatingPointDivide));
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4130000000000077ul));
        }

        [Test]
        public void HER_and_HDR()
        {
            Short(0, 0x41100000);
            Rr(0x34, 2, 0);
            Assert.That((uint)(R.GetFloating(2) >> 32), Is.EqualTo(0x40800000u));
            R.SetFloating(4, 0x4130000000000000);
            Rr(0x24, 6, 4);
            Assert.That(R.GetFloating(6), Is.EqualTo(0x4118000000000000ul));
        }

        [Test]
        public void LRER_rounds_and_carries()
        {
            R.SetFloating(2, 0x4112345688000000);
            Rr(0x35, 0, 2);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x41123457u));
            R.SetFloating(2, 0x41FFFFFF80000000);
            Rr(0x35, 0, 2);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x42100000u), "carry out: shift right, char + 1");
        }

        [Test]
        public void LRDR_rounds_extended_to_long()
        {
            R.SetFloating(4, 0x41123456789ABCDE);
            R.SetFloating(6, 0x3380000000000000);
            Rr(0x25, 0, 4);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x41123456789ABCDFul));
        }

        [Test]
        public void AXR_adds_a_digit_far_down()
        {
            // 1.0 + 16^-12: the 1 lands in fraction digit 13 of the high part.
            R.SetFloating(0, 0x4110000000000000);
            R.SetFloating(2, 0x3300000000000000);
            R.SetFloating(4, 0x3510000000000000);
            R.SetFloating(6, 0);
            Rr(0x36, 0, 4);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4110000000000010ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x3300000000000000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        [TestCase(0x41100000u, 0x41100000u, 0)]
        [TestCase(0x41000000u, 0xC2000000u, 0)]
        [TestCase(0x41100000u, 0x42010000u, 0)]
        [TestCase(0x41100000u, 0x41200000u, 1)]
        [TestCase(0xC1100000u, 0x41100000u, 1)]
        [TestCase(0x41300000u, 0x41200000u, 2)]
        public void CER_compares_algebraically(uint a, uint b, int cc)
        {
            Short(0, a);
            Short(2, b);
            Rr(0x39, 0, 2);
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [Test]
        public void Load_family_signs_and_condition_codes()
        {
            Short(2, 0x41100000, 0x5555);
            Short(0, 0, 0xAAAA);
            Rr(0x33, 0, 2);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xC11000000000AAAAul), "LCER: sign inverted, right half kept");
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Rr(0x31, 4, 2);
            Assert.That((uint)(R.GetFloating(4) >> 32), Is.EqualTo(0xC1100000u));
            R.SetFloating(6, 0x8000000000000000);
            Rr(0x20, 6, 6);
            Assert.That(R.GetFloating(6), Is.EqualTo(0ul), "LPDR of minus zero");
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void LE_and_STE_STD()
        {
            S370TestFixture.Load(_mem, 0x400, 0x41, 0x12, 0x34, 0x56);
            Short(2, 0, 0x99);
            Rx(0x78, 2);
            Assert.That(R.GetFloating(2), Is.EqualTo(0x4112345600000099ul));
            R.SetFloating(4, 0x0123456789ABCDEF);
            Rx(0x60, 4);
            Assert.That(_mem[0x400], Is.EqualTo(0x01));
            Assert.That(_mem[0x407], Is.EqualTo(0xEF));
        }

        [TestCase(0x3A, 1, 2)]
        [TestCase(0x3A, 0, 8)]
        [TestCase(0x36, 2, 0)]
        [TestCase(0x26, 0, 6)]
        [TestCase(0x25, 0, 2)]
        public void Bad_register_numbers_are_specification_exceptions(int op, int r1, int r2)
        {
            Rr((byte)op, r1, r2);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }
    }
}
