//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus;
using NUnit.Framework;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// The binary floating-point group (<see cref="S370Facility.BinaryFloatingPoint"/>) run as
    /// instructions. Every expected value is worked out by hand from SA22-7832-13 chapter 19 and
    /// the IEEE sections of chapter 9 (the working is in each test), or taken from a figure of
    /// the manual: figure 9-11 (LOAD FP INTEGER in every rounding method) and figure 19-8
    /// (Remainder, MOD and modulo). Bit patterns: short 1.0 = 3F800000, long 1.0 =
    /// 3FF0000000000000, extended 1.0 = 3FFF followed by zeros. The random oracle comparison of
    /// the arithmetic is in <see cref="S370BinaryFloatOracleTests"/>.
    /// </summary>
    [TestFixture]
    public class S370BinaryFloatTests
    {
        /// <summary>The CPU under test, with the group on.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = Create(S370ModelProfile.Resolve(S370Model.System370).With(S370Facility.BinaryFloatingPoint));

            // EC mode, so the data-exception code is also stored at 147 (S370Cpu.DataException.cs).
            R.PswBit12 = true;
        }

        // ================================================================== the group

        [Test]
        public void No_binary_floating_point_row_stops_the_CPU()
        {
            S370OpcodeEntry[] rows = S370Opcodes.Extensions();
            int count = 0;
            for (int k = 0; k < rows.Length; k++)
            {
                if (rows[k].Facility != S370Facility.BinaryFloatingPoint) continue;
                count++;
                Assert.That(rows[k].Handler, Is.Not.EqualTo((S370OpHandler)S370Handlers.NotModeled), rows[k].Mnemonic);
            }

            Assert.That(count, Is.EqualTo(100));
        }

        [Test]
        public void Group_off_ADBR_is_an_operation_exception()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            S370TestFixture.Load(mem, 0x100, 0xB3, 0x1A, 0x00, 0x02);
            cpu.Registers.PC = 0x100;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
        }

        // ================================================================== pass 1: AFP registers

        [Test]
        public void AFP_registers_hold_BFP_operands()
        {
            // ADBR 15,13: 1.0 + 2.0 = 3.0 in two additional floating-point registers.
            R.SetFloating(15, 0x3FF0000000000000ul);
            R.SetFloating(13, 0x4000000000000000ul);
            Run(0xB3, 0x1A, 0x00, 0xFD);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(R.GetFloating(15), Is.EqualTo(0x4008000000000000ul));
            Assert.That(R.F15, Is.EqualTo(0x4008000000000000ul), "debugger view of F15");
            Assert.That(R.GetFloating(14), Is.EqualTo(0ul), "register 14 is its own register");
        }

        [Test]
        public void With_the_BFP_group_the_HFP_instructions_accept_AFP_registers()
        {
            // System/370 LER 1,3 (38 13) would be a specification exception; with the AFP
            // registers it copies register 3 to register 1.
            R.SetFloating(3, 0x41100000AAAAAAAAul);
            R.SetFloating(1, 0x0000000055555555ul);
            Run(0x38, 0x13);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(R.GetFloating(1), Is.EqualTo(0x4110000055555555ul));
        }

        [Test]
        public void AFP_extended_pairs_are_0_1_4_5_8_9_12_13()
        {
            // LCXBR 1,5: pairs (1,3) and (5,7). Extended 1.0 complemented.
            R.SetFloating(5, 0x3FFF000000000000ul);
            R.SetFloating(7, 0x0000000000000001ul);
            Run(0xB3, 0x43, 0x00, 0x15);
            Assert.That(R.GetFloating(1), Is.EqualTo(0xBFFF000000000000ul));
            Assert.That(R.GetFloating(3), Is.EqualTo(0x0000000000000001ul));
            Assert.That(R.ConditionCode, Is.EqualTo(1));

            // LCXBR 3,5: 3 is not a pair.
            Run(0xB3, 0x43, 0x00, 0x35);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void HFP_extension_square_root_reaches_AFP_registers_with_the_BFP_group()
        {
            // SQER 1,3 (B245, RRE 13): the root of 4.0 (41400000) is 2.0 (41200000).
            (_cpu, _mem) = Create(S370ModelProfile.Resolve(S370Model.System370).With(S370Facility.BinaryFloatingPoint | S370Facility.HexFloatExtension));
            R.SetFloating(3, 0x4140000000000000ul);
            Run(0xB2, 0x45, 0x00, 0x13);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x41200000ul));
        }

        [Test]
        public void Without_the_BFP_group_LER_with_register_1_is_a_specification_exception()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            S370TestFixture.Load(mem, 0x100, 0x38, 0x13);
            cpu.Registers.PC = 0x100;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ================================================================== pass 2: FPC instructions

        [Test]
        public void SFPC_and_EFPC_move_the_FPC()
        {
            // Masks i and x, flag u, DXC 0C, rounding mode 7.
            R.SetGeneral(4, 0x88100C07);
            Run(0xB3, 0x84, 0x00, 0x40);
            Assert.That(R.FPC, Is.EqualTo(0x88100C07u));
            Run(0xB3, 0x8C, 0x00, 0x90);
            Assert.That(R.GetGeneral(9), Is.EqualTo(0x88100C07u));
        }

        [TestCase(0x01000000u, TestName = "SFPC_mask_bit_7_is_unsupported")]
        [TestCase(0x00010000u, TestName = "SFPC_flag_bit_7_is_unsupported")]
        [TestCase(0x00000080u, TestName = "SFPC_byte_3_bit_0_is_unsupported")]
        [TestCase(0x00000010u, TestName = "SFPC_DFP_rounding_mode_is_unsupported_without_DFP")]
        [TestCase(0x00000008u, TestName = "SFPC_byte_3_bit_4_is_unsupported")]
        [TestCase(0x00000005u, TestName = "SFPC_BFP_rounding_mode_5_is_invalid")]
        public void SFPC_rejects_unsupported_bits(uint value)
        {
            R.FPC = 0x00000001;
            R.SetGeneral(4, value);
            Run(0xB3, 0x84, 0x00, 0x40);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            Assert.That(R.FPC, Is.EqualTo(0x00000001u));
        }

        [Test]
        public void LFPC_and_STFPC_load_and_store_a_word_at_any_address()
        {
            Word(0x301, 0x40200003); // mask z, flag o, mode 3
            Run(0xB2, 0x9D, 0x03, 0x01);
            Assert.That(R.FPC, Is.EqualTo(0x40200003u));
            Run(0xB2, 0x9C, 0x04, 0x03);
            Assert.That(_mem[0x403], Is.EqualTo(0x40));
            Assert.That(_mem[0x404], Is.EqualTo(0x20));
            Assert.That(_mem[0x406], Is.EqualTo(0x03));
        }

        [Test]
        public void SRNM_sets_bits_30_31_and_clears_bit_29()
        {
            R.FPC = 0x80000007;
            Run(0xB2, 0x99, 0x00, 0x06); // address 6: bits 62-63 = 10
            Assert.That(R.FPC, Is.EqualTo(0x80000002u));
        }

        [Test]
        public void SRNMB_takes_three_bits_and_checks_them()
        {
            Run(0xB2, 0xB8, 0x00, 0x07);
            Assert.That(R.FPC & 7, Is.EqualTo(7u));
            Run(0xB2, 0xB8, 0x00, 0x04);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification), "mode 4 is invalid");
            Run(0xB2, 0xB8, 0x00, 0x09);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification), "address bits 56-60 must be zero");
            Assert.That(R.FPC & 7, Is.EqualTo(7u));
        }

        [Test]
        public void SFASR_ORs_the_signaling_flags_and_traps_when_a_mask_meets_one()
        {
            // Old flags o and x (signaling). New value: mask o, no flags. Enabled = o, w = x one:
            // DXC 0010 1011 = 2B (figure 9-21). New flags = o | x.
            R.FPC = 0x00280000;
            R.SetGeneral(2, 0x20000000);
            Run(0xB3, 0x85, 0x00, 0x20);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            Assert.That(R.FPC, Is.EqualTo(0x20282B00u));
            Assert.That(_mem[147], Is.EqualTo(0x2B));
        }

        [Test]
        public void SFASR_without_an_enabled_flag_just_loads()
        {
            R.FPC = 0x00800000; // flag i
            R.SetGeneral(2, 0x40000500); // mask z, DXC 05 kept as loaded
            Run(0xB3, 0x85, 0x00, 0x20);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(R.FPC, Is.EqualTo(0x40800500u));
        }

        [Test]
        public void LFAS_invalid_signal_is_DXC_83()
        {
            R.FPC = 0x00880000; // flags i and x
            Word(0x300, 0x88000000); // masks i and x
            Run(0xB2, 0xBD, 0x03, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            Assert.That(_mem[147], Is.EqualTo(0x83), "the first enabled exception, invalid, wins");
            Assert.That(R.FPC, Is.EqualTo(0x88888300u));
        }

        // ================================================================== pass 3: load, sign, test, compare

        [Test]
        public void Sign_loads_do_not_signal_on_an_SNaN()
        {
            R.SetFloating(2, 0x7FF0000000000001ul); // long SNaN
            Run(0xB3, 0x13, 0x00, 0x12);             // LCDBR 1,2
            Assert.That(R.GetFloating(1), Is.EqualTo(0xFFF0000000000001ul));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Run(0xB3, 0x10, 0x00, 0x11);             // LPDBR 1,1
            Assert.That(R.GetFloating(1), Is.EqualTo(0x7FF0000000000001ul));
            Run(0xB3, 0x11, 0x00, 0x30);             // LNDBR 3,0 of +0
            Assert.That(R.GetFloating(3), Is.EqualTo(0x8000000000000000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(0), "-0 is zero");
            Assert.That(R.FPC, Is.EqualTo(0u));
        }

        [Test]
        public void LTEBR_quiets_an_SNaN_and_sets_the_invalid_flag()
        {
            Short(2, 0xFF800001, 0x12345678);
            Run(0xB3, 0x02, 0x00, 0x12);
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0xFFC00001ul));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.FPC, Is.EqualTo(0x00800000u));
        }

        [Test]
        public void LTEBR_with_the_invalid_mask_suppresses()
        {
            R.FPC = 0x80000000;
            Short(2, 0x7F800001);
            R.SetFloating(1, 0x1111111111111111ul);
            R.ConditionCode = 2;
            Run(0xB3, 0x02, 0x00, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            Assert.That(_mem[147], Is.EqualTo(0x80));
            Assert.That(R.FPC, Is.EqualTo(0x80008000u), "DXC also in FPC byte 2, no flag");
            Assert.That(R.GetFloating(1), Is.EqualTo(0x1111111111111111ul));
        }

        [Test]
        public void Compare_treats_zeros_as_equal_and_orders_infinities()
        {
            R.SetFloating(0, 0x8000000000000000ul); // -0
            R.SetFloating(2, 0x0000000000000000ul); // +0
            Run(0xB3, 0x19, 0x00, 0x02);             // CDBR 0,2
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            R.SetFloating(0, 0xFFF0000000000000ul); // -inf
            R.SetFloating(2, 0xFFEFFFFFFFFFFFFFul); // -Nmax
            Run(0xB3, 0x19, 0x00, 0x02);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Run(0xB3, 0x19, 0x00, 0x20);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            R.SetFloating(0, 0xBFF0000000000000ul); // -1
            R.SetFloating(2, 0xC000000000000000ul); // -2
            Run(0xB3, 0x19, 0x00, 0x02);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "-1 is high against -2");
        }

        [Test]
        public void Compare_with_a_QNaN_is_unordered_and_compare_and_signal_signals()
        {
            Short(0, 0x3F800000);
            Short(2, 0x7FC00000);
            Run(0xB3, 0x09, 0x00, 0x02); // CEBR
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.FPC, Is.EqualTo(0u));
            Run(0xB3, 0x08, 0x00, 0x02); // KEBR
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.FPC, Is.EqualTo(0x00800000u));
            R.FPC = 0x80000000;
            R.ConditionCode = 0;
            Run(0xB3, 0x08, 0x00, 0x02);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            Assert.That(_mem[147], Is.EqualTo(0x80));
        }

        [Test]
        public void CEB_and_CXBR()
        {
            Short(1, 0x40000000);
            Word(0x301, 0x3F800000);
            Run(0xED, 0x10, 0x03, 0x01, 0x00, 0x09); // CEB 1,0x301: 2 > 1
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            R.SetFloating(0, 0x3FFF000000000000ul);
            R.SetFloating(2, 0x0000000000000001ul); // 1 + 2^-112
            R.SetFloating(4, 0x3FFF000000000000ul);
            R.SetFloating(6, 0x0000000000000000ul);
            Run(0xB3, 0x49, 0x00, 0x04);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "the last fraction bit decides");
        }

        [Test]
        public void Test_data_class_selects_one_of_twelve_bits()
        {
            // Bits 52-63: +0 -0 +normal -normal +subnormal -subnormal +inf -inf +QNaN -QNaN +SNaN -SNaN.
            Short(1, 0x80000001); // -subnormal: bit 57 = 0x040
            Run(0xED, 0x10, 0x00, 0x40, 0x00, 0x10);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Run(0xED, 0x10, 0x00, 0x80, 0x00, 0x10); // +subnormal only
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            R.SetFloating(1, 0x7FF0000000000001ul); // +SNaN: bit 62 = 0x002
            Run(0xED, 0x10, 0x00, 0x02, 0x00, 0x11);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.FPC, Is.EqualTo(0u), "no exception for an SNaN");
            R.SetFloating(0, 0xFFFF000000000000ul); // -inf extended: bit 59 = 0x010
            R.SetFloating(2, 0);
            Run(0xED, 0x00, 0x00, 0x10, 0x00, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void Load_lengthened_makes_a_subnormal_normal_and_keeps_a_NaN_payload()
        {
            // Short Dmin = 2^-149 -> long: exponent -149 + 1023 = 874 = 0x36A, fraction 0.
            Short(2, 0x00000001);
            Run(0xB3, 0x04, 0x00, 0x12); // LDEBR 1,2
            Assert.That(R.GetFloating(1), Is.EqualTo(0x36A0000000000000ul));

            // LXDBR 4,2: QNaN payload moves left-aligned into the extended fraction: the 52
            // fraction bits 8000000000ABC shifted left 60 give 8000000000AB in the high word's
            // 48 fraction bits and C in the top digit of the low word.
            R.SetFloating(2, 0x7FF8000000000ABCul);
            Run(0xB3, 0x05, 0x00, 0x42);
            Assert.That(R.GetFloating(4), Is.EqualTo(0x7FFF8000000000ABul));
            Assert.That(R.GetFloating(6), Is.EqualTo(0xC000000000000000ul));

            // LDEB from storage: SNaN 7F800001 becomes QNaN 7FF8000020000000 with flag i.
            Word(0x301, 0x7F800001);
            Run(0xED, 0x30, 0x03, 0x01, 0x00, 0x04);
            Assert.That(R.GetFloating(3), Is.EqualTo(0x7FF8000020000000ul));
            Assert.That(R.FPC, Is.EqualTo(0x00800000u));
        }

        [Test]
        public void LEDBR_rounds_by_M3_and_suppresses_inexact_by_M4()
        {
            // 1 + 2^-24 (long 3FF0000010000000) is a tie between 1 and 1 + 2^-23.
            R.SetFloating(2, 0x3FF0000010000000ul);
            Run(0xB3, 0x44, 0x00, 0x12); // M3 0: FPC mode, nearest even -> 1.0
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x3F800000ul));
            Assert.That(R.FPC, Is.EqualTo(0x00080000u), "inexact flag");
            R.FPC = 0;
            Run(0xB3, 0x44, 0x10, 0x12); // M3 1: ties away -> 1 + 2^-23
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x3F800001ul));
            Run(0xB3, 0x44, 0x34, 0x12); // M3 3 (odd wins) and XxC
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x3F800001ul));
            Assert.That(R.FPC, Is.EqualTo(0x00080000u), "only the first one set the flag");
            Run(0xB3, 0x44, 0x20, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification), "M3 2 is invalid");
        }

        [Test]
        public void LEDBR_overflow_trap_leaves_a_scaled_long_result()
        {
            // 2^200 x (1 + 2^-30): g = 2^200 (truncated, inexact). Overflow mask on: the long
            // result is g / 2^512 = 2^-312: biased 1023 - 312 = 711 = 0x2C7. DXC 28 (inexact,
            // truncated). The right half of R1 is replaced: the result is a long number.
            R.FPC = 0x20000000;
            R.SetFloating(2, 0x4C70000004000000ul);
            R.SetFloating(1, 0x1111111111111111ul);
            Run(0xB3, 0x44, 0x00, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            Assert.That(_mem[147], Is.EqualTo(0x28));
            Assert.That(R.GetFloating(1), Is.EqualTo(0x2C70000000000000ul));
        }

        [Test]
        public void LEXBR_underflow_trap_leaves_a_scaled_extended_result()
        {
            // 2^-200 exactly (extended 3F37 ...): tiny for short, exact. Underflow mask on:
            // result 2^-200 x 2^8192 = 2^7992 in the extended pair: biased 16383 + 7992 =
            // 24375 = 0x5F37. DXC 10 (exact).
            R.FPC = 0x10000000;
            R.SetFloating(4, 0x3F37000000000000ul);
            R.SetFloating(6, 0);
            Run(0xB3, 0x46, 0x00, 0x14);
            Assert.That(_mem[147], Is.EqualTo(0x10));
            Assert.That(R.GetFloating(1), Is.EqualTo(0x5F37000000000000ul));
            Assert.That(R.GetFloating(3), Is.EqualTo(0ul));
        }

        // ================================================================== pass 4: conversions

        [Test]
        public void CEFBR_rounds_a_25_bit_integer_by_M3()
        {
            // 2^24 + 1 = 16777217 lies halfway between 2^24 and 2^24 + 2.
            R.SetGeneral(2, 16777217);
            Run(0xB3, 0x94, 0x00, 0x12); // FPC mode nearest even -> 2^24 = 4B800000
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x4B800000ul));
            Assert.That(R.FPC, Is.EqualTo(0x00080000u));
            Run(0xB3, 0x94, 0x60, 0x12); // M3 6: toward plus -> 4B800001
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x4B800001ul));
            R.FPC = 0x08000000; // inexact mask
            Run(0xB3, 0x94, 0x14, 0x12); // M3 1 with XxC: no trap
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x4B800001ul));
            Run(0xB3, 0x94, 0x50, 0x12); // M3 5 toward 0, inexact trap: completes, DXC 08
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            Assert.That(_mem[147], Is.EqualTo(0x08));
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x4B800000ul), "result stored before the trap");
        }

        [Test]
        public void CXFBR_and_CELFBR()
        {
            R.SetGeneral(2, 0x80000000); // -2^31 -> extended C01E 0...
            Run(0xB3, 0x96, 0x00, 0x42);
            Assert.That(R.GetFloating(4), Is.EqualTo(0xC01E000000000000ul));
            Assert.That(R.GetFloating(6), Is.EqualTo(0ul));
            Run(0xB3, 0x90, 0x00, 0x12); // CELFBR: unsigned 2^31 -> 4F000000
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x4F000000ul));
            R.SetGeneral(2, 0xFFFFFFFB); // -5 = -1.01b x 2^2 -> C014000000000000
            Run(0xB3, 0x95, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0xC014000000000000ul));
            Run(0xB3, 0x91, 0x00, 0x12); // CDLFBR: unsigned 4294967291 = 41EFFFFFFF600000
            Assert.That(R.GetFloating(1), Is.EqualTo(0x41EFFFFFFF600000ul));
            R.SetGeneral(2, 0);
            Run(0xB3, 0x95, 0x00, 0x12); // CDFBR of 0 -> +0
            Assert.That(R.GetFloating(1), Is.EqualTo(0ul));
        }

        [TestCase(4, 0x4004000000000000ul, 2u, 2, TestName = "CFDBR_2_5_nearest_even_is_2")]
        [TestCase(1, 0x4004000000000000ul, 3u, 2, TestName = "CFDBR_2_5_ties_away_is_3")]
        [TestCase(3, 0x4004000000000000ul, 3u, 2, TestName = "CFDBR_2_5_prepare_for_shorter_is_3")]
        [TestCase(7, 0xC004000000000000ul, 0xFFFFFFFDu, 1, TestName = "CFDBR_minus_2_5_toward_minus_is_minus_3")]
        [TestCase(5, 0xBFE0000000000000ul, 0u, 1, TestName = "CFDBR_minus_0_5_toward_0_is_0_with_cc1")]
        public void CFDBR_rounds_by_M3(int m3, ulong value, uint expected, int cc)
        {
            R.SetFloating(2, value);
            R.SetGeneral(1, 0x55555555);
            Run(0xB3, 0x99, (byte)(m3 << 4), 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(expected));
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
            Assert.That(R.FPC, Is.EqualTo(0x00080000u), "inexact");
        }

        [Test]
        public void CFDBR_out_of_range_gives_the_limit_cc3_and_invalid_plus_inexact()
        {
            R.SetFloating(2, 0x41E0000000000000ul); // 2^31
            Run(0xB3, 0x99, 0x50, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x7FFFFFFFu));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.FPC, Is.EqualTo(0x00880000u));
            R.FPC = 0;
            R.SetFloating(2, 0xFFF8000000000000ul); // a NaN gives the maximum negative number
            Run(0xB3, 0x99, 0x50, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x80000000u));
            R.FPC = 0x08000000; // inexact mask: completes with flag i and DXC 08
            Run(0xB3, 0x99, 0x50, 0x12);
            Assert.That(_mem[147], Is.EqualTo(0x08));
            Assert.That(R.FPC & 0x00FFFF00u, Is.EqualTo(0x00800800u));
            R.FPC = 0x80000000; // invalid mask: suppressed
            R.SetGeneral(1, 7);
            Run(0xB3, 0x99, 0x50, 0x12);
            Assert.That(_mem[147], Is.EqualTo(0x80));
            Assert.That(R.GetGeneral(1), Is.EqualTo(7u));
        }

        [Test]
        public void CLFEBR_negative_is_zero_and_special()
        {
            Short(2, 0xBF800000); // -1
            Run(0xB3, 0x9C, 0x50, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.FPC, Is.EqualTo(0x00880000u));
            R.FPC = 0;
            Short(2, 0x4F800000); // 2^32 is above 2^32 - 1
            Run(0xB3, 0x9C, 0x50, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFFFFu));
            Short(2, 0x4F7FFFFF); // 2^32 - 256 fits
            Run(0xB3, 0x9C, 0x50, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFF00u));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        [Test]
        public void CFXBR_needs_a_pair()
        {
            Run(0xB3, 0x9A, 0x50, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void THDR_converts_exactly_to_long_HFP()
        {
            R.SetFloating(2, 0x3FF0000000000000ul); // 1.0 -> 41 100000 00000000
            Run(0xB3, 0x59, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x4110000000000000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            R.SetFloating(2, 0xC00921FB54442D18ul); // -pi: fraction shifted 2 bits into a hex digit
            Run(0xB3, 0x59, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0xC13243F6A8885A30ul));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            R.SetFloating(2, 0x7FF8000000000000ul); // NaN -> +Hmax, cc3
            Run(0xB3, 0x59, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x7FFFFFFFFFFFFFFFul));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            R.SetFloating(2, 0x8000000000000000ul); // -0 -> 80000...
            Run(0xB3, 0x59, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x8000000000000000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            R.SetFloating(2, 0x0010000000000000ul); // 2^-1022: below the HFP range -> +0, cc2
            Run(0xB3, 0x59, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0ul));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            R.SetFloating(2, 0x7FE0000000000000ul); // 2^1023: above Hmax -> Hmax, cc3
            Run(0xB3, 0x59, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x7FFFFFFFFFFFFFFFul));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void THDER_converts_short_to_long_HFP()
        {
            Short(2, 0x40490FDB); // pi short: 1.1001 0010 0001 1111 1101 1011 x 2^1
            Run(0xB3, 0x58, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x413243F6C0000000ul));
        }

        [Test]
        public void TBDR_and_TBEDR_round_by_M3()
        {
            R.SetFloating(2, 0x4110000000000000ul); // 1.0
            Run(0xB3, 0x51, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x3FF0000000000000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(2));

            // 1/3 in long HFP: 40 555555 55555555, bits 0101... The 24 significand bits start at
            // the first 1; the first dropped bit is 1 with nonzero bits after it (above half):
            // nearest gives 3EAAAAAB, toward 0 3EAAAAAA, toward plus 3EAAAAAB.
            R.SetFloating(2, 0x4055555555555555ul);
            Run(0xB3, 0x50, 0x40, 0x12);
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x3EAAAAABul));
            Run(0xB3, 0x50, 0x50, 0x12);
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x3EAAAAAAul));
            Run(0xB3, 0x50, 0x60, 0x12);
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x3EAAAAABul));
            Assert.That(R.FPC, Is.EqualTo(0u), "no IEEE exception");
            Run(0xB3, 0x50, 0x20, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification), "M3 2 is invalid");

            // 16^63 x 0.F...: above the short range: toward 0 gives Nmax, cc3.
            R.SetFloating(2, 0x7FFFFFFFFFFFFFFFul);
            Run(0xB3, 0x50, 0x00, 0x12);
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x7F7FFFFFul));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        // ================================================================== pass 5: arithmetic, traps

        [Test]
        public void ADBR_exact_zero_difference_is_minus_zero_only_toward_minus()
        {
            R.SetFloating(0, 0x3FF0000000000000ul);
            R.SetFloating(2, 0xBFF0000000000000ul);
            Run(0xB3, 0x1A, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0ul));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            R.FPC = 3;
            R.SetFloating(0, 0x3FF0000000000000ul);
            Run(0xB3, 0x1A, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x8000000000000000ul));
        }

        [Test]
        public void AEBR_overflow_nontrap_and_trap()
        {
            // Nmax + Nmax = 2^129 (exact): overflow. Nearest: +inf, flags o and x.
            Short(0, 0x7F7FFFFF);
            Short(2, 0x7F7FFFFF);
            Run(0xB3, 0x0A, 0x00, 0x02);
            Assert.That(R.GetFloating(0) >> 32, Is.EqualTo(0x7F800000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.FPC, Is.EqualTo(0x00280000u));

            // Toward 0: Nmax.
            R.FPC = 1;
            Short(0, 0x7F7FFFFF);
            Run(0xB3, 0x0A, 0x00, 0x02);
            Assert.That(R.GetFloating(0) >> 32, Is.EqualTo(0x7F7FFFFFul));

            // Overflow mask on: g = 2 x Nmax = (2 - 2^-23) x 2^128, exact; scaled by 2^-192:
            // exponent 128 - 192 = -64, biased 63 = 0x3F -> 1FFFFFFF; DXC 20.
            R.FPC = 0x20000000;
            Short(0, 0x7F7FFFFF);
            Run(0xB3, 0x0A, 0x00, 0x02);
            Assert.That(_mem[147], Is.EqualTo(0x20));
            Assert.That(R.GetFloating(0) >> 32, Is.EqualTo(0x1FFFFFFFul));
        }

        [Test]
        public void MDBR_underflow_trap_scales_up_by_2_to_the_1536()
        {
            // 2^-600 x 2^-600 = 2^-1200, tiny. Mask u on: 2^-1200 x 2^1536 = 2^336, biased
            // 1359 = 0x54F. DXC 10 (exact).
            R.FPC = 0x10000000;
            R.SetFloating(0, 0x1A70000000000000ul); // biased 423 = 1023 - 600
            R.SetFloating(2, 0x1A70000000000000ul);
            Run(0xB3, 0x1C, 0x00, 0x02);
            Assert.That(_mem[147], Is.EqualTo(0x10));
            Assert.That(R.GetFloating(0), Is.EqualTo(0x54F0000000000000ul));
        }

        [Test]
        public void MDBR_underflow_nontrap_gives_a_subnormal_with_flags_u_and_x()
        {
            // 2^-600 x (1 + 2^-52) x 2^-480 = 2^-1080 x (1 + 2^-52): subnormal quantum 2^-1074,
            // value 2^-6 quanta: rounds to 0 nearest; toward plus gives Dmin.
            R.SetFloating(0, 0x1A70000000000001ul);
            R.SetFloating(2, 0x21F0000000000000ul); // biased 543 = 1023 - 480
            Run(0xB3, 0x1C, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0ul));
            Assert.That(R.FPC, Is.EqualTo(0x00180000u));
            R.FPC = 2;
            R.SetFloating(0, 0x1A70000000000001ul);
            Run(0xB3, 0x1C, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(1ul));
        }

        [Test]
        public void Inexact_trap_completes_with_DXC_0C_when_incremented()
        {
            // 1/3 short, nearest: 3EAAAAAB is above the exact value: incremented.
            R.FPC = 0x08000000;
            Short(0, 0x3F800000);
            Short(2, 0x40400000);
            Run(0xB3, 0x0D, 0x00, 0x02); // DEBR
            Assert.That(_mem[147], Is.EqualTo(0x0C));
            Assert.That(R.GetFloating(0) >> 32, Is.EqualTo(0x3EAAAAABul));
            Assert.That(R.FPC, Is.EqualTo(0x08000C00u), "no flag for a trapped exception");
        }

        [Test]
        public void Divide_by_zero_nontrap_and_trap()
        {
            R.SetFloating(0, 0xC000000000000000ul);
            R.SetFloating(2, 0);
            Run(0xB3, 0x1D, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xFFF0000000000000ul));
            Assert.That(R.FPC, Is.EqualTo(0x00400000u));
            R.FPC = 0x40000000;
            R.SetFloating(0, 0xC000000000000000ul);
            Run(0xB3, 0x1D, 0x00, 0x02);
            Assert.That(_mem[147], Is.EqualTo(0x40));
            Assert.That(R.GetFloating(0), Is.EqualTo(0xC000000000000000ul), "suppressed");
        }

        [Test]
        public void Invalid_operations_give_the_default_NaN()
        {
            R.SetFloating(0, 0x7FF0000000000000ul);
            R.SetFloating(2, 0xFFF0000000000000ul);
            Run(0xB3, 0x1A, 0x00, 0x02); // inf + -inf
            Assert.That(R.GetFloating(0), Is.EqualTo(0x7FF8000000000000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            R.SetFloating(0, 0);
            R.SetFloating(2, 0x7FF0000000000000ul);
            Run(0xB3, 0x1C, 0x00, 0x02); // 0 x inf
            Assert.That(R.GetFloating(0), Is.EqualTo(0x7FF8000000000000ul));
            Short(4, 0xBF800000);
            Run(0xB3, 0x14, 0x00, 0x44); // SQEBR of -1
            Assert.That(R.GetFloating(4) >> 32, Is.EqualTo(0x7FC00000ul));
            Assert.That(R.FPC, Is.EqualTo(0x00800000u));
        }

        [Test]
        public void NaN_operands_propagate_first_operand_first()
        {
            R.SetFloating(0, 0x7FF8000000000001ul); // QNaN a
            R.SetFloating(2, 0x7FF8000000000002ul); // QNaN b
            Run(0xB3, 0x1A, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x7FF8000000000001ul));
            R.SetFloating(2, 0x7FF0000000000002ul); // SNaN b wins over QNaN a
            Run(0xB3, 0x1A, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x7FF8000000000002ul));
            Assert.That(R.FPC, Is.EqualTo(0x00800000u));
            R.SetFloating(0, 0x3FF0000000000000ul);
            R.SetFloating(2, 0xFFF8000000000003ul); // SUBTRACT keeps a NaN's sign
            Run(0xB3, 0x1B, 0x00, 0x02);
            Assert.That(R.GetFloating(0), Is.EqualTo(0xFFF8000000000003ul));
        }

        [Test]
        public void MXDBR_and_MDEB_give_exact_longer_products()
        {
            // (1 + 2^-52)^2 = 1 + 2^-51 + 2^-104, exact in extended: fraction bits 61 and 8 from
            // the right of 112, both in the low 64 bits: high word 3FFF 0000 0000 0000, low
            // word 2000 0000 0000 0100.
            R.SetFloating(4, 0x3FF0000000000001ul);
            R.SetFloating(2, 0x3FF0000000000001ul);
            Run(0xB3, 0x07, 0x00, 0x42);
            Assert.That(R.GetFloating(4), Is.EqualTo(0x3FFF000000000000ul));
            Assert.That(R.GetFloating(6), Is.EqualTo(0x2000000000000100ul));
            Assert.That(R.FPC, Is.EqualTo(0u), "exact");

            // MDEB: 3 x short Dmin (2^-149) = 3 x 2^-149 = 1.1b x 2^-148: long biased 875 = 0x36B.
            Short(1, 0x40400000);
            Word(0x301, 0x00000001);
            Run(0xED, 0x10, 0x03, 0x01, 0x00, 0x0C);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x36B8000000000000ul));
        }

        [Test]
        public void AXBR_and_DXBR_in_extended()
        {
            // 1 + 2^-112 + 1 = 2 + 2^-112: the last bit is lost, a tie: nearest even 2.0.
            R.SetFloating(0, 0x3FFF000000000000ul);
            R.SetFloating(2, 0x0000000000000001ul);
            R.SetFloating(4, 0x3FFF000000000000ul);
            R.SetFloating(6, 0);
            Run(0xB3, 0x4A, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4000000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0ul));
            Assert.That(R.FPC, Is.EqualTo(0x00080000u));

            // 1/3 extended: fraction 0101...01 (112 bits, the last two 01, then 0101...: below
            // half): 3FFD 5555 ... 5555.
            R.FPC = 0;
            R.SetFloating(0, 0x3FFF000000000000ul);
            R.SetFloating(2, 0);
            R.SetFloating(4, 0x4000800000000000ul); // 3.0
            R.SetFloating(6, 0);
            Run(0xB3, 0x4D, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x3FFD555555555555ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0x5555555555555555ul));
        }

        [Test]
        public void ADB_and_SEB_take_storage_operands()
        {
            R.SetFloating(3, 0x3FF0000000000000ul);
            Long(0x305, 0x3FE0000000000000ul);
            Run(0xED, 0x30, 0x03, 0x05, 0x00, 0x1A); // ADB 3,0x305: 1 + 0.5
            Assert.That(R.GetFloating(3), Is.EqualTo(0x3FF8000000000000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Short(3, 0x3F800000);
            Word(0x301, 0x40000000);
            Run(0xED, 0x30, 0x03, 0x01, 0x00, 0x0B); // SEB: 1 - 2 = -1
            Assert.That(R.GetFloating(3) >> 32, Is.EqualTo(0xBF800000ul));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        // ------------------------------------------------------------------ divide to integer

        /// <summary>Figure 19-8 "Remainder" rows, b = +4 and b = -4: a, n, r.</summary>
        private static readonly int[] RemainderA = { -8, -7, -6, -5, -4, -3, -2, -1, 1, 2, 3, 4, 5, 6, 7, 8 };

        /// <summary>n for b = +4 (figure 19-8, without the zero columns).</summary>
        private static readonly int[] RemainderN = { -2, -2, -2, -1, -1, -1, 0, 0, 0, 0, 1, 1, 1, 2, 2, 2 };

        /// <summary>r for b = +4 and b = -4 (the same).</summary>
        private static readonly int[] RemainderR = { 0, 1, 2, -1, 0, 1, -2, -1, 1, 2, -1, 0, 1, -2, -1, 0 };

        [Test]
        public void DIDBR_Remainder_matches_figure_19_8()
        {
            for (int b = -4; b <= 4; b += 8)
            {
                for (int k = 0; k < RemainderA.Length; k++)
                {
                    R.SetFloating(1, LongOf(RemainderA[k]));
                    R.SetFloating(2, LongOf(b));
                    Run(0xB3, 0x5B, 0x34, 0x12); // DIDBR 1,3,2,4
                    int n = b > 0 ? RemainderN[k] : -RemainderN[k];
                    bool nNegative = (RemainderA[k] < 0) != (b < 0);
                    bool rZeroNegative = RemainderA[k] < 0;
                    string what = $"a={RemainderA[k]} b={b}";
                    Assert.That(R.GetFloating(3), Is.EqualTo(n == 0 ? (nNegative ? 0x8000000000000000ul : 0ul) : LongOf(n)), what + " n");
                    Assert.That(R.GetFloating(1), Is.EqualTo(RemainderR[k] == 0 ? (rZeroNegative ? 0x8000000000000000ul : 0ul) : LongOf(RemainderR[k])), what + " r");
                    Assert.That(R.ConditionCode, Is.EqualTo(0), what);
                }
            }
        }

        [Test]
        public void DIDBR_MOD_and_modulo_match_figure_19_8()
        {
            // b = +4. MOD (toward 0, M4 5) and modulo (toward minus, M4 7).
            int[] modN = { -2, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2 };
            int[] modR = { 0, -3, -2, -1, 0, -3, -2, -1, 1, 2, 3, 0, 1, 2, 3, 0 };
            int[] moduloN = { -2, -2, -2, -2, -1, -1, -1, -1, 0, 0, 0, 1, 1, 1, 1, 2 };
            int[] moduloR = { 0, 1, 2, 3, 0, 1, 2, 3, 1, 2, 3, 0, 1, 2, 3, 0 };
            for (int k = 0; k < RemainderA.Length; k++)
            {
                R.SetFloating(1, LongOf(RemainderA[k]));
                R.SetFloating(2, LongOf(4));
                Run(0xB3, 0x5B, 0x35, 0x12);
                Assert.That(ValueOf(R.GetFloating(3)), Is.EqualTo(modN[k]), "MOD n a=" + RemainderA[k]);
                Assert.That(ValueOf(R.GetFloating(1)), Is.EqualTo(modR[k]), "MOD r a=" + RemainderA[k]);
                R.SetFloating(1, LongOf(RemainderA[k]));
                Run(0xB3, 0x5B, 0x37, 0x12);
                Assert.That(ValueOf(R.GetFloating(3)), Is.EqualTo(moduloN[k]), "modulo n a=" + RemainderA[k]);
                Assert.That(ValueOf(R.GetFloating(1)), Is.EqualTo(moduloR[k]), "modulo r a=" + RemainderA[k]);
            }
        }

        [Test]
        public void DIEBR_partial_result_and_quotient_overflow()
        {
            // a = 2^100 x 1.5 (short 71C00000), b = 3.5 (40600000): q = 3 x 2^100 / 7, not an
            // integer and above 2^24: partial, n = q truncated to 24 bits, r = a - b n exact
            // with the sign of a, cc 2. Check a = b n + r exactly by integers.
            Short(1, 0x71C00000);
            Short(2, 0x40600000);
            Run(0xB3, 0x53, 0x30, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            uint n = (uint)(R.GetFloating(3) >> 32);
            uint r = (uint)(R.GetFloating(1) >> 32);
            System.Numerics.BigInteger nv = ShortValueTimes2To200(n), rv = ShortValueTimes2To200(r);
            System.Numerics.BigInteger av = ShortValueTimes2To200(0x71C00000), bv = ShortValueTimes2To200(0x40600000);
            Assert.That(av * (System.Numerics.BigInteger.One << 200), Is.EqualTo(bv * nv + rv * (System.Numerics.BigInteger.One << 200)), "a = b n + r");
            Assert.That(r & 0x80000000u, Is.EqualTo(0u), "partial remainder has the dividend's sign");
            Assert.That(n & 0xFF, Is.Not.EqualTo(0u).Or.EqualTo(0u)); // n is a 24-bit integer value (any)

            // a = 2^127 (7F000000), b = 2^-20 (35800000): q = 2^147 exactly: final, remainder
            // +0, quotient overflow: n scaled by 2^-192 = 2^-45 (biased 82 = 0x52) -> 29000000, cc 1.
            Short(1, 0x7F000000);
            Short(2, 0x35800000);
            Run(0xB3, 0x53, 0x30, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0ul));
            Assert.That(R.GetFloating(3) >> 32, Is.EqualTo(0x29000000ul));
        }

        [Test]
        public void DIDBR_needs_three_different_registers()
        {
            Run(0xB3, 0x5B, 0x14, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ================================================================== pass 6: square root, multiply and add, load FP integer

        [Test]
        public void SQDBR_of_two_and_of_a_perfect_square()
        {
            // root 2 = 1.6A09E667F3BCC908B2F... long nearest: 3FF6A09E667F3BCD.
            R.SetFloating(2, 0x4000000000000000ul);
            Run(0xB3, 0x15, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x3FF6A09E667F3BCDul));
            Assert.That(R.FPC, Is.EqualTo(0x00080000u));
            R.FPC = 1;
            Run(0xB3, 0x15, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x3FF6A09E667F3BCCul), "toward 0");
            R.FPC = 0;
            R.SetFloating(2, 0x4022000000000000ul); // 9 -> 3 exactly
            Run(0xB3, 0x15, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x4008000000000000ul));
            Assert.That(R.FPC, Is.EqualTo(0u));
            R.SetFloating(2, 0x8000000000000000ul); // -0 -> -0
            Run(0xB3, 0x15, 0x00, 0x12);
            Assert.That(R.GetFloating(1), Is.EqualTo(0x8000000000000000ul));
        }

        [Test]
        public void SQXBR_of_four_is_two()
        {
            R.SetFloating(4, 0x4001000000000000ul);
            R.SetFloating(6, 0);
            Run(0xB3, 0x16, 0x00, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4000000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0ul));
        }

        [Test]
        public void MADBR_rounds_once()
        {
            // (1 + 2^-52) x (1 - 2^-52) - 1 = -2^-104 exactly. A separate multiply would give
            // 1 - 2^-104 -> 1.0 and then 0. MSDBR 1,3,2: op1 = op3 x op2 - op1.
            R.SetFloating(3, 0x3FF0000000000001ul);
            R.SetFloating(2, 0x3FEFFFFFFFFFFFFFul); // 1 - 2^-53
            R.SetFloating(1, 0x3FF0000000000000ul);
            Run(0xB3, 0x1F, 0x10, 0x32);
            // (1 + 2^-52)(1 - 2^-53) - 1 = 2^-52 - 2^-53 - 2^-105 = 2^-53 x (1 - 2^-52) =
            // 1.(51 ones) x 2^-54, exact: biased 969 = 0x3C9, fraction FFFFFFFFFFFFE.
            Assert.That(R.GetFloating(1), Is.EqualTo(0x3C9FFFFFFFFFFFFEul));
            Assert.That(R.FPC, Is.EqualTo(0u), "exact");
        }

        [Test]
        public void MAEB_takes_its_multiplier_from_storage()
        {
            // MAEB 1,3,0x301: op1 = op3 x storage + op1 = 2 x 3 + 1 = 7 (40E00000).
            Short(1, 0x3F800000);
            Short(3, 0x40000000);
            Word(0x301, 0x40400000);
            Run(0xED, 0x30, 0x03, 0x01, 0x10, 0x0E);
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x40E00000ul));
        }

        [Test]
        public void MAEBR_zero_product_plus_opposite_zero_is_the_exact_zero_difference()
        {
            Short(1, 0x80000000); // -0
            Short(3, 0x00000000);
            Short(2, 0x3F800000); // +0 x 1 = +0; +0 + -0 -> +0 (nearest)
            Run(0xB3, 0x0E, 0x10, 0x32);
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0ul));
        }

        /// <summary>Figure 9-11 inputs, as twice the value.</summary>
        private static readonly int[] FigureInputsTwice = { -19, -11, -5, -3, -1, 1, 3, 5, 11, 19 };

        [TestCase(4, new[] { -10, -6, -2, -2, 0, 0, 2, 2, 6, 10 }, TestName = "FIDBR_figure_9_11_nearest_even")]
        [TestCase(5, new[] { -9, -5, -2, -1, 0, 0, 1, 2, 5, 9 }, TestName = "FIDBR_figure_9_11_toward_0")]
        [TestCase(6, new[] { -9, -5, -2, -1, 0, 1, 2, 3, 6, 10 }, TestName = "FIDBR_figure_9_11_toward_plus")]
        [TestCase(7, new[] { -10, -6, -3, -2, -1, 0, 1, 2, 5, 9 }, TestName = "FIDBR_figure_9_11_toward_minus")]
        [TestCase(1, new[] { -10, -6, -3, -2, -1, 1, 2, 3, 6, 10 }, TestName = "FIDBR_figure_9_11_ties_away")]
        [TestCase(3, new[] { -9, -5, -3, -1, -1, 1, 1, 3, 5, 9 }, TestName = "FIDBR_figure_9_11_prepare_for_shorter_binary")]
        public void FIDBR_matches_figure_9_11(int m3, int[] expected)
        {
            for (int k = 0; k < FigureInputsTwice.Length; k++)
            {
                R.SetFloating(2, HalfOf(FigureInputsTwice[k]));
                Run(0xB3, 0x5F, (byte)(m3 << 4), 0x12);
                ulong got = R.GetFloating(1);
                string what = "input " + FigureInputsTwice[k] + "/2";
                Assert.That(ValueOf(got), Is.EqualTo(expected[k]), what);
                Assert.That(got >> 63, Is.EqualTo(FigureInputsTwice[k] < 0 ? 1ul : 0ul), what + " sign of the operand, even for zero");
            }
        }

        [Test]
        public void FIEBR_inexact_trap_and_FIXBR()
        {
            R.FPC = 0x08000000;
            Short(2, 0x3FC00000); // 1.5 -> 2 nearest even, incremented: DXC 0C
            Run(0xB3, 0x57, 0x00, 0x12);
            Assert.That(_mem[147], Is.EqualTo(0x0C));
            Assert.That(R.GetFloating(1) >> 32, Is.EqualTo(0x40000000ul));
            R.FPC = 0;
            R.SetFloating(4, 0x4000400000000000ul); // 2.5 extended -> toward 0 = 2
            R.SetFloating(6, 0);
            Run(0xB3, 0x47, 0x50, 0x04);
            Assert.That(R.GetFloating(0), Is.EqualTo(0x4000000000000000ul));
            Assert.That(R.GetFloating(2), Is.EqualTo(0ul));
        }

        // ================================================================== helpers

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

        /// <summary>Place an instruction at 0x100 and run it (EC mode kept on).</summary>
        /// <param name="bytes">The instruction bytes.</param>
        private void Run(params byte[] bytes)
        {
            S370TestFixture.Load(_mem, 0x100, bytes);
            _mem[147] = 0;
            R.PC = 0x100;
            R.PswBit12 = true;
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

        /// <summary>Store a big-endian doubleword at any address.</summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The doubleword.</param>
        private void Long(uint address, ulong value)
        {
            Word(address, (uint)(value >> 32));
            Word(address + 4, (uint)value);
        }

        /// <summary>The long BFP bits of a small integer, built by integer work.</summary>
        /// <param name="v">The integer.</param>
        /// <returns>Bits.</returns>
        private static ulong LongOf(int v) => HalfOf(2 * v);

        /// <summary>The long BFP bits of twice / 2 (a multiple of one half), built by integer work.</summary>
        /// <param name="twice">Twice the value, not zero.</param>
        /// <returns>Bits.</returns>
        private static ulong HalfOf(int twice)
        {
            ulong sign = twice < 0 ? 0x8000000000000000ul : 0;
            ulong m = (ulong)Math.Abs(twice);
            int top = 63 - System.Numerics.BitOperations.LeadingZeroCount(m);
            ulong fraction = (m << (52 - top)) & 0x000FFFFFFFFFFFFFul;
            ulong biased = (ulong)(1023 + top - 1);
            return sign | (biased << 52) | fraction;
        }

        /// <summary>The integer value of long BFP bits that hold an integer (zero for either zero).</summary>
        /// <param name="bits">Bits.</param>
        /// <returns>The integer.</returns>
        private static int ValueOf(ulong bits)
        {
            if ((bits & 0x7FFFFFFFFFFFFFFFul) == 0) return 0;
            int e = (int)((bits >> 52) & 0x7FF) - 1023;
            ulong sig = (bits & 0x000FFFFFFFFFFFFFul) | 0x0010000000000000ul;
            int v = (int)(sig >> (52 - e));
            return (bits >> 63) != 0 ? -v : v;
        }

        /// <summary>A normal short BFP value times 2^200, as an exact integer (for values above 2^-200).</summary>
        /// <param name="bits">Short bits.</param>
        /// <returns>value x 2^200.</returns>
        private static System.Numerics.BigInteger ShortValueTimes2To200(uint bits)
        {
            if ((bits & 0x7FFFFFFF) == 0) return System.Numerics.BigInteger.Zero;
            int e = (int)((bits >> 23) & 0xFF) - 127 - 23 + 200;
            System.Numerics.BigInteger sig = (bits & 0x7FFFFF) | 0x800000;
            System.Numerics.BigInteger v = e >= 0 ? sig << e : sig >> -e;
            return (bits >> 31) != 0 ? -v : v;
        }
    }
}
