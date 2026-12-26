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

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// A debugger breakpoint ends the PC/AT's run loop: the CPU stops in front of the
    /// instruction and the machine returns, without ticking its devices for an instruction
    /// that did not run. Before 2026-11-08 the x86 never checked breakpoints (BUGS.md
    /// "x86 CPU: debugger breakpoints never stop it").
    /// </summary>
    [TestFixture]
    public class PcAtBreakpointRunLoopTests
    {
        [Test]
        public void Run_StopsAtABreakpointOnTheResetVector()
        {
            PcAt386Machine machine = new PcAt386Machine();
            machine.Reset();
            uint resetVector = machine.Cpu80x86.LinearPC;          // 0xFFFF0
            machine.Cpu80x86.Debugger = new SingleAddressDebuggerHost(resetVector);

            long executed = machine.Run(1000);

            Assert.That(executed, Is.EqualTo(0L), "nothing runs: the very first instruction has the breakpoint");
            Assert.That(machine.Cpu80x86.StopMode, Is.EqualTo(StopMode.PAUSED));
            // Paused, not Halted: the engine never runs a Halted machine until it is reset, so
            // a Halted breakpoint stop left the debugger's continue with the CPU standing still
            // (2026-11-10). This line asserted Halted until then and pinned that bug.
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(machine.Cpu80x86.Registers.State.IP, Is.EqualTo((ushort)0x0000));
            Assert.That(machine.Cpu80x86.Registers.State.CS, Is.EqualTo((ushort)0xFFFF));
        }

        /// <summary>A debugger with one breakpoint.</summary>
        private sealed class SingleAddressDebuggerHost : IDebuggerHost
        {
            private readonly uint _address;

            public SingleAddressDebuggerHost(uint address)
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
