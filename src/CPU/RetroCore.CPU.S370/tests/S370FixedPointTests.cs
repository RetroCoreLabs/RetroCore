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
    /// Subtract, logical arithmetic, compare, AND/OR, absolute value, multiply, divide, shifts,
    /// load/store multiple, index branches, TM, SPM, MVN, MVZ and TR (GA22-7000-4 pages 117-145).
    /// </summary>
    [TestFixture]
    public class S370FixedPointTests
    {
        /// <summary>The CPU under test.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp() => (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);

        /// <summary>Place an instruction at 0x100 and run it.</summary>
        /// <param name="bytes">The instruction bytes.</param>
        private void Run(params byte[] bytes)
        {
            S370TestFixture.Load(_mem, 0x100, bytes);
            R.PC = 0x100;
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(1));
        }

        [Test]
        public void SR_of_a_register_with_itself_is_zero()
        {
            R.SetGeneral(1, 0x12345678);
            Run(0x1B, 0x11);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void SR_maximum_negative_minus_maximum_negative_is_zero_without_overflow()
        {
            R.SetGeneral(1, 0x80000000);
            R.SetGeneral(2, 0x80000000);
            Run(0x1B, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void SR_zero_minus_maximum_negative_overflows()
        {
            R.SetGeneral(1, 0);
            R.SetGeneral(2, 0x80000000);
            Run(0x1B, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void SH_subtracts_a_sign_extended_halfword()
        {
            S370TestFixture.Load(_mem, 0x400, 0xFF, 0xFF);
            R.SetGeneral(1, 5);
            Run(0x4B, 0x10, 0x04, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(6u));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        [TestCase(1u, 2u, 3u, 1)]
        [TestCase(0u, 0u, 0u, 0)]
        [TestCase(0xFFFFFFFFu, 1u, 0u, 2)]
        [TestCase(0xFFFFFFFFu, 2u, 1u, 3)]
        public void ALR_condition_code_is_carry_and_nonzero(uint a, uint b, uint sum, int cc)
        {
            R.SetGeneral(1, a);
            R.SetGeneral(2, b);
            Run(0x1E, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(sum));
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [TestCase(5u, 5u, 0u, 2)]
        [TestCase(5u, 3u, 2u, 3)]
        [TestCase(3u, 5u, 0xFFFFFFFEu, 1)]
        [TestCase(0u, 0u, 0u, 2)]
        public void SLR_condition_code(uint a, uint b, uint diff, int cc)
        {
            R.SetGeneral(1, a);
            R.SetGeneral(2, b);
            Run(0x1F, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(diff));
            Assert.That(R.ConditionCode, Is.EqualTo(cc), "zero difference always carries");
        }

        [TestCase(1u, 1u, 0)]
        [TestCase(0xFFFFFFFFu, 1u, 1)]
        [TestCase(1u, 0xFFFFFFFFu, 2)]
        public void CR_is_signed(uint a, uint b, int cc)
        {
            R.SetGeneral(1, a);
            R.SetGeneral(2, b);
            Run(0x19, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [TestCase(0xFFFFFFFFu, 1u, 2)]
        [TestCase(1u, 0xFFFFFFFFu, 1)]
        public void CLR_is_unsigned(uint a, uint b, int cc)
        {
            R.SetGeneral(1, a);
            R.SetGeneral(2, b);
            Run(0x15, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [Test]
        public void CLC_stops_at_first_difference_and_CLI_compares_unsigned()
        {
            S370TestFixture.Load(_mem, 0x400, 0x01, 0x80, 0x00);
            S370TestFixture.Load(_mem, 0x500, 0x01, 0x7F, 0xFF);
            Run(0xD5, 0x02, 0x04, 0x00, 0x05, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "0x80 > 0x7F decides; the later 0x00 < 0xFF is not looked at");
            Run(0x95, 0x81, 0x04, 0x01);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void CLM_compares_selected_bytes()
        {
            S370TestFixture.Load(_mem, 0x400, 0x22, 0x45);
            R.SetGeneral(1, 0x11223344);
            Run(0xBD, 0x16, 0x04, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(1), "bytes 22 33 against 22 45: first low");
        }

        [Test]
        public void C_and_CH_compare_with_storage()
        {
            S370TestFixture.Load(_mem, 0x400, 0x80, 0x00, 0x00, 0x00, 0xFF, 0xFF);
            R.SetGeneral(1, 0);
            Run(0x59, 0x10, 0x04, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Run(0x49, 0x10, 0x04, 0x04);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "0 > -1");
        }

        [Test]
        public void NR_OR_NI_OI_NC_OC()
        {
            R.SetGeneral(1, 0xF0F0F0F0);
            R.SetGeneral(2, 0x0F0F0F0F);
            Run(0x14, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Run(0x16, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x0F0F0F0Fu));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            _mem[0x400] = 0x5A;
            Run(0x94, 0x0F, 0x04, 0x00);
            Assert.That(_mem[0x400], Is.EqualTo(0x0A));
            Run(0x96, 0x80, 0x04, 0x00);
            Assert.That(_mem[0x400], Is.EqualTo(0x8A));
            S370TestFixture.Load(_mem, 0x410, 0xFF, 0x0F);
            S370TestFixture.Load(_mem, 0x420, 0x3C, 0xF0);
            Run(0xD4, 0x01, 0x04, 0x10, 0x04, 0x20);
            Assert.That(_mem[0x410], Is.EqualTo(0x3C));
            Assert.That(_mem[0x411], Is.EqualTo(0x00));
            Run(0xD6, 0x01, 0x04, 0x10, 0x04, 0x20);
            Assert.That(_mem[0x411], Is.EqualTo(0xF0));
        }

        [Test]
        public void LPR_and_LNR()
        {
            R.SetGeneral(2, 0xFFFFFFFB);
            Run(0x10, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(5u));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Run(0x11, 0x31);
            Assert.That(R.GetGeneral(3), Is.EqualTo(0xFFFFFFFBu));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            R.SetGeneral(2, 0x80000000);
            Run(0x10, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x80000000u));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void MR_uses_the_odd_register_and_fills_the_pair()
        {
            R.SetGeneral(2, 0xDEAD);
            R.SetGeneral(3, 0xFFFFFFFE);
            R.SetGeneral(5, 0x40000000);
            Run(0x1C, 0x25);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0xFFFFFFFFu), "-2 * 2^30 = -2^31, high word all ones");
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x80000000u));
        }

        [Test]
        public void MR_with_odd_R1_is_a_specification_exception()
        {
            Run(0x1C, 0x35);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void MH_keeps_the_low_32_bits()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x10);
            R.SetGeneral(1, 0x10000001);
            Run(0x4C, 0x10, 0x04, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00000010u));
        }

        [Test]
        public void DR_remainder_has_the_dividend_sign()
        {
            R.SetGeneral(2, 0xFFFFFFFF);
            R.SetGeneral(3, unchecked((uint)-7));
            R.SetGeneral(4, 2);
            Run(0x1D, 0x24);
            Assert.That((int)R.GetGeneral(2), Is.EqualTo(-1), "remainder");
            Assert.That((int)R.GetGeneral(3), Is.EqualTo(-3), "quotient");
        }

        [Test]
        public void DR_by_zero_is_a_divide_exception_and_leaves_the_dividend()
        {
            R.SetGeneral(2, 0);
            R.SetGeneral(3, 100);
            R.SetGeneral(4, 0);
            Run(0x1D, 0x24);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.FixedPointDivide));
            Assert.That(R.GetGeneral(3), Is.EqualTo(100u));
        }

        [Test]
        public void DR_quotient_too_big_is_a_divide_exception()
        {
            R.SetGeneral(2, 1);
            R.SetGeneral(3, 0);
            R.SetGeneral(4, 1);
            Run(0x1D, 0x24);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.FixedPointDivide));
        }

        [Test]
        public void Shift_amount_is_the_low_six_bits_of_the_address()
        {
            R.SetGeneral(1, 1);
            R.SetGeneral(2, 0x44);
            Run(0x89, 0x10, 0x20, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x10u), "0x44 & 63 = 4");
        }

        [Test]
        public void SRL_and_SLL_by_32_or_more_clear_the_register()
        {
            R.SetGeneral(1, 0xFFFFFFFF);
            Run(0x88, 0x10, 0x00, 0x20);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
        }

        [Test]
        public void SRA_rounds_down_minus_5_to_minus_3()
        {
            R.SetGeneral(1, unchecked((uint)-5));
            Run(0x8A, 0x10, 0x00, 0x01);
            Assert.That((int)R.GetGeneral(1), Is.EqualTo(-3));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void SLA_overflow_keeps_the_sign()
        {
            R.SetGeneral(1, 0x40000000);
            Run(0x8B, 0x10, 0x00, 0x01);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u), "the 1 leaves bit 1, sign stays 0");
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void SLA_of_a_negative_number_shifted_fully_gives_minus_2_to_the_31()
        {
            R.SetGeneral(1, 0xFFFFFFFF);
            Run(0x8B, 0x10, 0x00, 0x1F);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x80000000u));
            Assert.That(R.ConditionCode, Is.EqualTo(1), "31 shifts move out only ones, like the sign: no overflow (a 32nd would move out a zero)");
        }

        [Test]
        public void SLDL_and_SRDA_work_on_the_pair()
        {
            R.SetGeneral(2, 0x00000001);
            R.SetGeneral(3, 0x80000000);
            Run(0x8D, 0x20, 0x00, 0x01);
            Assert.That(R.GetGeneral(2), Is.EqualTo(3u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0u));
            R.SetGeneral(2, 0x80000000);
            R.SetGeneral(3, 0);
            Run(0x8E, 0x20, 0x00, 0x20);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0xFFFFFFFFu));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x80000000u));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void SRDL_with_odd_R1_is_a_specification_exception()
        {
            Run(0x8C, 0x30, 0x00, 0x01);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void STM_and_LM_wrap_from_15_to_0()
        {
            R.SetGeneral(14, 0xE);
            R.SetGeneral(15, 0xF);
            R.SetGeneral(0, 0x0);
            R.SetGeneral(1, 0x1);
            Run(0x90, 0xE1, 0x04, 0x00);
            Assert.That(_mem[0x403], Is.EqualTo(0xE));
            Assert.That(_mem[0x40F], Is.EqualTo(0x1));
            R.SetGeneral(14, 0);
            R.SetGeneral(1, 0);
            Run(0x98, 0xE1, 0x04, 0x00);
            Assert.That(R.GetGeneral(14), Is.EqualTo(0xEu));
            Assert.That(R.GetGeneral(1), Is.EqualTo(1u));
        }

        [Test]
        public void BXLE_loop_counts_with_odd_comparand_R3()
        {
            // R1 = index 0, R3 = 5 is odd: increment and comparand are both register 5 (= 1).
            // BXLE 1,5,0x100 branches while index <= 1, i.e. two branches then falls through.
            R.SetGeneral(1, 0);
            R.SetGeneral(5, 1);
            S370TestFixture.Load(_mem, 0x100, 0x87, 0x15, 0x01, 0x00, 0x0A, 0x00);
            S370TestFixture.Load(_mem, 96, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00); // SVC new PSW: wait
            R.PC = 0x100;
            _cpu.ExecuteMany(10);
            Assert.That(R.GetGeneral(1), Is.EqualTo(2u));
            Assert.That(S370TestFixture.Address(S370TestFixture.ReadPsw(_mem, S370TestFixture.SupervisorCallOldPsw)), Is.EqualTo(0x106u), "fell through to the SVC");
        }

        [Test]
        public void BXH_with_even_R3_uses_the_next_register_as_comparand()
        {
            R.SetGeneral(1, 10);
            R.SetGeneral(4, unchecked((uint)-1));
            R.SetGeneral(5, 5);
            Run(0x86, 0x14, 0x02, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(9u));
            Assert.That(R.PC, Is.EqualTo(0x200u), "9 > 5");
        }

        [TestCase(0x00, 0xFF, 0)]
        [TestCase(0xF0, 0xFF, 1)]
        [TestCase(0xF0, 0xF0, 3)]
        [TestCase(0xAA, 0x00, 0)]
        public void TM_condition_codes(int value, int mask, int cc)
        {
            _mem[0x400] = (byte)value;
            Run(0x91, (byte)mask, 0x04, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [Test]
        public void SPM_sets_CC_and_program_mask_from_bits_2_to_7()
        {
            R.SetGeneral(1, 0x2A000000);
            Run(0x04, 0x10);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.ProgramMask, Is.EqualTo(0xA));
        }

        [Test]
        public void MVN_MVZ_and_TR()
        {
            S370TestFixture.Load(_mem, 0x400, 0xF1, 0xF2);
            S370TestFixture.Load(_mem, 0x410, 0xC7, 0xD8);
            Run(0xD1, 0x01, 0x04, 0x00, 0x04, 0x10);
            Assert.That(_mem[0x400], Is.EqualTo(0xF7));
            Run(0xD3, 0x01, 0x04, 0x00, 0x04, 0x10);
            Assert.That(_mem[0x401], Is.EqualTo(0xD8));
            for (int n = 0; n < 256; n++) _mem[0x800 + n] = (byte)(255 - n);
            S370TestFixture.Load(_mem, 0x420, 0x00, 0x01, 0xFF);
            Run(0xDC, 0x02, 0x04, 0x20, 0x08, 0x00);
            Assert.That(_mem[0x420], Is.EqualTo(0xFF));
            Assert.That(_mem[0x421], Is.EqualTo(0xFE));
            Assert.That(_mem[0x422], Is.EqualTo(0x00));
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }
    }
}
