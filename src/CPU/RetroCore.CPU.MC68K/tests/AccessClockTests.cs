//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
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
        public void WithATranslator_ReportsThePhysicalAddressOfEachBusCycle()
        {
            SystemBus.SystemBus physical = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Space(0, "RAM")
                    .Ram(0, 0x7FFF, "RAM")
                .Build();
            physical.WritePhysical16(Program, 0, 0x2080);   // MOVE.L D0,(A0) : 12 clocks
            _cpu.State.PhysicalBus = physical;
            _cpu.State.Translator = new TwoPageTranslator();
            _cpu.AttachAccessClock(new CpuAccessClock(_scheduler, _arbiter));
            _cpu.State.A0 = 0x37FE;   // the second word is on the other page
            _cpu.State.D0 = 0x12345678;

            int cycles = _cpu.ExecuteOneSafe();

            Assert.That(cycles, Is.EqualTo(12));
            Assert.That(_arbiter.Granted, Is.EqualTo(new List<(long, uint, bool)>
            {
                (2, 0x1000, false), (6, 0x67FE, true), (10, 0x1000, true),
            }));
        }

        // Each entry pushes six bytes and reads the vector, and the chips move on meanwhile.
        [Test]
        public void AnInterruptDuringTheEntryOfAnother_IsAcknowledgedOnItsOwn()
        {
            _bus.WriteMemory32((24 + 3) * 4, 0x4000);
            _bus.WriteMemory32((24 + 6) * 4, 0x5000);
            _cpu.State.InterruptMask = 0;
            List<int> levels = new List<int>();
            _cpu.OnInterruptAcknowledged += (level, vector) => levels.Add(level);
            _scheduler.RegisterDeviceByInterval(new InterruptSource(_cpu, 6), 10, "comes 10 clocks into the entry");
            _cpu.PendingInterruptLevel = 3;

            _cpu.ExecuteOneSafe();
            Assert.That(levels, Is.EqualTo(new List<int> { 3 }));
            Assert.That(_cpu.State.PC, Is.EqualTo(0x4000u));

            _cpu.ExecuteOneSafe();
            Assert.That(levels, Is.EqualTo(new List<int> { 3, 6 }));
            Assert.That(_cpu.State.PC, Is.EqualTo(0x5000u));
        }

        // The 68000 has the next word ready before an instruction ends ("prefetch", MC68000 User's
        // Manual), so the clocks a register instruction works on after that run on past the fetch, and
        // those at the start of a branch follow them without a gap.
        [Test]
        public void ClocksWithoutTheBus_AtTheEndAndTheStart_RunTogether()
        {
            Load(0xB7CA, 0x66FC, 0x4E71, 0x4E71);   // CMPA.L A2,A3 : 6 clocks ; BNE.S *-2 : 10 clocks
            _cpu.State.A2 = 1;

            long returned = _cpu.ExecuteOneSafe();
            Assert.That(returned, Is.EqualTo(4), "two clocks are left over");
            returned += _cpu.ExecuteOneSafe();
            Assert.That(returned, Is.EqualTo(16));
            Assert.That(_scheduler.CurrentTick, Is.EqualTo(16));
            Assert.That(_arbiter.Granted, Is.EqualTo(new List<(long, uint, bool)>
            {
                (2, 0x1000, false), (6, 0x1002, false), (14, 0x1000, false),
            }), "the branch fetches the first word of its target in its own clocks");
        }

        [TestCase(0x3020, 10)]   // MOVE.W -(A0),D0
        [TestCase(0x3030, 14)]   // MOVE.W 0(A0,D0.W),D0
        public void AnAddressThatIsWorkedOut_ComesBeforeTheRead(int instruction, int clocks)
        {
            Load((ushort)instruction, 0x0000);
            _cpu.State.A0 = 0x3000;
            Assert.That(_cpu.ExecuteOneSafe(), Is.EqualTo(clocks));
            Assert.That(_arbiter.Granted[_arbiter.Granted.Count - 1].Tick, Is.EqualTo(clocks - 2));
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

        /// <summary>
        /// A 68040 and a 68060 report each access with a bus cycle of two clocks, C1 and C2 (M68040 User's Manual,
        /// figure 7-7).
        /// </summary>
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void A68040_ReportsItsAccesses_InCyclesOfTwoClocks(CpuLevel level)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, level);
            cpu.AttachAccessClock(new CpuAccessClock(_scheduler));
            Assert.That(cpu.State.ClocksPerBusCycle, Is.EqualTo(2));
            Assert.That(cpu.State.AccessClock, Is.Not.Null);
        }
    }
}
