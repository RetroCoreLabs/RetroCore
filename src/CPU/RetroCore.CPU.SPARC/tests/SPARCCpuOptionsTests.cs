//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// What the CPU does with <see cref="CpuOptions"/>.
/// </summary>
[TestFixture]
public class SPARCCpuOptionsTests
{
    [Test]
    public void OnAMachineWithoutWindows_AutomaticMeansOff_AndOnSaysWhyNot()
    {
        SPARCCpu cpu = new SPARCCpu(new TestBus(), CpuLevel.CY7C601);
        Assert.That(cpu.RunsAs, Is.EqualTo(new CpuRunsAs(CpuTiming.Fast, CpuJitState.Off, string.Empty)));

        SPARCCpu asked = new SPARCCpu(new TestBus(), CpuLevel.CY7C601, new CpuOptions { Jit = CpuJit.On });
        Assert.That(asked.RunsAs.Jit, Is.EqualTo(CpuJitState.Off));
        Assert.That(asked.RunsAs.Why, Does.StartWith("SPARC: generated code needs windows on the caches"));
        Assert.That(asked.CanRunAhead, Is.False);
    }

    [Test]
    public void AVersion9Processor_SaysThatItHasNoGeneratedCode()
    {
        SPARCCpu cpu = new SPARCCpu(new TestBus(), CpuLevel.STP1030, new CpuOptions { Jit = CpuJit.On });

        Assert.That(cpu.RunsAs.Why, Does.StartWith("SPARC: generated code needs a Version 7 or 8 processor"));
    }

    [Test]
    public void WithWindows_AutomaticMeansOnForLinux()
    {
        using JitTestCpu test = new JitTestCpu(generated: true);
        test.Cpu.Use(CpuOptions.Default);

        Assert.That(test.Cpu.RunsAs.Jit, Is.EqualTo(OperatingSystem.IsLinux() ? CpuJitState.On : CpuJitState.Off));
    }

    [Test]
    public void WithoutItsWindowsOrWithAnotherTiming_TheJitWaits()
    {
        using JitTestCpu test = new JitTestCpu(generated: true);
        Assert.That(test.Cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.On));

        test.Cpu.Timing = SparcTimingModel.MicroSparc2;
        Assert.That(test.Cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Waiting), "generated code counts one clock for an instruction");
        test.Cpu.Timing = SparcTimingModel.OneCyclePerInstruction;
        Assert.That(test.Cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.On));

        test.Cpu.State.DataWindow = null;
        Assert.That(test.Cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Waiting));
    }

    [Test]
    public void TheTimingFollowsTheModelOfThePart()
    {
        SPARCCpu cpu = new SPARCCpu(new TestBus(), CpuLevel.CY7C601);
        cpu.Timing = SparcTimingModel.MicroSparc2;
        Assert.That(cpu.RunsAs.Timing, Is.EqualTo(CpuTiming.Normal));

        cpu.Timing = SparcTimingModel.OneCyclePerInstruction;
        Assert.That(cpu.RunsAs.Timing, Is.EqualTo(CpuTiming.Fast));
        Assert.That(() => cpu.Use(new CpuOptions { Timing = CpuTiming.Accurate }), Throws.TypeOf<NotSupportedException>());
    }
}
