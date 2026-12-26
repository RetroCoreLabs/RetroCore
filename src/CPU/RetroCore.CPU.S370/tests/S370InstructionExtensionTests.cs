//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using RetroCore.SystemBus;
using NUnit.Framework;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// The instruction extension (<see cref="S370Facility.InstructionExtension"/>), first pass:
    /// encodings, condition codes and exceptions from IBM z/Architecture Principles of
    /// Operation SA22-7832-13 chapter 7, and the operation exception when the group is off.
    /// </summary>
    [TestFixture]
    public class S370InstructionExtensionTests
    {
        /// <summary>The CPU under test, with the extension on.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp() => (_cpu, _mem) = Create(S370ModelProfile.Resolve(S370Model.System370).With(S370Facility.InstructionExtension));

        // ---------------------------------------------------------------- the setting

        [Test]
        public void Extension_is_off_by_default_and_its_codes_are_operation_exceptions()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            Assert.That(cpu.Model.Has(S370Facility.InstructionExtension), Is.False);
            S370TestFixture.Load(mem, 0x100, 0xA7, 0x38, 0xFF, 0xFE);
            cpu.Registers.PC = 0x100;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
            Assert.That(cpu.Registers.GetGeneral(3), Is.EqualTo(0u));
            ulong old = S370TestFixture.ReadPsw(mem, S370TestFixture.ProgramOldPsw);
            Assert.That(S370TestFixture.Ilc(old), Is.EqualTo(2), "A7 is a 4-byte code by its first two bits");
        }

        [Test]
        public void Six_byte_E3_code_off_is_an_operation_exception_with_ilc_3()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            S370TestFixture.Load(mem, 0x100, 0xE3, 0x10, 0x20, 0x00, 0x00, 0x58);
            cpu.Registers.PC = 0x100;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
            Assert.That(S370TestFixture.Ilc(S370TestFixture.ReadPsw(mem, S370TestFixture.ProgramOldPsw)), Is.EqualTo(3));
        }

        [Test]
        public void Without_the_extension_84_stays_WRITE_DIRECT_and_with_it_84_is_BRXH()
        {
            (S370Cpu plain, _) = S370TestFixture.Create(S370Model.System370);
            Assert.That(plain.Instructionset.Lookup(0x84, 0).OpCodeName, Is.EqualTo("WRD"));
            Assert.That(_cpu.Instructionset.Lookup(0x84, 0).OpCodeName, Is.EqualTo("BRXH"));
            Assert.That(_cpu.Instructionset.Lookup(0x85, 0).OpCodeName, Is.EqualTo("BRXLE"));
        }

        [Test]
        public void With_refuses_other_groups_and_System360()
        {
            S370ModelProfile p370 = S370ModelProfile.Resolve(S370Model.System370);
            Assert.Throws<ArgumentException>(() => p370.With(S370Facility.Decimal));
            Assert.Throws<ArgumentException>(() => S370ModelProfile.Resolve(S370Model.System360).With(S370Facility.InstructionExtension));
            Assert.That(p370.With(S370Facility.TurnkeyInstructionExtensions).Has(S370Facility.TurnkeyInstructionExtensions), Is.True);
            Assert.That(p370.Has(S370Facility.InstructionExtension), Is.False, "With returns a new profile");
        }

        [Test]
        public void SAM24_completes_and_changes_nothing()
        {
            // SAM24 (010C): stopped loudly until Ronny's decision 2026-12-02; now it does what the
            // reference implementation does in System/370 mode: nothing (see ExtensionModes tests).
            R.ConditionCode = 2;
            Run(0x01, 0x0C);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(R.PC, Is.EqualTo(0x102u));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        [Test]
        public void Turnkey_groups_install_the_binary_floating_point_rows()
        {
            (S370Cpu cpu, _) = Create(S370ModelProfile.Resolve(S370Model.System370).With(S370Facility.TurnkeyInstructionExtensions));
            Assert.That(cpu.Instructionset.Lookup(0xB3, 0x1A).OpCodeName, Is.EqualTo("ADBR"));
            Assert.That(cpu.Instructionset.Lookup(0xB3, 0x1A).Handler, Is.EqualTo((S370OpHandler)S370Handlers.ADBR));
            Assert.That(_cpu.Instructionset.Lookup(0xB3, 0x1A).Handler, Is.EqualTo((S370OpHandler)S370Handlers.OperationException),
                "the binary floating-point group is separate from the general one");
        }

        [Test]
        public void No_crypto_rows_exist_even_with_every_group_on()
        {
            (S370Cpu cpu, _) = Create(S370ModelProfile.Resolve(S370Model.System370).With(S370Facility.TurnkeyInstructionExtensions));
            Assert.That(cpu.Instructionset.Lookup(0xB9, 0x2E).Handler, Is.EqualTo((S370OpHandler)S370Handlers.OperationException), "KM");
            Assert.That(cpu.Instructionset.Lookup(0xB9, 0x3E).Handler, Is.EqualTo((S370OpHandler)S370Handlers.OperationException), "KIMD");
        }

        // ---------------------------------------------------------------- immediate

        [Test]
        public void LHI_sign_extends_and_keeps_the_condition_code()
        {
            R.ConditionCode = 2;
            Run(0xA7, 0x38, 0xFF, 0xFE);
            Assert.That(R.GetGeneral(3), Is.EqualTo(0xFFFFFFFEu));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.PC, Is.EqualTo(0x104u));
        }

        [Test]
        public void AHI_overflow_sets_cc3_and_interrupts_when_the_mask_bit_is_on()
        {
            R.SetGeneral(1, 0x7FFFFFFF);
            Run(0xA7, 0x1A, 0x00, 0x01);
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x80000000u));
            R.SetGeneral(1, 0x7FFFFFFF);
            R.ProgramMask = 8;
            Run(0xA7, 0x1A, 0x00, 0x01);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.FixedPointOverflow));
        }

        [TestCase(0x00000005u, 5, 0)]
        [TestCase(0x00000004u, 5, 1)]
        [TestCase(0x00000006u, 5, 2)]
        [TestCase(0xFFFFFFFFu, -1, 0)]
        public void CHI_compares_signed(uint r1, int imm, int cc)
        {
            R.SetGeneral(1, r1);
            Run(0xA7, 0x1E, (byte)(imm >> 8), (byte)imm);
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [Test]
        public void MHI_keeps_the_low_32_bits_without_overflow()
        {
            R.SetGeneral(1, 0x40000000);
            R.ConditionCode = 1;
            Run(0xA7, 0x1C, 0x00, 0x04);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [TestCase(0x0000u, 0x00F0u, 0)]
        [TestCase(0x00F0u, 0x00F0u, 3)]
        [TestCase(0x0070u, 0x00F0u, 1)]
        [TestCase(0x0080u, 0x00F0u, 2)]
        [TestCase(0xFFFFu, 0x0000u, 0)]
        public void TMLL_condition_codes(uint low, uint mask, int cc)
        {
            R.SetGeneral(1, 0xABCD0000u | low);
            Run(0xA7, 0x11, (byte)(mask >> 8), (byte)mask);
            Assert.That(R.ConditionCode, Is.EqualTo(cc));
        }

        [Test]
        public void TMLH_tests_bits_0_to_15()
        {
            R.SetGeneral(1, 0x80000000);
            Run(0xA7, 0x10, 0x80, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void NILH_ands_the_high_half_and_sets_cc_from_it()
        {
            R.SetGeneral(1, 0x12345678);
            Run(0xA5, 0x16, 0x00, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00005678u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void OILL_and_IILH_and_LLILH()
        {
            R.SetGeneral(1, 0x12340000);
            Run(0xA5, 0x1B, 0x00, 0x01);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x12340001u));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Run(0xA5, 0x12, 0xAB, 0xCD);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xABCD0001u));
            Run(0xA5, 0x1E, 0x00, 0x07);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00070000u));
        }

        [Test]
        public void IILF_XILF_NILF_OILF()
        {
            Run(0xC0, 0x19, 0x12, 0x34, 0x56, 0x78);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x12345678u));
            Assert.That(R.PC, Is.EqualTo(0x106u));
            Run(0xC0, 0x17, 0x12, 0x34, 0x56, 0x78);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Run(0xC0, 0x1D, 0x00, 0x00, 0x00, 0x0F);
            Run(0xC0, 0x1B, 0x00, 0x00, 0x00, 0x03);
            Assert.That(R.GetGeneral(1), Is.EqualTo(3u));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void AFI_ALFI_SLFI_CLFI()
        {
            R.SetGeneral(1, 10);
            Run(0xC2, 0x19, 0xFF, 0xFF, 0xFF, 0xF6);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            R.SetGeneral(1, 0xFFFFFFFF);
            Run(0xC2, 0x1B, 0x00, 0x00, 0x00, 0x01);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(2), "zero with carry");
            R.SetGeneral(1, 1);
            Run(0xC2, 0x15, 0x00, 0x00, 0x00, 0x02);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFFFFu));
            Assert.That(R.ConditionCode, Is.EqualTo(1), "not zero, borrow");
            Run(0xC2, 0x1F, 0x00, 0x00, 0x00, 0x02);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "unsigned high");
        }

        [Test]
        public void MSFI_low_32_bits()
        {
            R.SetGeneral(1, 0xFFFFFFFF);
            Run(0xC2, 0x11, 0x00, 0x00, 0x00, 0x03);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFFFDu));
        }

        // ---------------------------------------------------------------- relative branches

        [Test]
        public void BRC_branches_relative_to_its_own_address()
        {
            Run(0xA7, 0xF4, 0x00, 0x04);
            Assert.That(R.PC, Is.EqualTo(0x108u));
            Run(0xA7, 0xF4, 0xFF, 0xF0);
            Assert.That(R.PC, Is.EqualTo(0x0E0u), "negative offset");
        }

        [Test]
        public void BRC_not_taken_falls_through()
        {
            R.ConditionCode = 1;
            Run(0xA7, 0x84, 0x00, 0x40);
            Assert.That(R.PC, Is.EqualTo(0x104u));
        }

        [Test]
        public void BRAS_links_the_24_bit_address_with_zero_high_byte()
        {
            R.ConditionCode = 3;
            R.ProgramMask = 0xF;
            Run(0xA7, 0xE5, 0x00, 0x03);
            Assert.That(R.GetGeneral(14), Is.EqualTo(0x104u), "BAS-style link: no ILC, CC or mask");
            Assert.That(R.PC, Is.EqualTo(0x106u));
        }

        [Test]
        public void BRASL_and_BRCL_use_32_bit_offsets()
        {
            Run(0xC0, 0xE5, 0x00, 0x00, 0x08, 0x00);
            Assert.That(R.GetGeneral(14), Is.EqualTo(0x106u));
            Assert.That(R.PC, Is.EqualTo(0x1100u));
            Run(0xC0, 0xF4, 0xFF, 0xFF, 0xFF, 0xFE);
            Assert.That(R.PC, Is.EqualTo(0x0FCu));
        }

        [Test]
        public void BRCT_counts_down_and_branches_while_not_zero()
        {
            R.SetGeneral(1, 2);
            Run(0xA7, 0x16, 0x00, 0x08);
            Assert.That(R.GetGeneral(1), Is.EqualTo(1u));
            Assert.That(R.PC, Is.EqualTo(0x110u));
            Run(0xA7, 0x16, 0x00, 0x08);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.PC, Is.EqualTo(0x104u));
        }

        [Test]
        public void BRXH_and_BRXLE()
        {
            R.SetGeneral(1, 1);
            R.SetGeneral(2, 1);
            R.SetGeneral(3, 1);
            Run(0x84, 0x12, 0x00, 0x04);
            Assert.That(R.GetGeneral(1), Is.EqualTo(2u));
            Assert.That(R.PC, Is.EqualTo(0x108u), "2 > 1");
            R.SetGeneral(1, 0);
            Run(0x85, 0x12, 0x00, 0x04);
            Assert.That(R.PC, Is.EqualTo(0x108u), "1 <= 1");
        }

        [Test]
        public void CRJ_and_CLRJ_branch_on_the_mask_and_keep_the_cc()
        {
            R.ConditionCode = 3;
            R.SetGeneral(1, 0xFFFFFFFF);
            R.SetGeneral(2, 1);
            Run(0xEC, 0x12, 0x00, 0x08, 0x40, 0x76);
            Assert.That(R.PC, Is.EqualTo(0x110u), "-1 < 1 signed, mask 4");
            Run(0xEC, 0x12, 0x00, 0x08, 0x40, 0x77);
            Assert.That(R.PC, Is.EqualTo(0x106u), "unsigned: first high, mask 4 not taken");
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void CIJ_CLIJ_CIB_CLIB()
        {
            R.SetGeneral(1, 5);
            Run(0xEC, 0x18, 0x00, 0x04, 0x05, 0x7E);
            Assert.That(R.PC, Is.EqualTo(0x108u));
            R.SetGeneral(1, 0xFFFFFFFF);
            Run(0xEC, 0x12, 0x00, 0x04, 0xFF, 0x7F);
            Assert.That(R.PC, Is.EqualTo(0x108u), "0xFFFFFFFF > 0xFF unsigned, mask 2");
            R.SetGeneral(4, 0x300);
            R.SetGeneral(1, 0);
            Run(0xEC, 0x18, 0x40, 0x10, 0x00, 0xFE);
            Assert.That(R.PC, Is.EqualTo(0x310u));
            Run(0xEC, 0x14, 0x40, 0x10, 0x01, 0xFF);
            Assert.That(R.PC, Is.EqualTo(0x310u), "0 < 1 unsigned");
        }

        [Test]
        public void CRB_and_CLRB_branch_to_a_base_displacement_address()
        {
            R.SetGeneral(1, 7);
            R.SetGeneral(2, 7);
            R.SetGeneral(4, 0x200);
            Run(0xEC, 0x12, 0x40, 0x20, 0x80, 0xF6);
            Assert.That(R.PC, Is.EqualTo(0x220u));
            Run(0xEC, 0x12, 0x40, 0x20, 0x60, 0xF7);
            Assert.That(R.PC, Is.EqualTo(0x106u));
        }

        // ---------------------------------------------------------------- relative long

        [Test]
        public void LARL_gives_the_relative_address()
        {
            Run(0xC0, 0x10, 0x00, 0x00, 0x00, 0x08);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x110u));
        }

        [Test]
        public void LRL_STRL_and_alignment()
        {
            S370TestFixture.Load(_mem, 0x110, 0xDE, 0xAD, 0xBE, 0xEF);
            Run(0xC4, 0x1D, 0x00, 0x00, 0x00, 0x08);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xDEADBEEFu));
            R.SetGeneral(2, 0x01020304);
            Run(0xC4, 0x2F, 0x00, 0x00, 0x00, 0x10);
            Assert.That(_mem[0x120], Is.EqualTo(1));
            Assert.That(_mem[0x123], Is.EqualTo(4));
            Run(0xC4, 0x1D, 0x00, 0x00, 0x00, 0x09);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification), "0x112 is not a word boundary");
        }

        [Test]
        public void LHRL_LLHRL_STHRL_CHRL_CLHRL()
        {
            S370TestFixture.Load(_mem, 0x110, 0x80, 0x01);
            Run(0xC4, 0x15, 0x00, 0x00, 0x00, 0x08);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFF8001u));
            Run(0xC4, 0x12, 0x00, 0x00, 0x00, 0x08);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x8001u));
            Run(0xC6, 0x17, 0x00, 0x00, 0x00, 0x08);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Run(0xC6, 0x15, 0x00, 0x00, 0x00, 0x08);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "0x8001 > -32767");
            R.SetGeneral(1, 0xAABB);
            Run(0xC4, 0x17, 0x00, 0x00, 0x00, 0x10);
            Assert.That(_mem[0x120], Is.EqualTo(0xAA));
        }

        [Test]
        public void CRL_and_CLRL()
        {
            S370TestFixture.Load(_mem, 0x110, 0xFF, 0xFF, 0xFF, 0xFF);
            R.SetGeneral(1, 1);
            Run(0xC6, 0x1D, 0x00, 0x00, 0x00, 0x08);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Run(0xC6, 0x1F, 0x00, 0x00, 0x00, 0x08);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void PFD_and_PFDRL_change_nothing_and_take_no_access_exception()
        {
            R.SetGeneral(2, 0xFFFFF0);
            Run(0xE3, 0x12, 0x20, 0x00, 0x00, 0x36);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
            Assert.That(R.PC, Is.EqualTo(0x106u));
            Run(0xC6, 0x12, 0x7F, 0xFF, 0xFF, 0xFF);
            Assert.That(R.PC, Is.EqualTo(0x106u));
        }

        // ---------------------------------------------------------------- EXECUTE and relative addresses

        [Test]
        public void EX_of_a_relative_branch_counts_from_the_subject()
        {
            S370TestFixture.Load(_mem, 0x200, 0xA7, 0xF4, 0x00, 0x10);
            Run(0x44, 0x00, 0x02, 0x00);
            Assert.That(R.PC, Is.EqualTo(0x220u), "SA22-7832-13 page 5-12");
        }

        [Test]
        public void EX_of_LARL_counts_from_the_execute_instruction()
        {
            S370TestFixture.Load(_mem, 0x200, 0xC0, 0x10, 0x00, 0x00, 0x00, 0x10);
            Run(0x44, 0x00, 0x02, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x120u), "SA22-7832-13 page 5-11");
        }

        [Test]
        public void EXRL_runs_the_subject_with_R1_ored_in()
        {
            S370TestFixture.Load(_mem, 0x200, 0xA7, 0x08, 0x00, 0x07);
            R.SetGeneral(1, 0x30);
            Run(0xC6, 0x10, 0x00, 0x00, 0x00, 0x80);
            Assert.That(R.GetGeneral(3), Is.EqualTo(7u), "LHI 0 became LHI 3");
            Assert.That(R.PC, Is.EqualTo(0x106u));
        }

        [Test]
        public void EX_of_EXRL_is_an_execute_exception()
        {
            S370TestFixture.Load(_mem, 0x200, 0xC6, 0x00, 0x00, 0x00, 0x00, 0x80);
            Run(0x44, 0x00, 0x02, 0x00);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Execute));
        }

        [Test]
        public void EXRL_of_EX_is_an_execute_exception_with_ilc_3()
        {
            S370TestFixture.Load(_mem, 0x200, 0x44, 0x00, 0x03, 0x00);
            Run(0xC6, 0x00, 0x00, 0x00, 0x00, 0x80);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Execute));
            Assert.That(S370TestFixture.Ilc(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw)), Is.EqualTo(3));
        }

        // ---------------------------------------------------------------- RRE / RRF

        [Test]
        public void MSR_LBR_LHR_LLCR_LLHR_LRVR()
        {
            R.SetGeneral(2, 0x123456F0);
            Run(0xB9, 0x26, 0x00, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFFF0u));
            Run(0xB9, 0x27, 0x00, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x000056F0u));
            Run(0xB9, 0x94, 0x00, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xF0u));
            Run(0xB9, 0x95, 0x00, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x56F0u));
            Run(0xB9, 0x1F, 0x00, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xF0563412u));
            R.SetGeneral(1, 3);
            R.SetGeneral(2, 0xFFFFFFFE);
            Run(0xB2, 0x52, 0x00, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFFFAu));
        }

        [Test]
        public void MLR_and_DLR_use_an_even_odd_pair()
        {
            R.SetGeneral(3, 0xFFFFFFFF);
            R.SetGeneral(4, 0xFFFFFFFF);
            Run(0xB9, 0x96, 0x00, 0x24);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0xFFFFFFFEu));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x00000001u));
            R.SetGeneral(4, 0xFFFFFFFF);
            Run(0xB9, 0x97, 0x00, 0x24);
            Assert.That(R.GetGeneral(3), Is.EqualTo(0xFFFFFFFFu), "quotient");
            Assert.That(R.GetGeneral(2), Is.EqualTo(0u), "remainder");
        }

        [Test]
        public void DLR_odd_R1_is_a_specification_exception_and_overflow_a_divide_exception()
        {
            Run(0xB9, 0x97, 0x00, 0x34);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
            R.SetGeneral(2, 5);
            R.SetGeneral(3, 0);
            R.SetGeneral(4, 5);
            Run(0xB9, 0x97, 0x00, 0x24);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.FixedPointDivide));
            Assert.That(R.GetGeneral(2), Is.EqualTo(5u), "nothing changes");
        }

        [Test]
        public void ALCR_and_SLBR_chain_a_64_bit_add_and_subtract()
        {
            // 0x00000001_FFFFFFFF + 0x00000000_00000001 in pairs (2,3) and (4,5).
            R.SetGeneral(2, 1);
            R.SetGeneral(3, 0xFFFFFFFF);
            R.SetGeneral(4, 0);
            R.SetGeneral(5, 1);
            Run(0x1E, 0x35);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Run(0xB9, 0x98, 0x00, 0x24);
            Assert.That(R.GetGeneral(2), Is.EqualTo(2u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0u));
            Run(0x1F, 0x35);
            Assert.That(R.ConditionCode, Is.EqualTo(1), "borrow");
            Run(0xB9, 0x99, 0x00, 0x24);
            Assert.That(R.GetGeneral(2), Is.EqualTo(1u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0xFFFFFFFFu));
        }

        [Test]
        public void Distinct_operand_forms_leave_the_sources_alone()
        {
            R.SetGeneral(2, 7);
            R.SetGeneral(3, 9);
            Run(0xB9, 0xF8, 0x30, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(16u));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Run(0xB9, 0xF9, 0x30, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFFFEu));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Run(0xB9, 0xF4, 0x30, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(1u));
            Run(0xB9, 0xF7, 0x30, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(14u));
            Run(0xB9, 0xF6, 0x30, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(15u));
            Run(0xB9, 0xFB, 0x30, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(1), "7 - 9 logical: not zero, borrow");
            Run(0xB9, 0xFA, 0x30, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(16u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(7u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(9u));
            Run(0xEC, 0x12, 0xFF, 0xFF, 0x00, 0xD8);
            Assert.That(R.GetGeneral(1), Is.EqualTo(6u));
            Run(0xEC, 0x12, 0xFF, 0xF9, 0x00, 0xDA);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(2), "negative immediate: zero, no borrow");
        }

        [Test]
        public void LOCR_loads_only_when_the_mask_selects_the_cc()
        {
            R.SetGeneral(2, 5);
            R.ConditionCode = 1;
            Run(0xB9, 0xF2, 0x80, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Run(0xB9, 0xF2, 0x40, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(5u));
        }

        // ---------------------------------------------------------------- RXY

        [Test]
        public void LY_takes_a_negative_20_bit_displacement()
        {
            S370TestFixture.Load(_mem, 0x400, 0x11, 0x22, 0x33, 0x44);
            R.SetGeneral(2, 0x404);
            Run(0xE3, 0x10, 0x2F, 0xFC, 0xFF, 0x58);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x11223344u));
        }

        [Test]
        public void LY_takes_a_displacement_above_4095()
        {
            S370TestFixture.Load(_mem, 0x1400, 0x55, 0x66, 0x77, 0x88);
            Run(0xE3, 0x10, 0x04, 0x00, 0x01, 0x58);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x55667788u), "DH 01 DL 400 = 0x1400");
        }

        [Test]
        public void STY_LT_LB_LLC_LHY_LLH()
        {
            R.SetGeneral(1, 0x80FF7F01);
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x50);
            Assert.That(_mem[0x500], Is.EqualTo(0x80));
            Run(0xE3, 0x20, 0x05, 0x00, 0x00, 0x12);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x80FF7F01u));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Run(0xE3, 0x20, 0x05, 0x00, 0x00, 0x76);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0xFFFFFF80u));
            Run(0xE3, 0x20, 0x05, 0x00, 0x00, 0x94);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x80u));
            Run(0xE3, 0x20, 0x05, 0x00, 0x00, 0x78);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0xFFFF80FFu));
            Run(0xE3, 0x20, 0x05, 0x00, 0x00, 0x95);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x80FFu));
        }

        [Test]
        public void LRV_LRVH_STRV_STRVH()
        {
            S370TestFixture.Load(_mem, 0x500, 0x01, 0x02, 0x03, 0x04);
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x1E);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x04030201u));
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x1F);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x04030201u & 0xFFFF0000u | 0x0201u));
            R.SetGeneral(1, 0xA1B2C3D4);
            Run(0xE3, 0x10, 0x06, 0x00, 0x00, 0x3E);
            Assert.That(new[] { _mem[0x600], _mem[0x601], _mem[0x602], _mem[0x603] }, Is.EqualTo(new byte[] { 0xD4, 0xC3, 0xB2, 0xA1 }));
            Run(0xE3, 0x10, 0x07, 0x00, 0x00, 0x3F);
            Assert.That(new[] { _mem[0x700], _mem[0x701] }, Is.EqualTo(new byte[] { 0xD4, 0xC3 }));
        }

        [Test]
        public void Arithmetic_RXY_forms()
        {
            S370TestFixture.Load(_mem, 0x500, 0x00, 0x00, 0x00, 0x05, 0xFF, 0xFE);
            R.SetGeneral(1, 10);
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x5A);
            Assert.That(R.GetGeneral(1), Is.EqualTo(15u));
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x5B);
            Assert.That(R.GetGeneral(1), Is.EqualTo(10u));
            Run(0xE3, 0x10, 0x05, 0x04, 0x00, 0x7A);
            Assert.That(R.GetGeneral(1), Is.EqualTo(8u), "AHY -2");
            Run(0xE3, 0x10, 0x05, 0x04, 0x00, 0x7B);
            Assert.That(R.GetGeneral(1), Is.EqualTo(10u));
            Run(0xE3, 0x10, 0x05, 0x04, 0x00, 0x7C);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFFECu), "MHY");
            Run(0xE3, 0x10, 0x05, 0x04, 0x00, 0x79);
            Assert.That(R.ConditionCode, Is.EqualTo(1), "CHY -20 < -2");
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x59);
            Assert.That(R.ConditionCode, Is.EqualTo(1), "CY");
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x55);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "CLY");
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x54);
            Assert.That(R.GetGeneral(1), Is.EqualTo(4u), "NY");
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x56);
            Assert.That(R.GetGeneral(1), Is.EqualTo(5u), "OY");
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x57);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u), "XY");
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            R.SetGeneral(1, 3);
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x51);
            Assert.That(R.GetGeneral(1), Is.EqualTo(15u), "MSY");
            R.SetGeneral(1, 0xFFFFFFFF);
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x5E);
            Assert.That(R.ConditionCode, Is.EqualTo(3), "ALY: not zero with carry");
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x5F);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFFFFu), "SLY");
        }

        [Test]
        public void MFY_ML_DL_need_an_even_R1()
        {
            S370TestFixture.Load(_mem, 0x500, 0xFF, 0xFF, 0xFF, 0xFE);
            R.SetGeneral(3, 3);
            Run(0xE3, 0x20, 0x05, 0x00, 0x00, 0x5C);
            Assert.That(R.GetGeneral(2), Is.EqualTo(0xFFFFFFFFu));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0xFFFFFFFAu), "MFY signed -6");
            R.SetGeneral(3, 3);
            Run(0xE3, 0x20, 0x05, 0x00, 0x00, 0x96);
            Assert.That(R.GetGeneral(2), Is.EqualTo(2u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0xFFFFFFFAu), "ML unsigned");
            Run(0xE3, 0x20, 0x05, 0x00, 0x00, 0x97);
            Assert.That(R.GetGeneral(3), Is.EqualTo(3u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0u));
            Run(0xE3, 0x30, 0x05, 0x00, 0x00, 0x96);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void ALC_and_SLB_from_storage()
        {
            S370TestFixture.Load(_mem, 0x500, 0x00, 0x00, 0x00, 0x01);
            R.SetGeneral(1, 1);
            R.ConditionCode = 2;
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x98);
            Assert.That(R.GetGeneral(1), Is.EqualTo(3u));
            R.ConditionCode = 1;
            Run(0xE3, 0x10, 0x05, 0x00, 0x00, 0x99);
            Assert.That(R.GetGeneral(1), Is.EqualTo(1u));
        }

        [Test]
        public void MS_is_the_RX_multiply_single()
        {
            S370TestFixture.Load(_mem, 0x500, 0xFF, 0xFF, 0xFF, 0xFF);
            R.SetGeneral(1, 9);
            Run(0x71, 0x10, 0x05, 0x00);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xFFFFFFF7u));
        }

        // ---------------------------------------------------------------- RSY

        [Test]
        public void RLL_and_the_distinct_shifts()
        {
            R.SetGeneral(2, 0x80000001);
            Run(0xEB, 0x12, 0x00, 0x04, 0x00, 0x1D);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00000018u));
            Run(0xEB, 0x12, 0x00, 0x01, 0x00, 0xDF);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00000002u));
            Run(0xEB, 0x12, 0x00, 0x1F, 0x00, 0xDE);
            Assert.That(R.GetGeneral(1), Is.EqualTo(1u));
            Run(0xEB, 0x12, 0x00, 0x04, 0x00, 0xDC);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xF8000000u));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x80000001u));
        }

        [Test]
        public void SLAK_overflow()
        {
            R.SetGeneral(2, 0x40000000);
            Run(0xEB, 0x12, 0x00, 0x01, 0x00, 0xDD);
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            R.ProgramMask = 8;
            Run(0xEB, 0x12, 0x00, 0x01, 0x00, 0xDD);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.FixedPointOverflow));
        }

        [Test]
        public void LOC_and_STOC()
        {
            S370TestFixture.Load(_mem, 0x500, 0x12, 0x34, 0x56, 0x78);
            R.ConditionCode = 0;
            Run(0xEB, 0x14, 0x05, 0x00, 0x00, 0xF2);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u), "mask 4 does not select CC 0");
            Run(0xEB, 0x18, 0x05, 0x00, 0x00, 0xF2);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x12345678u));
            R.SetGeneral(1, 0xCAFEBABE);
            Run(0xEB, 0x18, 0x06, 0x00, 0x00, 0xF3);
            Assert.That(_mem[0x600], Is.EqualTo(0xCA));
        }

        [Test]
        public void LOC_not_taken_touches_no_storage()
        {
            R.ConditionCode = 0;
            R.SetGeneral(2, 0xFFFFF0);
            Run(0xEB, 0x14, 0x20, 0x00, 0x00, 0xF2);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
        }

        [Test]
        public void Interlocked_load_and_update_forms()
        {
            S370TestFixture.Load(_mem, 0x500, 0x00, 0x00, 0x00, 0x0C);
            R.SetGeneral(2, 3);
            Run(0xEB, 0x12, 0x05, 0x00, 0x00, 0xF8);
            Assert.That(R.GetGeneral(1), Is.EqualTo(12u), "old value");
            Assert.That(_mem[0x503], Is.EqualTo(15));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Run(0xEB, 0x12, 0x05, 0x00, 0x00, 0xF4);
            Assert.That(_mem[0x503], Is.EqualTo(3));
            Run(0xEB, 0x12, 0x05, 0x00, 0x00, 0xF7);
            Assert.That(_mem[0x503], Is.EqualTo(0));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Run(0xEB, 0x12, 0x05, 0x00, 0x00, 0xF6);
            Assert.That(_mem[0x503], Is.EqualTo(3));
            R.SetGeneral(2, 0xFFFFFFFD);
            Run(0xEB, 0x12, 0x05, 0x00, 0x00, 0xFA);
            Assert.That(_mem[0x503], Is.EqualTo(0));
            Assert.That(R.ConditionCode, Is.EqualTo(2), "zero with carry");
        }

        [Test]
        public void Interlocked_forms_need_a_word_boundary()
        {
            Run(0xEB, 0x12, 0x05, 0x02, 0x00, 0xF8);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ---------------------------------------------------------------- storage and immediate

        [Test]
        public void ASI_ALSI_AGSI_ALGSI()
        {
            S370TestFixture.Load(_mem, 0x500, 0x00, 0x00, 0x00, 0x01);
            Run(0xEB, 0xFF, 0x05, 0x00, 0x00, 0x6A);
            Assert.That(_mem[0x503], Is.EqualTo(0));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Run(0xEB, 0xFF, 0x05, 0x00, 0x00, 0x6E);
            Assert.That(_mem[0x500], Is.EqualTo(0xFF));
            Assert.That(R.ConditionCode, Is.EqualTo(1), "0 - 1: not zero, borrow");
            S370TestFixture.Load(_mem, 0x600, 0x7F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF);
            Run(0xEB, 0x01, 0x06, 0x00, 0x00, 0x7A);
            Assert.That(R.ConditionCode, Is.EqualTo(3), "64-bit overflow");
            Assert.That(_mem[0x600], Is.EqualTo(0x80));
            S370TestFixture.Load(_mem, 0x700, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF);
            Run(0xEB, 0x01, 0x07, 0x00, 0x00, 0x7E);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "zero with carry");
        }

        [Test]
        public void SIL_moves_and_compares()
        {
            Run(0xE5, 0x4C, 0x05, 0x00, 0xFF, 0xFE);
            Assert.That(new[] { _mem[0x500], _mem[0x501], _mem[0x502], _mem[0x503] }, Is.EqualTo(new byte[] { 0xFF, 0xFF, 0xFF, 0xFE }));
            Run(0xE5, 0x5C, 0x05, 0x00, 0xFF, 0xFE);
            Assert.That(R.ConditionCode, Is.EqualTo(0), "CHSI");
            Run(0xE5, 0x5D, 0x05, 0x00, 0xFF, 0xFE);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "CLFHSI: zero-extended immediate is small");
            Run(0xE5, 0x44, 0x06, 0x00, 0x12, 0x34);
            Assert.That(_mem[0x600], Is.EqualTo(0x12));
            Run(0xE5, 0x54, 0x06, 0x00, 0x12, 0x35);
            Assert.That(R.ConditionCode, Is.EqualTo(1), "CHHSI");
            Run(0xE5, 0x55, 0x06, 0x00, 0x12, 0x33);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "CLHHSI");
            Run(0xE5, 0x48, 0x07, 0x00, 0xFF, 0xFF);
            Assert.That(_mem[0x700], Is.EqualTo(0xFF));
            Assert.That(_mem[0x707], Is.EqualTo(0xFF));
            Run(0xE5, 0x58, 0x07, 0x00, 0xFF, 0xFF);
            Assert.That(R.ConditionCode, Is.EqualTo(0), "CGHSI");
            Run(0xE5, 0x59, 0x07, 0x00, 0xFF, 0xFF);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "CLGHSI");
        }

        // ---------------------------------------------------------------- string, checksum, TRTR

        [Test]
        public void MVST_moves_up_to_and_including_the_ending_character()
        {
            S370TestFixture.Load(_mem, 0x500, 0xC1, 0xC2, 0x00, 0xC3);
            R.SetGeneral(1, 0x600);
            R.SetGeneral(2, 0x500);
            Run(0xB2, 0x55, 0x00, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x602u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x500u));
            Assert.That(_mem[0x601], Is.EqualTo(0xC2));
            Assert.That(_mem[0x603], Is.EqualTo(0));
        }

        [Test]
        public void MVST_stops_with_cc3_after_256_bytes()
        {
            for (int n = 0; n < 300; n++) _mem[0x1000 + n] = 0x40;
            R.SetGeneral(1, 0x2000);
            R.SetGeneral(2, 0x1000);
            Run(0xB2, 0x55, 0x00, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x2100u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1100u));
        }

        [Test]
        public void MVST_with_nonzero_high_bits_in_register_0_is_a_specification_exception()
        {
            R.SetGeneral(0, 0x100);
            Run(0xB2, 0x55, 0x00, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        [Test]
        public void CLST_condition_codes()
        {
            S370TestFixture.Load(_mem, 0x500, 0xC1, 0xC2, 0x00);
            S370TestFixture.Load(_mem, 0x600, 0xC1, 0xC2, 0x00);
            R.SetGeneral(1, 0x500);
            R.SetGeneral(2, 0x600);
            Run(0xB2, 0x5D, 0x00, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x500u));
            _mem[0x601] = 0xC3;
            Run(0xB2, 0x5D, 0x00, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x501u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x601u));
            R.SetGeneral(1, 0x500);
            R.SetGeneral(2, 0x600);
            _mem[0x601] = 0x00;
            Run(0xB2, 0x5D, 0x00, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "the second operand ends first and is low");
        }

        [Test]
        public void SRST_finds_or_reaches_the_end()
        {
            S370TestFixture.Load(_mem, 0x500, 0xC1, 0xC2, 0x5B, 0xC3);
            R.SetGeneral(0, 0x5B);
            R.SetGeneral(1, 0x504);
            R.SetGeneral(2, 0x500);
            Run(0xB2, 0x5E, 0x00, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x502u));
            R.SetGeneral(1, 0x502);
            Run(0xB2, 0x5E, 0x00, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x502u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x500u));
        }

        [Test]
        public void SRST_with_equal_addresses_takes_no_access_exception()
        {
            R.SetGeneral(1, 0xFFFFF0);
            R.SetGeneral(2, 0xFFFFF0);
            Run(0xB2, 0x5E, 0x00, 0x12);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.None));
        }

        [Test]
        public void CKSM_end_around_carry_and_zero_padding()
        {
            S370TestFixture.Load(_mem, 0x500, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x02, 0x01);
            R.SetGeneral(1, 0);
            R.SetGeneral(2, 0x500);
            R.SetGeneral(3, 9);
            Run(0xB2, 0x41, 0x00, 0x12);
            // FFFFFFFF + 00000002 = 1_00000001 -> 00000002; + 01000000 = 01000002.
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x01000002u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x509u));
            Assert.That(R.GetGeneral(3), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Run(0xB2, 0x41, 0x00, 0x13);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification), "odd R2");
        }

        [Test]
        public void TRTR_scans_right_to_left()
        {
            // Function table at 0x800: byte 0x5B has function 0x11.
            _mem[0x800 + 0x5B] = 0x11;
            S370TestFixture.Load(_mem, 0x500, 0x5B, 0x40, 0x5B, 0x40);
            R.SetGeneral(1, 0xAA000000);
            R.SetGeneral(2, 0xBBBBBB00);
            Run(0xD0, 0x03, 0x05, 0x03, 0x08, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(1), "found before the leftmost byte");
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xAA000502u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0xBBBBBB11u));
            Run(0xD0, 0x01, 0x05, 0x01, 0x08, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(2), "found at the leftmost byte");
        }

        // ---------------------------------------------------------------- disassembler

        [TestCase(new byte[] { 0xA7, 0x38, 0xFF, 0xFE }, "LHI 3,-2")]
        [TestCase(new byte[] { 0xA7, 0xF4, 0x00, 0x04 }, "BRC 15,*+8")]
        [TestCase(new byte[] { 0xC0, 0x10, 0xFF, 0xFF, 0xFF, 0xFC }, "LARL 1,*-8")]
        [TestCase(new byte[] { 0xE3, 0x10, 0x2F, 0xFC, 0xFF, 0x58 }, "LY 1,-4(2)")]
        [TestCase(new byte[] { 0xB9, 0xF8, 0x30, 0x12 }, "ARK 1,2,3")]
        [TestCase(new byte[] { 0xEB, 0x12, 0x00, 0x04, 0x00, 0x1D }, "RLL 1,2,4")]
        [TestCase(new byte[] { 0xEC, 0x12, 0x00, 0x08, 0x40, 0x76 }, "CRJ 1,2,4,*+16")]
        [TestCase(new byte[] { 0xE5, 0x4C, 0x05, 0x00, 0xFF, 0xFE }, "MVHI 1280,-2")]
        public void Disassembler_writes_the_later_formats(byte[] bytes, string text)
        {
            S370TestFixture.Load(_mem, 0x100, bytes);
            Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0x100), Is.EqualTo(text));
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Build a CPU on a bus with RAM from 0 for <paramref name="profile"/>.</summary>
        /// <param name="profile">The model profile.</param>
        /// <returns>The CPU and the storage array.</returns>
        internal static (S370Cpu Cpu, byte[] Memory) Create(S370ModelProfile profile)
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
    }
}
