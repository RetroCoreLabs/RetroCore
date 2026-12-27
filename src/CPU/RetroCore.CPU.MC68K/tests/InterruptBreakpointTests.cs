//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// A breakpoint on the first instruction of an interrupt handler stops the CPU before that
    /// instruction runs, and the CPU goes on from there.
    /// </summary>
    [TestFixture]
    public class InterruptBreakpointTests
    {
        [TestCase(4)]
        [TestCase(7)]
        public void BreakpointOnTheHandler_Stops(int level)
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x000000, 0x00010000);
            bus.WriteLong(0x000004, 0x00001000);
            bus.WriteLong((uint)(24 + level) * 4, 0x00002000);    // the autovector
            for (uint address = 0; address < 0x20; address += 2)
            {
                bus.WriteWord(0x1000 + address, 0x4E71);          // NOP
                bus.WriteWord(0x2000 + address, 0x4E71);
            }
            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();
            cpu.State.InterruptMask = 0;
            cpu.Debugger = new OneBreakpoint(0x2000);
            cpu.PendingInterruptLevel = level;

            for (int i = 0; i < 4 && cpu.StopMode == StopMode.NONE; i++) cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stopped by the breakpoint");
            Assert.That(cpu.State.PC, Is.EqualTo(0x2000u), "in front of the handler's first instruction");

            cpu.ClearStopMode();
            cpu.ExecuteOne();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.State.PC, Is.EqualTo(0x2002u), "that instruction ran");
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
