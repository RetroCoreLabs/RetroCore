//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Clocks an interrupt entry takes, and that everyone who counts clocks sees them.
    /// </summary>
    /// <remarks>
    /// Source: Intel, MCS-80/85 Family User's Manual, January 1983. On the 8085 a TRAP, RST 7.5,
    /// RST 6.5 or RST 5.5 makes the processor run a RESTART it generates itself: page 2-15 with
    /// figure 2-19 shows its first machine cycle of six states, and the two stack writes of three
    /// states follow, 12 together. On INTR the instruction put on the bus is run as if fetched
    /// (pages 2-13 and 2-14 for the 8085, page 4-11 with figure 4-8 for the 8080), so it takes what
    /// that instruction takes: a RST 12 on the 8085 and 11 on the 8080 (table 5-1, page 5-19). It may
    /// be a CALL: the processor then takes its two address bytes from the bus as well, 18 clocks on
    /// the 8085 (pages 2-13 and 2-14, figures 2-17 and 2-18) and 17 on the 8080 (table 5-1). That the
    /// 8080 fetches all three bytes that way: MCS-80 User's Manual, October 1977, page 6-33.
    /// Coming out of HLT the same machine cycles run, starting at state T1 (page 2-16 with figure
    /// 2-20 for the 8085, pages 4-13 and 4-15 for the 8080), so the entry takes the same clocks;
    /// the halt states before it are waiting time and not part of the entry.
    /// </remarks>
    [TestFixture]
    public class Cpu8080InterruptClockTests : Cpu8080TestFixture
    {
        private const ushort ProgramStart = 0x1000;
        private const byte OpcodeNop = 0x00;
        private const byte OpcodeHlt = 0x76;
        private const byte OpcodeRst7 = 0xFF;
        private const byte OpcodeCall = 0xCD;

        /// <summary>A NOP takes 4 states on both processors (table 5-1, page 5-19).</summary>
        private const int NopClocks = 4;

        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.TRAP, 12, false)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST7_5, 12, false)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST6_5, 12, false)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST5_5, 12, false)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.INTR, 12, false)]
        [TestCase(Cpu8080.CpuType.Cpu8080, Intel8080Registers.InterruptPin.INTR, 11, false)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.TRAP, 12, true)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST7_5, 12, true)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST6_5, 12, true)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST5_5, 12, true)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.INTR, 12, true)]
        [TestCase(Cpu8080.CpuType.Cpu8080, Intel8080Registers.InterruptPin.INTR, 11, true)]
        public void InterruptEntry_TakesTheClocksOfTheManual(
            Cpu8080.CpuType cpuType,
            Intel8080Registers.InterruptPin pin,
            int entryClocks,
            bool fromHalt)
        {
            Cpu8080 cpu = BuildInterruptedCpu(cpuType, pin, fromHalt);
            long totalBefore = cpu.TotalCycles;

            // One call takes the interrupt and runs the first instruction of the handler, a NOP.
            int clocks = cpu.ExecuteOne();

            Assert.That(clocks, Is.EqualTo(entryClocks + NopClocks),
                "the caller drives the scheduler and the speed limiter with this number");
            Assert.That(cpu.TotalCycles - totalBefore, Is.EqualTo(clocks),
                "the processor's own clock count must agree with what it told the caller");
        }

        [TestCase(Cpu8080.CpuType.CPU8085, 18, false)]
        [TestCase(Cpu8080.CpuType.Cpu8080, 17, false)]
        [TestCase(Cpu8080.CpuType.CPU8085, 18, true)]
        [TestCase(Cpu8080.CpuType.Cpu8080, 17, true)]
        public void IntrWithACallOnTheBus_CallsTheAddressOfItsOtherTwoBytes(
            Cpu8080.CpuType cpuType, int entryClocks, bool fromHalt)
        {
            const ushort Handler = 0x2345;
            Cpu8080 cpu = BuildInterruptedCpu(cpuType, Intel8080Registers.InterruptPin.INTR, fromHalt);
            uint interruptedAt = cpu.Registers.PC;
            cpu.Set_INTR_Opcode(OpcodeCall, Handler);

            int clocks = cpu.ExecuteOne();

            Assert.That(clocks, Is.EqualTo(entryClocks + NopClocks));
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(Handler + 1)), "the NOP at the handler ran");
            // The program counter does not move while the bytes come from the bus.
            Assert.That(cpu.StackPullWord(), Is.EqualTo((ushort)interruptedAt), "return address");
        }

        [Test]
        public void Trace_ShowsTheHandlerStartingAfterTheEntryClocks()
        {
            Cpu8080 cpu = BuildInterruptedCpu(
                Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST6_5, fromHalt: false);
            cpu.Tracer = cpu.CreateDisassemblyTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(4);
            long totalBefore = cpu.TotalCycles;

            cpu.ExecuteOne();
            cpu.ExecuteOne();

            IReadOnlyList<ExecutionTrace> trace = cpu.GetTraceRingSnapshot();
            Assert.That(trace, Has.Count.EqualTo(2));
            // A trace line carries the clock count at the start of its instruction.
            Assert.That(trace[0].Cycles - totalBefore, Is.EqualTo(12), "first instruction of the handler");
            Assert.That(trace[1].Cycles - totalBefore, Is.EqualTo(12 + NopClocks), "second instruction");
        }

        [Test]
        public void MaskedInterrupt_AddsNoClocks()
        {
            Cpu8080 cpu = BuildInterruptedCpu(
                Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST5_5, fromHalt: false);
            cpu.Registers.SetInterruptMask(Intel8080Registers.InterruptPin.RST5_5, setMask: true);

            Assert.That(cpu.ExecuteOne(), Is.EqualTo(NopClocks));
        }

        /// <summary>
        /// Builds a processor in memory full of NOPs with one interrupt waiting to be taken.
        /// </summary>
        private static Cpu8080 BuildInterruptedCpu(
            Cpu8080.CpuType cpuType,
            Intel8080Registers.InterruptPin pin,
            bool fromHalt)
        {
            TestBus bus = new TestBus();
            Cpu8080 cpu = new Cpu8080(bus, cpuType);
            cpu.Reset();
            cpu.Registers.PC = ProgramStart;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.InterruptEnable = true;
            bus.WriteMemory(ProgramStart, fromHalt ? OpcodeHlt : OpcodeNop);
            if (fromHalt)
            {
                cpu.ExecuteOne();
                Assert.That(cpu.Registers.stopMode.HasFlag(StopMode.WAIT), Is.True, "HLT must have halted it");
            }

            if (pin == Intel8080Registers.InterruptPin.INTR)
            {
                cpu.Set_INTR_Opcode(OpcodeRst7);
            }
            else
            {
                cpu.SetInterruptPending(pin);
            }

            return cpu;
        }
    }
}
