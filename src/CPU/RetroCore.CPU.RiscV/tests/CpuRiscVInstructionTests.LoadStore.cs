//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>Load + store per-opcode tests (LB/LH/LW/LBU/LHU + SB/SH/SW).</summary>
[TestFixture]
public class CpuRiscV_LoadStore_Tests : CpuRiscVTestFixture
{
    private const uint LOAD = 0b0000011;
    private const uint STORE = 0b0100011;

    [Test]
    public void Lb_SignedByteLoad()
    {
        _bus.Memory[0x100] = 0xFF;
        SetX(5, 0x100);
        LoadAndExecute(EncI(LOAD, 6, 0b000, 5, 0));
        Assert.That(GetX(6), Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void Lbu_UnsignedByteLoad()
    {
        _bus.Memory[0x100] = 0xFF;
        SetX(5, 0x100);
        LoadAndExecute(EncI(LOAD, 6, 0b100, 5, 0));
        Assert.That(GetX(6), Is.EqualTo(0xFFu));
    }

    [Test]
    public void Lh_SignedHalfLoad()
    {
        _bus.WriteMemory16(0x100, 0xFFFE);
        SetX(5, 0x100);
        LoadAndExecute(EncI(LOAD, 6, 0b001, 5, 0));
        Assert.That(GetX(6), Is.EqualTo(0xFFFFFFFEu));
    }

    [Test]
    public void Lhu_UnsignedHalfLoad()
    {
        _bus.WriteMemory16(0x100, 0xFFFE);
        SetX(5, 0x100);
        LoadAndExecute(EncI(LOAD, 6, 0b101, 5, 0));
        Assert.That(GetX(6), Is.EqualTo(0xFFFEu));
    }

    [Test]
    public void Lw_WordLoad()
    {
        _bus.WriteMemory32(0x100, 0xDEADBEEFu);
        SetX(5, 0x100);
        LoadAndExecute(EncI(LOAD, 6, 0b010, 5, 0));
        Assert.That(GetX(6), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void Lw_Misaligned_LoadsInHardware()
    {
        // Misaligned accesses are done in hardware on this hart (more in CpuRiscVMisalignedTests).
        _bus.WriteMemory32(0x100, 0x44332211u);
        _bus.WriteMemory32(0x104, 0x88776655u);
        SetX(5, 0x101);  // unaligned
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);
        LoadAndExecute(EncI(LOAD, 6, 0b010, 5, 0));
        Assert.That(GetX(6), Is.EqualTo(0x55443322u), "bytes 0x101-0x104, little-endian");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u), "no trap to mtvec");
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0u));
    }

    [Test]
    public void Sb_ByteStore()
    {
        SetX(5, 0x100);
        SetX(6, 0xDEADBEEFu);
        LoadAndExecute(EncS(STORE, 0b000, 5, 6, 0));
        Assert.That(_bus.Memory[0x100], Is.EqualTo(0xEF));
    }

    [Test]
    public void Sh_HalfStore()
    {
        SetX(5, 0x100);
        SetX(6, 0xDEADBEEFu);
        LoadAndExecute(EncS(STORE, 0b001, 5, 6, 0));
        Assert.That(_bus.ReadMemory16(0x100), Is.EqualTo((ushort)0xBEEF));
    }

    [Test]
    public void Sw_WordStore()
    {
        SetX(5, 0x100);
        SetX(6, 0xDEADBEEFu);
        LoadAndExecute(EncS(STORE, 0b010, 5, 6, 0));
        Assert.That(_bus.ReadMemory32(0x100), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void Sw_PositiveOffset()
    {
        SetX(5, 0x100);
        SetX(6, 0xCAFEBABEu);
        LoadAndExecute(EncS(STORE, 0b010, 5, 6, 8));
        Assert.That(_bus.ReadMemory32(0x108), Is.EqualTo(0xCAFEBABEu));
    }

    [Test]
    public void Sw_NegativeOffset()
    {
        SetX(5, 0x100);
        SetX(6, 0xCAFEBABEu);
        LoadAndExecute(EncS(STORE, 0b010, 5, 6, -4));
        Assert.That(_bus.ReadMemory32(0xFC), Is.EqualTo(0xCAFEBABEu));
    }

    [Test]
    public void Sw_Misaligned_StoresInHardware()
    {
        // Misaligned accesses are done in hardware on this hart (more in CpuRiscVMisalignedTests).
        SetX(5, 0x101);
        SetX(6, 0xCAFEBABEu);
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);
        LoadAndExecute(EncS(STORE, 0b010, 5, 6, 0));
        Assert.That(_bus.ReadMemory32(0x100), Is.EqualTo(0xFEBABE00u), "BE BA FE at 0x101-0x103");
        Assert.That(_bus.ReadMemory32(0x104), Is.EqualTo(0x000000CAu), "CA at 0x104");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u), "no trap to mtvec");
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0u));
    }
}
