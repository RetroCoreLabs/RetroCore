//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.CPM80.Tests
{
    /// <summary>
    /// A data breakpoint on a plain address stops the CP/M-80 machine.
    /// </summary>
    [TestFixture]
    public sealed class Cpm80DataBreakpointTests
    {
        [Test]
        public void ADataBreakpoint_StopsTheMachine()
        {
            CPM80Machine machine = new CPM80Machine();
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For8080(0x1000, 0x1100));
        }
    }
}
