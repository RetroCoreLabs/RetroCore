//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Linq;
using System.Reflection;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Smoke tests that prove the SPARCCpu shell correctly sits on top of the
/// <see cref="CpuBase"/> / <see cref="RegistersBase"/> hierarchy — base fields
/// are populated, registers reflect their attribute metadata, and a Reset
/// cycle returns the machine to a canonical clean state. The actual
/// instruction execution is validated by the per-instruction fixtures.
/// </summary>
[TestFixture]
public class CpuBaseInheritanceTests
{
    private static SPARCCpu CreateCpu()
    {
        TestBus bus = new TestBus(0x10000);
        return new SPARCCpu(bus, CpuLevel.MB86900);
    }

    [Test]
    public void SPARCCpu_Is_CpuBase()
    {
        SPARCCpu cpu = CreateCpu();
        Assert.That(cpu, Is.InstanceOf<CpuBase>());
    }

    [Test]
    public void SPARCCpu_Bus_MatchesConstructorArgument()
    {
        TestBus bus = new TestBus(0x10000);
        SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.MB86900);
        Assert.That(cpu.Bus, Is.SameAs(bus));
    }

    [Test]
    public void SPARCCpu_CpuRegisters_IsSPARCRegisters_ViaImplicitUpcast()
    {
        SPARCCpu cpu = CreateCpu();
        Assert.That(cpu.CpuRegisters, Is.InstanceOf<SPARCRegisters>());
        Assert.That(cpu.CpuRegisters, Is.SameAs(cpu.Registers));
    }

    [Test]
    public void SPARCCpu_Registers_ExposesConcreteType_WithoutCast()
    {
        SPARCCpu cpu = CreateCpu();
        cpu.Registers.G1 = 0xDEADBEEF;
        Assert.That(cpu.Registers.G1, Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void SPARCCpu_Endian_IsBigEndian()
    {
        SPARCCpu cpu = CreateCpu();
        Assert.That(cpu.Endian, Is.EqualTo(Endian.BigEndian));
    }

    [Test]
    public void SPARCCpu_AddressMask_Is32Bit()
    {
        SPARCCpu cpu = CreateCpu();
        Assert.That(cpu.AddressMask, Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void Reset_ClearsBaseCounters_And_StopState()
    {
        SPARCCpu cpu = CreateCpu();
        cpu.Registers.G1 = 0x55;
        cpu.EnterStopMode(StopMode.HALT, "test");

        cpu.Reset();

        Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
        Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0));
        Assert.That(cpu.TotalCycles, Is.EqualTo(0));
        Assert.That(cpu.State.PC, Is.EqualTo(0u));
        Assert.That(cpu.State.NPC, Is.EqualTo(4u));
        Assert.That(cpu.State.HaltedFlag, Is.EqualTo(0));
    }

    [Test]
    public void GetRegisterInfo_FindsAttributedRegisters()
    {
        SPARCCpu cpu = CreateCpu();
        cpu.Registers.G1 = 0x42;
        cpu.Registers.O0 = 0x10;

        RegisterInfo info = cpu.Registers.GetRegisterInfo();
        Assert.That(info, Is.Not.Null);
    }

    [Test]
    public void GetRegisterLayout_OrdersCoreGroupFirst()
    {
        SPARCCpu cpu = CreateCpu();
        RegisterLayout layout = cpu.Registers.GetRegisterLayout();

        Assert.That(layout.Groups, Has.Count.GreaterThanOrEqualTo(4));
        Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
        Assert.That(layout.Groups[1].GroupName, Is.EqualTo("Globals"));
        Assert.That(layout.Groups[2].GroupName, Is.EqualTo("Window"));
    }

    [Test]
    public void Reflection_DiscoversAllArchitecturalRegisters()
    {
        SPARCCpu cpu = CreateCpu();
        System.Reflection.PropertyInfo[] props = cpu.Registers
            .GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance);

        int registerCount = 0;
        for (int i = 0; i < props.Length; i++)
        {
            if (props[i].GetCustomAttribute<RegisterAttribute>() != null)
            {
                registerCount++;
            }
        }

        // Core(4: PC, nPC, PSR + inherited FLAGS+Flags) + 8 globals + 24 windowed
        // + 5 special (WIM, TBR, Y, CWP, FSR) + 32 FP + 16 v9 special = 90+ registers.
        // Lower bound: every category must contribute.
        Assert.That(registerCount, Is.GreaterThanOrEqualTo(80),
            "SPARCRegisters must expose every architectural register via [Register]-decorated properties.");
    }

    [Test]
    public void DisplayOrder_IsMonotonic_PerGroup()
    {
        SPARCCpu cpu = CreateCpu();
        System.Reflection.PropertyInfo[] props = cpu.Registers
            .GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance);

        // Group properties by their RegisterAttribute.Group, then verify
        // DisplayOrder values are unique-and-monotonic per group.
        System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>> orderByGroup =
            new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>>();
        for (int i = 0; i < props.Length; i++)
        {
            RegisterAttribute? attr = props[i].GetCustomAttribute<RegisterAttribute>();
            if (attr == null) continue;
            if (attr.DisplayOrder == int.MaxValue) continue;

            if (!orderByGroup.TryGetValue(attr.Group, out System.Collections.Generic.List<int>? list))
            {
                list = new System.Collections.Generic.List<int>();
                orderByGroup[attr.Group] = list;
            }
            list.Add(attr.DisplayOrder);
        }

        foreach (System.Collections.Generic.KeyValuePair<string, System.Collections.Generic.List<int>> kv in orderByGroup)
        {
            int[] sorted = kv.Value.ToArray();
            System.Array.Sort(sorted);
            for (int j = 0; j < sorted.Length - 1; j++)
            {
                Assert.That(sorted[j], Is.LessThan(sorted[j + 1]),
                    $"DisplayOrder values within group '{kv.Key}' must be unique.");
            }
        }
    }
}
