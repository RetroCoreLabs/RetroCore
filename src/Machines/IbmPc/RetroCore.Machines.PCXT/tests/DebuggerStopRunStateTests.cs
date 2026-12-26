//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// A debugger breakpoint stops the machine as Paused, so the debugger's continue runs it again.
    /// </summary>
    /// <remarks>
    /// The host (EmulationEngine) does not run a machine whose state is Halted until it is reset.
    /// Until 2026-11-10 the run loop marked a breakpoint stop Halted, so continue cleared the CPU's
    /// stop mode and the CPU still stood at the breakpoint for good (seen with OS/2 on the PC/AT).
    /// </remarks>
    [TestFixture]
    public class DebuggerStopRunStateTests
    {
        [Test]
        public void BreakpointStop_LeavesTheMachinePaused_NotHalted()
        {
            PcXtMachine machine = new PcXtMachine();
            machine.Cpu.Debugger = new OneAddressBreakpoint(machine.Cpu.BreakpointAddress);

            long executed = machine.Run(100);

            Assert.That(executed, Is.EqualTo(0), "the breakpoint is on the first instruction");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
        }

        [Test]
        public void ContinueAfterABreakpoint_RunsPastIt()
        {
            PcXtMachine machine = new PcXtMachine();
            uint at = machine.Cpu.BreakpointAddress;
            machine.Cpu.Debugger = new OneAddressBreakpoint(at);
            machine.Run(100);

            machine.Cpu.ClearStopMode();             // the debugger's continue
            long executed = machine.Run(1);

            Assert.That(executed, Is.EqualTo(1), "the instruction under the breakpoint ran");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(machine.RunState, Is.Not.EqualTo(MachineRunState.Halted));
        }

        private sealed class OneAddressBreakpoint : IDebuggerHost
        {
            private readonly uint _address;

            public OneAddressBreakpoint(uint address)
            {
                _address = address;
            }

            public bool HasBreakpoints => true;

            public bool ShouldBreak(uint pc) => pc == _address;

            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }
    }
}
