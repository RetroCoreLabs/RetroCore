//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// A processor with a debugger attached runs every instruction as one without.
    /// </summary>
    /// <remarks>
    /// <see cref="Cpu8086.ExecuteOne"/> has two ways through an instruction: a short one, and one that also
    /// looks after the debugger, the tracer, interrupts and the single-step trap. An attached debugger that
    /// never stops the processor forces the second one, so the same random bytes, run as code on two
    /// processors, compare the two: registers, flags, clocks and memory, with prefixes, repeated strings,
    /// faults and undefined opcodes among them. A debugger that watches the program's data also puts its own
    /// object in front of the bus.
    /// </remarks>
    [TestFixture(CpuLevel.Intel8088)]
    [TestFixture(CpuLevel.Intel80286)]
    [TestFixture(CpuLevel.Intel80386)]
    [TestFixture(CpuLevel.Intel80486)]
    public sealed class ObservedCpuRunsTheSameTests
    {
        private const int MemorySize = 0x100000;
        private const int Programs = 400;
        private const int StepsPerProgram = 200;

        private readonly CpuLevel _level;

        /// <summary>
        /// Makes the test of one processor.
        /// </summary>
        /// <param name="level">The processor.</param>
        public ObservedCpuRunsTheSameTests(CpuLevel level)
        {
            _level = level;
        }

        /// <summary>
        /// Random code gives the same registers and clocks after every instruction, and the same memory.
        /// </summary>
        /// <param name="watchesData">
        /// True when the debugger also watches the program's data.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void RandomCode_RunsTheSame_WithAndWithoutADebugger(bool watchesData)
        {
            int told = 0;
            TestBus plainBus = new TestBus(MemorySize);
            TestBus observedBus = new TestBus(MemorySize);
            Cpu8086 plain = new Cpu8086(plainBus, _level);
            Cpu8086 observed = new Cpu8086(observedBus, _level);
            if (watchesData) observed.WatchLogicalAccesses((address, space, value, isWrite, region, type) => told++);
            Random random = new Random(486);
            int faults = 0;
            for (int program = 0; program < Programs; program++)
            {
                random.NextBytes(plainBus.Memory);
                // More two-byte opcodes than chance gives, as they are the ones charged by a second byte.
                for (int i = 0; i < MemorySize / 16; i++) plainBus.Memory[random.Next(MemorySize)] = 0x0F;
                plainBus.Memory.CopyTo(observedBus.Memory, 0);
                plain.Reset();
                observed.Reset();
                // No breakpoint is at this address: the bus has 20 address lines.
                observed.Debugger = new SingleAddressDebuggerHost(0xFFFFFFFF);
                Seed(plain, random);
                plain.Registers.State.EIP &= 0xFFFFu;
                CopyRegisters(plain, observed);
                for (int step = 0; step < StepsPerProgram; step++)
                {
                    int plainClocks = plain.ExecuteOne();
                    int observedClocks = observed.ExecuteOne();
                    if (plain.Registers.State.FaultRaisedThisInstruction) faults++;
                    if (plainClocks != observedClocks || Text(plain) != Text(observed))
                    {
                        Assert.Fail($"program {program} step {step}\nplain    {plainClocks} clocks {Text(plain)}\nobserved {observedClocks} clocks {Text(observed)}");
                    }
                }
                Assert.That(observedBus.Memory.AsSpan().SequenceEqual(plainBus.Memory), Is.True, $"memory after program {program}");
            }
            Assert.That(observed.TotalCycles, Is.EqualTo(plain.TotalCycles));
            Assert.That(told > 0, Is.EqualTo(watchesData));
            // The 8088 has no fault but the divide error, so only the later ones must have met some.
            if (_level != CpuLevel.Intel8088) Assert.That(faults, Is.GreaterThan(100));
        }

        private static void Seed(Cpu8086 cpu, Random random)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            s.EAX = (uint)random.Next();
            s.EBX = Offset(random);
            s.ECX = (uint)random.Next(16);
            s.EDX = (uint)random.Next();
            s.ESI = Offset(random);
            s.EDI = Offset(random);
            s.EBP = Offset(random);
            s.ESP = Offset(random);
            s.EIP = (uint)random.Next();
        }

        // An offset in a segment; every second one is the last byte, where a word does not fit and faults.
        private static uint Offset(Random random)
        {
            return random.Next(2) == 0 ? 0xFFFFu : (uint)random.Next(0x10000);
        }

        private static void CopyRegisters(Cpu8086 from, Cpu8086 to)
        {
            ref CpuState8086 a = ref from.Registers.State;
            ref CpuState8086 b = ref to.Registers.State;
            b.EAX = a.EAX;
            b.EBX = a.EBX;
            b.ECX = a.ECX;
            b.EDX = a.EDX;
            b.ESI = a.ESI;
            b.EDI = a.EDI;
            b.EBP = a.EBP;
            b.ESP = a.ESP;
            b.EIP = a.EIP;
        }

        private static string Text(Cpu8086 cpu)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            return $"EIP {s.EIP:X8} EAX {s.EAX:X8} EBX {s.EBX:X8} ECX {s.ECX:X8} EDX {s.EDX:X8} ESI {s.ESI:X8} EDI {s.EDI:X8} "
                + $"EBP {s.EBP:X8} ESP {s.ESP:X8} CS {s.CS:X4} DS {s.DS:X4} ES {s.ES:X4} SS {s.SS:X4} "
                + $"C{s.CF} P{s.PF} A{s.AF} Z{s.ZF} S{s.SF} T{s.TF} I{s.IF} D{s.DF} O{s.OF} opcode {s.CurrentOpcode:X2} "
                + $"halted {s.Halted} shutdown {s.Shutdown} count {s.TotalInstructionsExecuted}";
        }
    }
}
