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
    /// The instruction extension, second pass: the rest of the general instructions from
    /// SA22-7832-13 chapter 7 (and TEST DECIMAL, chapter 8), with values worked out by hand
    /// from the manual's text.
    /// </summary>
    [TestFixture]
    public class S370ExtensionGeneralTests
    {
        /// <summary>The CPU under test, with the general extension on.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            _mem = new byte[S370TestFixture.DefaultStorage];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, S370TestFixture.DefaultStorage - 1, _mem, "main storage").Build();
            _cpu = new S370Cpu(bus, S370ModelProfile.Resolve(S370Model.System370).With(S370Facility.InstructionExtension), S370TestFixture.DefaultStorage, S370CpuIdentity.Generic);
        }

        // ---------------------------------------------------------------- what stays loud

        [Test]
        public void No_general_row_stops_the_CPU_any_more()
        {
            S370OpcodeEntry[] rows = S370Opcodes.Extensions();
            string loud = "";
            for (int n = 0; n < rows.Length; n++)
            {
                if (rows[n].Facility == S370Facility.InstructionExtension && rows[n].Handler == (S370OpHandler)S370Handlers.NotModeled) loud += rows[n].Mnemonic + " ";
            }

            // The ten rows that waited for a decision (BSM BASSM TAM SAM24 SAM31 CRT CLRT EPSW CIT
            // CLFIT) run since Ronny's decision 2026-12-02 ("check with the oracle").
            Assert.That(loud.Trim(), Is.Empty);
        }

        // ---------------------------------------------------------------- sorting

        [Test]
        public void CFC_forms_the_codeword_of_the_first_unequal_halfword()
        {
            Halves(0x1000, 0x0001, 0x0002, 0x0003);
            Halves(0x1100, 0x0001, 0x0002, 0x0005);
            R.SetGeneral(1, 0x1000);
            R.SetGeneral(2, 0);
            R.SetGeneral(3, 0x1100);
            Run(0xB2, 0x1A, 0x00, 0x06);
            Assert.That(R.ConditionCode, Is.EqualTo(1), "operand 1 low, ascending");
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x0006FFFAu), "index+2 = 6, one's complement of 0005");
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x1000u));
        }

        [Test]
        public void CFC_descending_exchanges_when_operand_1_is_low_and_equal_operands_give_a_negative_codeword()
        {
            Halves(0x1000, 0x0001, 0x0003);
            Halves(0x1100, 0x0001, 0x0005);
            R.SetGeneral(1, 0x1000);
            R.SetGeneral(2, 0);
            R.SetGeneral(3, 0x1100);
            Run(0xB2, 0x1A, 0x00, 0x07);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x00040003u), "the lower halfword, operand 1's");
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x1100u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x1000u));

            R.SetGeneral(1, 0x1000);
            R.SetGeneral(2, 0);
            R.SetGeneral(3, 0x1000);
            Run(0xB2, 0x1A, 0x00, 0x02);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x80001000u));
        }

        [Test]
        public void UPT_swaps_a_higher_node_and_ends_with_cc1_at_the_root()
        {
            Word(0x2000, 9);
            Word(0x2004, 0x77);
            R.SetGeneral(0, 5);
            R.SetGeneral(1, 0xAA);
            R.SetGeneral(4, 0x1FF8);
            R.SetGeneral(5, 0x10);
            Run(0x01, 0x02);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(0), Is.EqualTo(9u));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x77u));
            Assert.That(ReadWord(0x2000), Is.EqualTo(5u));
            Assert.That(ReadWord(0x2004), Is.EqualTo(0xAAu));
            Assert.That(R.GetGeneral(5), Is.EqualTo(0u));
        }

        [Test]
        public void UPT_equal_codeword_loads_GR2_GR3_and_a_negative_GR0_gives_cc3()
        {
            Word(0x2000, 5);
            Word(0x2004, 0x33);
            R.SetGeneral(0, 5);
            R.SetGeneral(4, 0x1FF8);
            R.SetGeneral(5, 0x10);
            Run(0x01, 0x02);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x33u));
            R.SetGeneral(0, 0x80000000);
            R.SetGeneral(5, 0x10);
            Run(0x01, 0x02);
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.GetGeneral(5), Is.EqualTo(8u));
        }

        // ---------------------------------------------------------------- long move and compare

        [Test]
        public void MVCLE_pads_and_sets_cc2_for_a_longer_first_operand()
        {
            Bytes(0x1100, 0x58, 0x59);
            Pair(2, 0x1000, 5);
            Pair(4, 0x1100, 2);
            Run(0xA8, 0x24, 0x00, 0x40);
            Assert.That(_mem[0x1000..0x1005], Is.EqualTo(new byte[] { 0x58, 0x59, 0x40, 0x40, 0x40 }));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1005u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0u));
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x1102u));
        }

        [Test]
        public void MVCLE_stops_with_cc3_after_the_CPU_determined_amount()
        {
            Pair(2, 0x1000, 300);
            Pair(4, 0x2000, 300);
            Run(0xA8, 0x24, 0x00, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.GetGeneral(3), Is.EqualTo(44u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1100u));
        }

        [Test]
        public void CLCLE_compares_with_the_pad_and_points_at_the_unequal_byte()
        {
            Bytes(0x1000, 0x41, 0x42, 0x40);
            Bytes(0x1100, 0x41, 0x42);
            Pair(2, 0x1000, 3);
            Pair(4, 0x1100, 2);
            Run(0xA9, 0x24, 0x00, 0x40);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Bytes(0x1000, 0x41, 0x43);
            Pair(2, 0x1000, 2);
            Pair(4, 0x1100, 2);
            Run(0xA9, 0x24, 0x00, 0x40);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1001u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(1u));
        }

        [Test]
        public void MVCLU_pads_with_two_bytes_and_refuses_odd_lengths()
        {
            Bytes(0x1100, 0x00, 0x41);
            Pair(2, 0x1000, 6);
            Pair(4, 0x1100, 2);
            Run(0xEB, 0x24, 0x00, 0x20, 0x00, 0x8E);
            Assert.That(_mem[0x1000..0x1006], Is.EqualTo(new byte[] { 0x00, 0x41, 0x00, 0x20, 0x00, 0x20 }));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Pair(2, 0x1000, 3);
            Run(0xEB, 0x24, 0x00, 0x20, 0x00, 0x8E);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void CLCLU_compares_two_byte_characters()
        {
            Bytes(0x1000, 0x00, 0x41, 0x01, 0x00);
            Bytes(0x1100, 0x00, 0x41, 0x00, 0xFF);
            Pair(2, 0x1000, 4);
            Pair(4, 0x1100, 4);
            Run(0xEB, 0x24, 0x00, 0x20, 0x00, 0x8F);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "0100 above 00FF");
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1002u));
        }

        [Test]
        public void CUSE_finds_equal_substrings()
        {
            Bytes(0x1000, 0x58, 0x41, 0x42);
            Bytes(0x1100, 0x59, 0x41, 0x42);
            R.SetGeneral(0, 2);
            R.SetGeneral(1, 0x40);
            Pair(2, 0x1000, 3);
            Pair(4, 0x1100, 3);
            Run(0xB2, 0x57, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1001u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(2u));
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x1101u));
        }

        [Test]
        public void CUSE_end_reached_with_last_bytes_equal_is_cc1_and_unequal_is_cc2()
        {
            Bytes(0x1000, 0x58, 0x41);
            Bytes(0x1100, 0x59, 0x41);
            R.SetGeneral(0, 3);
            Pair(2, 0x1000, 2);
            Pair(4, 0x1100, 2);
            Run(0xB2, 0x57, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1001u), "first byte of the equal run");
            Bytes(0x1100, 0x59, 0x42);
            Pair(2, 0x1000, 2);
            Pair(4, 0x1100, 2);
            Run(0xB2, 0x57, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0u));
        }

        // ---------------------------------------------------------------- translate

        [Test]
        public void TRE_translates_until_the_test_byte()
        {
            for (int n = 0; n < 256; n++) _mem[0x3000 + n] = (byte)(n ^ 0x20);
            Bytes(0x1000, 0x61, 0x62, 0x2C, 0x63);
            R.SetGeneral(0, 0x2C);
            Pair(2, 0x1000, 4);
            R.SetGeneral(4, 0x3000);
            Run(0xB2, 0xA5, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(_mem[0x1000..0x1004], Is.EqualTo(new byte[] { 0x41, 0x42, 0x2C, 0x63 }));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1002u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(2u));
        }

        [Test]
        public void TROO_translates_the_whole_operand_with_cc0()
        {
            for (int n = 0; n < 256; n++) _mem[0x3000 + n] = (byte)(n ^ 0x20);
            Bytes(0x1100, 0x61, 0x62);
            R.SetGeneral(0, 0xFF);
            R.SetGeneral(1, 0x3000);
            Pair(2, 0x1000, 2);
            R.SetGeneral(4, 0x1100);
            Run(0xB9, 0x93, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_mem[0x1000..0x1002], Is.EqualTo(new byte[] { 0x41, 0x42 }));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0u));
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x1102u));
        }

        [Test]
        public void TROT_stops_at_the_test_character_unless_the_C_bit_is_one()
        {
            // One to two: byte 0x61 selects the halfword at table + 0xC2.
            Bytes(0x3000 + 0xC2, 0x12, 0x34);
            Bytes(0x1100, 0x61);
            R.SetGeneral(0, 0x1234);
            R.SetGeneral(1, 0x3000);
            Pair(2, 0x1000, 1);
            R.SetGeneral(4, 0x1100);
            Run(0xB9, 0x92, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Run(0xB9, 0x92, 0x10, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_mem[0x1000..0x1002], Is.EqualTo(new byte[] { 0x12, 0x34 }));
        }

        [Test]
        public void TRTE_and_TRTRE_find_the_nonzero_function_code()
        {
            _mem[0x3000 + 0x2C] = 7;
            Bytes(0x1000, 0x61, 0x2C, 0x62, 0x63);
            R.SetGeneral(1, 0x3000);
            Pair(2, 0x1000, 4);
            R.SetGeneral(4, 0xFFFFFFFF);
            Run(0xB9, 0xBF, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(4), Is.EqualTo(7u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1001u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(3u));

            Pair(2, 0x1003, 4);
            Run(0xB9, 0xBD, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1001u), "right to left from 1003");
            Assert.That(R.GetGeneral(3), Is.EqualTo(2u));
        }

        [Test]
        public void SRSTU_finds_a_two_byte_character()
        {
            Bytes(0x1000, 0x00, 0x42, 0x00, 0x41);
            R.SetGeneral(0, 0x0041);
            R.SetGeneral(2, 0x1004);
            R.SetGeneral(4, 0x1000);
            Run(0xB9, 0xBE, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1002u));
            R.SetGeneral(0, 0x0043);
            R.SetGeneral(2, 0x1004);
            Run(0xB9, 0xBE, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            R.SetGeneral(0, 0x10000);
            Run(0xB9, 0xBE, 0x00, 0x24);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ---------------------------------------------------------------- Unicode

        [Test]
        public void CU12_converts_one_to_four_byte_UTF8()
        {
            Bytes(0x1100, 0x41, 0xC3, 0xA9, 0xE2, 0x82, 0xAC, 0xF0, 0x9F, 0x98, 0x80);
            Pair(2, 0x1000, 20);
            Pair(4, 0x1100, 10);
            Run(0xB2, 0xA7, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_mem[0x1000..0x100A], Is.EqualTo(new byte[] { 0x00, 0x41, 0x00, 0xE9, 0x20, 0xAC, 0xD8, 0x3D, 0xDE, 0x00 }));
            Assert.That(R.GetGeneral(3), Is.EqualTo(10u));
        }

        [Test]
        public void CU12_invalid_byte_is_cc2_and_the_W_bit_refuses_C0()
        {
            Bytes(0x1100, 0x41, 0x80);
            Pair(2, 0x1000, 20);
            Pair(4, 0x1100, 2);
            Run(0xB2, 0xA7, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x1101u));

            Bytes(0x1100, 0xC0, 0x80);
            Pair(2, 0x1000, 20);
            Pair(4, 0x1100, 2);
            Run(0xB2, 0xA7, 0x10, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "W=1: C0 is invalid");
            Run(0xB2, 0xA7, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(0), "W=0: C0 80 is accepted");
        }

        [Test]
        public void CU12_destination_full_is_cc1()
        {
            Bytes(0x1100, 0x41, 0x42);
            Pair(2, 0x1000, 3);
            Pair(4, 0x1100, 2);
            Run(0xB2, 0xA7, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(5), Is.EqualTo(1u));
        }

        [Test]
        public void CU21_CU14_CU41_CU24_CU42_round_trip_a_surrogate_pair()
        {
            Bytes(0x1100, 0xD8, 0x3D, 0xDE, 0x00);
            Pair(2, 0x1000, 8);
            Pair(4, 0x1100, 4);
            Run(0xB2, 0xA6, 0x00, 0x24);
            Assert.That(_mem[0x1000..0x1004], Is.EqualTo(new byte[] { 0xF0, 0x9F, 0x98, 0x80 }), "CU21");

            Pair(2, 0x1200, 8);
            Pair(4, 0x1000, 4);
            Run(0xB9, 0xB0, 0x00, 0x24);
            Assert.That(_mem[0x1200..0x1204], Is.EqualTo(new byte[] { 0x00, 0x01, 0xF6, 0x00 }), "CU14");

            Pair(2, 0x1300, 8);
            Pair(4, 0x1200, 4);
            Run(0xB9, 0xB2, 0x00, 0x24);
            Assert.That(_mem[0x1300..0x1304], Is.EqualTo(new byte[] { 0xF0, 0x9F, 0x98, 0x80 }), "CU41");

            Pair(2, 0x1400, 8);
            Pair(4, 0x1100, 4);
            Run(0xB9, 0xB1, 0x00, 0x24);
            Assert.That(_mem[0x1400..0x1404], Is.EqualTo(new byte[] { 0x00, 0x01, 0xF6, 0x00 }), "CU24");

            Pair(2, 0x1500, 8);
            Pair(4, 0x1400, 4);
            Run(0xB9, 0xB3, 0x00, 0x24);
            Assert.That(_mem[0x1500..0x1504], Is.EqualTo(new byte[] { 0xD8, 0x3D, 0xDE, 0x00 }), "CU42");
        }

        [Test]
        public void CU42_refuses_a_high_surrogate_value_and_CU21_W_checks_the_low_surrogate()
        {
            Bytes(0x1100, 0x00, 0x00, 0xD8, 0x00);
            Pair(2, 0x1000, 8);
            Pair(4, 0x1100, 4);
            Run(0xB9, 0xB3, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Bytes(0x1100, 0xD8, 0x3D, 0x00, 0x41);
            Pair(4, 0x1100, 4);
            Run(0xB2, 0xA6, 0x10, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x1100u), "R2 at the high surrogate");
        }

        // ---------------------------------------------------------------- pack and unpack

        [Test]
        public void PKA_packs_ASCII_digits_with_a_plus_sign()
        {
            Bytes(0x900, 0x31, 0x32, 0x33, 0x34, 0x35);
            Run(0xE9, 0x04, 0x08, 0x00, 0x09, 0x00);
            Assert.That(_mem[0x80D..0x810], Is.EqualTo(new byte[] { 0x12, 0x34, 0x5C }));
            Assert.That(_mem[0x800], Is.EqualTo((byte)0));
            Run(0xE9, 0x20, 0x08, 0x00, 0x09, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification), "L2 = 32");
        }

        [Test]
        public void PKU_packs_Unicode_digits()
        {
            Bytes(0x900, 0x00, 0x31, 0x0E, 0x52);
            Run(0xE1, 0x03, 0x08, 0x00, 0x09, 0x00);
            Assert.That(_mem[0x80E..0x810], Is.EqualTo(new byte[] { 0x01, 0x2C }));
            Run(0xE1, 0x02, 0x08, 0x00, 0x09, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification), "even L2");
        }

        [Test]
        public void UNPKA_and_UNPKU_unpack_and_set_the_cc_from_the_sign()
        {
            _mem[0x90D] = 0x12;
            _mem[0x90E] = 0x34;
            _mem[0x90F] = 0x5D;
            Run(0xEA, 0x04, 0x08, 0x00, 0x09, 0x00);
            Assert.That(_mem[0x800..0x805], Is.EqualTo(new byte[] { 0x31, 0x32, 0x33, 0x34, 0x35 }));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Run(0xE2, 0x03, 0x08, 0x00, 0x09, 0x00);
            Assert.That(_mem[0x800..0x804], Is.EqualTo(new byte[] { 0x00, 0x34, 0x00, 0x35 }));
            _mem[0x90F] = 0x57;
            Run(0xEA, 0x00, 0x08, 0x00, 0x09, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(3), "sign 7 is invalid");
        }

        [TestCase(new byte[] { 0x12, 0x3C }, 0)]
        [TestCase(new byte[] { 0x12, 0x38 }, 1)]
        [TestCase(new byte[] { 0x1A, 0x3C }, 2)]
        [TestCase(new byte[] { 0xA2, 0x37 }, 3)]
        public void TP_tests_digits_and_sign(byte[] field, int cc)
        {
            Bytes(0x800, field);
            Run(0xEB, 0x10, 0x08, 0x00, 0x00, 0xC0);
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [Test]
        public void CVBY_and_CVDY_take_a_20_bit_displacement_and_any_boundary()
        {
            Bytes(0x801, 0, 0, 0, 0, 0, 0, 0x12, 0x3D);
            Run(0xE3, 0x10, 0x08, 0x01, 0x00, 0x06);
            Assert.That(R.GetGeneral(1), Is.EqualTo(unchecked((uint)-123)));
            Run(0xE3, 0x10, 0x09, 0x03, 0x00, 0x26);
            Assert.That(_mem[0x903..0x90B], Is.EqualTo(new byte[] { 0, 0, 0, 0, 0, 0, 0x12, 0x3D }));
        }

        // ---------------------------------------------------------------- CSST, LPD

        [Test]
        public void CSST_equal_swaps_and_stores_and_unequal_loads_R3()
        {
            Word(0x800, 5);
            Word(0xA00, 0x11112222);
            Word(0xA10, 0xCAFEBABE);
            R.SetGeneral(0, 0x0200);
            R.SetGeneral(1, 0xA00);
            R.SetGeneral(3, 5);
            Run(0xC8, 0x32, 0x08, 0x00, 0x09, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(ReadWord(0x800), Is.EqualTo(0x11112222u));
            Assert.That(ReadWord(0x900), Is.EqualTo(0xCAFEBABEu));
            Run(0xC8, 0x32, 0x08, 0x00, 0x09, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x11112222u));
        }

        [Test]
        public void CSST_function_code_2_is_a_specification_exception()
        {
            R.SetGeneral(0, 2);
            Run(0xC8, 0x32, 0x08, 0x00, 0x09, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void CSST_function_code_1_compares_the_hidden_high_half_and_R3_and_a_retry_succeeds()
        {
            // Doubleword at 0x800 = 00000001 00000005; R3 = 5 with a hidden high half of 0:
            // unequal, so both halves are loaded (the reference's System/370 behaviour).
            Word(0x800, 1);
            Word(0x804, 5);
            Word(0xA00, 0xAAAA0000);
            Word(0xA04, 0x0000BBBB);
            Word(0xA10, 0xCAFEBABE);
            R.SetGeneral(0, 0x0201);
            R.SetGeneral(1, 0xA00);
            R.SetGeneral(3, 5);
            Run(0xC8, 0x32, 0x08, 0x00, 0x09, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(3), Is.EqualTo(5u));
            Assert.That(R.GetGeneralHigh(3), Is.EqualTo(1u));
            Assert.That(ReadWord(0x900), Is.EqualTo(0u), "nothing stored on a mismatch");

            // The retry compares equal: the doubleword is replaced and the store value stored.
            Run(0xC8, 0x32, 0x08, 0x00, 0x09, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(ReadWord(0x800), Is.EqualTo(0xAAAA0000u));
            Assert.That(ReadWord(0x804), Is.EqualTo(0x0000BBBBu));
            Assert.That(ReadWord(0x900), Is.EqualTo(0xCAFEBABEu));
        }

        [Test]
        public void CSST_function_code_1_needs_a_doubleword_boundary()
        {
            R.SetGeneral(0, 0x0001);
            R.SetGeneral(1, 0xA00);
            Run(0xC8, 0x32, 0x08, 0x04, 0x09, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void LLILF_LLILH_LLILL_zero_the_hidden_high_half_and_IILF_keeps_it()
        {
            R.SetGeneralHigh(4, 0x12345678);
            Run(0xC0, 0x49, 0x00, 0x00, 0x00, 0x07);   // IILF 4,7
            Assert.That(R.GetGeneralHigh(4), Is.EqualTo(0x12345678u));
            Run(0xC0, 0x4F, 0x00, 0x00, 0x00, 0x07);   // LLILF 4,7
            Assert.That(R.GetGeneralHigh(4), Is.EqualTo(0u));
            R.SetGeneralHigh(4, 1);
            Run(0xA5, 0x4E, 0x00, 0x07);               // LLILH 4,7
            Assert.That(R.GetGeneralHigh(4), Is.EqualTo(0u));
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x00070000u));
            R.SetGeneralHigh(4, 1);
            Run(0xA5, 0x4F, 0x00, 0x07);               // LLILL 4,7
            Assert.That(R.GetGeneralHigh(4), Is.EqualTo(0u));
        }

        [Test]
        public void LPD_loads_a_pair_with_cc0()
        {
            Word(0x800, 1);
            Word(0x900, 2);
            Run(0xC8, 0x24, 0x08, 0x00, 0x09, 0x00);
            Assert.That(R.GetGeneral(2), Is.EqualTo(1u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(2u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Run(0xC8, 0x34, 0x08, 0x00, 0x09, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ---------------------------------------------------------------- COMPRESSION CALL

        [Test]
        public void CMPSC_compresses_ABC_to_one_9_bit_symbol()
        {
            BuildCompressionDictionary();
            Bytes(0x1100, 0x41, 0x42, 0x43, 0x41);
            R.SetGeneral(0, 0x1000);
            R.SetGeneral(1, 0x4000);
            Pair(2, 0x1000, 8);
            Pair(4, 0x1100, 4);
            Run(0xB2, 0x63, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_mem[0x1000..0x1003], Is.EqualTo(new byte[] { 0x80, 0x10, 0x40 }), "symbols 100 and 041 hex");
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1002u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(6u));
            Assert.That(R.GetGeneral(1) & 7, Is.EqualTo(2u), "CBN");
            Assert.That(R.GetGeneral(5), Is.EqualTo(0u));
        }

        [Test]
        public void CMPSC_AB_at_the_end_does_not_match_the_three_character_child()
        {
            BuildCompressionDictionary();
            Bytes(0x1100, 0x41, 0x42);
            R.SetGeneral(0, 0x1000);
            R.SetGeneral(1, 0x4000);
            Pair(2, 0x1000, 8);
            Pair(4, 0x1100, 2);
            Run(0xB2, 0x63, 0x00, 0x24);
            Assert.That(_mem[0x1000..0x1003], Is.EqualTo(new byte[] { 0x20, 0x90, 0x80 }), "symbols 041 and 042");
        }

        [Test]
        public void CMPSC_expands_unpreceded_and_preceded_entries()
        {
            // Expansion dictionary at 6000: 256 = "ABC" (unpreceded), 257 = "DE" after 256 at offset 3.
            Long(0x6000 + (256 * 8), 0x0341424300000000ul);
            Long(0x6000 + (257 * 8), 0x4100444500000003ul);
            Bytes(0x1100, 0x80, 0x10, 0x40, 0x10, 0x00);
            R.SetGeneral(0, 0x1100);
            R.SetGeneral(1, 0x6000);
            Pair(2, 0x1000, 64);
            Pair(4, 0x1100, 3);
            Run(0xB2, 0x63, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_mem[0x1000..0x1004], Is.EqualTo(new byte[] { 0x41, 0x42, 0x43, 0x41 }));
            Assert.That(R.GetGeneral(1) & 7, Is.EqualTo(2u));
            Assert.That(R.GetGeneral(5), Is.EqualTo(1u));

            // Symbol 257 at bit 0: 1 0000 0001.
            Bytes(0x1200, 0x80, 0x80);
            R.SetGeneral(1, 0x6000);
            Pair(2, 0x1000, 64);
            Pair(4, 0x1200, 2);
            Run(0xB2, 0x63, 0x00, 0x24);
            Assert.That(_mem[0x1000..0x1005], Is.EqualTo(new byte[] { 0x41, 0x42, 0x43, 0x44, 0x45 }));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1005u));
        }

        [Test]
        public void CMPSC_full_first_operand_is_cc1_and_bad_CDSS_is_a_specification_exception()
        {
            Bytes(0x1100, 0x00, 0x00, 0x00);
            R.SetGeneral(0, 0x1100);
            R.SetGeneral(1, 0x6000);
            Pair(2, 0x1000, 1);
            Pair(4, 0x1100, 3);
            Run(0xB2, 0x63, 0x00, 0x24);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0u));
            R.SetGeneral(0, 0x6100);
            Run(0xB2, 0x63, 0x00, 0x24);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>
        /// Compression dictionary at 4000 (CDSS 1): alphabet entry 'A' has one child 256 with
        /// child character 'B' and examine bit one; entry 256 has one additional extension
        /// character 'C' (page D-11 layouts).
        /// </summary>
        private void BuildCompressionDictionary()
        {
            Long(0x4000 + (0x41 * 8), 0x3000000000000000ul | (256ul << 40) | (0x42ul << 32));
            Long(0x4000 + (256 * 8), (1ul << 53) | (0x43ul << 32));
        }

        private void Halves(uint at, params ushort[] values)
        {
            for (int n = 0; n < values.Length; n++)
            {
                _mem[at + (n * 2)] = (byte)(values[n] >> 8);
                _mem[at + (n * 2) + 1] = (byte)values[n];
            }
        }

        private void Bytes(uint at, params byte[] values) => S370TestFixture.Load(_mem, at, values);

        private void Word(uint at, uint v) => Bytes(at, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);

        private void Long(uint at, ulong v)
        {
            Word(at, (uint)(v >> 32));
            Word(at + 4, (uint)v);
        }

        private uint ReadWord(uint at) => (uint)((_mem[at] << 24) | (_mem[at + 1] << 16) | (_mem[at + 2] << 8) | _mem[at + 3]);

        private void Pair(int even, uint address, uint length)
        {
            R.SetGeneral(even, address);
            R.SetGeneral(even + 1, length);
        }

        private void Run(params byte[] bytes)
        {
            S370TestFixture.Load(_mem, 0x100, bytes);
            R.PC = 0x100;
            _cpu.ExecuteOne();
        }
    }
}
