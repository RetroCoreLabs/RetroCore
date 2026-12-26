//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>The surface every processor of the house has: base class, registers, reset, disassembler, trace.</summary>
    [TestFixture]
    public sealed class Ibm3705CpuTests
    {
        /// <summary>The base class contract.</summary>
        [Test]
        public void Is_a_cpu()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            CpuBase cpu = f.Cpu;
            Assert.That(cpu.CpuRegisters, Is.SameAs(f.Cpu.Registers));
            Assert.That(cpu.Endian, Is.EqualTo(Endian.BigEndian));
            Assert.That(cpu.AddressMask, Is.EqualTo(0x3FFFFu));
            Assert.That(cpu.DebuggerDisassembler, Is.Not.Null);
            Assert.That(cpu.Description, Is.Not.Null);
        }

        /// <summary>All registers are found with their metadata.</summary>
        [Test]
        public void Registers_have_metadata()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            RegisterLayout info = f.Cpu.Registers.GetRegisterLayout();
            int count = 0;
            for (int i = 0; i < info.Groups.Count; i++) count += info.Groups[i].Registers.Count;
            Assert.That(info.Groups, Has.Count.EqualTo(6));
            Assert.That(count, Is.EqualTo(5 + 32 + 10), "the core group has the base class's Flags text too");
            f.State.General[27] = 0x12345;
            Assert.That(f.Cpu.Registers.TryBuildLiveAccessor("G3R3", out RegisterReadAccessor read, out int width), Is.True);
            Assert.That(width, Is.EqualTo(20));
            Assert.That(read(f.Cpu.Registers), Is.EqualTo(0x12345UL));
        }

        /// <summary>The latches as text, both ways.</summary>
        [TestCase("CZ L5", 3u)]
        [TestCase("C- L5", 2u)]
        [TestCase("-Z L5", 1u)]
        [TestCase("-- L5", 0u)]
        public void Flags_text(string text, uint latches)
        {
            Ibm3705Registers registers = Ibm3705TestFixture.Create().Cpu.Registers;
            registers.Flags = text;
            Assert.That(registers.FLAGS, Is.EqualTo(latches));
            Assert.That(registers.Flags, Is.EqualTo(text));
        }

        /// <summary>A reset keeps storage, registers and keys, and clears what phase 1 clears.</summary>
        [Test]
        public void Reset_is_phase_one()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(3);
            f.Set(4, 0x777);
            f.Memory[0x2000] = 0x99;
            f.Out(0x73, 0x0619);
            f.Cpu.PressInterrupt();
            f.Out(0x79, 0x04D0);
            f.Cpu.Reset();
            Assert.That(f.State.General[12], Is.EqualTo(0x777u));
            Assert.That(f.Memory[0x2000], Is.EqualTo(0x99));
            Assert.That(f.State.StorageKeys[3], Is.EqualTo(1));
            Assert.That(f.State.ProtectionEnabled, Is.False);
            Assert.That(f.State.Requests7F, Is.Zero);
            Assert.That(f.State.Entered, Is.Zero);
            Assert.That(f.State.Masks, Is.EqualTo(Ibm3705Requests.MaskAll));
            Assert.That(f.State.TestMode && f.State.CheckStopMode && f.State.Load, Is.True);
        }

        /// <summary>Every operand format, in the syntax of GC30-3003-2 pages 3-2 to 3-4.</summary>
        [TestCase(0xA808, 0, "B X'0100A'")]
        [TestCase(0xA803, 0, "B X'01000'")]
        [TestCase(0x9809, 0, "BCL X'00FFA'")]
        [TestCase(0xCB88, 0, "BB 3(1,1),X'0100A'")]
        [TestCase(0xFA08, 0, "BB 3(0,6),X'0100A'")]
        [TestCase(0xBB88, 0, "BCT 3(1),X'0100A'")]
        [TestCase(0x827F, 0, "LRI 3(0),X'7F'")]
        [TestCase(0x5318, 0, "ACR 3(1),5(1)")]
        [TestCase(0x5398, 0, "AR 3,5")]
        [TestCase(0x4B05, 0, "IC 3(1),5(4)")]
        [TestCase(0x4307, 0, "LH 3,6(4)")]
        [TestCase(0x438A, 0, "ST 3,8(4)")]
        [TestCase(0x6310, 0, "ICT 3(1),6")]
        [TestCase(0xBC02, 0xABCC, "BAL 4,X'2ABCC'")]
        [TestCase(0x738C, 0, "IN 3,X'78'")]
        [TestCase(0x7344, 0, "OUT 3,X'74'")]
        [TestCase(0xB840, 0, "EXIT")]
        [TestCase(0x0000, 0, "DC X'0000'")]
        public void Disassembly(int first, int second, string text)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Load(0x1000, first, second);
            Assert.That(f.Cpu.DebuggerDisassembler.DisassembleSingleInstruction(0x1000), Is.EqualTo(text));
        }

        /// <summary>Addresses have four digits without Extended Addressing.</summary>
        [Test]
        public void Disassembly_of_sixteen_bits()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(Ibm3705Model.Ibm3704, 65536);
            f.Load(0x1000, 0xBC02, 0xABCC);
            Assert.That(f.Cpu.DebuggerDisassembler.DisassembleSingleInstruction(0x1000), Is.EqualTo("BAL 4,X'ABCC'"));
        }

        /// <summary>A range steps over the second halfword of an RA instruction.</summary>
        [Test]
        public void Disassembly_of_a_range()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Load(0x1000, 0xBC02, 0xABCC, 0xB840);
            Dictionary<uint, string> lines = f.Cpu.DebuggerDisassembler.Disassemble(0x1000, 0x1004);
            Assert.That(lines.Keys, Is.EqualTo(new[] { 0x1000u, 0x1004u }));
            Assert.That(f.Cpu.DebuggerDisassembler.GetMnemonicOnly(0x1004), Is.EqualTo("EXIT"));
        }

        /// <summary>The trace sees each instruction.</summary>
        [Test]
        public void Trace()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Cpu.EnableTraceRingBuffer(8);
            f.Cpu.Tracer = f.Cpu.CreateDisassemblyTracer();
            f.Cpu.TracingEnabled = true;
            f.Run(0x825A);
            f.Run(0xA800);
            IReadOnlyList<ExecutionTrace> ring = f.Cpu.GetTraceRingSnapshot();
            Assert.That(ring, Has.Count.EqualTo(2));
            Assert.That(ring[0].Pc, Is.EqualTo(0x1000u));
            Assert.That(ring[0].OpCodeName, Is.EqualTo("LRI"));
        }

        /// <summary>Instructions are counted.</summary>
        [Test]
        public void Instructions_are_counted()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Run(0x825A);
            f.Run(0x0B00);
            Assert.That(f.Cpu.TotalInstructionsExecuted, Is.EqualTo(2));
            Assert.That(f.Cpu.TotalCycles, Is.EqualTo(3));
        }

        /// <summary>The debugger reads without side effects and gets X'FF' beyond storage.</summary>
        [Test]
        public void Debugger_reads()
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Memory[0x2000] = 0x42;
            Assert.That(f.Cpu.ReadByteForDebugger(0x2000), Is.EqualTo(0x42));
            Assert.That(f.Cpu.ReadByteForDebugger(0x40000), Is.EqualTo(0xFF));
        }
    }
}
