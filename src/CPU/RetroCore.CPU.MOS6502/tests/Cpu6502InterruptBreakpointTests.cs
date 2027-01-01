//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// A breakpoint on the first instruction of an interrupt handler stops the CPU before that
    /// instruction runs, and the CPU goes on from there.
    /// </summary>
    [TestFixture]
    public class Cpu6502InterruptBreakpointTests
    {
        [TestCase(IrqType.IRQ, 0xFFFE, false)]
        [TestCase(IrqType.NMI, 0xFFFA, false)]
        [TestCase(IrqType.IRQ, 0xFFFE, true)]
        [TestCase(IrqType.NMI, 0xFFFA, true)]
        public void BreakpointOnTheHandler_Stops(IrqType type, int vector, bool clockPerAccess)
        {
            TestBus6502 bus = new TestBus6502();
            System.Array.Fill<byte>(bus.Memory, 0xEA);       // NOP
            bus.Memory[vector] = 0x00;
            bus.Memory[vector + 1] = 0x90;
            CpuMOS6502 cpu = new CpuMOS6502(bus);
            cpu.Reset();
            for (int i = 0; i < 2; i++) cpu.ExecuteOne();    // the reset, and one NOP
            cpu.Registers.State.I = false;
            if (clockPerAccess) cpu.AttachBusClock(new TestBusClock());
            cpu.Debugger = new OneBreakpoint(0x9000);
            cpu.RaiseInterrupt(type);

            for (int i = 0; i < 4 && cpu.StopMode == StopMode.NONE; i++) cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stopped by the breakpoint");
            Assert.That(cpu.Registers.State.PC, Is.EqualTo((ushort)0x9000), "in front of the handler's first instruction");

            cpu.ClearStopMode();
            cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.Registers.State.PC, Is.EqualTo((ushort)0x9001), "that instruction ran");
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
