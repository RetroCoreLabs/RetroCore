//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// A data breakpoint on a plain address stops the RISC-V machines.
/// </summary>
[TestFixture]
public sealed class RiscVDataBreakpointTests
{
    private const uint Code = 0x8000_4000;
    private const uint Data = 0x8000_8100;
    private const uint UartScratch = RiscVVirt.UartBase + 7;

    [Test]
    public void DataAccesses_AreSeenOnThe32BitMachine()
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.RiscVCpu, LogicalAccessProgram.ForRiscV(Code, Data));
        LoopOnTheBusCheck.Run(machine, machine.RiscVCpu, AccessLoop.ForRiscV(Code, Data, UartScratch, 0x5A));
        DataBreakpointFormsCheck.Run(machine, machine.RiscVCpu, AccessLoop.ForRiscV(Code, Data, UartScratch, 0x5A));
    }

    [Test]
    public void DataAccesses_AreSeenOnThe64BitMachine()
    {
        RiscV64Xv6Machine machine = new RiscV64Xv6Machine();
        LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.RiscVCpu, LogicalAccessProgram.ForRiscV(Code, Data));
        LoopOnTheBusCheck.Run(machine, machine.RiscVCpu, AccessLoop.ForRiscV(Code, Data, UartScratch, 0x5A));
        DataBreakpointFormsCheck.Run(machine, machine.RiscVCpu, AccessLoop.ForRiscV(Code, Data, UartScratch, 0x5A));
    }
}
