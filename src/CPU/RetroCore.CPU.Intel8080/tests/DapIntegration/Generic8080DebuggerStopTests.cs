//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Generic8080;
using RetroCore.Testing;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// The debugger stops the generic machine of this CPU by the rule all machines share.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public sealed class Generic8080DebuggerStopTests
    {
        /// <summary>
        /// At a data breakpoint and at a breakpoint on an instruction.
        /// </summary>
        [Test]
        public void TheDebugger_StopsTheMachine()
        {
            Generic8080Machine machine = new Generic8080Machine();
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For8080(0x1000, 0x2000));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For8080(0x1000, 0x2000));
        }
    }
}
