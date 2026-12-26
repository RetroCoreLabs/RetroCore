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
    /// Program-event recording (GA22-7000-4 "Program-Event Recording", pages 39-44): the four
    /// events, the area with its wraparound, the PER code at 150 and the PER address at 152,
    /// events together with another program interruption, SUPERVISOR CALL, EXECUTE, and the
    /// rule that the controls in force when the instruction starts decide.
    /// </summary>
    [TestFixture]
    public sealed class S370ProgramEventRecordingTests
    {
        /// <summary>Where the test programs start.</summary>
        private const uint Code = 0x1000;

        /// <summary>EC-mode PSW, PER mask (bit 1) on, key 0, supervisor state, at <see cref="Code"/>.</summary>
        private const ulong PerPsw = 0x4008000000000000ul | Code;

        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);

            // Program new PSW at 104 -> 0x600, supervisor-call new PSW at 96 -> 0x500, both BC
            // and disabled, so PER is off once an interruption is taken.
            S370TestFixture.Load(_mem, 104, 0, 0, 0, 0, 0, 0, 0x06, 0x00);
            S370TestFixture.Load(_mem, 96, 0, 0, 0, 0, 0, 0, 0x05, 0x00);
        }

        [Test]
        public void Successful_branch_stores_PER_code_bit_0_and_the_branch_instruction_address()
        {
            Arm(S370Cpu.PerEventBranch, 0, 0);
            R.SetGeneral(5, 0x2000);
            S370TestFixture.Load(_mem, Code, 0x07, 0xF5);          // BCR 15,5
            _cpu.ExecuteOne();
            Assert.That(ProgramCode(), Is.EqualTo(0x0080), "bit 8 of the interruption code");
            Assert.That(Half(150), Is.EqualTo(0x8000), "PER code bit 0");
            Assert.That(Word(152), Is.EqualTo(Code), "PER address = the branch instruction");
            Assert.That(S370TestFixture.Address(S370TestFixture.ReadPsw(_mem, 40)), Is.EqualTo(0x2000u), "old PSW = branch target");
            Assert.That(ProgramIlc(), Is.EqualTo(1));
            Assert.That(R.PC, Is.EqualTo(0x600u));
        }

        [Test]
        public void Branch_not_taken_is_no_event()
        {
            Arm(S370Cpu.PerEventBranch, 0, 0);
            R.SetGeneral(5, 0x2000);
            S370TestFixture.Load(_mem, Code, 0x07, 0x05);          // BCR 0,5: never taken
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + 2));
        }

        [Test]
        public void Branch_to_the_next_instruction_is_still_a_successful_branch()
        {
            Arm(S370Cpu.PerEventBranch, 0, 0);
            R.SetGeneral(5, Code + 2);
            S370TestFixture.Load(_mem, Code, 0x07, 0xF5);
            _cpu.ExecuteOne();
            Assert.That(Half(150), Is.EqualTo(0x8000));
        }

        [Test]
        public void Instruction_fetch_in_the_area_is_PER_code_bit_1()
        {
            Arm(S370Cpu.PerEventFetch, Code + 1, Code + 1);       // only the second byte: not the first
            S370TestFixture.Load(_mem, Code, 0x07, 0x00, 0x07, 0x00);
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + 2), "first byte outside the area: no event");

            Arm(S370Cpu.PerEventFetch, Code, Code);
            _cpu.ExecuteOne();
            Assert.That(Half(150), Is.EqualTo(0x4000));
            Assert.That(R.PC, Is.EqualTo(0x600u));
        }

        [Test]
        public void Area_with_start_above_end_wraps_round_address_zero()
        {
            Arm(S370Cpu.PerEventFetch, 0xFFFFF0, Code);
            S370TestFixture.Load(_mem, Code, 0x07, 0x00);
            _cpu.ExecuteOne();
            Assert.That(Half(150), Is.EqualTo(0x4000));
        }

        [Test]
        public void Store_touching_the_area_is_PER_code_bit_2_and_a_store_beside_it_is_not()
        {
            Arm(S370Cpu.PerEventStorage, 0x3006, 0x3006);
            R.SetGeneral(6, 0x3000);
            S370TestFixture.Load(_mem, Code, 0x50, 0x10, 0x60, 0x00,     // ST 1,0(6): 3000-3003
                                             0x50, 0x10, 0x60, 0x04);    // ST 1,4(6): 3004-3007
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + 4), "no event");
            _cpu.ExecuteOne();
            Assert.That(Half(150), Is.EqualTo(0x2000));
            Assert.That(Word(152), Is.EqualTo(Code + 4));
        }

        [Test]
        public void Store_of_the_same_value_is_still_an_alteration()
        {
            Arm(S370Cpu.PerEventStorage, 0x3000, 0x3003);
            R.SetGeneral(6, 0x3000);
            R.SetGeneral(1, 0);                                   // storage already zero
            S370TestFixture.Load(_mem, Code, 0x50, 0x10, 0x60, 0x00);
            _cpu.ExecuteOne();
            Assert.That(Half(150), Is.EqualTo(0x2000));
        }

        [Test]
        public void STCM_with_mask_zero_alters_nothing()
        {
            Arm(S370Cpu.PerEventStorage, 0x3000, 0x3003);
            R.SetGeneral(6, 0x3000);
            S370TestFixture.Load(_mem, Code, 0xBE, 0x10, 0x60, 0x00);    // STCM 1,0,0(6)
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + 4));
        }

        [Test]
        public void CS_alters_storage_only_when_it_stores()
        {
            Arm(S370Cpu.PerEventStorage, 0x3000, 0x3003);
            R.SetGeneral(6, 0x3000);
            R.SetGeneral(1, 5);                                   // word is 0: unequal, R1 loaded
            S370TestFixture.Load(_mem, Code, 0xBA, 0x12, 0x60, 0x00,     // CS 1,2,0(6)
                                             0xBA, 0x12, 0x60, 0x00);
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + 4), "not stored: no event");
            _cpu.ExecuteOne();                                    // now R1 = 0 = word: stored
            Assert.That(Half(150), Is.EqualTo(0x2000));
        }

        [Test]
        public void Interruption_stores_are_not_monitored()
        {
            // The whole of storage watched; the instruction stores nothing itself, only the
            // interruption stores its old PSW and codes.
            Arm(S370Cpu.PerEventStorage, 0, 0xFFFFFF);
            S370TestFixture.Load(_mem, Code, 0x0A, 0x01);          // SVC 1
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x500u), "SVC taken, no PER interruption after it");
        }

        [Test]
        public void Register_load_of_the_same_value_is_a_register_alteration()
        {
            Arm(S370Cpu.PerEventRegister | 0x1000u, 0, 0);        // watch register 3
            S370TestFixture.Load(_mem, Code, 0x18, 0x43,           // LR 4,3: register 4 not watched
                                             0x18, 0x33);          // LR 3,3
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + 2), "no event");
            _cpu.ExecuteOne();
            Assert.That(Half(150), Is.EqualTo(0x1000));
        }

        [Test]
        public void Event_and_fixed_point_overflow_share_one_interruption()
        {
            Arm(S370Cpu.PerEventRegister | 0x1000u, 0, 0);
            R.Psw = PerPsw | 0x0000080000000000ul;               // program mask: fixed-point overflow
            R.SetGeneral(3, 0x7FFFFFFF);
            R.SetGeneral(4, 1);
            S370TestFixture.Load(_mem, Code, 0x1A, 0x34);          // AR 3,4: overflow, R3 stored
            _cpu.ExecuteOne();
            Assert.That(ProgramCode(), Is.EqualTo(0x0088));
            Assert.That(Half(150), Is.EqualTo(0x1000));
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo((S370ProgramInterruption)0x0088));
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x602u), "no second interruption: NOPR at 600 ran");
        }

        [Test]
        public void Suppressed_store_is_no_alteration()
        {
            Arm(S370Cpu.PerEventStorage, 0, 0xFFFFFF);
            R.SetGeneral(6, 0x20000);                             // past the 64 KB installed
            S370TestFixture.Load(_mem, Code, 0x50, 0x10, 0x60, 0x00);
            _cpu.ExecuteOne();
            Assert.That(ProgramCode(), Is.EqualTo(0x0005), "addressing only");
        }

        [Test]
        public void Fetch_event_on_SVC_comes_after_the_supervisor_call_interruption()
        {
            Arm(S370Cpu.PerEventFetch, Code, Code);
            S370TestFixture.Load(_mem, Code, 0x0A, 0x07);          // SVC 7
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Address(S370TestFixture.ReadPsw(_mem, 32)), Is.EqualTo(Code + 2), "SVC old PSW");
            ulong programOld = S370TestFixture.ReadPsw(_mem, 40);
            Assert.That(S370TestFixture.Address(programOld), Is.EqualTo(0x500u), "program old PSW = SVC new PSW");
            Assert.That(S370TestFixture.Code(programOld), Is.EqualTo(0x0080), "BC old PSW carries the code");
            Assert.That(S370TestFixture.Ilc(programOld), Is.EqualTo(1), "ILC of the SVC");
            Assert.That(Word(152), Is.EqualTo(Code));
            Assert.That(R.PC, Is.EqualTo(0x600u));
        }

        [Test]
        public void EXECUTE_subject_in_the_area_gives_the_EXECUTE_address()
        {
            Arm(S370Cpu.PerEventFetch, 0x1100, 0x1100);
            R.SetGeneral(7, 0x1100);
            S370TestFixture.Load(_mem, Code, 0x44, 0x00, 0x70, 0x00);   // EX 0,0(7)
            S370TestFixture.Load(_mem, 0x1100, 0x18, 0x11);             // LR 1,1
            _cpu.ExecuteOne();
            Assert.That(Half(150), Is.EqualTo(0x4000));
            Assert.That(Word(152), Is.EqualTo(Code));
            Assert.That(ProgramIlc(), Is.EqualTo(2), "length of EXECUTE");
        }

        [Test]
        public void PER_mask_off_or_BC_mode_records_nothing()
        {
            Arm(S370Cpu.PerEventFetch, 0, 0xFFFFFF);
            R.Psw = 0x0008000000000000ul | Code;                  // EC, PER mask off
            _cpu.RecomputePer();
            S370TestFixture.Load(_mem, Code, 0x07, 0x00);
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + 2));

            R.Psw = 0x4000000000000000ul | Code;                  // BC: bit 1 is the channel-1 mask
            _cpu.Registers.State.CR9 = S370Cpu.PerEventFetch;
            _cpu.RecomputePer();
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + 2));
        }

        [Test]
        public void LCTL_that_turns_PER_off_still_reports_its_own_fetch()
        {
            Arm(S370Cpu.PerEventFetch, 0, 0xFFFFFF);
            R.SetGeneral(6, 0x3000);                              // word at 3000 is zero
            S370TestFixture.Load(_mem, Code, 0xB7, 0x99, 0x60, 0x00,    // LCTL 9,9,0(6)
                                             0x07, 0x00);
            _cpu.ExecuteOne();
            Assert.That(Half(150), Is.EqualTo(0x4000), "the controls at the start decide");
            Assert.That(R.GetControl(9), Is.EqualTo(0u));
        }

        [Test]
        public void MVCL_with_zero_lengths_still_alters_its_count_registers()
        {
            Arm(S370Cpu.PerEventRegister | (0x8000u >> 3), 0, 0); // watch register 3 = R1+1
            R.SetGeneral(2, 0x3000);
            R.SetGeneral(3, 0);
            R.SetGeneral(4, 0x3100);
            R.SetGeneral(5, 0);
            S370TestFixture.Load(_mem, Code, 0x0E, 0x24);          // MVCL 2,4
            _cpu.ExecuteOne();
            Assert.That(Half(150), Is.EqualTo(0x1000));
        }

        [Test]
        public void Translation_feature_off_means_no_PER()
        {
            byte[] memory = new byte[S370TestFixture.DefaultStorage];
            RetroCore.SystemBus.SystemBus bus = new RetroCore.SystemBus.MachineBuilder()
                .Memory().Ram(0, S370TestFixture.DefaultStorage - 1, memory, "main storage").Build();
            S370ModelProfile profile = S370ModelProfile.Resolve(S370Model.System370).Without(S370Facility.Translation);
            S370Cpu cpu = new S370Cpu(bus, profile, S370TestFixture.DefaultStorage, S370CpuIdentity.Generic);
            cpu.Registers.State.CR9 = S370Cpu.PerEventFetch;
            cpu.Registers.State.CR11 = 0xFFFFFF;
            cpu.Registers.Psw = PerPsw;
            cpu.RecomputePer();
            Assert.That(cpu.ProgramEventRecordingArmed, Is.False);
        }

        /// <summary>Set CR9-CR11 and an EC PSW with the PER mask, and arm PER as LPSW would.</summary>
        private void Arm(uint cr9, uint start, uint end)
        {
            R.State.CR9 = cr9;
            R.State.CR10 = start;
            R.State.CR11 = end;
            R.Psw = PerPsw;
            _cpu.RecomputePer();
            if (_mem[0x600] == 0) S370TestFixture.Load(_mem, 0x600, 0x07, 0x00);
        }

        /// <summary>The EC-mode program interruption code at 142-143.</summary>
        private int ProgramCode() => Half(142);

        /// <summary>The EC-mode program ILC in bits 5-6 of byte 141.</summary>
        private int ProgramIlc() => (_mem[141] >> 1) & 3;

        private int Half(uint address) => (_mem[address] << 8) | _mem[address + 1];

        private uint Word(uint address) =>
            ((uint)_mem[address] << 24) | ((uint)_mem[address + 1] << 16) | ((uint)_mem[address + 2] << 8) | _mem[address + 3];
    }
}
