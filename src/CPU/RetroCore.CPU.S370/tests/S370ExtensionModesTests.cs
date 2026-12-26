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
    /// The instruction extension, third pass: BSM, BASSM, TAM, SAM24, SAM31, EPSW and the
    /// compare-and-trap instructions, as the reference implementation runs them in System/370
    /// mode (shared doc architecture/s370-tk5-extra-instructions.md). Values worked out by hand.
    /// </summary>
    [TestFixture]
    public class S370ExtensionModesTests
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

        // ---------------------------------------------------------------- addressing mode

        [Test]
        public void BSM_clears_bit_0_of_R1_and_branches_to_24_bits_of_R2()
        {
            R.SetGeneral(1, 0xFFFFFFFF);
            R.SetGeneral(2, 0x81234568);
            Run(0x0B, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x7FFFFFFFu));
            Assert.That(R.PC, Is.EqualTo(0x234568u), "no switch to the 31-bit mode: 24 bits");
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        [Test]
        public void BSM_with_R2_zero_does_not_branch_and_R1_zero_is_left_alone()
        {
            R.SetGeneral(0, 0x80000000);
            R.SetGeneral(1, 0x80000000);
            Run(0x0B, 0x10);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0u));
            Assert.That(R.PC, Is.EqualTo(0x102u));
            R.SetGeneral(2, 0x500);
            Run(0x0B, 0x02);
            Assert.That(R.GetGeneral(0), Is.EqualTo(0x80000000u), "R1 = 0: register 0 is not changed");
            Assert.That(R.PC, Is.EqualTo(0x500u));
        }

        [Test]
        public void BASSM_links_the_24_bit_next_address_and_branches()
        {
            R.ConditionCode = 3;
            R.SetGeneral(2, 0x80000600);
            Run(0x0C, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00000102u), "bits 0-7 zero, no BAL-style ILC or CC");
            Assert.That(R.PC, Is.EqualTo(0x600u));
            Run(0x0C, 0x10);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00000102u));
            Assert.That(R.PC, Is.EqualTo(0x102u), "R2 = 0: link only");
        }

        [Test]
        public void BASR_links_24_bits_branches_to_the_old_R2_and_R2_zero_does_not_branch()
        {
            R.ConditionCode = 3;
            R.ProgramMask = 0xF;
            R.SetGeneral(14, 0xFF000600);
            Run(0x0D, 0xEE);   // BASR 14,14
            Assert.That(R.GetGeneral(14), Is.EqualTo(0x00000102u), "bits 0-7 zero: no ILC, CC or program mask");
            Assert.That(R.PC, Is.EqualTo(0x600u), "the old contents of 14, 24 bits");
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Run(0x0D, 0x10);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00000102u));
            Assert.That(R.PC, Is.EqualTo(0x102u), "R2 = 0: link only");
        }

        [Test]
        public void BAS_links_24_bits_and_branches_with_the_address_taken_before_the_link()
        {
            R.ConditionCode = 2;
            R.SetGeneral(11, 0x00000400);
            R.SetGeneral(14, 0x11);
            Run(0x4D, 0xE0, 0xBB, 0x62);   // BAS 14,X'B62'(11), the instruction TK5's nucleus stopped on
            Assert.That(R.GetGeneral(14), Is.EqualTo(0x00000104u));
            Assert.That(R.PC, Is.EqualTo(0xF62u));
            Assert.That(R.ConditionCode, Is.EqualTo(2));
            R.SetGeneral(5, 0x700);
            Run(0x4D, 0x50, 0x50, 0x10);   // BAS 5,16(5)
            Assert.That(R.PC, Is.EqualTo(0x710u), "the base is read before the link is loaded");
            Assert.That(R.GetGeneral(5), Is.EqualTo(0x00000104u));
        }

        [Test]
        public void BAS_and_BASR_are_operation_exceptions_without_the_extension()
        {
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, S370TestFixture.DefaultStorage - 1, _mem, "main storage").Build();
            _cpu = new S370Cpu(bus, S370ModelProfile.Resolve(S370Model.System370), S370TestFixture.DefaultStorage, S370CpuIdentity.Generic);
            Run(0x4D, 0xE0, 0xBB, 0x62);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
            Run(0x0D, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
        }

        [Test]
        public void TAM_is_always_cc0_and_SAM24_SAM31_change_nothing()
        {
            R.ConditionCode = 3;
            Run(0x01, 0x0B);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            R.ConditionCode = 1;
            Run(0x01, 0x0D);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.PC, Is.EqualTo(0x102u));
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Run(0x01, 0x0B);
            Assert.That(R.ConditionCode, Is.EqualTo(0), "SAM31 did not switch the mode");
        }

        [Test]
        public void EPSW_extracts_the_BC_PSW_as_stored_now()
        {
            R.Psw = 0x07050000_00000000UL;   // masks 07, key 0, BC, problem state bit 15 on
            R.PC = 0x100;
            R.ConditionCode = 2;
            R.ProgramMask = 0xA;
            R.SetGeneral(2, 0x55555555);
            Run(0xB9, 0x8D, 0x00, 0x12);
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x07050000u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0xAA000104u), "ILC 2, CC 2, mask A, next instruction 104");
        }

        [Test]
        public void EPSW_in_EC_mode_and_with_R2_zero()
        {
            R.Psw = 0x030C0000_00000000UL;   // EC mode (bit 12), I/O and external masks, M W P = 1 0 0 (DAT off)
            R.PC = 0x100;
            R.ConditionCode = 1;
            R.SetGeneral(0, 0x66666666);
            Run(0xB9, 0x8D, 0x00, 0x30);
            Assert.That(R.GetGeneral(3), Is.EqualTo(0x030C1000u), "CC in bits 18-19");
            Assert.That(R.GetGeneral(0), Is.EqualTo(0x66666666u), "R2 = 0: nothing else stored");
        }

        // ---------------------------------------------------------------- compare and trap

        [Test]
        public void CRT_traps_with_DXC_FF_at_144_in_EC_mode()
        {
            EcMode();
            R.SetGeneral(1, 7);
            R.SetGeneral(2, 7);
            Run(0xB9, 0x72, 0x80, 0x12);   // CRT 1,2,8 (equal)
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            Assert.That(_mem[0x90..0x94], Is.EqualTo(new byte[] { 0, 0, 0, 0xFF }));
        }

        [Test]
        public void A_trap_in_BC_mode_stores_no_DXC()
        {
            _mem[0x90] = 0xEE;
            _mem[0x93] = 0xEE;
            R.SetGeneral(1, 7);
            R.SetGeneral(2, 7);
            Run(0xB9, 0x72, 0x80, 0x12);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw)), Is.EqualTo(7));
            Assert.That(_mem[0x90], Is.EqualTo(0xEE));
            Assert.That(_mem[0x93], Is.EqualTo(0xEE));
        }

        [Test]
        public void CRT_is_signed_and_CLRT_unsigned_and_no_trap_completes_with_cc_kept()
        {
            EcMode();
            R.ConditionCode = 3;
            R.SetGeneral(1, 1);
            R.SetGeneral(2, 0xFFFFFFFF);
            Run(0xB9, 0x72, 0x40, 0x12);   // CRT 1,2,4 (low): 1 > -1, no trap
            Assert.That(R.PC, Is.EqualTo(0x104u));
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Run(0xB9, 0x73, 0x40, 0x12);   // CLRT 1,2,4: 1 < FFFFFFFF, trap
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
        }

        [Test]
        public void CIT_signed_immediate_and_CLFIT_unsigned_immediate()
        {
            EcMode();
            R.SetGeneral(1, 0xFFFFFFFB);                  // -5
            Run(0xEC, 0x10, 0xFF, 0xFF, 0x20, 0x72);     // CIT 1,-1,2 (high): -5 < -1, no trap
            Assert.That(R.PC, Is.EqualTo(0x106u));
            Run(0xEC, 0x10, 0xFF, 0xFF, 0x40, 0x72);     // CIT 1,-1,4 (low): trap
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));
            EcMode();
            R.SetGeneral(1, 0x10000);
            Run(0xEC, 0x10, 0xFF, 0xFF, 0x40, 0x73);     // CLFIT 1,FFFF,4: 10000 > FFFF, no trap
            Assert.That(R.PC, Is.EqualTo(0x106u));
            Run(0xEC, 0x10, 0xFF, 0xFF, 0x20, 0x73);     // CLFIT 1,FFFF,2 (high): trap
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Data));

            // Signed against unsigned: 5 against FFFF is low unsigned (trap), high signed.
            EcMode();
            R.SetGeneral(1, 5);
            Run(0xEC, 0x10, 0xFF, 0xFF, 0x40, 0x73);     // CLFIT 1,FFFF,4 (low): trap
            Assert.That(R.PC, Is.Not.EqualTo(0x106u), "trapped");
            EcMode();
            R.SetGeneral(1, 0xFFFFFFFB);                  // -5 against +1: low signed, high unsigned
            Run(0xEC, 0x10, 0x00, 0x01, 0x40, 0x72);     // CIT 1,1,4 (low): trap
            Assert.That(R.PC, Is.Not.EqualTo(0x106u), "trapped");
        }

        [Test]
        public void Without_the_extension_the_new_codes_are_operation_exceptions()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            S370TestFixture.Load(mem, 0x100, 0x0B, 0x12);
            cpu.Registers.PC = 0x100;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));
        }

        /// <summary>EC mode with the program new PSW also in EC mode, so an interruption is clean.</summary>
        private void EcMode()
        {
            R.Psw = 0x00080000_00000000UL;
            S370TestFixture.Load(_mem, 0x68, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00, 0x08, 0x00);
            _mem[0x90] = 0;
            _mem[0x91] = 0;
            _mem[0x92] = 0;
            _mem[0x93] = 0;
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
