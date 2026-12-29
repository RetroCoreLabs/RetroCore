//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address stops the Commodore LCD.
    /// </summary>
    [TestFixture]
    public sealed class CommodoreLcdDataBreakpointTests
    {
        [Test]
        public void ADataBreakpoint_StopsTheMachine()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(1000);
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(0x0400, 0x0500));
        }
    }
}
