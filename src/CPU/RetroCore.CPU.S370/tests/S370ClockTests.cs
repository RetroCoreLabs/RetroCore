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
    /// Time-of-day clock, clock comparator and CPU timer: SCK, STCK, SCKC, STCKC, SPT, STPT and
    /// external interruptions 1004 and 1005. GA22-7000-4 pages 46-49, 87-88, 108-109, 111-112,
    /// 141. The time base is a fake source the test moves by hand.
    /// </summary>
    [TestFixture]
    public sealed class S370ClockTests
    {
        /// <summary>One microsecond in clock units (bit 51).</summary>
        private const ulong Us = 0x1000ul;

        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;
        private FakeTime _time = null!;
        private S370TodClock _clock = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);
            _time = new FakeTime();
            _clock = new S370TodClock(_time);
            _cpu.TodClock = _clock;

            // New PSWs, BC, disabled: external 88 -> 0x300, program 104 -> 0x600.
            S370TestFixture.Load(_mem, 88, 0, 0, 0, 0, 0, 0, 0x03, 0x00);
            S370TestFixture.Load(_mem, 104, 0, 0, 0, 0, 0, 0, 0x06, 0x00);
        }

        [Test]
        public void Epoch_bit_0_turns_on_11_May_1971_as_page_47_says()
        {
            // "bit 0 of the TOD clock turns on May 11, 1971 at 11:56:53.685248 A.M. GMT"
            DateTime at = new DateTime(1971, 5, 11, 11, 56, 53, DateTimeKind.Utc).AddTicks(6852480);
            Assert.That(S370TodClock.ValueFromDate(at), Is.EqualTo(0x8000000000000000ul));
            Assert.That(S370TodClock.ValueFromDate(at.AddTicks(-10)), Is.EqualTo(0x7FFFFFFFFFFFF000ul));
        }

        [Test]
        public void STCK_after_manual_power_on_is_elapsed_time_with_cc_1()
        {
            _clock.PowerOn();
            _time.Ns += 5_999;   // five whole microseconds
            Run(0xB2, 0x05, 0x02, 0x00);
            Assert.That(ReadDouble(0x200), Is.EqualTo(5 * Us));
            Assert.That(R.ConditionCode, Is.EqualTo(1), "not-set state");
        }

        [Test]
        public void STCK_in_set_state_gives_cc_0_and_bit_51_steps_each_microsecond()
        {
            _clock.StartAt(0x1234_5678_9ABC_D000ul, S370TodClockState.Set);
            _time.Ns += 1_000_000;
            Run(0xB2, 0x05, 0x02, 0x00);
            Assert.That(ReadDouble(0x200), Is.EqualTo(0x1234_5678_9ABC_D000ul + 1_000 * Us));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void STCK_twice_in_the_same_microsecond_stores_different_rising_values()
        {
            _clock.StartAt(0x1000_0000_0000_0000ul, S370TodClockState.Set);
            Load(0x100, 0xB2, 0x05, 0x02, 0x00, 0xB2, 0x05, 0x02, 0x08);
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            ulong first = ReadDouble(0x200);
            ulong second = ReadDouble(0x208);
            Assert.That(second, Is.GreaterThan(first), "page 47: successive values are not the same");
            Assert.That(second & S370TodClock.ResolutionMask, Is.EqualTo(first & S370TodClock.ResolutionMask), "only bits 52-63 differ");
        }

        [Test]
        public void STCK_is_not_privileged_and_needs_no_boundary()
        {
            _clock.StartAt(0, S370TodClockState.Set);
            _time.Ns += 3_000;
            Load(0x100, 0xB2, 0x05, 0x02, 0x03);
            R.Psw = 0x0001000000000100ul;   // problem state
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x104u), "no program interruption");
            ulong v = 0;
            for (int n = 0; n < 8; n++) v = (v << 8) | _mem[0x203 + n];
            Assert.That(v, Is.EqualTo(3 * Us));
        }

        [Test]
        public void SCK_sets_the_value_and_the_set_state_with_cc_0()
        {
            _clock.PowerOn();
            WriteDouble(0x200, 0x0000_0000_0010_0FFFul);   // bits 52-63 are dropped
            Run(0xB2, 0x04, 0x02, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_clock.State, Is.EqualTo(S370TodClockState.Set));
            _time.Ns += 2_000;
            Run(0xB2, 0x05, 0x02, 0x08);
            Assert.That(ReadDouble(0x208), Is.EqualTo(0x0000_0000_0010_0000ul + 2 * Us));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void SCK_with_the_TOD_switch_secure_changes_nothing_and_gives_cc_1()
        {
            _clock.StartAt(7 * Us, S370TodClockState.NotSet);
            _clock.SettingEnabled = false;
            WriteDouble(0x200, 0x4000_0000_0000_0000ul);
            Run(0xB2, 0x04, 0x02, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(_clock.State, Is.EqualTo(S370TodClockState.NotSet));
            Assert.That(_clock.ValueAt(_time.Ns), Is.EqualTo(7 * Us));
        }

        [Test]
        public void SCK_is_privileged()
        {
            Load(0x100, 0xB2, 0x04, 0x02, 0x00);
            R.Psw = 0x0001000000000100ul;
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw)), Is.EqualTo(2));
        }

        [Test]
        public void SCK_off_a_doubleword_boundary_is_a_specification_exception()
        {
            Load(0x100, 0xB2, 0x04, 0x02, 0x04);
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, S370TestFixture.ProgramOldPsw)), Is.EqualTo(6));
        }

        [Test]
        public void Sync_control_bit_holds_the_clock_stopped_until_LCTL_clears_it()
        {
            R.SetControl(0, R.GetControl(0) | 0x20000000u);   // CR0 bit 2
            WriteDouble(0x200, 0x0000_0000_0100_0000ul);
            Run(0xB2, 0x04, 0x02, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(0), "set, though it stays stopped");
            _time.Ns += 10_000;
            Run(0xB2, 0x05, 0x02, 0x08);
            Assert.That(R.ConditionCode, Is.EqualTo(3), "stopped state");
            Assert.That(ReadDouble(0x208), Is.EqualTo(0x0000_0000_0100_0000ul), "not incremented while stopped");

            WriteWord(0x210, R.GetControl(0) & ~0x20000000u);
            Run(0xB7, 0x00, 0x02, 0x10);   // LCTL 0,0,X'210'
            _time.Ns += 4_000;
            Run(0xB2, 0x05, 0x02, 0x08);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(ReadDouble(0x208), Is.EqualTo(0x0000_0000_0100_0000ul + 4 * Us));
        }

        [Test]
        public void Clock_comparator_interrupts_with_code_1004_once_the_clock_passes_it()
        {
            _clock.StartAt(0, S370TodClockState.Set);
            WriteDouble(0x200, 10 * Us);
            Load(0x100, 0xB2, 0x06, 0x02, 0x00, 0x07, 0x00, 0x07, 0x00, 0x07, 0x00);   // SCKC, NOPR...
            R.SetControl(0, R.GetControl(0) | 0x00000800u);   // CR0 bit 20
            R.Psw = 0x0100000000000100ul;
            _cpu.ExecuteOne();
            _time.Ns = 10_999;   // equal, not yet past
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x106u), "comparator not below the clock yet");
            _time.Ns = 11_000;
            _cpu.ExecuteOne();
            ulong old = S370TestFixture.ReadPsw(_mem, 24);
            Assert.That(S370TestFixture.Code(old), Is.EqualTo(0x1004));
            Assert.That(R.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void Clock_comparator_request_waits_while_its_submask_is_off_and_lasts()
        {
            _clock.StartAt(100 * Us, S370TodClockState.Set);
            WriteDouble(0x200, 0);
            Load(0x100, 0xB2, 0x06, 0x02, 0x00, 0x07, 0x00, 0x07, 0x00);
            R.Psw = 0x0100000000000100ul;   // CR0 bit 20 is zero after reset
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x106u), "masked by the submask");
            R.SetControl(0, R.GetControl(0) | 0x00000800u);
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x300u), "the condition still exists: taken");
        }

        [Test]
        public void CPU_timer_interrupts_with_code_1005_when_negative()
        {
            _clock.StartAt(0, S370TodClockState.Set);
            WriteDouble(0x200, 3 * Us);
            Load(0x100, 0xB2, 0x08, 0x02, 0x00, 0x07, 0x00, 0x07, 0x00);   // SPT, NOPR, NOPR
            R.SetControl(0, R.GetControl(0) | 0x00000400u);   // CR0 bit 21
            R.Psw = 0x0100000000000100ul;
            _cpu.ExecuteOne();
            _time.Ns = 3_999;   // timer at zero: not negative
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x106u));
            _time.Ns = 4_000;
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 24)), Is.EqualTo(0x1005));
        }

        [Test]
        public void Clock_comparator_ranks_above_the_CPU_timer()
        {
            _clock.StartAt(50 * Us, S370TodClockState.Set);
            WriteDouble(0x200, 0);
            Load(0x100, 0xB2, 0x06, 0x02, 0x00, 0xB2, 0x08, 0x02, 0x00, 0x07, 0x00);   // SCKC 0, SPT 0
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            _time.Ns += 1_000;
            R.SetControl(0, R.GetControl(0) | 0x00000C00u);
            R.Psw = 0x0100000000000108ul;
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 24)), Is.EqualTo(0x1004));
        }

        [Test]
        public void STPT_shows_the_timer_counting_down_and_STCKC_the_comparator()
        {
            _clock.StartAt(0, S370TodClockState.Set);
            WriteDouble(0x200, 0x0000_0000_0001_0FFFul);   // bits 52-63 not kept
            Load(0x100, 0xB2, 0x08, 0x02, 0x00, 0xB2, 0x06, 0x02, 0x00, 0xB2, 0x09, 0x02, 0x08, 0xB2, 0x07, 0x02, 0x10);
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            _time.Ns += 7_500;
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            Assert.That(ReadDouble(0x208), Is.EqualTo(0x0000_0000_0001_0000ul - 7 * Us));
            Assert.That(ReadDouble(0x210), Is.EqualTo(0x0000_0000_0001_0000ul));
        }

        [Test]
        public void CPU_timer_stands_still_in_the_stopped_state()
        {
            _clock.StartAt(0, S370TodClockState.Set);
            WriteDouble(0x200, 100 * Us);
            Run(0xB2, 0x08, 0x02, 0x00);
            _time.Ns += 10_000;
            _cpu.CpuReset();   // enters the stopped state
            _time.Ns += 50_000;
            _cpu.Start();
            _time.Ns += 5_000;
            Assert.That(_cpu.CpuTimer, Is.EqualTo((long)(85 * Us)));
        }

        [Test]
        public void Initial_CPU_reset_zeroes_timer_and_comparator_but_not_the_clock()
        {
            _clock.StartAt(9 * Us, S370TodClockState.Set);
            WriteDouble(0x200, 0x7000ul);
            Load(0x100, 0xB2, 0x06, 0x02, 0x00, 0xB2, 0x08, 0x02, 0x00);
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            _cpu.InitialCpuReset();
            Assert.That(_cpu.ClockComparator, Is.EqualTo(0ul));
            Assert.That(_cpu.CpuTimer, Is.EqualTo(0L));
            Assert.That(_clock.ValueAt(_time.Ns), Is.EqualTo(9 * Us));
            Assert.That(_clock.State, Is.EqualTo(S370TodClockState.Set));
        }

        [Test]
        public void Enabled_wait_for_the_CPU_timer_keeps_running_until_it_interrupts()
        {
            _clock.StartAt(0, S370TodClockState.Set);
            WriteDouble(0x200, 2 * Us);
            WriteDouble(0x208, 0x0102000000000300ul);   // BC PSW: external mask (bit 7), wait (bit 14)
            Load(0x100, 0xB2, 0x08, 0x02, 0x00, 0x82, 0x00, 0x02, 0x08);   // SPT, LPSW
            R.SetControl(0, R.GetControl(0) | 0x00000400u);
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE), "not a wait nothing can end");
            Assert.That(R.State.WaitState, Is.True);
            _time.Ns += 3_000;
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 24)), Is.EqualTo(0x1005));
        }

        [Test]
        public void Without_a_clock_STCK_stores_zeros_and_SCK_gives_condition_code_3()
        {
            _cpu.TodClock = null;
            S370TestFixture.Load(_mem, 0x200, 1, 2, 3, 4, 5, 6, 7, 8);
            Run(0xB2, 0x05, 0x02, 0x00);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(R.ConditionCode, Is.EqualTo(3), "GA22-7000-4 page 46, not operational");
            Assert.That(_mem[0x200], Is.EqualTo(0));
            Assert.That(_mem[0x207], Is.EqualTo(0));
            R.ConditionCode = 0;
            Run(0xB2, 0x04, 0x02, 0x00);
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void Without_a_clock_the_CPU_timer_and_comparator_keep_their_values()
        {
            _cpu.TodClock = null;
            S370TestFixture.Load(_mem, 0x208, 0x80, 0, 0, 0, 0, 0, 0x10, 0);
            Run(0xB2, 0x08, 0x02, 0x08);                       // SPT
            Run(0xB2, 0x09, 0x02, 0x10);                       // STPT
            Assert.That(_mem[0x210], Is.EqualTo(0x80));
            Assert.That(_mem[0x216], Is.EqualTo(0x10));
            Run(0xB2, 0x06, 0x02, 0x08);                       // SCKC
            Run(0xB2, 0x07, 0x02, 0x18);                       // STCKC
            Assert.That(_mem[0x21E], Is.EqualTo(0x10));

            // A negative CPU timer still requests its interruption (page 87).
            R.SetControl(0, R.GetControl(0) | 0x00000400u);
            R.Psw = 0x0100000000000100ul;
            S370TestFixture.Load(_mem, 0x100, 0x07, 0x00);
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 24)), Is.EqualTo(0x1005));
        }

        [Test]
        public void Host_time_base_reads_the_wall_clock()
        {
            S370TodClock clock = new S370TodClock(new S370HostTimeSource());
            ulong before = S370TodClock.ValueFromDate(DateTime.UtcNow);
            clock.PowerOnFromHostDate(TimeSpan.Zero);
            int cc = clock.Store(out ulong value);
            ulong after = S370TodClock.ValueFromDate(DateTime.UtcNow) + 0xFFF;
            Assert.That(cc, Is.EqualTo(0));
            Assert.That(value, Is.InRange(before, after));
        }

        [Test]
        public void Host_offset_moves_the_power_on_value()
        {
            S370TodClock clock = new S370TodClock(_time);
            clock.PowerOnFromHostDate(TimeSpan.FromHours(2));
            ulong now = S370TodClock.ValueFromDate(DateTime.UtcNow);
            ulong twoHours = 2ul * 3600 * 1_000_000 * Us;
            Assert.That(clock.ValueAt(_time.Ns) - now, Is.InRange(twoHours - 60_000_000 * Us, twoHours));
        }

        [Test]
        public void Machine_time_base_follows_the_machine_and_survives_a_time_restart()
        {
            long machineNs = 0;
            S370MachineTimeSource source = new S370MachineTimeSource(() => machineNs);
            S370TodClock clock = new S370TodClock(source);
            clock.StartAt(0, S370TodClockState.Set);
            machineNs = 8_000;
            Assert.That(clock.ValueAt(source.Nanoseconds), Is.EqualTo(8 * Us));
            source.BeforeTimeRestart();
            machineNs = 1_000;
            Assert.That(clock.ValueAt(source.Nanoseconds), Is.EqualTo(9 * Us), "carries on, never backwards");
        }

        [Test]
        public void Machine_time_going_backwards_unannounced_throws()
        {
            long machineNs = 5_000;
            S370MachineTimeSource source = new S370MachineTimeSource(() => machineNs);
            machineNs = 1_000;
            Assert.Throws<InvalidOperationException>(() => _ = source.Nanoseconds);
        }

        [Test]
        public void Changing_the_time_base_keeps_the_clock_and_timer_values()
        {
            _clock.StartAt(20 * Us, S370TodClockState.Set);
            WriteDouble(0x200, 50 * Us);
            Run(0xB2, 0x08, 0x02, 0x00);
            _time.Ns += 5_000;
            FakeTime other = new FakeTime { Ns = 900_000 };
            _cpu.ChangeTimeSource(other);
            other.Ns += 1_000;
            Assert.That(_clock.ValueAt(other.Ns), Is.EqualTo(26 * Us));
            Assert.That(_cpu.CpuTimer, Is.EqualTo((long)(44 * Us)));
        }

        private void Run(params byte[] instruction)
        {
            Load(0x100, instruction);
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
        }

        private void Load(uint address, params byte[] bytes) => S370TestFixture.Load(_mem, address, bytes);

        private ulong ReadDouble(uint address) => S370TestFixture.ReadPsw(_mem, address);

        private void WriteDouble(uint address, ulong value)
        {
            for (int n = 7; n >= 0; n--)
            {
                _mem[address + n] = (byte)value;
                value >>= 8;
            }
        }

        private void WriteWord(uint address, uint value)
        {
            _mem[address] = (byte)(value >> 24);
            _mem[address + 1] = (byte)(value >> 16);
            _mem[address + 2] = (byte)(value >> 8);
            _mem[address + 3] = (byte)value;
        }

        /// <summary>A time source the test moves by hand.</summary>
        private sealed class FakeTime : IS370TimeSource
        {
            /// <summary>Gets or sets the time in nanoseconds.</summary>
            public long Ns { get; set; }

            /// <inheritdoc/>
            public long Nanoseconds => Ns;
        }
    }
}
