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
    /// A 68030 that reports each access, and a processor that is replaced by another, as a processor card does.
    /// </summary>
    [TestFixture]
    public class AccessClock030Tests
    {
        private const uint Program = 0x1000;
        private const uint SlowMemory = 0x6000;
        private const int SlowWait = 7;

        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;
        private DeviceScheduler _scheduler = null!;
        private Arbiter _arbiter = null!;

        private sealed class Arbiter : IBusArbiter
        {
            private bool _waited;
            public readonly List<uint> Granted = new List<uint>();

            public int RequestBus(uint address, bool isWrite)
            {
                _waited = !_waited && address >= SlowMemory;
                if (_waited) return SlowWait;
                Granted.Add(address);
                return 0;
            }

            public bool Is32BitsWide(uint address) => true;
        }

        [SetUp]
        public void SetUp()
        {
            if (!MC68KCpu.CountsCycles) Assert.Ignore("Needs the build that counts cycles (-p:FastMode=false).");
            _bus = new MockSystemBus();
            _bus.WriteMemory32(0, 0x8000);
            _bus.WriteMemory32(4, Program);
            _scheduler = new DeviceScheduler(50_000_000);
            _arbiter = new Arbiter();
            _cpu = new MC68KCpu(_bus, CpuLevel.M68030);
            Start();
        }

        private void Start()
        {
            _cpu.AttachAccessClock(new CpuAccessClock(_scheduler, _arbiter));
            _cpu.Reset();
        }

        private void Load(params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++) _bus.WriteMemory16(Program + (uint)(i * 2), words[i]);
        }

        private int Run(int instructions)
        {
            int clocks = 0;
            for (int i = 0; i < instructions; i++) clocks += _cpu.ExecuteOneSafe();
            return clocks;
        }

        [Test]
        public void ALoopInTheInstructionCache_FetchesNothing_AndTakesTheClocksOfTheManual()
        {
            Load(0x4E7B, 0x0002, 0x4E71, 0x4E71, 0x60FA);   // MOVEC D0,CACR ; NOP ; NOP ; BRA back to the first NOP
            _cpu.State.D0 = 1;
            Run(7);
            _arbiter.Granted.Clear();
            long before = _scheduler.CurrentTick;

            int clocks = Run(3);

            Assert.That(_arbiter.Granted, Is.Empty);
            // MC68030 User's Manual, page 11-48, a branch that is taken: 6; NOP is 2 (the table of this core).
            Assert.That(clocks, Is.EqualTo(2 + 2 + 6));
            Assert.That(_scheduler.CurrentTick - before, Is.EqualTo(clocks));
        }

        [TestCase(0x3000u, 0)]
        [TestCase(0x7000u, SlowWait)]
        public void AnAccessToSlowMemory_WaitsForIt_AndOtherMemoryDoesNot(uint address, int expected)
        {
            Load(0x4E7B, 0x0002, 0x2010, 0x60FC);   // MOVEC D0,CACR ; MOVE.L (A0),D0 ; BRA back to the MOVE
            _cpu.State.D0 = 1;
            _cpu.State.A0 = 0x3000;
            Run(5);
            int quick = Run(2);

            _cpu.State.A0 = address;
            _arbiter.Granted.Clear();
            long before = _scheduler.CurrentTick;
            int clocks = Run(2);

            Assert.That(_arbiter.Granted, Is.EqualTo(new List<uint> { address }));
            Assert.That(clocks - quick, Is.EqualTo(expected));
            Assert.That(_scheduler.CurrentTick - before, Is.EqualTo(clocks));
        }

        [Test]
        public void WithTheMmuOn_ThePhysicalAddressIsReported()
        {
            // One level of 256 entries, 16 MB each, and pages of 32 KB: logical $01xxxxxx is physical $00xxxxxx.
            const uint table = 0x4000;
            _bus.WriteMemory32(table, 0x00000001);
            _bus.WriteMemory32(table + 4, 0x00000001);
            Load(0x2010);   // MOVE.L (A0),D0
            _cpu.State.A0 = 0x01003000;
            _cpu.State.CRP = table;
            _cpu.State.CRPLimit = 0x7FFF0002;
            _cpu.State.TC = 0x80F08900;
            _cpu.State.MmuEnabled = 1;
            _bus.WriteMemory32(0x3000, 0x12345678);

            Run(1);

            Assert.That(_cpu.State.D0, Is.EqualTo(0x12345678));
            Assert.That(_arbiter.Granted[^1], Is.EqualTo(0x3000));
        }

        [Test]
        public void ReplacedByA68EC020_RunsAsOne_AndBackAgain()
        {
            Load(0x4E71);
            _bus.WriteMemory32(4 * 4, 0x2000);   // illegal instruction
            int entered = 0;
            _cpu.ExceptionEntered += (at, handler, vector, address) => entered++;

            _cpu.Replace(CpuLevel.M68020, 0x00FFFFFF);
            Assert.That(_cpu.State.AccessClock, Is.Null, "the machine attaches the clock again");
            Start();
            Assert.That(_cpu.Level, Is.EqualTo(CpuLevel.M68020));
            Assert.That(_cpu.State.PC, Is.EqualTo(Program));
            Assert.That(_cpu.AddressMask, Is.EqualTo(0x00FFFFFF));
            Assert.That(_cpu.State.ClocksPerBusCycle, Is.EqualTo(3));

            _cpu.Replace(CpuLevel.M68030);
            Start();
            Load(0x4AFC);   // ILLEGAL
            Run(1);
            Assert.That(entered, Is.EqualTo(1), "the event handler is still there");
            Assert.That(_cpu.AddressMask, Is.EqualTo(0xFFFFFFFF));
            Assert.That(_cpu.State.ClocksPerBusCycle, Is.EqualTo(2));
        }
    }
}
