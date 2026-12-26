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
    /// The first working set of general instructions, each against its page in GA22-7000-4.
    /// Every test: set registers and storage, run one instruction at 0x100, check the result.
    /// </summary>
    [TestFixture]
    public class S370GeneralInstructionTests
    {
        /// <summary>The CPU under test.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp() => NewCpu(S370Model.System370);

        /// <summary>Build a fresh CPU for a model.</summary>
        /// <param name="model">The model.</param>
        private void NewCpu(S370Model model)
        {
            (_cpu, _mem) = S370TestFixture.Create(model);
        }

        /// <summary>Place an instruction at 0x100 and run it.</summary>
        /// <param name="bytes">The instruction bytes.</param>
        private void Run(params byte[] bytes)
        {
            S370TestFixture.Load(_mem, 0x100, bytes);
            R.PC = 0x100;
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(1));
        }

        /// <summary>Assert that the CPU did not stop.</summary>
        private void AssertRunning() => Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE), _cpu.LastStopReason);

        // ------------------------------------------------------------ ADD (page 117)

        [TestCase(5u, 7u, 12u, 2)]
        [TestCase(5u, 0xFFFFFFFBu, 0u, 0)]
        [TestCase(5u, 0xFFFFFFF0u, 0xFFFFFFF5u, 1)]
        [TestCase(0xFFFFFFFFu, 3u, 2u, 2)]
        public void AR_sum_and_condition_code(uint a, uint b, uint sum, int cc)
        {
            R.SetGeneral(1, a);
            R.SetGeneral(2, b);
            Run(0x1A, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(sum));
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
            Assert.That(R.PC, Is.EqualTo(0x102u));
            AssertRunning();
        }

        [Test]
        public void AR_overflow_masked_sets_CC3_and_keeps_wrapped_sum()
        {
            R.SetGeneral(1, 0x7FFFFFFF);
            R.SetGeneral(2, 1);
            Run(0x1A, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x80000000u), "a positive overflow yields a negative final sum");
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            AssertRunning();
        }

        [Test]
        public void AR_overflow_with_mask_bit_36_is_a_fixed_point_overflow_interruption()
        {
            R.ProgramMask = 0x8;
            R.SetGeneral(1, 0x80000000);
            R.SetGeneral(2, 0xFFFFFFFF);
            Run(0x1A, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x7FFFFFFFu), "a negative overflow results in a positive sum");
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.FixedPointOverflow));
            Assert.That(S370TestFixture.Cc(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw)), Is.EqualTo(3), "condition code in the old PSW");
        }

        [Test]
        public void A_adds_a_big_endian_fullword()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x01, 0x00, 0x00);
            R.SetGeneral(1, 0x10);
            R.SetGeneral(12, 0x400);
            Run(0x5A, 0x10, 0xC0, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00010010u));
        }

        [Test]
        public void AH_sign_extends_the_halfword()
        {
            S370TestFixture.Load(_mem, 0x400, 0xFF, 0xFE);
            R.SetGeneral(1, 10);
            Run(0x4A, 0x10, 0x04, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(8u));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        // ------------------------------------------------------------ loads (pages 130-131)

        [Test]
        public void L_and_ST_move_a_word_big_endian()
        {
            S370TestFixture.Load(_mem, 0x400, 0x12, 0x34, 0x56, 0x78);
            Run(0x58, 0x30, 0x04, 0x00);
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x12345678u));
            Run(0x50, 0x30, 0x05, 0x00);
            Assert.That(_mem[0x500], Is.EqualTo(0x12));
            Assert.That(_mem[0x503], Is.EqualTo(0x78));
        }

        [Test]
        public void L_with_index_and_base_adds_both_and_register_0_means_none()
        {
            S370TestFixture.Load(_mem, 0x434, 0xCA, 0xFE, 0xBA, 0xBE);
            R.SetGeneral(0, 0x1000);
            R.SetGeneral(3, 0x30);
            R.SetGeneral(12, 0x400);
            Run(0x58, 0x13, 0xC0, 0x04);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xCAFEBABEu));
            Run(0x58, 0x20, 0x04, 0x34);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0xCAFEBABEu), "X2 = 0 and B2 = 0 add nothing");
        }

        [Test]
        public void L_unaligned_is_allowed_on_System370()
        {
            S370TestFixture.Load(_mem, 0x401, 0x11, 0x22, 0x33, 0x44);
            Run(0x58, 0x10, 0x04, 0x01);
            AssertRunning();
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x11223344u));
        }

        [Test]
        public void L_unaligned_is_a_specification_exception_on_System360()
        {
            NewCpu(S370Model.System360);
            R.SetGeneral(1, 0xDEADBEEF);
            Run(0x58, 0x10, 0x04, 0x02);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xDEADBEEFu), "suppressed");
        }

        [Test]
        public void L_beyond_installed_storage_is_an_addressing_exception()
        {
            R.SetGeneral(12, S370TestFixture.DefaultStorage);
            Run(0x58, 0x10, 0xC0, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Addressing));
        }

        [Test]
        public void Store_with_a_mismatching_key_is_a_protection_exception_and_changes_nothing()
        {
            // GA22-7000-4 page 37: a store needs the keys to match. Block 0 has key 0, the
            // instruction at 0x100 is fetchable (fetch-protection bit 0), the store is not.
            R.ProtectionKey = 3;
            R.SetGeneral(1, 0x11223344);
            Run(0x50, 0x10, 0x04, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Protection));
            Assert.That(_mem[0x400], Is.EqualTo(0), "store suppressed");
        }

        [Test]
        public void Store_with_a_matching_key_is_allowed_and_sets_reference_and_change()
        {
            _cpu.StorageKeys.Set(0, 3 << 3);
            R.ProtectionKey = 3;
            R.SetGeneral(1, 0x11223344);
            Run(0x50, 0x10, 0x04, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(_mem[0x400], Is.EqualTo(0x11));
            Assert.That(_cpu.StorageKeys.Get(0) & 3, Is.EqualTo(3), "reference and change recorded");
        }

        [Test]
        public void Fetch_from_a_fetch_protected_block_with_another_key_is_a_protection_exception()
        {
            // Block 1 (0x800-0xFFF): key 5 with fetch protection. PSW key 3 may not read it.
            _cpu.StorageKeys.Set(1, (5 << 3) | 0x04);
            R.ProtectionKey = 3;
            Run(0x58, 0x10, 0x08, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Protection));
        }

        [Test]
        public void Fetch_from_a_block_without_fetch_protection_is_allowed_with_any_key()
        {
            _cpu.StorageKeys.Set(1, 5 << 3);
            _mem[0x800] = 0x7F;
            R.ProtectionKey = 3;
            Run(0x58, 0x10, 0x08, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x7F000000u));
        }

        [Test]
        public void LR_copies_and_leaves_CC()
        {
            R.ConditionCode = 2;
            R.SetGeneral(7, 0x80000001);
            Run(0x18, 0x47);
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x80000001u));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        [TestCase(0u, 0)]
        [TestCase(0x80000000u, 1)]
        [TestCase(1u, 2)]
        public void LTR_sets_CC_from_sign(uint v, int cc)
        {
            R.SetGeneral(2, v);
            Run(0x12, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(v));
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [Test]
        public void LCR_complements_and_maximum_negative_overflows_unchanged()
        {
            R.SetGeneral(2, 5);
            Run(0x13, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFFFBu));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            R.SetGeneral(2, 0x80000000);
            Run(0x13, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x80000000u));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void LH_sign_extends()
        {
            S370TestFixture.Load(_mem, 0x400, 0x80, 0x01);
            Run(0x48, 0x10, 0x04, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFF8001u));
        }

        [Test]
        public void LA_keeps_24_bits_and_zeroes_bits_0_to_7()
        {
            R.SetGeneral(3, 0xFFFFFFFF);
            Run(0x41, 0x13, 0x00, 0x02);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00000001u), "0xFFFFFFFF + 2 modulo 2^24");
        }

        [Test]
        public void LA_beyond_storage_does_not_check_access()
        {
            R.SetGeneral(3, 0x00FF0000);
            Run(0x41, 0x13, 0x00, 0x00);
            AssertRunning();
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00FF0000u));
        }

        [Test]
        public void IC_inserts_into_bits_24_to_31_only()
        {
            _mem[0x400] = 0xAB;
            R.SetGeneral(1, 0x11223344);
            Run(0x43, 0x10, 0x04, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x112233ABu));
        }

        [Test]
        public void ICM_inserts_under_mask_and_sets_CC_from_first_inserted_bit()
        {
            S370TestFixture.Load(_mem, 0x400, 0x81, 0x02);
            R.SetGeneral(1, 0x11223344);
            Run(0xBF, 0x1A, 0x04, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x81220244u), "mask 1010 fills bytes 0 and 2");
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void ICM_mask_zero_sets_CC0_and_changes_nothing()
        {
            R.SetGeneral(1, 0x11223344);
            R.ConditionCode = 2;
            Run(0xBF, 0x10, 0x04, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x11223344u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void STC_STH_STCM_store_the_right_bytes()
        {
            R.SetGeneral(1, 0x11223344);
            Run(0x42, 0x10, 0x04, 0x00);
            Run(0x40, 0x10, 0x04, 0x02);
            Run(0xBE, 0x15, 0x04, 0x04);
            Assert.That(_mem[0x400], Is.EqualTo(0x44));
            Assert.That(_mem[0x402], Is.EqualTo(0x33));
            Assert.That(_mem[0x403], Is.EqualTo(0x44));
            Assert.That(_mem[0x404], Is.EqualTo(0x22), "mask 0101 stores bytes 1 and 3");
            Assert.That(_mem[0x405], Is.EqualTo(0x44));
            Assert.That(_mem[0x406], Is.EqualTo(0x00));
        }

        // ------------------------------------------------------------ XOR, move, TS

        [Test]
        public void XC_of_a_field_with_itself_clears_it()
        {
            S370TestFixture.Load(_mem, 0x400, 1, 2, 3, 4);
            Run(0xD7, 0x03, 0x04, 0x00, 0x04, 0x00);
            Assert.That(_mem[0x400] | _mem[0x401] | _mem[0x402] | _mem[0x403], Is.EqualTo(0));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void XI_and_X_set_CC_1_for_nonzero()
        {
            _mem[0x400] = 0x0F;
            Run(0x97, 0xFF, 0x04, 0x00);
            Assert.That(_mem[0x400], Is.EqualTo(0xF0));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void MVC_one_byte_right_propagates_the_first_character()
        {
            _mem[0x400] = 0x40;
            _mem[0x401] = 0x11;
            _mem[0x402] = 0x22;
            Run(0xD2, 0x01, 0x04, 0x01, 0x04, 0x00);
            Assert.That(_mem[0x401], Is.EqualTo(0x40));
            Assert.That(_mem[0x402], Is.EqualTo(0x40));
        }

        [Test]
        public void MVI_stores_the_immediate_byte()
        {
            Run(0x92, 0x5C, 0x04, 0x10);
            Assert.That(_mem[0x410], Is.EqualTo(0x5C));
        }

        [Test]
        public void TS_sets_CC_from_bit_0_and_stores_all_ones()
        {
            _mem[0x400] = 0x00;
            Run(0x93, 0x00, 0x04, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_mem[0x400], Is.EqualTo(0xFF));
            Run(0x93, 0x00, 0x04, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        // ------------------------------------------------------------ branches (121-122)

        [Test]
        public void BALR_loads_link_information_then_branches()
        {
            R.ConditionCode = 2;
            R.ProgramMask = 0x5;
            R.SetGeneral(15, 0x2000);
            Run(0x05, 0xEF);
            Assert.That(R.GetGeneral(14), Is.EqualTo(0x65000102u), "ILC 1, CC 2, mask 0101, address 0x102");
            Assert.That(R.PC, Is.EqualTo(0x2000u));
        }

        [Test]
        public void BALR_with_same_register_branches_to_the_old_contents()
        {
            R.SetGeneral(14, 0x3000);
            Run(0x05, 0xEE);
            Assert.That(R.PC, Is.EqualTo(0x3000u));
            Assert.That(R.GetGeneral(14) & 0xFFFFFF, Is.EqualTo(0x102u));
        }

        [Test]
        public void BALR_with_R2_zero_links_without_branching()
        {
            Run(0x05, 0xC0);
            Assert.That(R.PC, Is.EqualTo(0x102u));
            Assert.That(R.GetGeneral(12), Is.EqualTo(0x40000102u));
        }

        [Test]
        public void BAL_link_has_ILC_2()
        {
            Run(0x45, 0xE0, 0x02, 0x00);
            Assert.That(R.GetGeneral(14) >> 30, Is.EqualTo(2u));
            Assert.That(R.PC, Is.EqualTo(0x200u));
        }

        [TestCase(0, 8, true)]
        [TestCase(1, 4, true)]
        [TestCase(2, 2, true)]
        [TestCase(3, 1, true)]
        [TestCase(0, 7, false)]
        [TestCase(3, 14, false)]
        public void BC_mask_selects_condition_codes(int cc, int mask, bool taken)
        {
            R.ConditionCode = cc;
            Run(0x47, (byte)(mask << 4), 0x02, 0x00);
            Assert.That(R.PC, Is.EqualTo(taken ? 0x200u : 0x104u));
        }

        [Test]
        public void BCR_with_R2_zero_never_branches()
        {
            Run(0x07, 0xF0);
            Assert.That(R.PC, Is.EqualTo(0x102u));
            AssertRunning();
        }

        [Test]
        public void BCT_counts_down_and_falls_through_at_zero()
        {
            R.SetGeneral(3, 2);
            Run(0x46, 0x30, 0x02, 0x00);
            Assert.That(R.PC, Is.EqualTo(0x200u));
            Run(0x46, 0x30, 0x02, 0x00);
            Assert.That(R.GetGeneral(3), Is.EqualTo(0u));
            Assert.That(R.PC, Is.EqualTo(0x104u));
        }

        [Test]
        public void BCTR_with_R2_zero_counts_without_branching()
        {
            R.SetGeneral(3, 0);
            Run(0x06, 0x30);
            Assert.That(R.GetGeneral(3), Is.EqualTo(0xFFFFFFFFu));
            Assert.That(R.PC, Is.EqualTo(0x102u));
        }

        // ------------------------------------------------------------ EXECUTE (129)

        [Test]
        public void EX_ORs_R1_into_the_MVC_length()
        {
            // Subject at 0x300: MVC 0x500(1),0x400 with length field 0; R2 low byte = 3 -> 4 bytes.
            S370TestFixture.Load(_mem, 0x300, 0xD2, 0x00, 0x05, 0x00, 0x04, 0x00);
            S370TestFixture.Load(_mem, 0x400, 1, 2, 3, 4, 5);
            R.SetGeneral(2, 0xFFFFFF03);
            Run(0x44, 0x20, 0x03, 0x00);
            AssertRunning();
            Assert.That(_mem[0x503], Is.EqualTo(4));
            Assert.That(_mem[0x504], Is.EqualTo(0), "only four bytes");
            Assert.That(_mem[0x301], Is.EqualTo(0), "storage not changed by the OR");
            Assert.That(R.PC, Is.EqualTo(0x104u));
        }

        [Test]
        public void EX_of_BALR_links_with_ILC_2_and_address_past_EX()
        {
            S370TestFixture.Load(_mem, 0x300, 0x05, 0xEF);
            R.SetGeneral(15, 0x2000);
            Run(0x44, 0x00, 0x03, 0x00);
            Assert.That(R.GetGeneral(14), Is.EqualTo(0x80000104u));
            Assert.That(R.PC, Is.EqualTo(0x2000u));
        }

        [Test]
        public void EX_of_EX_is_an_execute_exception()
        {
            S370TestFixture.Load(_mem, 0x300, 0x44, 0x00, 0x03, 0x00);
            Run(0x44, 0x00, 0x03, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Execute));
        }

        [Test]
        public void EX_of_an_odd_address_is_a_specification_exception()
        {
            Run(0x44, 0x00, 0x03, 0x01);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void SVC_stores_the_old_PSW_with_its_code_and_loads_the_new_PSW()
        {
            // SVC new PSW at 96: supervisor state, address 0x400.
            S370TestFixture.Load(_mem, 96, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x04, 0x00);
            Run(0x0A, 0x23); // at 0x100
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            ulong old = S370TestFixture.ReadPsw(_mem, S370TestFixture.SupervisorCallOldPsw);
            Assert.That(S370TestFixture.Code(old), Is.EqualTo(35), "interruption code = I field");
            Assert.That(S370TestFixture.Ilc(old), Is.EqualTo(1));
            Assert.That(S370TestFixture.Address(old), Is.EqualTo(0x102u), "next instruction");
            Assert.That(R.PC, Is.EqualTo(0x400u));
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None), "an SVC is not a program interruption");
        }

        // ------------------------------------------------------------ a small program

        [Test]
        public void Loop_sums_1_to_10()
        {
            // 0x100 SR? not yet; use XR 1,1 to clear, LA 2,10, AR 1,2, BCT 2,0x104, then SVC 0.
            byte[] program =
            {
                0x17, 0x11,             // 100 XR 1,1
                0x41, 0x20, 0x00, 0x0A, // 102 LA 2,10
                0x1A, 0x12,             // 106 AR 1,2
                0x46, 0x20, 0x01, 0x06, // 108 BCT 2,0x106
                0x0A, 0x00,             // 10C SVC 0
            };
            S370TestFixture.Load(_mem, 0x100, program);
            S370TestFixture.Load(_mem, 96, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00); // SVC new PSW: wait
            R.PC = 0x100;
            long n = _cpu.ExecuteMany(1000);
            Assert.That(R.GetGeneral(1), Is.EqualTo(55u));
            Assert.That(n, Is.EqualTo(2 + 10 + 10 + 1));
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.WAIT), "the SVC new PSW is a wait PSW");
        }
    }
}
