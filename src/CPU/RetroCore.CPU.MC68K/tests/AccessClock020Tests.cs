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
    /// A 68020 that reports each access: which accesses its 32-bit bus and its instruction cache save,
    /// and that the scheduler and the CPU agree on the time.
    /// </summary>
    [TestFixture]
    public class AccessClock020Tests
    {
        private const uint Program = 0x1000;

        // Below this address the memory of the test is 32 bits wide, from it on 16 bits.
        private const uint NarrowMemory = 0x6000;

        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;
        private DeviceScheduler _scheduler = null!;
        private Arbiter _arbiter = null!;

        private sealed class Arbiter : IBusArbiter
        {
            private readonly DeviceScheduler _scheduler;
            public readonly List<(long Tick, uint Address, bool Write)> Granted = new List<(long, uint, bool)>();

            public Arbiter(DeviceScheduler scheduler) => _scheduler = scheduler;

            public int RequestBus(uint address, bool isWrite)
            {
                Granted.Add((_scheduler.CurrentTick, address, isWrite));
                return 0;
            }

            public bool Is32BitsWide(uint address) => address < NarrowMemory;
        }

        [SetUp]
        public void SetUp()
        {
            if (!MC68KCpu.CountsCycles) Assert.Ignore("Needs the build that counts cycles (-p:FastMode=false).");
            _bus = new MockSystemBus();
            _bus.WriteMemory32(0, 0x8000);
            _bus.WriteMemory32(4, Program);
            _cpu = new MC68KCpu(_bus, CpuLevel.M68020, 0x00FFFFFF);
            _scheduler = new DeviceScheduler(14_187_580);
            _arbiter = new Arbiter(_scheduler);
            _cpu.AttachAccessClock(new CpuAccessClock(_scheduler, _arbiter));
            _cpu.Reset();
        }

        private void Load(params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++) _bus.WriteMemory16(Program + (uint)(i * 2), words[i]);
        }

        // The addresses of the accesses, a write with a minus sign.
        private List<long> Accesses()
        {
            List<long> list = new List<long>();
            for (int i = 0; i < _arbiter.Granted.Count; i++)
            {
                list.Add(_arbiter.Granted[i].Write ? -(long)_arbiter.Granted[i].Address : _arbiter.Granted[i].Address);
            }
            return list;
        }

        [Test]
        public void TwoInstructionWords_AreOneAccess()
        {
            Load(0x4E71, 0x4E71, 0x4E71, 0x4E71);   // four NOPs

            for (int i = 0; i < 4; i++) _cpu.ExecuteOneSafe();

            Assert.That(Accesses(), Is.EqualTo(new List<long> { 0x1000, 0x1004 }));
        }

        [TestCase(0x3000u, new long[] { 0x1000, -0x3000 }, TestName = "LongWrite_InWideMemory_IsOneAccess")]
        [TestCase(0x3002u, new long[] { 0x1000, -0x3002, -0x3004 }, TestName = "LongWrite_AcrossTwoLongs_IsTwoAccesses")]
        [TestCase(0x3001u, new long[] { 0x1000, -0x3001, -0x3003, -0x3004 }, TestName = "LongWrite_AtAnOddAddress")]
        [TestCase(0x7000u, new long[] { 0x1000, -0x7000, -0x7002 }, TestName = "LongWrite_InNarrowMemory_IsTwoAccesses")]
        public void LongWrite(uint address, long[] expected)
        {
            Load(0x2080, 0x4E71);   // MOVE.L D0,(A0)
            _cpu.State.A0 = address;
            _cpu.State.D0 = 0x12345678;

            _cpu.ExecuteOneSafe();

            Assert.That(Accesses(), Is.EqualTo(expected));
            for (uint i = 0; i < 4; i++)
            {
                Assert.That(_bus.ReadMemory(address + i), Is.EqualTo((byte)(0x12345678 >> (int)(24 - (i * 8)))));
            }
        }

        [TestCase(0x3000u, 2)]
        [TestCase(0x3002u, 3)]
        [TestCase(0x3003u, 4)]
        [TestCase(0x7000u, 3)]
        public void LongRead_GivesTheLong(uint address, int accesses)
        {
            Load(0x2010, 0x4E71);   // MOVE.L (A0),D0
            for (uint i = 0; i < 4; i++) _bus.WriteMemory(address + i, (byte)(0x11 * (i + 1)));
            _cpu.State.A0 = address;

            _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.D0, Is.EqualTo(0x11223344u));
            Assert.That(_arbiter.Granted, Has.Count.EqualTo(accesses));
        }

        [Test]
        public void WordAtAnOddAddress_IsReadAndWritten()
        {
            Load(0x3290, 0x4E71);   // MOVE.W (A0),(A1)
            _bus.WriteMemory(0x3001, 0x12);
            _bus.WriteMemory(0x3002, 0x34);
            _cpu.State.A0 = 0x3001;
            _cpu.State.A1 = 0x3103;

            _cpu.ExecuteOneSafe();

            Assert.That(_bus.ReadMemory(0x3103), Is.EqualTo(0x12));
            Assert.That(_bus.ReadMemory(0x3104), Is.EqualTo(0x34));
            Assert.That(Accesses(), Is.EqualTo(new List<long> { 0x1000, 0x3001, -0x3103, -0x3104 }));
        }

        [Test]
        public void ALoopInTheCache_MakesNoFetches()
        {
            // MOVE.L D0,(A0) ; ADDQ.L #1,D0 ; BRA.S to the start
            Load(0x2080, 0x5280, 0x60FA, 0x4E71);
            _cpu.State.A0 = 0x3000;
            _cpu.State.CACR = 1;
            MemoryAccess.UpdateInstructionCacheControl(ref _cpu.State, 1);
            for (int i = 0; i < 3; i++) _cpu.ExecuteOneSafe();
            _arbiter.Granted.Clear();

            for (int i = 0; i < 9; i++) _cpu.ExecuteOneSafe();

            Assert.That(Accesses(), Is.EqualTo(new List<long> { -0x3000, -0x3000, -0x3000 }));
        }

        [Test]
        public void ABusCycle_IsThreeClocks_AndRegisterWorkFromTheCacheTwo()
        {
            Load(0x5280, 0x5280, 0x2080, 0x4E71);   // ADDQ.L #1,D0 twice ; MOVE.L D0,(A0)
            _cpu.State.A0 = 0x3000;

            int first = _cpu.ExecuteOneSafe();
            int second = _cpu.ExecuteOneSafe();
            int third = _cpu.ExecuteOneSafe();

            // ADDQ takes 2 clocks and MOVE.L Dn,(An) 4, 3 of them for the write (Mc68020Clocks).
            Assert.That(first, Is.EqualTo(3 + 2));
            Assert.That(second, Is.EqualTo(2), "the word came with the first one");
            Assert.That(third, Is.EqualTo(3 + 4), "one fetch, and the write of the instruction");
        }

        [Test]
        public void TimeAgrees_AfterInstructionsTrapsInterruptsAndStop()
        {
            _bus.WriteMemory32(32 * 4, 0x4000);
            _bus.WriteMemory32(27 * 4, 0x4000);
            _bus.WriteMemory16(0x4000, 0x4E73);
            // MULU #$FFFF,D1 ; TRAP #0 ; STOP #$2000 ; BRA to the start
            Load(0xC2FC, 0xFFFF, 0x4E40, 0x4E72, 0x2000, 0x60F4);

            long returned = 0;
            for (int i = 0; i < 60; i++)
            {
                if (i % 12 == 11) _cpu.PendingInterruptLevel = 3;
                returned += _cpu.ExecuteOneSafe();
                Assert.That(_scheduler.CurrentTick, Is.EqualTo(returned), "scheduler after step " + i);
                Assert.That(_cpu.TotalCycles, Is.EqualTo(returned), "TotalCycles after step " + i);
            }
        }

        // A debugger that watches data must not change what the program does or how long it takes.
        [Test]
        public void ADataBreakpoint_ChangesNoAccessAndNoClock()
        {
            // MOVE.L (A0),D0 ; MOVE.W (A1),D1 ; MOVE.W D1,(A2) ; MOVE.L #$11223344,(A3) ; NOP ; BRA to the start
            Load(0x2010, 0x3211, 0x3481, 0x26BC, 0x1122, 0x3344, 0x4E71, 0x60F0);
            _bus.WriteMemory16(0x3000, 0x1234);
            _bus.WriteMemory16(0x3002, 0x5678);
            _cpu.State.A0 = 0x3000;
            _cpu.State.A1 = 0x3001;
            _cpu.State.A2 = 0x3103;
            _cpu.State.A3 = 0x3200;
            int plain = Run(12);
            List<long> accesses = Accesses();

            SetUp();
            Load(0x2010, 0x3211, 0x3481, 0x26BC, 0x1122, 0x3344, 0x4E71, 0x60F0);
            _bus.WriteMemory16(0x3000, 0x1234);
            _bus.WriteMemory16(0x3002, 0x5678);
            _cpu.State.A0 = 0x3000;
            _cpu.State.A1 = 0x3001;
            _cpu.State.A2 = 0x3103;
            _cpu.State.A3 = 0x3200;
            _cpu.WatchLogicalAccesses((address, space, value, isWrite, source, type) => { });
            int watched = Run(12);

            Assert.That(Accesses(), Is.EqualTo(accesses));
            Assert.That(watched, Is.EqualTo(plain));
        }

        private int Run(int instructions)
        {
            int clocks = 0;
            for (int i = 0; i < instructions; i++) clocks += _cpu.ExecuteOneSafe();
            return clocks;
        }

        [Test]
        public void AReset_EmptiesTheCache()
        {
            Load(0x7001);   // MOVEQ #1,D0
            _cpu.State.CACR = 1;
            MemoryAccess.UpdateInstructionCacheControl(ref _cpu.State, 1);
            _cpu.ExecuteOneSafe();
            Load(0x7002);   // MOVEQ #2,D0

            _cpu.Reset();
            _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.D0, Is.EqualTo(2u));
            Assert.That(_cpu.State.CACR, Is.Zero);
        }

        [Test]
        public void With24AddressLines_TheTopByteIsNotSeen()
        {
            Load(0x2010, 0x4E71);   // MOVE.L (A0),D0
            _bus.WriteMemory32(0x3000, 0xCAFEF00D);
            _cpu.State.A0 = 0x81003000;

            _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.D0, Is.EqualTo(0xCAFEF00Du));
        }
    }
}
