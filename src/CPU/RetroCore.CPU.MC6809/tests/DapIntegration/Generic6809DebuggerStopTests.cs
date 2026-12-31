//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Generic6809;
using RetroCore.Testing;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// The debugger stops the generic machine of this CPU by the rule all machines share.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public sealed class Generic6809DebuggerStopTests
    {
        /// <summary>
        /// At a data breakpoint and at a breakpoint on an instruction.
        /// </summary>
        [Test]
        public void TheDebugger_StopsTheMachine()
        {
            Generic6809Machine machine = new Generic6809Machine();
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6809(0x1000, 0x2000));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For6809(0x1000, 0x2000));
        }
    }
}
