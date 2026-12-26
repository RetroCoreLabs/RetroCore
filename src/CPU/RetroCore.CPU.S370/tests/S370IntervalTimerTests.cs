//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// The interval timer at location 80 (GA22-7000-4 pages 49-50 and 86; A22-6821-7 pages
    /// 17.1 and 81-82): one unit in bit 23 every 1/300 second on the injected time source, the
    /// request when it goes from zero or positive to negative, the masks, the stopped state,
    /// prefixing and the facility setting.
    /// </summary>
    [TestFixture]
    public sealed class S370IntervalTimerTests
    {
        /// <summary>One period of 1/300 second, rounded up to a whole nanosecond.</summary>
        private const long Period = 3_333_334;

        private const uint Code = 0x1000;

        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;
        private FakeTime _time = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);
            _time = new FakeTime { Ns = 5_000_000_000 };
            _cpu.IntervalTimerSource = _time;
            S370TestFixture.Load(_mem, 88, 0, 0, 0, 0, 0, 0, 0x03, 0x00);       // external new PSW -> 0x300
            for (uint a = Code; a < Code + 0x100; a += 2) S370TestFixture.Load(_mem, a, 0x07, 0x00);  // NOPRs
            R.Psw = Code;                                                         // BC, every mask off
        }

        [Test]
        public void One_period_subtracts_one_in_bit_23()
        {
            SetTimer(0x00000312);
            _time.Ns += Period - 1;
            _cpu.ExecuteOne();
            Assert.That(Timer(), Is.EqualTo(0x00000312u), "period not over yet");
            _time.Ns += 1;
            _cpu.ExecuteOne();
            Assert.That(Timer(), Is.EqualTo(0x00000212u), "bits 24-31 untouched");
        }

        /// <summary>
        /// GA22-7000-4 page 246: "The interval timer is not updated while the rate control is in
        /// the instruction-step setting." Back at PROCESS it counts on from where it was.
        /// </summary>
        [Test]
        public void Instruction_step_holds_the_interval_timer()
        {
            SetTimer(0x00000312);
            _cpu.InstructionStep = true;
            _time.Ns += 10 * Period;
            _cpu.ExecuteOne();
            Assert.That(Timer(), Is.EqualTo(0x00000312u), "not updated at INSTRUCTION STEP");
            _cpu.ExecuteOne();
            Assert.That(_cpu.Stopped, Is.True, "the step ended in the stopped state");

            // The rate control is changed in the stopped state: page 246 makes a change in the
            // operating state unpredictable.
            _cpu.InstructionStep = false;
            _cpu.Start();
            _cpu.ExecuteOne();
            Assert.That(Timer(), Is.EqualTo(0x00000312u), "the held time is not caught up");
            _time.Ns += Period;
            _cpu.ExecuteOne();
            Assert.That(Timer(), Is.EqualTo(0x00000212u), "counts again at PROCESS");
        }

        [Test]
        public void One_second_is_exactly_300_units_with_no_rounding_drift()
        {
            SetTimer(0x10000000);
            for (int n = 1; n <= 1000; n++)
            {
                _time.Ns += 1_000_000;
                _cpu.ExecuteOne();
            }

            Assert.That(Timer(), Is.EqualTo(0x10000000u - (300u * 0x100u)));
        }

        [Test]
        public void A_delay_subtracts_every_period_at_once()
        {
            SetTimer(0x00010000);
            _time.Ns += 10 * Period;
            _cpu.ExecuteOne();
            Assert.That(Timer(), Is.EqualTo(0x00010000u - 0xA00u));
        }

        [Test]
        public void Going_from_zero_to_negative_makes_a_request_that_stays_pending()
        {
            SetTimer(0x00000050);
            _time.Ns += Period;
            _cpu.ExecuteOne();
            Assert.That(Timer(), Is.EqualTo(0xFFFFFF50u));
            Assert.That(_cpu.ExternalInterruptionsPending, Is.EqualTo(S370Cpu.ExternalCodeIntervalTimer));
        }

        [Test]
        public void Negative_to_more_negative_and_the_wrap_to_positive_make_no_request()
        {
            SetTimer(0xFFFFFF50);
            _time.Ns += Period;
            _cpu.ExecuteOne();
            SetTimer(0x80000010);
            _time.Ns += Period;
            _cpu.ExecuteOne();
            Assert.That(Timer(), Is.EqualTo(0x7FFFFF10u), "overflow ignored");
            Assert.That(_cpu.ExternalInterruptionsPending, Is.EqualTo(0));
        }

        [Test]
        public void Enabled_request_is_an_external_interruption_with_code_bit_8()
        {
            R.Psw = 0x0100000000000000ul | Code;                 // external mask; CR0 bit 24 on after reset
            SetTimer(0x00000000);
            _time.Ns += Period;
            _cpu.ExecuteOne();
            ulong old = S370TestFixture.ReadPsw(_mem, 24);
            Assert.That(S370TestFixture.Code(old), Is.EqualTo(0x0080));
            Assert.That(R.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void Control_register_0_bit_24_holds_the_request()
        {
            R.SetControl(0, 0x00000060u);
            R.Psw = 0x0100000000000000ul | Code;
            SetTimer(0x00000000);
            _time.Ns += Period;
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + 2), "masked by the submask");
            R.SetControl(0, 0x000000E0u);
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void Enabled_wait_is_ended_by_the_timer()
        {
            S370TestFixture.Load(_mem, 0x400, 0x01, 0x02, 0x00, 0x00, 0x00, 0x00, 0x20, 0x00);   // wait, external mask
            S370TestFixture.Load(_mem, Code, 0x82, 0x00, 0x04, 0x00);                           // LPSW 0x400
            SetTimer(0x00000100);
            _cpu.ExecuteOne();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE), "the timer can end this wait");
            _time.Ns += 2 * Period;
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void Stopped_state_does_not_count_and_the_period_goes_on_afterwards()
        {
            SetTimer(0x00010000);
            _time.Ns += Period / 2;
            _cpu.ExecuteOne();
            _cpu.CpuReset();                                      // stopped
            _time.Ns += 100 * Period;
            _cpu.Start();
            _time.Ns += (Period / 2) + 1;
            _cpu.ExecuteOne();
            Assert.That(Timer(), Is.EqualTo(0x0000FF00u), "only the time while operating counted");
        }

        [Test]
        public void Location_80_is_a_real_address_and_is_prefixed()
        {
            R.State.Prefix = 0x8000;
            SetAbsolute(0x8000 + 80, 0x00000500);
            _time.Ns += Period;
            _cpu.ExecuteOne();
            Assert.That(Word(0x8000 + 80), Is.EqualTo(0x00000400u));
            Assert.That(Word(80), Is.EqualTo(0u), "absolute 80 is not the timer under this prefix");
        }

        [Test]
        public void The_clock_source_is_used_when_no_timer_source_is_set()
        {
            _cpu.IntervalTimerSource = null;
            Assert.That(_cpu.IntervalTimerCounting, Is.False, "no clock either");
            _cpu.TodClock = new S370TodClock(_time);
            Assert.That(_cpu.IntervalTimerCounting, Is.True);
            SetTimer(0x00000200);
            _time.Ns += Period;
            _cpu.ExecuteOne();
            Assert.That(Timer(), Is.EqualTo(0x00000100u));
        }

        [Test]
        public void System360_counts_with_PSW_bit_7_alone()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System360);
            _cpu.IntervalTimerSource = _time;
            S370TestFixture.Load(_mem, 88, 0, 0, 0, 0, 0, 0, 0x03, 0x00);
            S370TestFixture.Load(_mem, Code, 0x07, 0x00);
            R.Psw = 0x0100000000000000ul | Code;
            SetTimer(0x00000000);
            _time.Ns += Period;
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 24)), Is.EqualTo(0x0080), "PSW bit 24");
        }

        [Test]
        public void System360_without_the_timer_feature_never_counts()
        {
            byte[] memory = new byte[S370TestFixture.DefaultStorage];
            RetroCore.SystemBus.SystemBus bus = new RetroCore.SystemBus.MachineBuilder()
                .Memory().Ram(0, S370TestFixture.DefaultStorage - 1, memory, "main storage").Build();
            S370ModelProfile profile = S370ModelProfile.Resolve(S370Model.System360).Without(S370Facility.IntervalTimer);
            S370Cpu cpu = new S370Cpu(bus, profile, S370TestFixture.DefaultStorage, S370CpuIdentity.Generic);
            cpu.IntervalTimerSource = _time;
            Assert.That(cpu.IntervalTimerCounting, Is.False);
        }

        [Test]
        public void Every_System370_has_the_timer()
        {
            Assert.Throws<ArgumentException>(() => S370ModelProfile.Resolve(S370Model.System370).Without(S370Facility.IntervalTimer));
        }

        private void SetTimer(uint value) => SetAbsolute(80, value);

        private void SetAbsolute(uint address, uint value) =>
            S370TestFixture.Load(_mem, address, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);

        private uint Timer() => Word(80);

        private uint Word(uint address) =>
            ((uint)_mem[address] << 24) | ((uint)_mem[address + 1] << 16) | ((uint)_mem[address + 2] << 8) | _mem[address + 3];

        /// <summary>A time source the test moves by hand.</summary>
        private sealed class FakeTime : IS370TimeSource
        {
            public long Ns { get; set; }

            public long Nanoseconds => Ns;
        }
    }
}
