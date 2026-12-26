// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

/// <summary>
/// Confirms the Base → Concrete inheritance wiring actually produced by the rewire
/// to RetroCore.CPU.Base.CpuBase. Regressions here mean the class
/// hierarchy silently broke — e.g., somebody dropped the `: CpuBase` declaration,
/// or the base package got omitted from the csproj.
/// </summary>
[TestFixture]
public class CpuBaseInheritanceTests
{
    [Test]
    public void PowerPCCpu_IsA_CpuBase()
    {
        TestBus bus = new TestBus();
        PowerPCCpu cpu = new PowerPCCpu(bus);

        Assert.That(cpu, Is.InstanceOf<CpuBase>(),
            "PowerPCCpu must inherit from RetroCore.CPU.Base.CpuBase so shared CPU tooling (debugger, scheduler, UI) can target it polymorphically.");
    }

    [Test]
    public void PowerPCCpu_Bus_ExposedThroughBase()
    {
        TestBus bus = new TestBus();
        PowerPCCpu cpu = new PowerPCCpu(bus);

        Assert.That(cpu.Bus, Is.SameAs(bus), "Bus accessible via the CpuBase property.");
    }

    [Test]
    public void PowerPCCpu_Reset_TransitionsBaseStopModeToNone()
    {
        TestBus bus = new TestBus();
        PowerPCCpu cpu = new PowerPCCpu(bus);

        cpu.Reset();

        Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE),
            "Base Reset must clear the stop-mode latch, even when a concrete CPU overrides Reset.");
        Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0L));
        Assert.That(cpu.TotalCycles, Is.EqualTo(0L));
    }

    [Test]
    public void PowerPCCpu_CpuRegisters_IsPowerPCRegisters()
    {
        TestBus bus = new TestBus();
        PowerPCCpu cpu = new PowerPCCpu(bus);

        Assert.That(cpu.CpuRegisters, Is.Not.Null,
            "PowerPCCpu constructor must assign a PowerPCRegisters instance to CpuBase.CpuRegisters — debugger/UI depends on this.");
        Assert.That(cpu.CpuRegisters, Is.InstanceOf<PowerPCRegisters>());
        Assert.That(cpu.CpuRegisters, Is.InstanceOf<RegistersBase>(),
            "PowerPCRegisters must inherit from RegistersBase so reflection-driven debugger tooling can consume it.");
    }

    [Test]
    public void PowerPCRegisters_Reflection_DiscoversCoreGprAndSpr()
    {
        TestBus bus = new TestBus();
        PowerPCCpu cpu = new PowerPCCpu(bus);

        RegisterInfo info = cpu.CpuRegisters!.GetRegisterInfo();

        // Spot-check one register from each declared group.
        Assert.That(info.GetRegisterByName("PC"), Is.Not.Null, "Core: PC missing");
        Assert.That(info.GetRegisterByName("MSR"), Is.Not.Null, "Core: MSR missing");
        Assert.That(info.GetRegisterByName("GPR0"), Is.Not.Null, "GPR: GPR0 missing");
        Assert.That(info.GetRegisterByName("GPR31"), Is.Not.Null, "GPR: GPR31 missing");
        Assert.That(info.GetRegisterByName("LR"), Is.Not.Null, "SPR: LR missing");
        Assert.That(info.GetRegisterByName("CTR"), Is.Not.Null, "SPR: CTR missing");
        Assert.That(info.GetRegisterByName("XER_CA"), Is.Not.Null, "XER: carry bit missing");
        Assert.That(info.GetRegisterByName("SRR0"), Is.Not.Null, "Exception: SRR0 missing");
    }

    [Test]
    public void PowerPCRegisters_Layout_GroupsOrderedCoreGprSprXerException()
    {
        TestBus bus = new TestBus();
        PowerPCCpu cpu = new PowerPCCpu(bus);

        RegisterLayout layout = cpu.CpuRegisters!.GetRegisterLayout();

        Assert.That(layout.Groups, Has.Count.EqualTo(5));
        Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
        Assert.That(layout.Groups[1].GroupName, Is.EqualTo("GPR"));
        Assert.That(layout.Groups[2].GroupName, Is.EqualTo("SPR"));
        Assert.That(layout.Groups[3].GroupName, Is.EqualTo("XER"));
        Assert.That(layout.Groups[4].GroupName, Is.EqualTo("Exception"));
        // GPR group must have all 32 registers.
        Assert.That(layout.Groups[1].Registers, Has.Count.EqualTo(32), "All 32 GPRs must appear in the GPR group.");
    }

    [Test]
    public void PowerPCRegisters_Live_ReflectsCpuState()
    {
        TestBus bus = new TestBus();
        PowerPCCpu cpu = new PowerPCCpu(bus);

        cpu.State.GPR3 = 0xCAFEBABE;
        RegisterInfo info = cpu.CpuRegisters!.GetRegisterInfo();
        Assert.That(info.GetRegisterByName("GPR3")!.registerValue, Is.EqualTo(0xCAFEBABEu),
            "PowerPCRegisters must read live CpuState, not a stale copy.");
    }
}
