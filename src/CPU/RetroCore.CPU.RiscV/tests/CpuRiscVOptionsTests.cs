//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.NativeCode;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// What the hart does with <see cref="CpuOptions"/>.
/// </summary>
[TestFixture]
public class CpuRiscVOptionsTests
{
    [Test]
    public void WithoutOptions_TheJitIsOff_AndNobodyMissesIt()
    {
        CpuRiscV hart = new CpuRiscV(new TestBus());

        Assert.That(hart.RunsAs, Is.EqualTo(new CpuRunsAs(CpuTiming.Fast, CpuJitState.Off, string.Empty)));
        Assert.That(hart.CanRunAhead, "decoded runs need no JIT");
    }

    [Test]
    public void EachConstructor_TakesTheOptions()
    {
        if (!ExecutableMemory.IsSupported) Assert.Ignore("Generated code needs x86-64 Windows or Linux.");
        CpuOptions options = new CpuOptions { Jit = CpuJit.On };
        CpuRiscV[] harts =
        {
            new CpuRiscV(new TestBus(), CpuLevel.RV32I_MAFD_None, options),
            new CpuRiscV(new TestBus(), IsaExtensions.M, options),
            new CpuRiscV(new TestBus(), Xlen.Rv64, IsaExtensions.M, options),
        };
        for (int i = 0; i < harts.Length; i++)
        {
            Assert.That(harts[i].RunsAs, Is.EqualTo(new CpuRunsAs(CpuTiming.Fast, CpuJitState.On, string.Empty)), "constructor " + i);
            harts[i].Use(CpuOptions.Default);
            Assert.That(harts[i].RunsAs.Jit, Is.EqualTo(CpuJitState.Off), "automatic, constructor " + i);
        }
    }

    [Test]
    public void AccurateTiming_IsRefused()
    {
        CpuOptions options = new CpuOptions { Timing = CpuTiming.Accurate };

        Assert.That(() => new CpuRiscV(new TestBus(), options: options), Throws.TypeOf<System.NotSupportedException>());
    }
}
