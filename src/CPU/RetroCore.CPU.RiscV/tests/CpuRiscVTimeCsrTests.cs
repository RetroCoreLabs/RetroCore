//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.RiscV;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The time and timeh CSRs: they exist only with Zicntr and a platform time source, and read it.
/// </summary>
[TestFixture]
public class CpuRiscVTimeCsrTests
{
    private const IsaExtensions Base = IsaExtensions.Zicntr;

    [Test]
    public void WithoutTimeSource_TimeDoesNotExist()
    {
        CSRFile csrs = Build(Xlen.Rv32, Base);
        Assert.That(csrs.TryAccess(CSRFile.TIME, CpuStateRiscV.PRIV_M, false, out _), Is.False);
        Assert.That(csrs.TryAccess(CSRFile.TIMEH, CpuStateRiscV.PRIV_M, false, out _), Is.False);
    }

    [Test]
    public void WithoutZicntr_TimeDoesNotExist_EvenWithASource()
    {
        CSRFile csrs = Build(Xlen.Rv32, IsaExtensions.None);
        csrs.Time = () => 5;
        Assert.That(csrs.TryAccess(CSRFile.TIME, CpuStateRiscV.PRIV_M, false, out _), Is.False);
    }

    [Test]
    public void Rv32_TimeIsTheLowHalf_TimehTheHighHalf()
    {
        CSRFile csrs = Build(Xlen.Rv32, Base);
        csrs.Time = () => 0x1122334455667788ul;
        Assert.That(csrs.TryAccess(CSRFile.TIME, CpuStateRiscV.PRIV_M, false, out ulong low), Is.True);
        Assert.That(csrs.TryAccess(CSRFile.TIMEH, CpuStateRiscV.PRIV_M, false, out ulong high), Is.True);
        Assert.That(low, Is.EqualTo(0x55667788ul));
        Assert.That(high, Is.EqualTo(0x11223344ul));
    }

    [Test]
    public void Rv64_TimeIsAll64Bits_TimehDoesNotExist()
    {
        CSRFile csrs = Build(Xlen.Rv64, Base);
        csrs.Time = () => 0x1122334455667788ul;
        Assert.That(csrs.TryAccess(CSRFile.TIME, CpuStateRiscV.PRIV_M, false, out ulong value), Is.True);
        Assert.That(value, Is.EqualTo(0x1122334455667788ul));
        Assert.That(csrs.TryAccess(CSRFile.TIMEH, CpuStateRiscV.PRIV_M, false, out _), Is.False);
    }

    [Test]
    public void Time_IsReadOnly()
    {
        CSRFile csrs = Build(Xlen.Rv32, Base);
        csrs.Time = () => 1;
        Assert.That(csrs.TryAccess(CSRFile.TIME, CpuStateRiscV.PRIV_M, true, out _), Is.False);
    }

    [Test]
    public void UMode_NeedsMcounterenTm()
    {
        CSRFile csrs = Build(Xlen.Rv32, Base);
        csrs.Time = () => 1;
        Assert.That(csrs.TryAccess(CSRFile.TIME, CpuStateRiscV.PRIV_U, false, out _), Is.False);
        csrs.Mcounteren = 1u << 1;   // TM
        Assert.That(csrs.TryAccess(CSRFile.TIME, CpuStateRiscV.PRIV_U, false, out _), Is.True);
    }

    private static CSRFile Build(Xlen xlen, IsaExtensions extensions)
    {
        CpuRiscV cpu = new CpuRiscV(new TestBus(4096), xlen, extensions);
        cpu.Reset();
        return cpu.Registers.State.Csrs;
    }
}
