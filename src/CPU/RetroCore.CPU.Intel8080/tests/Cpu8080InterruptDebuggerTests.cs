//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Symbols;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// What a debugger sees of interrupts and of HLT.
    /// </summary>
    [TestFixture]
    public class Cpu8080InterruptDebuggerTests
    {
        private const ushort Interrupted = 0x1000;
        private const ushort StackTop = 0xFF00;
        private const byte OpcodeHlt = 0x76;
        private const byte OpcodeRet = 0xC9;
        private const byte OpcodeRst7 = 0xFF;
        private const byte OpcodeCall = 0xCD;

        /// <summary>
        /// The instruction an interrupt puts on the bus is not in memory, so the call stack shows the
        /// interrupted address and not one or three bytes before it.
        /// </summary>
        [TestCase(Cpu8080.CpuType.Cpu8080, OpcodeRst7, 0x0000, 0x0038)]
        [TestCase(Cpu8080.CpuType.Cpu8080, OpcodeCall, 0x2000, 0x2000)]
        [TestCase(Cpu8080.CpuType.CPU8085, OpcodeRst7, 0x0000, 0x0038)]
        [TestCase(Cpu8080.CpuType.CPU8085, OpcodeCall, 0x2000, 0x2000)]
        public void CallFromAnInterrupt_IsShownAtTheInterruptedAddress(Cpu8080.CpuType cpuType, byte opcode, int operand, int target)
        {
            Cpu8080TestFixture.TestBus bus = new Cpu8080TestFixture.TestBus();
            bus.WriteMemory((uint)target + 1, OpcodeRet);
            CallStackTracker calls = new CallStackTracker();
            Cpu8080 cpu = Build(bus, cpuType, calls);

            cpu.Set_INTR_Opcode(opcode, (ushort)operand);
            cpu.ExecuteOne();

            Assert.That(calls.Depth, Is.EqualTo(1));
            Assert.That(calls.GetFramesDetailed()[0].CallerPc, Is.EqualTo((uint)Interrupted));
            Assert.That(calls.GetFramesDetailed()[0].TargetPc, Is.EqualTo((uint)target));
            Assert.That(calls.GetFramesDetailed()[0].ReturnPc, Is.EqualTo((uint)Interrupted));

            cpu.ExecuteOne();
            Assert.That(calls.Depth, Is.Zero, "the handler returned");
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)Interrupted));
        }

        /// <summary>
        /// The same two instructions out of memory are shown where they stand.
        /// </summary>
        [TestCase(OpcodeRst7, 1)]
        [TestCase(OpcodeCall, 3)]
        public void CallFromMemory_IsShownWhereItStands(byte opcode, int length)
        {
            Cpu8080TestFixture.TestBus bus = new Cpu8080TestFixture.TestBus();
            bus.WriteMemory(Interrupted, opcode);
            CallStackTracker calls = new CallStackTracker();
            Cpu8080 cpu = Build(bus, Cpu8080.CpuType.Cpu8080, calls);

            cpu.ExecuteOne();

            Assert.That(calls.GetFramesDetailed()[0].CallerPc, Is.EqualTo((uint)Interrupted));
            Assert.That(calls.GetFramesDetailed()[0].ReturnPc, Is.EqualTo((uint)(Interrupted + length)));
        }

        /// <summary>
        /// A breakpoint on the instruction after HLT stops the CPU when that instruction is about to
        /// run: after the interrupt handler returned, not while the CPU is halted in front of it.
        /// </summary>
        [TestCase(Cpu8080.CpuType.Cpu8080)]
        [TestCase(Cpu8080.CpuType.CPU8085)]
        public void BreakpointAfterHlt_WaitsForTheHandlerToReturn(Cpu8080.CpuType cpuType)
        {
            Cpu8080TestFixture.TestBus bus = new Cpu8080TestFixture.TestBus();
            bus.WriteMemory(Interrupted, OpcodeHlt);
            bus.WriteMemory(0x0039, OpcodeRet);
            Cpu8080 cpu = Build(bus, cpuType, new CallStackTracker());
            cpu.Debugger = new OneBreakpoint(Interrupted + 1);

            cpu.ExecuteOne();
            for (int i = 0; i < 5; i++)
            {
                Assert.That(cpu.ExecuteOne(), Is.EqualTo(1), "a halt state");
                Assert.That(cpu.StopMode & StopMode.PAUSED, Is.EqualTo(StopMode.NONE), "halted, not stopped by the debugger");
            }

            cpu.Set_INTR_Opcode(OpcodeRst7);
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(Interrupted + 1)), "back from the handler");
            Assert.That(cpu.StopMode & StopMode.PAUSED, Is.EqualTo(StopMode.NONE));

            Assert.That(cpu.ExecuteOne(), Is.Zero);
            Assert.That(cpu.StopMode & StopMode.PAUSED, Is.EqualTo(StopMode.PAUSED));
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(Interrupted + 1)));
        }

        /// <summary>
        /// A breakpoint on the first instruction of the handler stops the CPU before that instruction
        /// runs. The clocks of the interrupt entry are counted: it did happen.
        /// </summary>
        [TestCase(Cpu8080.CpuType.Cpu8080)]
        [TestCase(Cpu8080.CpuType.CPU8085)]
        public void BreakpointOnTheHandler_Stops(Cpu8080.CpuType cpuType)
        {
            Cpu8080TestFixture.TestBus bus = new Cpu8080TestFixture.TestBus();    // all NOP
            Cpu8080 cpu = Build(bus, cpuType, new CallStackTracker());
            cpu.Debugger = new OneBreakpoint(0x0038);
            long clocks = cpu.TotalCycles;

            cpu.Set_INTR_Opcode(OpcodeRst7);
            int entry = cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(cpu.Registers.PC, Is.EqualTo(0x0038u));
            Assert.That(entry, Is.GreaterThan(0));
            Assert.That(cpu.TotalCycles - clocks, Is.EqualTo((long)entry));

            cpu.ClearStopMode();
            cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.Registers.PC, Is.EqualTo(0x0039u));
        }

        private static Cpu8080 Build(Cpu8080TestFixture.TestBus bus, Cpu8080.CpuType cpuType, CallStackTracker calls)
        {
            Cpu8080 cpu = new Cpu8080(bus, cpuType);
            cpu.Reset();
            cpu.Registers.PC = Interrupted;
            cpu.Registers.SP = StackTop;
            cpu.Registers.InterruptEnable = true;
            cpu.CallStack = calls;
            return cpu;
        }

        // A debugger with one breakpoint.
        private sealed class OneBreakpoint : IDebuggerHost
        {
            private readonly uint _address;

            public OneBreakpoint(uint address)
            {
                _address = address;
            }

            public bool ShouldBreak(uint pc) => pc == _address;

            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }
    }
}
