//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// A breakpoint on the first instruction of an interrupt handler stops the CPU before that
    /// instruction runs, and the CPU goes on from there.
    /// </summary>
    [TestFixture]
    public class CpuZ80InterruptBreakpointTests
    {
        [TestCase(false, 0x0038)]
        [TestCase(true, 0x0066)]
        public void BreakpointOnTheHandler_Stops(bool nmi, int handler)
        {
            CpuZ80TestFixture.TestBus bus = new CpuZ80TestFixture.TestBus();    // all NOP
            CpuZ80 cpu = new CpuZ80(bus);
            cpu.Reset();
            cpu.Registers.PC = 0x1000;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.IFF1 = true;
            cpu.Registers.InterruptMode = InterruptMode.Mode1;
            cpu.Debugger = new OneBreakpoint((uint)handler);
            if (nmi) cpu.SetNMI();
            else cpu.SetINT();

            for (int i = 0; i < 4 && cpu.StopMode == StopMode.NONE; i++) cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stopped by the breakpoint");
            Assert.That((int)cpu.Registers.PC, Is.EqualTo(handler), "in front of the handler's first instruction");

            cpu.ClearStopMode();
            cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That((int)cpu.Registers.PC, Is.EqualTo(handler + 1), "that instruction ran");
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
