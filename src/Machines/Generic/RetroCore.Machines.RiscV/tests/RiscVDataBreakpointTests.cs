//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;
using RetroCore.Machines.Base;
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

    /// <summary>
    /// The data breakpoints of the 32-bit machine, with the hart's own routines and with generated code.
    /// </summary>
    /// <param name="jit">
    /// Whether generated code is on.
    /// </param>
    [TestCase(false)]
    [TestCase(true)]
    public void DataAccesses_AreSeenOnThe32BitMachine(bool jit)
    {
        RiscV32BareMachine machine = new RiscV32BareMachine();
        SwitchJit(machine, jit);
        LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.RiscVCpu, LogicalAccessProgram.ForRiscV(Code, Data));
        LoopOnTheBusCheck.Run(machine, machine.RiscVCpu, AccessLoop.ForRiscV(Code, Data, UartScratch, 0x5A));
        DataBreakpointFormsCheck.Run(machine, machine.RiscVCpu, AccessLoop.ForRiscV(Code, Data, UartScratch, 0x5A));
    }

    /// <summary>
    /// The data breakpoints of the 64-bit machine, with the hart's own routines and with generated code.
    /// </summary>
    /// <param name="jit">
    /// Whether generated code is on.
    /// </param>
    [TestCase(false)]
    [TestCase(true)]
    public void DataAccesses_AreSeenOnThe64BitMachine(bool jit)
    {
        RiscV64Xv6Machine machine = new RiscV64Xv6Machine();
        SwitchJit(machine, jit);
        LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.RiscVCpu, LogicalAccessProgram.ForRiscV(Code, Data));
        LoopOnTheBusCheck.Run(machine, machine.RiscVCpu, AccessLoop.ForRiscV(Code, Data, UartScratch, 0x5A));
        DataBreakpointFormsCheck.Run(machine, machine.RiscVCpu, AccessLoop.ForRiscV(Code, Data, UartScratch, 0x5A));
    }

    private static void SwitchJit(RiscVVirt machine, bool jit)
    {
        machine.RiscVCpu.Use(new CpuOptions { Jit = jit ? CpuJit.On : CpuJit.Off });
        machine.RiscVCpu.JitThreshold = 1;
        Assert.That(machine.RiscVCpu.RunsAs.Jit, Is.EqualTo(jit ? CpuJitState.On : CpuJitState.Off));
    }

    [Test]
    public void WhileItWaits_TheChipsGoOn() => WholeMachineStopsCheck.WaitingIsNotHeld(Ready(32, jit: true), Code, 0x73, 0x00, 0x50, 0x10, 0x6F, 0xF0, 0xDF, 0xFF);

    [TestCase(32, false)]
    [TestCase(32, true)]
    [TestCase(64, false)]
    [TestCase(64, true)]
    public void ABreakpoint_StopsTheWholeMachine(int bits, bool jit)
    {
        MachineBase machine = Ready(bits, jit);
        WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.ForRiscV(Code, Data, UartScratch, 0x5A));
    }

    [TestCase(32, false)]
    [TestCase(32, true)]
    [TestCase(64, false)]
    [TestCase(64, true)]
    public void AfterABreakpoint_NothingIsLost(int bits, bool jit)
        => WholeMachineStopsCheck.LosesNothing(() => Ready(bits, jit), AccessLoop.ForRiscV(Code, Data, UartScratch, 0x5A));

    private static RiscVVirt Ready(int bits, bool jit)
    {
        RiscVVirt machine = bits == 32 ? new RiscV32BareMachine() : new RiscV64Xv6Machine();
        SwitchJit(machine, jit);
        return machine;
    }
}
