//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// A 68000 that reports each access: when each access falls, that waits lengthen the
    /// instruction, and that the scheduler and the CPU always agree on the time.
    /// </summary>
    [TestFixture]
    public class AccessClockTests
    {
        private const uint Program = 0x1000;
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;
        private DeviceScheduler _scheduler = null!;
        private Arbiter _arbiter = null!;

        /// <summary>
        /// Notes the time of every request; can keep the bus for some clocks first.
        /// </summary>
        private sealed class Arbiter : IBusArbiter
        {
            private readonly DeviceScheduler _scheduler;
            public readonly List<(long Tick, uint Address, bool Write)> Granted = new List<(long, uint, bool)>();
            public uint BusyAddress = uint.MaxValue;
            public int BusyClocks;

            public Arbiter(DeviceScheduler scheduler) => _scheduler = scheduler;

            public int RequestBus(uint address, bool isWrite)
            {
                if (address == BusyAddress && BusyClocks > 0)
                {
                    BusyClocks -= 2;   // free later than it looked at first: the clock must ask again
                    return 2;
                }
                Granted.Add((_scheduler.CurrentTick, address, isWrite));
                return 0;
            }
        }

        [SetUp]
        public void SetUp()
        {
            if (!MC68KCpu.CountsCycles) Assert.Ignore("Needs the build that counts cycles (-p:FastMode=false).");
            _bus = new MockSystemBus();
            _bus.WriteMemory32(0, 0x8000);
            _bus.WriteMemory32(4, Program);
            _cpu = new MC68KCpu(_bus);
            _scheduler = new DeviceScheduler(7_093_790);
            _arbiter = new Arbiter(_scheduler);
            _cpu.AttachAccessClock(new CpuAccessClock(_scheduler, _arbiter));
            _cpu.Reset();
        }

        private void Load(params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++) _bus.WriteMemory16(Program + (uint)(i * 2), words[i]);
        }

        [Test]
        public void MoveWordToAbsoluteLong_ReportsEachBusCycleTwoClocksIn()
        {
            Load(0x33C0, 0x0000, 0x2000);   // MOVE.W D0,$2000 : 16 clocks, four bus cycles

            int cycles = _cpu.ExecuteOneSafe();

            Assert.That(cycles, Is.EqualTo(16));
            Assert.That(_arbiter.Granted, Is.EqualTo(new List<(long, uint, bool)>
            {
                (2, 0x1000, false), (6, 0x1002, false), (10, 0x1004, false), (14, 0x2000, true),
            }));
        }

        [Test]
        public void MoveLong_IsTwoWordCycles()
        {
            Load(0x2080);   // MOVE.L D0,(A0) : 12 clocks
            _cpu.State.A0 = 0x3000;
            _cpu.State.D0 = 0x12345678;

            int cycles = _cpu.ExecuteOneSafe();

            Assert.That(cycles, Is.EqualTo(12));
            Assert.That(_bus.ReadMemory32(0x3000), Is.EqualTo(0x12345678u));
            Assert.That(_arbiter.Granted, Has.Count.EqualTo(3));
            Assert.That(_arbiter.Granted[1], Is.EqualTo((6L, 0x3000u, true)));
            Assert.That(_arbiter.Granted[2], Is.EqualTo((10L, 0x3002u, true)));
        }

        [Test]
        public void ABusyBus_LengthensTheInstruction()
        {
            Load(0x3010);   // MOVE.W (A0),D0 : 8 clocks
            _cpu.State.A0 = 0x3000;
            _arbiter.BusyAddress = 0x3000;
            _arbiter.BusyClocks = 6;

            int cycles = _cpu.ExecuteOneSafe();

            Assert.That(cycles, Is.EqualTo(8 + 6));
            Assert.That(_arbiter.Granted[1].Tick, Is.EqualTo(6 + 6));
            Assert.That(_scheduler.CurrentTick, Is.EqualTo(14));
        }

        [Test]
        public void TimeAgrees_AfterInstructionsTrapsInterruptsAndStop()
        {
            // The handlers of the address error (vector 3), TRAP #0 (32) and level 3 (27) are an RTE.
            _bus.WriteMemory32(3 * 4, 0x4000);
            _bus.WriteMemory32(32 * 4, 0x4000);
            _bus.WriteMemory32(27 * 4, 0x4000);
            _bus.WriteMemory16(0x4000, 0x4E73);
            // MULU #$FFFF,D1 ; TRAP #0 ; STOP #$2000 ; NOP ; MOVE.W $3001,D0 (address error)
            Load(0xC2FC, 0xFFFF, 0x4E40, 0x4E72, 0x2000, 0x4E71, 0x3038, 0x3001);

            long returned = 0;
            for (int i = 0; i < 40; i++)
            {
                if (i == 12) _cpu.PendingInterruptLevel = 3;
                if (_cpu.State.PC == 0x100E) _cpu.State.HaltedFlag = 0;
                returned += _cpu.ExecuteOneSafe();
                Assert.That(_scheduler.CurrentTick, Is.EqualTo(returned), "scheduler after step " + i);
                Assert.That(_cpu.TotalCycles, Is.EqualTo(returned), "TotalCycles after step " + i);
            }
        }

        /// <summary>
        /// Asks for a level 3 interrupt on its first clock.
        /// </summary>
        private sealed class InterruptSource : ISchedulableDevice
        {
            private readonly MC68KCpu _cpu;
            private readonly int _level;

            public InterruptSource(MC68KCpu cpu, int level)
            {
                _cpu = cpu;
                _level = level;
            }

            public void Clock(in SchedulerTick tick) => _cpu.PendingInterruptLevel = _level;
        }

        private sealed class Counter : ISchedulableDevice
        {
            public long Clocks;

            public void Clock(in SchedulerTick tick) => Clocks++;
        }

        [TestCase(9, 3)]
        [TestCase(12, 3)]
        [TestCase(20, 3)]
        [TestCase(21, 3)]
        [TestCase(1001, 3)]
        [TestCase(1001, 7)]
        public void Stop_EndsOnTheClockOfTheInterrupt(int clock, int level)
        {
            _bus.WriteMemory32((uint)(24 + level) * 4, 0x4000);
            Load(0x4E72, 0x2000);   // STOP #$2000 : 8 clocks, two bus cycles
            Counter other = new Counter();
            _scheduler.RegisterDeviceByInterval(other, 2, "a chip on every second clock");
            _scheduler.RegisterDeviceByInterval(new InterruptSource(_cpu, level), clock, "the interrupt");

            int steps = 0;
            while (_cpu.State.PC != 0x4000)
            {
                _cpu.ExecuteOneSafe();
                steps++;
            }

            Assert.That(_scheduler.CurrentTick, Is.EqualTo(clock + 44), "the interrupt entry takes 44 clocks");
            Assert.That(_cpu.TotalCycles, Is.EqualTo(clock + 44));
            Assert.That(other.Clocks, Is.EqualTo((clock + 44) / 2), "no clock of the other chip is lost");
            Assert.That(steps, Is.LessThanOrEqualTo(3 + (clock / 16)), "steps, not one for each clock");
        }

        [Test]
        public void Stop_GoesOnWaitingBelowTheMask()
        {
            Load(0x4E72, 0x2300);   // STOP #$2300 : level 3 is masked
            _scheduler.RegisterDeviceByInterval(new InterruptSource(_cpu, 3), 9, "a masked interrupt");

            for (int i = 0; i < 20; i++) _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.PC, Is.EqualTo(Program + 4));
            Assert.That(_scheduler.CurrentTick, Is.EqualTo(8 + (19 * 16)));
            Assert.That(_cpu.TotalCycles, Is.EqualTo(_scheduler.CurrentTick));
        }

        [Test]
        public void WithoutAClock_TotalCyclesIsWhatWasReturned()
        {
            _cpu.AttachAccessClock(null);
            _bus.WriteMemory32(32 * 4, 0x4000);
            _bus.WriteMemory32(27 * 4, 0x4000);
            _bus.WriteMemory16(0x4000, 0x4E73);
            Load(0x4E40, 0x4E72, 0x2000, 0x4E71, 0x60FE);

            long returned = 0;
            for (int i = 0; i < 20; i++)
            {
                if (i == 8) _cpu.PendingInterruptLevel = 3;
                returned += _cpu.ExecuteOneSafe();
            }

            Assert.That(_cpu.TotalCycles, Is.EqualTo(returned));
            Assert.That(_scheduler.CurrentTick, Is.Zero, "nobody moved the scheduler");
        }

        [Test]
        public void ADebuggerRead_DoesNotMoveTime()
        {
            _ = _cpu.ReadByteForDebugger(0x1000);
            Assert.That(_scheduler.CurrentTick, Is.Zero);
            Assert.That(_arbiter.Granted, Is.Empty);
        }

        [Test]
        public void A68020_IsRefused()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68020);
            Assert.That(() => cpu.AttachAccessClock(new CpuAccessClock(_scheduler)), Throws.TypeOf<System.NotSupportedException>());
        }
    }
}
