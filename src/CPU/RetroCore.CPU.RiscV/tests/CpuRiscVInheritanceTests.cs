//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Reflection;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// CpuBase contract verification — proves the RV32I shell sits correctly on
/// top of <see cref="CpuBase"/> / <see cref="RegistersBase"/>.
/// </summary>
[TestFixture]
public class CpuRiscVInheritanceTests
{
    private static CpuRiscV CreateCpu()
    {
        TestBus bus = new TestBus(0x10000);
        return new CpuRiscV(bus, CpuLevel.RV32I_MAFD_None);
    }

    [Test]
    public void CpuRiscV_Is_CpuBase()
    {
        Assert.That(CreateCpu(), Is.InstanceOf<CpuBase>());
    }

    [Test]
    public void Bus_MatchesConstructorArgument()
    {
        TestBus bus = new TestBus(0x10000);
        CpuRiscV cpu = new CpuRiscV(bus);
        Assert.That(cpu.Bus, Is.SameAs(bus));
    }

    [Test]
    public void CpuRegisters_IsRiscVRegisters()
    {
        CpuRiscV cpu = CreateCpu();
        Assert.That(cpu.CpuRegisters, Is.InstanceOf<RiscVRegisters>());
        Assert.That(cpu.CpuRegisters, Is.SameAs(cpu.Registers));
    }

    [Test]
    public void Endian_IsLittleEndian()
    {
        Assert.That(CreateCpu().Endian, Is.EqualTo(RetroCore.Abstractions.Memory.Endian.LittleEndian));
    }

    [Test]
    public void AddressMask_Is32Bit()
    {
        Assert.That(CreateCpu().AddressMask, Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void Reset_ClearsBaseCounters()
    {
        CpuRiscV cpu = CreateCpu();
        cpu.Registers.X1 = 0xDEAD;
        cpu.EnterStopMode(StopMode.HALT, "test");
        cpu.Reset();
        Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
        Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0));
        Assert.That(cpu.TotalCycles, Is.EqualTo(0));
    }

    [Test]
    public void OptionE_TranslatorAndPhysicalBus_DeclaredOnState()
    {
        // Reflection check — proves Option E plug-in surface exists.
        var stateType = typeof(CpuStateRiscV);
        Assert.That(stateType.GetField("Translator"), Is.Not.Null);
        Assert.That(stateType.GetField("PhysicalBus"), Is.Not.Null);
    }

    [Test]
    public void Registers_ExposesAllAbiNames()
    {
        CpuRiscV cpu = CreateCpu();
        PropertyInfo[] props = cpu.Registers.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance);

        int registerCount = 0;
        for (int i = 0; i < props.Length; i++)
        {
            if (props[i].GetCustomAttribute<RegisterAttribute>() != null) registerCount++;
        }
        // 32 integer + PC + ~10 CSRs + inherited FLAGS/Flags from RegistersBase
        Assert.That(registerCount, Is.GreaterThanOrEqualTo(40),
            "RiscVRegisters must expose every architectural register via [Register] properties.");
    }

    [Test]
    public void GetRegisterLayout_OrdersCoreFirst()
    {
        CpuRiscV cpu = CreateCpu();
        RegisterLayout layout = cpu.Registers.GetRegisterLayout();
        Assert.That(layout.Groups, Has.Count.GreaterThanOrEqualTo(3));
        Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
    }

    [Test]
    public void X0_StaysZeroAfterAttemptedWrite()
    {
        CpuRiscV cpu = CreateCpu();
        cpu.Registers.X0 = 0xDEADBEEF;
        Assert.That(cpu.Registers.X0, Is.EqualTo(0u));
    }
}
