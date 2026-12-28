//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.Intelx86.Tests.Smoke
{
    /// <summary>
    /// A breakpoint on the first instruction of an interrupt handler stops the CPU before that
    /// instruction runs, and the CPU goes on from there.
    /// </summary>
    [TestFixture]
    public class Cpu8086InterruptBreakpointTests
    {
        [TestCase(CpuLevel.Intel8086, false)]
        [TestCase(CpuLevel.Intel8086, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80486, true)]
        public void BreakpointOnTheHandler_Stops(CpuLevel level, bool nmi)
        {
            TestBus bus = new TestBus();
            System.Array.Fill<byte>(bus.Memory, 0x90);       // NOP
            int vector = nmi ? 2 : 8;
            bus.Memory[vector * 4] = 0x00;                   // the handler at 3000:0000
            bus.Memory[vector * 4 + 1] = 0x00;
            bus.Memory[vector * 4 + 2] = 0x00;
            bus.Memory[vector * 4 + 3] = 0x30;
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.State.CS = 0x1000;
            cpu.Registers.State.EIP = 0;
            cpu.Registers.State.SS = 0x2000;
            cpu.Registers.State.ESP = 0x0800;
            cpu.Registers.State.IF = true;
            cpu.OnInterruptAcknowledge = () =>
            {
                cpu.SetInterruptLine(false);
                return 8;
            };
            cpu.Debugger = new OneBreakpoint(0x30000);
            if (nmi) cpu.SetNmiLine(true);
            else cpu.SetInterruptLine(true);

            for (int i = 0; i < 4 && cpu.StopMode == StopMode.NONE; i++) cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stopped by the breakpoint");
            Assert.That(cpu.BreakpointAddress, Is.EqualTo(0x30000u), "in front of the handler's first instruction");

            cpu.ClearStopMode();
            cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.BreakpointAddress, Is.EqualTo(0x30001u), "that instruction ran");
        }

        /// <summary>
        /// After HLT the CPU waits with CS:EIP on the next instruction. A breakpoint there stops when that
        /// instruction is about to run: after the handler returned.
        /// </summary>
        [TestCase(CpuLevel.Intel8086)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void BreakpointAfterHlt_WaitsForTheHandlerToReturn(CpuLevel level)
        {
            TestBus bus = new TestBus();
            System.Array.Fill<byte>(bus.Memory, 0x90);       // NOP
            bus.Memory[8 * 4] = 0x00;                        // the handler at 3000:0000
            bus.Memory[8 * 4 + 1] = 0x00;
            bus.Memory[8 * 4 + 2] = 0x00;
            bus.Memory[8 * 4 + 3] = 0x30;
            bus.Memory[0x10000] = 0xF4;                      // HLT
            bus.Memory[0x30000] = 0xCF;                      // IRET
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.State.CS = 0x1000;
            cpu.Registers.State.EIP = 0;
            cpu.Registers.State.SS = 0x2000;
            cpu.Registers.State.ESP = 0x0800;
            cpu.Registers.State.IF = true;
            cpu.OnInterruptAcknowledge = () =>
            {
                cpu.SetInterruptLine(false);
                return 8;
            };
            cpu.Debugger = new OneBreakpoint(0x10001);

            for (int i = 0; i < 6; i++) cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "waiting, not stopped by the debugger");
            Assert.That(cpu.BreakpointAddress, Is.EqualTo(0x10001u));

            cpu.SetInterruptLine(true);
            cpu.ExecuteOne();
            Assert.That(cpu.BreakpointAddress, Is.EqualTo(0x30000u), "in the handler");
            for (int i = 0; i < 3 && cpu.StopMode == StopMode.NONE; i++) cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(cpu.BreakpointAddress, Is.EqualTo(0x10001u));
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
