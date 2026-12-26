//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// menvcfg.FIOM and senvcfg.FIOM: writable on a hart whose S-mode can page.
/// </summary>
/// <remarks>
/// RISC-V ISA Manual, Vol II, "Machine Environment Configuration Register (menvcfg)": "If S-mode
/// is not supported, or if satp.MODE is read-only zero (always Bare), the implementation may make
/// FIOM read-only zero." "Supervisor Environment Configuration Register (senvcfg)": "If satp.MODE
/// is read-only zero (always Bare), the implementation may make FIOM read-only zero." This hart's
/// S-mode always has Sv39 (RV64) or Sv32 (RV32), so FIOM must be writable whenever S-mode is
/// there. Found by the riscv-arch-test reference model, which refuses a config that pairs Sv39
/// with a read-only FIOM.
/// </remarks>
[TestFixture]
public class CpuRiscVEnvcfgTests : CpuRiscVTestFixture
{
    private CSRFile Csrs => _cpu.Registers.State.Csrs;

    [SetUp]
    public override void SetUp()
    {
        _bus = new TestBus(64 * 1024);
    }

    [TestCase(Xlen.Rv64)]
    [TestCase(Xlen.Rv32)]
    public void WithS_MenvcfgFiom_IsWritable(Xlen xlen)
    {
        UseCpu(xlen, IsaExtensions.M | IsaExtensions.S);
        Csrs.Write(CSRFile.MENVCFG, CSRFile.ENVCFG_FIOM);
        Assert.That(Csrs.Read(CSRFile.MENVCFG), Is.EqualTo(CSRFile.ENVCFG_FIOM), "set");
        Csrs.Write(CSRFile.MENVCFG, 0);
        Assert.That(Csrs.Read(CSRFile.MENVCFG), Is.EqualTo(0ul), "cleared");
    }

    [TestCase(Xlen.Rv64)]
    [TestCase(Xlen.Rv32)]
    public void WithS_SenvcfgFiom_IsWritable_AndNothingElse(Xlen xlen)
    {
        UseCpu(xlen, IsaExtensions.M | IsaExtensions.S);
        Csrs.Write(CSRFile.SENVCFG, ulong.MaxValue);
        Assert.That(Csrs.Read(CSRFile.SENVCFG), Is.EqualTo(CSRFile.ENVCFG_FIOM), "set");
        Csrs.Write(CSRFile.SENVCFG, 0);
        Assert.That(Csrs.Read(CSRFile.SENVCFG), Is.EqualTo(0ul), "cleared");
    }

    [Test]
    public void WithoutS_MenvcfgFiom_ReadsZero()
    {
        UseCpu(Xlen.Rv64, IsaExtensions.M);
        Csrs.Write(CSRFile.MENVCFG, ulong.MaxValue);
        Assert.That(Csrs.Read(CSRFile.MENVCFG), Is.EqualTo(0ul));
    }

    [Test]
    public void Rv32_MenvcfghWrite_KeepsFiom_AndMenvcfgWrite_KeepsStce()
    {
        UseCpu(Xlen.Rv32, IsaExtensions.M | IsaExtensions.S | IsaExtensions.Sstc);
        Csrs.Write(CSRFile.MENVCFG, CSRFile.ENVCFG_FIOM);
        Csrs.Write(CSRFile.MENVCFGH, CSRFile.MENVCFG_STCE >> 32);
        Assert.That(Csrs.Read(CSRFile.MENVCFG), Is.EqualTo(CSRFile.ENVCFG_FIOM), "low half after the high write");
        Csrs.Write(CSRFile.MENVCFG, 0);
        Assert.That(Csrs.Read(CSRFile.MENVCFGH), Is.EqualTo(CSRFile.MENVCFG_STCE >> 32), "high half after the low write");
        Assert.That(Csrs.Read(CSRFile.MENVCFG), Is.EqualTo(0ul), "low half cleared");
    }

    [Test]
    public void Reset_ClearsBothFiomBits_AndSetsAdue()
    {
        UseCpu(Xlen.Rv64, IsaExtensions.M | IsaExtensions.S);
        Csrs.Write(CSRFile.MENVCFG, CSRFile.ENVCFG_FIOM);
        Csrs.Write(CSRFile.SENVCFG, CSRFile.ENVCFG_FIOM);
        _cpu.Reset();
        Assert.That(Csrs.Read(CSRFile.MENVCFG), Is.EqualTo(CSRFile.MENVCFG_ADUE), "menvcfg: FIOM clear, ADUE set");
        Assert.That(Csrs.Read(CSRFile.SENVCFG), Is.EqualTo(0ul), "senvcfg");
    }

    [TestCase(Xlen.Rv64)]
    [TestCase(Xlen.Rv32)]
    public void WithS_MenvcfgAdue_IsWritable(Xlen xlen)
    {
        UseCpu(xlen, IsaExtensions.M | IsaExtensions.S);
        Csrs.Write(CSRFile.MENVCFG, 0);
        if (xlen == Xlen.Rv32) Csrs.Write(CSRFile.MENVCFGH, 0);
        Assert.That(Csrs.Menvcfg & CSRFile.MENVCFG_ADUE, Is.EqualTo(0ul), "cleared");
        if (xlen == Xlen.Rv64) Csrs.Write(CSRFile.MENVCFG, CSRFile.MENVCFG_ADUE);
        else Csrs.Write(CSRFile.MENVCFGH, CSRFile.MENVCFG_ADUE >> 32);
        Assert.That(Csrs.Menvcfg & CSRFile.MENVCFG_ADUE, Is.EqualTo(CSRFile.MENVCFG_ADUE), "set");
    }

    [Test]
    public void WithoutS_MenvcfgAdue_ReadsZero_FromReset()
    {
        UseCpu(Xlen.Rv64, IsaExtensions.M);
        Assert.That(Csrs.Read(CSRFile.MENVCFG), Is.EqualTo(0ul));
    }

    private void UseCpu(Xlen xlen, IsaExtensions extensions)
    {
        _cpu = new CpuRiscV(_bus, xlen, extensions);
        _cpu.Reset();
    }
}
