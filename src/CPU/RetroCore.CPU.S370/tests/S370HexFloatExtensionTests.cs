//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.SystemBus;
using NUnit.Framework;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// The hexadecimal floating-point extension group (<see cref="S370Facility.HexFloatExtension"/>).
    /// Every expected value is worked out by hand from SA22-7832-13 chapter 18 (and chapter 9
    /// for the sign and zero loads); the working is in each test. Notation: a short number
    /// is sign+characteristic byte then six fraction digits, so 41100000 is +0.1 x 16^1 = 1.0.
    /// </summary>
    [TestFixture]
    public class S370HexFloatExtensionTests
    {
        /// <summary>The CPU under test, with the group on.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp() => (_cpu, _mem) = Create(S370ModelProfile.Resolve(S370Model.System370).With(S370Facility.HexFloatExtension));

        // ---------------------------------------------------------------- the setting

        [TestCase(new byte[] { 0xB2, 0x45, 0x00, 0x02 }, TestName = "Group_off_SQER_is_an_operation_exception")]
        [TestCase(new byte[] { 0xB3, 0x2E, 0x00, 0x24 }, TestName = "Group_off_MAER_is_an_operation_exception")]
        [TestCase(new byte[] { 0xED, 0x00, 0x04, 0x00, 0x00, 0x3B }, TestName = "Group_off_MY_is_an_operation_exception")]
        [TestCase(new byte[] { 0xB3, 0x74, 0x00, 0x00 }, TestName = "Group_off_LZER_is_an_operation_exception")]
        public void Group_off_is_an_operation_exception(byte[] code)
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            cpu.Registers.SetFloating(0, 0x4110000000000000ul);
            S370TestFixture.Load(mem, 0x100, code);
            cpu.Registers.PC = 0x100;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
            Assert.That(cpu.Registers.GetFloating(0), Is.EqualTo(0x4110000000000000ul));
        }

        [Test]
        public void No_hex_float_extension_row_stops_the_CPU()
        {
            S370OpcodeEntry[] rows = S370Opcodes.Extensions();
            for (int k = 0; k < rows.Length; k++)
            {
                if (rows[k].Facility != S370Facility.HexFloatExtension) continue;
                Assert.That(rows[k].Handler, Is.Not.EqualTo((S370OpHandler)S370Handlers.NotModeled), rows[k].Mnemonic);
            }
        }

        // ---------------------------------------------------------------- registers

        [Test]
        public void An_AFP_register_is_a_data_exception_with_DXC_1()
        {
            // Only 0, 2, 4, 6 exist; register 1 is an additional floating-point register.
            // The code is stored at 147 in EC mode (PSW bit 12), see S370Cpu.DataException.cs.
            R.PswBit12 = true;
            Run(0xB2, 0x45, 0x00, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            Assert.That(_mem[147], Is.EqualTo(1));
        }

        [Test]
        public void An_extended_operand_in_register_2_is_a_specification_exception()
        {
            R.SetFloating(0, 0x4110000000000000ul);
            Run(0xB3, 0x62, 0x00, 0x20); // LTXR 2,0
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ---------------------------------------------------------------- square root

        [Test]
        public void SQER_of_four_is_two()
        {
            // 41400000: characteristic 41 is odd, so the fraction is shifted right one digit
            // (0.04 hex = 1/64) and the result characteristic is (65 + 65) / 2 = 65. The root
            // of 1/64 is 1/8 = 0.2 hex: 41200000.
            Short(2, 0x41400000);
            Short(0, 0, 0xCAFEBABE);
            Run(0xB2, 0x45, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x41200000CAFEBABEul), "short result keeps the right half");
        }

        [Test]
        public void SQER_of_two_rounds_on_the_guard_digit()
        {
            // root 2 = 1.6A09E6 6... hex. Seven digits 16A09E6, plus 8 in the guard digit
            // = 16A09EE, guard dropped: 16A09E.
            Short(2, 0x41200000);
            Run(0xB2, 0x45, 0x00, 0x02);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x4116A09Eu));
        }

        [Test]
        public void SQDR_of_two_rounds_up_the_last_digit()
        {
            // root 2 = 1.6A09E667F3BCC 9 08... hex (the SHA-512 constant H0 is its fraction
            // 6A09E667F3BCC908). Fifteen digits ...BCC9; 9 + 8 carries: ...BCD.
            // Truncation would give 4116A09E667F3BCC.
            R.SetFloating(2, 0x4120000000000000ul);
            Run(0xB2, 0x44, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4116A09E667F3BCDul));
        }

        [Test]
        public void SQXR_of_two_gives_the_28_digit_root()
        {
            // The high part holds digits 1-14 (16A09E667F3BCC) exactly; the low part starts
            // with digits 15-16 (90) and has characteristic 41 - 14 = 33.
            R.SetFloating(4, 0x4120000000000000ul);
            R.SetFloating(6, 0x3300000000000000ul);
            Run(0xB3, 0x36, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4116A09E667F3BCCul));
            Assert.That(R.GetFloating(2) >> 48, Is.EqualTo(0x3390ul));
        }

        [Test]
        public void SQXR_of_four_is_exactly_two()
        {
            R.SetFloating(4, 0x4140000000000000ul);
            R.SetFloating(6, 0x3300000000000000ul);
            Run(0xB3, 0x36, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4120000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x3300000000000000ul));
        }

        [Test]
        public void SQER_normalizes_an_unnormalized_operand()
        {
            // 42004000 = 0.004 x 16^2 = 0.25, normalized 40400000 (even characteristic 64):
            // result characteristic (64 + 64) / 2 = 64, root 0.5 = 0.8 hex: 40800000.
            Short(2, 0x42004000);
            Run(0xB2, 0x45, 0x00, 0x02);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x40800000u));
        }

        [Test]
        public void SQER_of_a_negative_number_is_suppressed()
        {
            Short(2, 0xC1400000);
            Short(0, 0x11111111);
            Run(0xB2, 0x45, 0x00, 0x02);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.SquareRoot));
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x11111111u));
        }

        [Test]
        public void SQER_of_a_minus_zero_fraction_is_a_positive_true_zero()
        {
            Short(2, 0xC5000000);
            Short(0, 0x11111111);
            Run(0xB2, 0x45, 0x00, 0x02);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0u));
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
        }

        [Test]
        public void SQE_and_SQD_read_storage_at_any_address()
        {
            Word(0x401, 0x41400000);
            Run(0xED, 0x00, 0x04, 0x01, 0x00, 0x34); // SQE 0,X'401'
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x41200000u));
            Word(0x501, 0x41200000);
            Word(0x505, 0x00000000);
            Run(0xED, 0x20, 0x05, 0x01, 0x00, 0x35); // SQD 2,X'501'
            Assert.That(R.GetFloating(2), Is.EqualTo(0x4116A09E667F3BCDul));
        }

        // ---------------------------------------------------------------- multiply and add / subtract

        [Test]
        public void MAER_and_MSER()
        {
            // 2 x 3 + 1 = 7 and 2 x 3 - 1 = 5. MAER R1,R3,R2 = B32E, R1 in bits 16-19.
            Short(0, 0x41100000, 0xCAFEBABE);
            Short(2, 0x41200000);
            Short(4, 0x41300000);
            Run(0xB3, 0x2E, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x41700000CAFEBABEul));
            Short(0, 0x41100000);
            Run(0xB3, 0x2F, 0x00, 0x24);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x41500000u));
        }

        [Test]
        public void MSDR_keeps_the_whole_product()
        {
            // op3 = op2 = 1 + 16^-13 (fraction 10000000000001). The exact product is
            // 1 + 2*16^-13 + 16^-26; subtracting op1 = 1 + 2*16^-13 leaves 16^-26 = 0.1 x 16^-25,
            // characteristic 64 - 25 = 39 = X'27'. MULTIPLY then SUBTRACT would lose 16^-26
            // when the product is truncated to 14 digits and give zero.
            R.SetFloating(0, 0x4110000000000002ul);
            R.SetFloating(2, 0x4110000000000001ul);
            R.SetFloating(4, 0x4110000000000001ul);
            Run(0xB3, 0x3F, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x2710000000000000ul));
        }

        [Test]
        public void MADR_normalizes_and_truncates()
        {
            // 1.8 hex x 1.8 hex = 2.4 hex; plus 0.0000000000000F hex x 16 (op1 = 4000...0F, so
            // value F x 16^-14): 2.4 + 0.0000000000000F = 2.4000000000000F, 15 digits; truncated
            // to 14: 41 24000000000000.
            R.SetFloating(0, 0x400000000000000Ful);
            R.SetFloating(2, 0x4118000000000000ul);
            R.SetFloating(4, 0x4118000000000000ul);
            Run(0xB3, 0x3E, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4124000000000000ul));
        }

        [Test]
        public void MAER_zero_result_is_a_positive_true_zero_with_no_significance_exception()
        {
            R.ProgramMask = 0x1;
            Short(0, 0x41100000);
            Short(2, 0x41100000);
            Short(4, 0x41100000);
            Run(0xB3, 0x2F, 0x00, 0x24); // 1 x 1 - 1
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0u));
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
        }

        [Test]
        public void MAER_with_a_zero_product_gives_the_normalized_addend()
        {
            // 0 x 5 + 0.01 x 16^2 = 1.0 normalized: 41100000.
            Short(0, 0x42010000);
            Short(2, 0x00000000);
            Short(4, 0x41500000);
            Run(0xB3, 0x2E, 0x00, 0x24);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x41100000u));
        }

        [Test]
        public void MAER_underflow_masked_is_a_true_zero_and_unmasked_interrupts()
        {
            // 20100000 = 16^-33; squared 16^-66 = 0.1 x 16^-65: characteristic -1.
            Short(0, 0);
            Short(2, 0x20100000);
            Short(4, 0x20100000);
            Run(0xB3, 0x2E, 0x00, 0x24);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0u));
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));

            R.ProgramMask = 0x2;
            Short(0, 0);
            Run(0xB3, 0x2E, 0x00, 0x24);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x7F100000u), "characteristic -1 + 128");
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.ExponentUnderflow));
        }

        [Test]
        public void MAER_overflow_stores_the_wrapped_characteristic_and_interrupts()
        {
            // 61100000 = 16^32; squared 16^64 = 0.1 x 16^65: characteristic 129, stored 1.
            Short(0, 0);
            Short(2, 0x61100000);
            Short(4, 0x61100000);
            Run(0xB3, 0x2E, 0x00, 0x24);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x01100000u));
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.ExponentOverflow));
        }

        [Test]
        public void MAE_and_MSD_take_the_second_operand_from_storage()
        {
            // MAE R1,R3,D2(X2,B2) = ED (R3,X2) (B2,D2) (R1,0) 2E.
            Short(0, 0x41100000);
            Short(2, 0x41200000);
            Word(0x400, 0x41300000);
            Run(0xED, 0x20, 0x04, 0x00, 0x00, 0x2E);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x41700000u));

            R.SetFloating(4, 0x4110000000000000ul);
            R.SetFloating(2, 0x4120000000000000ul);
            Word(0x500, 0x41300000);
            Word(0x504, 0x00000000);
            Run(0xED, 0x20, 0x05, 0x00, 0x40, 0x3F); // MSD 4,2,X'500'
            Assert.That(R.GetFloating(4), Is.EqualTo(0x4150000000000000ul));
        }

        // ---------------------------------------------------------------- multiply, short product

        [Test]
        public void MEER_truncates_to_six_digits()
        {
            // 41FFFFFF squared: FFFFFF x FFFFFF = FFFFFE000001; the top digit is not zero, so
            // the characteristic is 65 + 65 - 64 = 66 and six digits FFFFFE are kept.
            Short(0, 0x41FFFFFF, 0x12345678);
            Short(2, 0x41FFFFFF);
            Run(0xB3, 0x37, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x42FFFFFE12345678ul));
        }

        [Test]
        public void MEE_multiplies_by_a_storage_word()
        {
            Short(0, 0x41200000);
            Word(0x400, 0x41300000);
            Run(0xED, 0x00, 0x04, 0x00, 0x00, 0x37);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x41600000u));
        }

        // ---------------------------------------------------------------- unnormalized multiply

        [Test]
        public void MYR_keeps_leading_zeros()
        {
            // 2 x 3 with unnormalized fractions 00000000000002 and 00000000000003: 28-digit
            // product ...06, characteristic 41 + 43 - 40 = 44; low part 44 - 14 = 36.
            R.SetFloating(2, 0x4100000000000002ul);
            R.SetFloating(4, 0x4300000000000003ul);
            Run(0xB3, 0x3B, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4400000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x3600000000000006ul));
        }

        [Test]
        public void MYR_wraps_the_characteristic_and_keeps_the_sign_of_a_zero()
        {
            // -0 x 16^63 and 0 x 16^63: characteristic 127 + 127 - 64 = 190, modulo 128 = 62
            // (3E), low 48 (30); sign minus even though the fraction is zero.
            R.SetFloating(2, 0xFF00000000000000ul);
            R.SetFloating(4, 0x7F00000000000000ul);
            Run(0xB3, 0x3B, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xBE00000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0xB000000000000000ul));
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
        }

        [Test]
        public void MYHR_and_MYLR_store_one_half()
        {
            R.SetFloating(2, 0x4100000000000002ul);
            R.SetFloating(4, 0x4300000000000003ul);
            Run(0xB3, 0x3D, 0x60, 0x24); // MYHR 6,2,4
            Assert.That(R.GetFloating(6), Is.EqualTo(0x4400000000000000ul));
            Run(0xB3, 0x39, 0x60, 0x24); // MYLR 6,2,4
            Assert.That(R.GetFloating(6), Is.EqualTo(0x3600000000000006ul));
        }

        [Test]
        public void MYR_with_R1_two_is_a_specification_exception()
        {
            Run(0xB3, 0x3B, 0x20, 0x24);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void MY_reads_the_multiplier_from_storage()
        {
            R.SetFloating(2, 0x4100000000000002ul);
            Word(0x400, 0x43000000);
            Word(0x404, 0x00000003);
            Run(0xED, 0x20, 0x04, 0x00, 0x40, 0x3B); // MY 4,2,X'400'
            Assert.That(R.GetFloating(4), Is.EqualTo(0x4400000000000000ul));
            Assert.That(R.GetFloating(6), Is.EqualTo(0x3600000000000006ul));
        }

        [Test]
        public void MAYR_adds_an_aligned_addend()
        {
            // 1.0 x 1.0: product fraction 0100...0 (28 digits), characteristic 66.
            // Addend 1.0 (characteristic 65) is shifted 65 - 66 + 14 = 13 digits up from the
            // product's lowest digit, so it lands on the same digit: 0200...0 = 2.0.
            R.SetFloating(0, 0x4110000000000000ul);
            R.SetFloating(2, 0x4110000000000000ul);
            R.SetFloating(4, 0x4110000000000000ul);
            Run(0xB3, 0x3A, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4202000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x3400000000000000ul));
        }

        [Test]
        public void MAYR_truncates_an_addend_above_the_28_digits_on_the_left()
        {
            // Addend -16^15 (D0100...0): it sits 28 digits up and has no digit among the 28 kept;
            // the sum -16^15 + 1 keeps 16^28 - 16^26 in the kept digits: FF00...0, sign minus.
            R.SetFloating(0, 0xD010000000000000ul);
            R.SetFloating(2, 0x4110000000000000ul);
            R.SetFloating(4, 0x4110000000000000ul);
            Run(0xB3, 0x3A, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xC2FF000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0xB400000000000000ul));
        }

        [Test]
        public void MAYR_digits_shifted_out_on_the_right_still_take_part()
        {
            // Addend -1 x 16^(51-64-14) lands one digit below the product's lowest digit.
            // 1.0 minus that is 0.00FF...F(26 F's)F..., truncated: 00 then 26 F digits.
            R.SetFloating(0, 0xB300000000000001ul);
            R.SetFloating(2, 0x4110000000000000ul);
            R.SetFloating(4, 0x4110000000000000ul);
            Run(0xB3, 0x3A, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4200FFFFFFFFFFFFul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x34FFFFFFFFFFFFFFul));
        }

        [Test]
        public void MAYR_an_addend_far_below_the_product_still_borrows()
        {
            // Addend -1 x 16^(32-64-14) (A0000000000000001): 20 digits below the product's
            // lowest digit. "All hexadecimal digits shifted out are preserved and participate
            // in the subsequent addition": 1.0 minus it truncates to 00 then 26 F digits.
            R.SetFloating(0, 0xA000000000000001ul);
            R.SetFloating(2, 0x4110000000000000ul);
            R.SetFloating(4, 0x4110000000000000ul);
            Run(0xB3, 0x3A, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4200FFFFFFFFFFFFul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x34FFFFFFFFFFFFFFul));
        }

        [Test]
        public void MAYR_a_nonzero_sum_with_zero_kept_digits_keeps_its_minus_sign()
        {
            // Product 0 (op2 fraction zero), addend a tiny minus number: the whole intermediate
            // sum is not zero, so the sign follows algebra (minus) although the 28 kept digits
            // are all zero.
            R.SetFloating(0, 0xA000000000000001ul);
            R.SetFloating(2, 0x4100000000000000ul);
            R.SetFloating(4, 0x4110000000000000ul);
            Run(0xB3, 0x3A, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xC200000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0xB400000000000000ul));
        }

        [Test]
        public void MSDR_a_product_far_below_the_addend_still_borrows()
        {
            // Product 16^-64 x 1.0 = 16^-64, minus 1.0: the exact result is -(1 - 16^-64) =
            // -0.FFFF... ; normalized and truncated to 14 digits: C0FFFFFFFFFFFFFF.
            // Dropping the tiny product would give C110000000000000.
            R.SetFloating(0, 0x4110000000000000ul);
            R.SetFloating(2, 0x0110000000000000ul);
            R.SetFloating(4, 0x4110000000000000ul);
            Run(0xB3, 0x3F, 0x00, 0x24);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xC0FFFFFFFFFFFFFFul));
        }

        [Test]
        public void MAYR_zero_sum_has_a_plus_sign_and_R1_may_name_the_higher_register()
        {
            // R1 = 2: the addend is register 2, the result goes to the pair 0/2.
            R.SetFloating(2, 0xC110000000000000ul);
            R.SetFloating(4, 0x4110000000000000ul);
            R.SetFloating(6, 0x4110000000000000ul);
            Run(0xB3, 0x3A, 0x20, 0x46);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4200000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x3400000000000000ul));
        }

        [Test]
        public void MAYHR_MAYLR_and_MAY_forms()
        {
            R.SetFloating(6, 0x4110000000000000ul);
            R.SetFloating(2, 0x4110000000000000ul);
            R.SetFloating(4, 0x4110000000000000ul);
            Run(0xB3, 0x3C, 0x60, 0x24); // MAYHR 6,2,4
            Assert.That(R.GetFloating(6), Is.EqualTo(0x4202000000000000ul));
            R.SetFloating(6, 0x4110000000000000ul);
            Run(0xB3, 0x38, 0x60, 0x24); // MAYLR 6,2,4
            Assert.That(R.GetFloating(6), Is.EqualTo(0x3400000000000000ul));

            R.SetFloating(0, 0x4110000000000000ul);
            Word(0x400, 0x41100000);
            Word(0x404, 0x00000000);
            Run(0xED, 0x40, 0x04, 0x00, 0x00, 0x3A); // MAY 0,4,X'400'
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4202000000000000ul));
            R.SetFloating(6, 0x4110000000000000ul);
            Run(0xED, 0x40, 0x04, 0x00, 0x60, 0x3C); // MAYH 6,4,X'400'
            Assert.That(R.GetFloating(6), Is.EqualTo(0x4202000000000000ul));
            R.SetFloating(6, 0x4110000000000000ul);
            Run(0xED, 0x40, 0x04, 0x00, 0x60, 0x38); // MAYL 6,4,X'400'
            Assert.That(R.GetFloating(6), Is.EqualTo(0x3400000000000000ul));
            Run(0xED, 0x40, 0x04, 0x00, 0x60, 0x3D); // MYH 6,4,X'400'
            Assert.That(R.GetFloating(6), Is.EqualTo(0x4201000000000000ul));
            Run(0xED, 0x40, 0x04, 0x00, 0x60, 0x39); // MYL 6,4,X'400'
            Assert.That(R.GetFloating(6), Is.EqualTo(0x3400000000000000ul));
        }

        // ---------------------------------------------------------------- extended loads

        [Test]
        public void LTXR_minus_zero_fraction_gives_a_minus_true_zero_and_cc0()
        {
            R.SetFloating(4, 0xC500000000000000ul);
            R.SetFloating(6, 0x3700000000000000ul);
            R.ConditionCode = 3;
            Run(0xB3, 0x62, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x8000000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x8000000000000000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void LCXR_sets_the_low_sign_and_characteristic()
        {
            // The low part's sign and characteristic are rebuilt: sign 1, 41 - 14 = 33.
            R.SetFloating(4, 0x4110000000000000ul);
            R.SetFloating(6, 0x0000000000000005ul);
            Run(0xB3, 0x63, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xC110000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0xB300000000000005ul));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void LPXR_and_LNXR()
        {
            R.SetFloating(4, 0xC110000000000000ul);
            R.SetFloating(6, 0xB300000000000005ul);
            Run(0xB3, 0x60, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4110000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x3300000000000005ul));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Run(0xB3, 0x61, 0x00, 0x40);
            Assert.That(R.GetFloating(4), Is.EqualTo(0xC110000000000000ul));
            Assert.That(R.GetFloating(6), Is.EqualTo(0xB300000000000005ul));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void LXR_copies_the_pair_unchanged_and_keeps_the_cc()
        {
            R.SetFloating(4, 0x1234567890ABCDEFul);
            R.SetFloating(6, 0xFEDCBA0987654321ul);
            R.ConditionCode = 3;
            Run(0xB3, 0x65, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x1234567890ABCDEFul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0xFEDCBA0987654321ul));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void LEXR_rounds_with_carry_and_overflows()
        {
            // FFFFFF 8...: one added at the first dropped bit carries out: 1000000, shifted
            // right one digit, characteristic 41 + 1 = 42: 42100000.
            R.SetFloating(4, 0x41FFFFFF80000000ul);
            R.SetFloating(6, 0x3300000000000000ul);
            Run(0xB3, 0x66, 0x00, 0x04);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x42100000u));

            // Characteristic 7F: 128, stored 0, exponent overflow.
            R.SetFloating(4, 0x7FFFFFFF80000000ul);
            Run(0xB3, 0x66, 0x00, 0x04);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x00100000u));
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.ExponentOverflow));
        }

        [TestCase(0x4120000000000000ul, 0x4110000000000000ul, 2)]
        [TestCase(0x4110000000000000ul, 0x4120000000000000ul, 1)]
        [TestCase(0x4110000000000000ul, 0x4201000000000000ul, 0)]
        public void CXR_compares(ulong a, ulong b, int cc)
        {
            R.SetFloating(0, a);
            R.SetFloating(2, (a & 0x8000000000000000ul) | 0x3300000000000000ul);
            R.SetFloating(4, b);
            R.SetFloating(6, (b & 0x8000000000000000ul) | (((b >> 56) - 14) & 0x7F) << 56);
            Run(0xB3, 0x69, 0x00, 0x04);
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [Test]
        public void CXR_sees_a_difference_in_the_low_part()
        {
            R.SetFloating(0, 0x4110000000000000ul);
            R.SetFloating(2, 0x3300000000000001ul);
            R.SetFloating(4, 0x4110000000000000ul);
            R.SetFloating(6, 0x3300000000000000ul);
            Run(0xB3, 0x69, 0x00, 0x04);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        // ---------------------------------------------------------------- lengthen

        [Test]
        public void LDER_and_LDE_clear_the_right_half()
        {
            R.SetFloating(2, 0x41123456CAFEBABEul);
            Run(0xB3, 0x24, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4112345600000000ul));
            Word(0x401, 0xC2ABCDEF);
            Run(0xED, 0x00, 0x04, 0x01, 0x00, 0x24); // LDE 0,X'401' (unaligned)
            Assert.That(R.GetFloating(0), Is.EqualTo(0xC2ABCDEF00000000ul));
        }

        [Test]
        public void LXDR_builds_the_low_part()
        {
            R.SetFloating(2, 0x4112345678ABCDEFul);
            Run(0xB3, 0x25, 0x00, 0x42);
            Assert.That(R.GetFloating(4), Is.EqualTo(0x4112345678ABCDEFul));
            Assert.That(R.GetFloating(6), Is.EqualTo(0x3300000000000000ul));
        }

        [Test]
        public void LXDR_zero_fraction_is_a_true_zero_with_the_source_sign()
        {
            R.SetFloating(2, 0xC500000000000000ul);
            Run(0xB3, 0x25, 0x00, 0x42);
            Assert.That(R.GetFloating(4), Is.EqualTo(0x8000000000000000ul));
            Assert.That(R.GetFloating(6), Is.EqualTo(0x8000000000000000ul));
        }

        [Test]
        public void LXER_LXD_and_LXE()
        {
            R.SetFloating(2, 0xC2ABCDEF12345678ul);
            Run(0xB3, 0x26, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xC2ABCDEF00000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0xB400000000000000ul));

            Word(0x400, 0x41123456);
            Word(0x404, 0x789ABCDE);
            Run(0xED, 0x40, 0x04, 0x00, 0x00, 0x25); // LXD 4,X'400'
            Assert.That(R.GetFloating(4), Is.EqualTo(0x41123456789ABCDEul));
            Assert.That(R.GetFloating(6), Is.EqualTo(0x3300000000000000ul));

            Run(0xED, 0x40, 0x04, 0x00, 0x00, 0x26); // LXE 4,X'400'
            Assert.That(R.GetFloating(4), Is.EqualTo(0x4112345600000000ul));
        }

        [Test]
        public void LXD_with_R1_two_is_a_specification_exception_before_the_storage_access()
        {
            // The register check comes first: no storage access is made.
            Run(0xED, 0x20, 0x0F, 0xF8, 0x00, 0x25);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ---------------------------------------------------------------- load FP integer

        [TestCase(0x41180000u, 0x41100000u)] // 1.5 -> 1
        [TestCase(0xC2123456u, 0xC2120000u)] // -18.2... -> -18
        [TestCase(0x40800000u, 0x00000000u)] // 0.5 -> positive true zero
        [TestCase(0xC0800000u, 0x00000000u)] // -0.5 -> positive true zero
        [TestCase(0x43001800u, 0x41100000u)] // unnormalized 0.0018 x 16^3 = 1.5 -> 1, normalized
        [TestCase(0x47123456u, 0x47123456u)] // already an integer
        public void FIER_truncates_toward_zero(uint source, uint expected)
        {
            Short(2, source);
            Short(0, 0, 0x5555AAAA);
            Run(0xB3, 0x77, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(((ulong)expected << 32) | 0x5555AAAAul));
        }

        [Test]
        public void FIDR_and_FIXR()
        {
            R.SetFloating(2, 0x4E10000000000001ul); // 14 integer digits: unchanged
            Run(0xB3, 0x7F, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4E10000000000001ul));

            // Extended 1.88 hex: the fraction digits after the point go; low part rebuilt.
            R.SetFloating(4, 0x4118800000000000ul);
            R.SetFloating(6, 0x3312345678901234ul);
            Run(0xB3, 0x67, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4110000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x3300000000000000ul));
        }

        [Test]
        public void FIXR_keeps_digits_of_the_low_part_that_are_integer()
        {
            // Characteristic 50 hex = 80: 16 integer digits, which reach two digits into the
            // low part (digits 15 and 16); everything after is dropped.
            R.SetFloating(4, 0x5012345678901234ul);
            R.SetFloating(6, 0x4256789ABCDEF012ul);
            Run(0xB3, 0x67, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x5012345678901234ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x4256000000000000ul));
        }

        // ---------------------------------------------------------------- sign and zero (chapter 9)

        [Test]
        public void LPDFR_LNDFR_LCDFR_change_only_the_sign_bit()
        {
            R.SetFloating(2, 0x8000000000000001ul);
            Run(0xB3, 0x70, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x0000000000000001ul));
            Run(0xB3, 0x71, 0x00, 0x00);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x8000000000000001ul));
            Run(0xB3, 0x73, 0x00, 0x40);
            Assert.That(R.GetFloating(4), Is.EqualTo(0x0000000000000001ul));
        }

        [Test]
        public void CPSDR_takes_the_sign_of_R3()
        {
            // CPSDR R1,R3,R2 = B372, R3 in bits 16-19.
            R.SetFloating(2, 0x4112345678ABCDEFul);
            R.SetFloating(4, 0x8000000000000000ul);
            Run(0xB3, 0x72, 0x40, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xC112345678ABCDEFul));
        }

        [Test]
        public void LZER_LZDR_LZXR()
        {
            R.SetFloating(0, 0x1111111122222222ul);
            Run(0xB3, 0x74, 0x00, 0x00);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x0000000022222222ul), "short: the left half only");
            Run(0xB3, 0x75, 0x00, 0x00);
            Assert.That(R.GetFloating(0), Is.EqualTo(0ul));
            R.SetFloating(4, 1);
            R.SetFloating(6, 2);
            Run(0xB3, 0x76, 0x00, 0x40);
            Assert.That(R.GetFloating(4), Is.EqualTo(0ul));
            Assert.That(R.GetFloating(6), Is.EqualTo(0ul));
            Run(0xB3, 0x76, 0x00, 0x60);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ---------------------------------------------------------------- integer conversions

        [Test]
        public void CEFR_truncates_and_CDFR_is_exact()
        {
            // 7FFFFFFF: 8 digits with characteristic 64 + 8 = 48 hex; short keeps 7FFFFF.
            R.SetGeneral(3, 0x7FFFFFFF);
            Run(0xB3, 0xB4, 0x00, 0x03);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0x487FFFFFu));
            Run(0xB3, 0xB5, 0x00, 0x03);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x487FFFFFFF000000ul));
            R.SetGeneral(3, 0xFFFFFFFF);
            Run(0xB3, 0xB4, 0x00, 0x03);
            Assert.That((uint)(R.GetFloating(0) >> 32), Is.EqualTo(0xC1100000u));
        }

        [Test]
        public void CXFR_of_the_most_negative_integer_and_of_zero()
        {
            // -2^31 = -80000000 hex: characteristic 48, low part 3A, both minus.
            R.SetGeneral(3, 0x80000000);
            Run(0xB3, 0xB6, 0x00, 0x03);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xC880000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0xBA00000000000000ul));
            R.SetGeneral(3, 0);
            Run(0xB3, 0xB6, 0x00, 0x03);
            Assert.That(R.GetFloating(0), Is.EqualTo(0ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0ul));
        }

        [TestCase(0x41280000u, 0, 2u, 2)] // 2.5 toward 0
        [TestCase(0x41280000u, 1, 3u, 2)] // tie away from 0
        [TestCase(0x41280000u, 4, 2u, 2)] // tie to even
        [TestCase(0x41380000u, 4, 4u, 2)] // 3.5 tie to even
        [TestCase(0x41280000u, 5, 2u, 2)]
        [TestCase(0x41280000u, 6, 3u, 2)]
        [TestCase(0x41280000u, 7, 2u, 2)]
        [TestCase(0xC1280000u, 7, 0xFFFFFFFDu, 1)] // -2.5 toward minus: -3
        [TestCase(0xC1280000u, 6, 0xFFFFFFFEu, 1)]
        [TestCase(0x41290000u, 4, 3u, 2)] // above one half
        [TestCase(0x3F100000u, 6, 1u, 2)] // 16^-2 toward plus
        [TestCase(0x3F100000u, 1, 0u, 2)] // rounds to zero, cc from the source sign
        [TestCase(0x80000000u, 6, 0u, 0)] // minus zero: cc 0
        [TestCase(0x49100000u, 0, 0x7FFFFFFFu, 3)] // 2^32: out of range
        [TestCase(0xC9100000u, 0, 0x80000000u, 3)]
        [TestCase(0xC8800000u, 0, 0x80000000u, 1)] // exactly -2^31 fits
        [TestCase(0x48800000u, 0, 0x7FFFFFFFu, 3)] // exactly 2^31 does not
        public void CFER_rounds_by_M3(uint source, int m3, uint expected, int cc)
        {
            Short(2, source);
            R.SetGeneral(5, 0x12345678);
            Run(0xB3, 0xB8, (byte)(m3 << 4), 0x52);
            Assert.That(R.GetGeneral(5), Is.EqualTo(expected));
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [Test]
        public void CFER_with_M3_two_is_a_specification_exception()
        {
            Short(2, 0x41280000);
            R.SetGeneral(5, 0x12345678);
            Run(0xB3, 0xB8, 0x20, 0x52);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            Assert.That(R.GetGeneral(5), Is.EqualTo(0x12345678u));
        }

        [Test]
        public void CFDR_and_CFXR()
        {
            R.SetFloating(2, 0x4812345678ABCDEFul); // 12345678.ABCDEF -> toward 0
            Run(0xB3, 0xB9, 0x00, 0x52);
            Assert.That(R.GetGeneral(5), Is.EqualTo(0x12345678u));
            Run(0xB3, 0xB9, 0x60, 0x52);
            Assert.That(R.GetGeneral(5), Is.EqualTo(0x12345679u));

            // Extended: one half sits in the low part (digit 15 = 8): 1.000...08 -> nearest even.
            R.SetFloating(4, 0x4E00000000000001ul); // 14 integer digits, value 1
            R.SetFloating(6, 0x4080000000000000ul); // next digit 8: exactly one half
            Run(0xB3, 0xBA, 0x40, 0x54);
            Assert.That(R.GetGeneral(5), Is.EqualTo(2u), "1.5 ties to even 2");
            Run(0xB3, 0xBA, 0x10, 0x54);
            Assert.That(R.GetGeneral(5), Is.EqualTo(2u));
            Run(0xB3, 0xBA, 0x00, 0x54);
            Assert.That(R.GetGeneral(5), Is.EqualTo(1u));
            Run(0xB3, 0xBA, 0x00, 0x56);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Build a CPU on a bus with RAM from 0 for <paramref name="profile"/>.</summary>
        /// <param name="profile">The model profile.</param>
        /// <returns>The CPU and the storage array.</returns>
        private static (S370Cpu Cpu, byte[] Memory) Create(S370ModelProfile profile)
        {
            byte[] memory = new byte[S370TestFixture.DefaultStorage];
            SystemBusType bus = new MachineBuilder()
                .Memory()
                .Ram(0, S370TestFixture.DefaultStorage - 1, memory, "main storage")
                .Build();
            return (new S370Cpu(bus, profile, S370TestFixture.DefaultStorage, S370CpuIdentity.Generic), memory);
        }

        /// <summary>Place an instruction at 0x100 and run it.</summary>
        /// <param name="bytes">The instruction bytes.</param>
        private void Run(params byte[] bytes)
        {
            S370TestFixture.Load(_mem, 0x100, bytes);
            R.PC = 0x100;
            _cpu.ExecuteOne();
        }

        /// <summary>Set the left half of a register (a short operand) and its right half.</summary>
        /// <param name="r">Register.</param>
        /// <param name="value">Short value.</param>
        /// <param name="right">Right half.</param>
        private void Short(int r, uint value, uint right = 0) => R.SetFloating(r, ((ulong)value << 32) | right);

        /// <summary>Store a big-endian word at any address.</summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The word.</param>
        private void Word(uint address, uint value) => S370TestFixture.Load(_mem, address, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }
}
