//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// Misaligned loads and stores, done in hardware: the right bytes, little-endian, no trap.
/// </summary>
/// <remarks>
/// Vol I, RV32I "Load and Store Instructions": the EEI may handle misaligned accesses in
/// hardware. The fault cases (mtval, nothing written) are in <see cref="CpuRiscVPrivilegeTests"/>.
/// The official rv32ui-p-ma_data test covers the rest.
/// </remarks>
[TestFixture]
public class CpuRiscVMisalignedTests : CpuRiscVTestFixture
{
    private const uint LOAD = 0x03, STORE = 0x23;

    [SetUp]
    public void FillMemory()
    {
        // 0x100.. holds 01 02 03 ... 10 (0x10F holds 10), then 0x110.. holds 80 81 82 ...
        for (uint i = 0; i < 16; i++) _bus.WriteMemory(0x100 + i, (byte)(i + 1));
        for (uint i = 0; i < 16; i++) _bus.WriteMemory(0x110 + i, (byte)(0x80 + i));
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);
    }

    [TestCase(0x101u, 0x05040302u)]
    [TestCase(0x102u, 0x06050403u)]
    [TestCase(0x103u, 0x07060504u)]
    [TestCase(0x10Du, 0x80100F0Eu)]   // 0E 0F 10, then 80 from the 0x110 block
    public void Lw_Misaligned_ReadsLittleEndian(uint addr, uint expected)
    {
        SetX(5, addr);
        LoadAndExecute(EncI(LOAD, 6, 0b010, 5, 0));
        Assert.That(GetX(6), Is.EqualTo(expected));
        AssertNoTrap();
    }

    [Test]
    public void Lh_Misaligned_SignExtends()
    {
        SetX(5, 0x10F);   // 10 80
        LoadAndExecute(EncI(LOAD, 6, 0b001, 5, 0));
        Assert.That(GetX(6), Is.EqualTo(0xFFFF8010u));
        AssertNoTrap();
    }

    [Test]
    public void Lhu_Misaligned_ZeroExtends()
    {
        SetX(5, 0x10F);
        LoadAndExecute(EncI(LOAD, 6, 0b101, 5, 0));
        Assert.That(GetX(6), Is.EqualTo(0x00008010u));
        AssertNoTrap();
    }

    [Test]
    public void Sw_Misaligned_WritesFourBytesOnly()
    {
        SetX(5, 0x103);
        SetX(6, 0xAABBCCDDu);
        LoadAndExecute(EncS(STORE, 0b010, 5, 6, 0));
        Assert.That(_bus.ReadMemory32(0x100), Is.EqualTo(0xDD030201u));
        Assert.That(_bus.ReadMemory32(0x104), Is.EqualTo(0x08AABBCCu));
        AssertNoTrap();
    }

    [Test]
    public void Sh_Misaligned_WritesTwoBytesOnly()
    {
        SetX(5, 0x101);
        SetX(6, 0xAABBCCDDu);
        LoadAndExecute(EncS(STORE, 0b001, 5, 6, 0));
        Assert.That(_bus.ReadMemory32(0x100), Is.EqualTo(0x04CCDD01u));
        AssertNoTrap();
    }

    private void AssertNoTrap()
    {
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4ul), "pc moved on; no trap to mtvec");
        Assert.That(_cpu.Registers.State.Csrs.Minstret, Is.EqualTo(1ul), "the instruction retired");
    }
}
