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
    /// <summary>LPSW, SSM, SPKA, IPK, LCTL, STCTL (GA22-7000-4 pages 104-111).</summary>
    [TestFixture]
    public class S370ControlTests
    {
        /// <summary>The CPU under test.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp() => (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);

        /// <summary>Run the bytes at 0x100.</summary>
        /// <param name="code">The instruction.</param>
        private void Run(params byte[] code)
        {
            S370TestFixture.Load(_mem, 0x100, code);
            R.PC = 0x100;
            _cpu.ExecuteOne();
        }

        [Test]
        public void LPSW_loads_a_BC_PSW_but_not_bits_16_to_33()
        {
            R.InterruptionCode = 0x1234;
            R.InstructionLengthCode = 2;
            // System mask FF, key 0, M=1, problem state, int code FFFF (ignored);
            // ILC 3 (ignored), CC 2, program mask 5, address 002000.
            S370TestFixture.Load(_mem, 0x400, 0xFF, 0x05, 0xFF, 0xFF, 0xE5, 0x00, 0x20, 0x00);
            Run(0x82, 0x00, 0x04, 0x00);
            Assert.That(R.PC, Is.EqualTo(0x2000u));
            Assert.That(R.SystemMask, Is.EqualTo(0xFF));
            Assert.That(R.MachineCheckMask, Is.True);
            Assert.That(R.ProblemState, Is.True);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.ProgramMask, Is.EqualTo(5));
            Assert.That(R.InterruptionCode, Is.EqualTo(0x1234), "bits 16-31 not loaded");
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        [Test]
        public void LPSW_with_wait_bit_enters_the_wait_state()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x0B, 0xAD);
            Run(0x82, 0x00, 0x04, 0x00);
            Assert.That(R.WaitState, Is.True);
            Assert.That((_cpu.StopMode & StopMode.WAIT) != 0, Is.True);
        }

        /// <summary>
        /// EC-mode PSW (GA22-7000-4 page 33): I/O and external masks in bits 6-7, bit 12 one,
        /// condition code in bits 18-19, address in 40-63.
        /// </summary>
        [Test]
        public void LPSW_loads_an_EC_mode_PSW()
        {
            S370TestFixture.Load(_mem, 0x400, 0x03, 0x58, 0x20, 0x00, 0x00, 0x00, 0x20, 0x00);
            Run(0x82, 0x00, 0x04, 0x00);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE), _cpu.LastStopReason);
            Assert.That(R.PswBit12, Is.True);
            Assert.That(R.SystemMask, Is.EqualTo(0x03));
            Assert.That(R.ProtectionKey, Is.EqualTo(5));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.PC, Is.EqualTo(0x2000u));
            Assert.That(R.Psw, Is.EqualTo(0x0358200000002000ul), "EC layout packs back unchanged");
        }

        /// <summary>
        /// A one in an unassigned EC bit (bit 16) is a specification exception right after the
        /// PSW becomes active, ILC 0, and the invalid PSW is the old PSW (page 34).
        /// </summary>
        [Test]
        public void LPSW_of_an_EC_PSW_with_an_unassigned_bit_is_a_specification_exception()
        {
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x08, 0x80, 0x00, 0x00, 0x00, 0x20, 0x00);
            Run(0x82, 0x00, 0x04, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            Assert.That(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw), Is.EqualTo(0x0008800000002000ul), "invalid PSW stored unmodified");
            Assert.That(_mem[140], Is.EqualTo(0));
            Assert.That(_mem[141], Is.EqualTo(0), "ILC 0");
            Assert.That((_mem[142] << 8) | _mem[143], Is.EqualTo(6), "code at 142-143 in EC mode");
        }

        /// <summary>
        /// On a System/360, bit 12 is the USASCII-8 bit (A22-6821-7 page 71): a valid PSW that
        /// switches the decimal codes; the CPU runs on under it.
        /// </summary>
        [Test]
        public void LPSW_with_bit_12_on_System360_enters_USASCII8_mode()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System360);
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00, 0x20, 0x00);
            Run(0x82, 0x00, 0x04, 0x00);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(_cpu.UsAscii8, Is.True);
            Assert.That(R.PC, Is.EqualTo(0x2000u));
        }

        /// <summary>
        /// A program interruption with an EC-mode current PSW puts the code at 142-143 and the
        /// ILC in bits 5-6 of byte 141 (GA22-7000-4 "Program Interruption").
        /// </summary>
        [Test]
        public void Program_interruption_in_EC_mode_stores_the_codes_at_140()
        {
            R.Psw = 0x0008000000000100ul;
            S370TestFixture.Load(_mem, 0x100, 0x00, 0x00);
            _cpu.ExecuteOne();
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
            Assert.That(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw), Is.EqualTo(0x0008000000000102ul));
            Assert.That(_mem[141], Is.EqualTo(1 << 1), "ILC 1 in bits 5-6");
            Assert.That((_mem[142] << 8) | _mem[143], Is.EqualTo(1));
        }

        /// <summary>
        /// SSM putting a one into an unassigned EC system-mask bit: specification after the
        /// instruction, ILC 2, address updated (page 34).
        /// </summary>
        [Test]
        public void SSM_setting_an_unassigned_EC_bit_is_a_specification_exception_with_ILC_2()
        {
            R.Psw = 0x0008000000000100ul;
            _mem[0x500] = 0x80;
            S370TestFixture.Load(_mem, 0x100, 0x80, 0x00, 0x05, 0x00);
            _cpu.ExecuteOne();
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            Assert.That(_mem[141], Is.EqualTo(2 << 1), "ILC 2");
            Assert.That(S370TestFixture.Address(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw)), Is.EqualTo(0x104u));
        }

        /// <summary>
        /// An invalid program new PSW gives a series of interruptions (page 35), one per step,
        /// never a recursion inside one step.
        /// </summary>
        [Test]
        public void Invalid_program_new_PSW_interrupts_again_on_the_next_step()
        {
            S370TestFixture.Load(_mem, 104, 0x00, 0x08, 0x80, 0x00, 0x00, 0x00, 0x30, 0x00);
            S370TestFixture.Load(_mem, 0x100, 0x00, 0x00);
            R.PC = 0x100;
            _cpu.ExecuteOne();
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
            Assert.That(R.PC, Is.EqualTo(0x3000u), "the invalid new PSW is current");
            _mem[42] = 0xEE;
            _cpu.ExecuteOne();
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            Assert.That(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw), Is.EqualTo(0x0008800000003000ul), "the invalid PSW became the old PSW");
            Assert.That(_mem[141], Is.EqualTo(0), "ILC 0");
        }

        [Test]
        public void STIDP_stores_the_generic_identity_by_default()
        {
            for (int n = 0; n < 8; n++) _mem[0x500 + n] = 0xEE;
            Run(0xB2, 0x02, 0x05, 0x00);
            Assert.That(S370TestFixture.ReadPsw(_mem, 0x500), Is.EqualTo(0ul), "all fields zero");
        }

        [Test]
        public void STIDP_stores_the_identity_the_machine_set()
        {
            // GA22-7000-4 page 111: version 8 bits, id 24, model 16, MCEL length 16.
            _cpu.Identity = new S370CpuIdentity(0x12, 0x012345, 0x0158, 0x0098);
            Run(0xB2, 0x02, 0x05, 0x00);
            Assert.That(S370TestFixture.ReadPsw(_mem, 0x500), Is.EqualTo(0x1201234501580098ul));
        }

        [Test]
        public void STIDP_of_a_known_model_stores_its_model_number()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);
            _cpu.Identity = S370CpuIdentity.ForModel(S370CpuModelNumber.Model168, 0x054321);
            Run(0xB2, 0x02, 0x05, 0x00);
            Assert.That(S370TestFixture.ReadPsw(_mem, 0x500), Is.EqualTo(0x0005432101680000ul));
        }

        [Test]
        public void STIDP_needs_a_doubleword_boundary()
        {
            Run(0xB2, 0x02, 0x05, 0x04);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void SSK_then_ISK_in_EC_mode_round_trips_all_seven_bits()
        {
            // GA22-7000-4 pages 105 and 110: SSK takes R1 bits 24-30; ISK in EC mode returns
            // them in 24-30 with bit 31 zero and bits 0-23 kept.
            R.Psw = 0x0008000000000100ul;
            R.SetGeneral(1, 0xABCDEF00 | (0x5D << 1));
            R.SetGeneral(2, 0x0000_1000);
            R.SetGeneral(3, 0x12345678);
            S370TestFixture.Load(_mem, 0x100, 0x08, 0x12, 0x09, 0x32);
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            Assert.That(_cpu.StorageKeys.Get(2), Is.EqualTo(0x5D));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x123456BAu));
        }

        [Test]
        public void ISK_in_BC_mode_returns_key_bits_0_to_4_only()
        {
            _cpu.StorageKeys.Set(2, 0x5F);
            R.SetGeneral(2, 0x0000_1000);
            R.SetGeneral(3, 0x123456FF);
            Run(0x09, 0x32);
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x123456B8u), "bits 0-4 of the key in 24-28, 29-31 zero");
        }

        [Test]
        public void SSK_with_low_address_bits_set_is_a_specification_exception()
        {
            R.SetGeneral(2, 0x0000_1004);
            Run(0x08, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void SSK_beyond_storage_is_an_addressing_exception()
        {
            R.SetGeneral(2, S370TestFixture.DefaultStorage);
            Run(0x08, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Addressing));
        }

        [Test]
        public void Instruction_fetch_from_a_fetch_protected_block_is_a_protection_exception()
        {
            _cpu.StorageKeys.Set(0, (5 << 3) | 0x04);
            R.ProtectionKey = 3;
            Run(0x07, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Protection));
        }

        [TestCase(0x00, 0)]
        [TestCase(0x01, 1)]
        [TestCase(0x02, 2)]
        [TestCase(0x03, 3)]
        public void RRB_sets_the_condition_code_from_reference_and_change_and_clears_reference(int bits, int cc)
        {
            // RRB 0x800(0): block 1.
            _cpu.StorageKeys.Set(1, (byte)((6 << 3) | bits));
            Run(0xB2, 0x13, 0x08, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
            Assert.That(_cpu.StorageKeys.Get(1), Is.EqualTo((6 << 3) | (bits & 1)), "only the reference bit cleared");
        }

        [Test]
        public void STNSM_stores_the_old_mask_then_ANDs()
        {
            // GA22-7000-4 page 113. BC mode, system mask 0x3C; STNSM 0x400,X'0F' leaves 0x0C.
            R.Psw = 0x3C00000000000100ul;
            S370TestFixture.Load(_mem, 0x100, 0xAC, 0x0F, 0x04, 0x00);
            _cpu.ExecuteOne();
            Assert.That(_mem[0x400], Is.EqualTo(0x3C));
            Assert.That(R.State.SystemMask, Is.EqualTo(0x0C));
        }

        [Test]
        public void STOSM_stores_the_old_mask_then_ORs()
        {
            R.Psw = 0x0100000000000100ul;
            S370TestFixture.Load(_mem, 0x100, 0xAD, 0xF0, 0x04, 0x00);
            _cpu.ExecuteOne();
            Assert.That(_mem[0x400], Is.EqualTo(0x01));
            Assert.That(R.State.SystemMask, Is.EqualTo(0xF1));
        }

        [Test]
        public void STOSM_turning_on_an_unassigned_EC_bit_is_a_specification_exception_with_ILC_2()
        {
            // EC mode (bit 12); OR in bit 0 (0x80), which is unassigned (page 113).
            R.Psw = 0x0008000000000100ul;
            S370TestFixture.Load(_mem, 0x100, 0xAD, 0x80, 0x04, 0x00);
            _cpu.ExecuteOne();
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            Assert.That(_mem[0x400], Is.EqualTo(0x00), "the old mask was still stored");
        }

        [Test]
        public void MC_with_its_class_masked_on_stores_class_and_code_and_interrupts()
        {
            // GA22-7000-4 pages 131-132. Class 3: CR8 bit 19 (0x1000). MC X'ABC'(0),3.
            R.SetControl(8, 0x1000);
            Run(0xAF, 0x03, 0x0A, 0xBC);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Monitoring));
            Assert.That(_mem[148], Is.EqualTo(0));
            Assert.That(_mem[149], Is.EqualTo(3));
            Assert.That(_mem[156], Is.EqualTo(0));
            Assert.That(_mem[157] << 16 | _mem[158] << 8 | _mem[159], Is.EqualTo(0xABC));
        }

        [Test]
        public void MC_with_its_class_masked_off_does_nothing()
        {
            R.SetControl(8, 0x8000 >> 4);
            Run(0xAF, 0x03, 0x0A, 0xBC);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(_mem[149], Is.EqualTo(0));
        }

        [Test]
        public void MC_with_bits_8_to_11_set_is_a_specification_exception()
        {
            R.SetControl(8, 0xFFFF);
            Run(0xAF, 0x13, 0x0A, 0xBC);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            Assert.That(_mem[149], Is.EqualTo(0), "suppressed");
        }

        [Test]
        public void LPSW_needs_a_doubleword_boundary()
        {
            Run(0x82, 0x00, 0x04, 0x04);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void LPSW_in_problem_state_is_privileged()
        {
            R.ProblemState = true;
            Run(0x82, 0x00, 0x04, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PrivilegedOperation));
        }

        [Test]
        public void SSM_replaces_the_system_mask()
        {
            _mem[0x400] = 0x7E;
            Run(0x80, 0x00, 0x04, 0x00);
            Assert.That(R.SystemMask, Is.EqualTo(0x7E));
        }

        [Test]
        public void SPKA_then_IPK()
        {
            R.SetGeneral(2, 0xABCDEF99);
            Run(0xB2, 0x0A, 0x00, 0x30);
            Assert.That(R.ProtectionKey, Is.EqualTo(3));
            Run(0xB2, 0x0B, 0x00, 0x00);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0xABCDEF30u));
        }

        [Test]
        public void LCTL_wraps_from_15_to_0_and_STCTL_stores_them_back()
        {
            S370TestFixture.Load(_mem, 0x400, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 3);
            Run(0xB7, 0xE1, 0x04, 0x00);
            Assert.That(R.GetControl(14), Is.EqualTo(1u));
            Assert.That(R.GetControl(15), Is.EqualTo(2u));
            Assert.That(R.GetControl(0), Is.EqualTo(3u));
            Assert.That(R.GetControl(1), Is.EqualTo(0u), "only three loaded");
            Run(0xB6, 0xF0, 0x05, 0x00);
            Assert.That(_mem[0x503], Is.EqualTo(2));
            Assert.That(_mem[0x507], Is.EqualTo(3));
        }

        [Test]
        public void LCTL_needs_a_word_boundary_on_System370()
        {
            Run(0xB7, 0x00, 0x04, 0x02);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }
    }
}
