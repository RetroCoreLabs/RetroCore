//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Generic6502;
using RetroCore.Testing;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// The debugger stops the generic machine of this CPU by the rule all machines share.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public sealed class Generic6502DebuggerStopTests
    {
        /// <summary>
        /// At a data breakpoint and at a breakpoint on an instruction.
        /// </summary>
        [Test]
        public void TheDebugger_StopsTheMachine()
        {
            Generic6502Machine machine = new Generic6502Machine();
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(0x1000, 0x2000));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For6502(0x1000, 0x2000));
        }
    }
}
