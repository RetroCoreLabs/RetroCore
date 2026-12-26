//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Smoke
{
    /// <summary>Construct / reset / fetch / one-NOP smoke tests for the Intel 8086 scaffold.</summary>
    [TestFixture]
    public class Cpu8086SmokeTests
    {
        [Test]
        public void Construct_FlatBus_Succeeds_WithRealModeSegmenterAttached()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);

            Assert.That(cpu.Registers, Is.Not.Null);
            Assert.That(cpu.Disassembler, Is.Not.Null);
            Assert.That(cpu.Segmenter, Is.Not.Null);
            Assert.That(cpu.Registers.State.Translator, Is.InstanceOf<RealModeSegmenter>(),
                "Option-E translator must be wired at construction time");
        }

        [Test]
        public void Reset_PowersOnAt_FFFF_0000()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();

            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0xFFFF));
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0000));
            Assert.That(cpu.LinearPC, Is.EqualTo((uint)0xFFFF0));
        }

        [Test]
        public void ExecuteOne_Nop_AdvancesIP_AndRetiresOneInstruction()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x0000;
            cpu.Registers.IP = 0x0000;
            bus.Memory[0] = 0x90; // NOP

            int cycles = cpu.ExecuteOne();

            // Timing is applied centrally: NOP's EU cost (3, 8086 Family User's Manual
            // 9800722-03 Table 2-21 page 2-62; this test said 2 until 2026-11-11) plus the cheap
            // per-instruction prefetch floor (base + 1 byte * perByte for the
            // 8086). Referenced from the public constants so this stays valid
            // when they are tuned. See docs/cycle-timing-good-enough.md.
            int expected = 3
                + CycleTiming.CycleTables.PrefetchBaseFor(CpuLevel.Intel8086)
                + 1 * CycleTiming.CycleTables.PrefetchPerByteFor(CpuLevel.Intel8086);
            Assert.That(cycles, Is.EqualTo(expected));
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0001));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(1L));
        }

        [Test]
        public void ExecuteMany_RetiresTheRequestedCount()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x0000;
            cpu.Registers.IP = 0x0000;
            for (int i = 0; i < 100; i++) bus.Memory[i] = 0x90;

            cpu.ExecuteMany(100);

            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(100L));
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)100));
        }

        [Test]
        public void PrefixLoop_SegmentOverridePrefix_IsConsumedAndRecorded()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x0000;
            cpu.Registers.IP = 0x0000;
            // ES: prefix (0x26) followed by NOP.
            bus.Memory[0] = 0x26;
            bus.Memory[1] = 0x90;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0002), "Both prefix and opcode bytes must be consumed");
        }
    }
}
