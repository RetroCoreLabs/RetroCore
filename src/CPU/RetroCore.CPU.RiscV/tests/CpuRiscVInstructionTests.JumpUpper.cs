//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>Jump (JAL / JALR) + upper-immediate (LUI / AUIPC) tests.</summary>
[TestFixture]
public class CpuRiscV_JumpUpper_Tests : CpuRiscVTestFixture
{
    [Test]
    public void Jal_LinksAndJumps()
    {
        // JAL ra, +16
        LoadAndExecute(EncJ(0b1101111, 1, 16));
        Assert.That(GetX(1), Is.EqualTo(4u), "Link register should hold PC+4 of the jal.");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(16u));
    }

    [Test]
    public void Jal_BackwardJump()
    {
        _bus.WriteMemory32(0x20, EncJ(0b1101111, 1, -16));
        _cpu.Registers.State.PC = 0x20;
        _cpu.ExecuteOne();
        Assert.That(GetX(1), Is.EqualTo(0x24u));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x10u));
    }

    [Test]
    public void Jalr_LinksAndJumpsClearsLsb()
    {
        SetX(5, 0x101);   // intentionally low-bit set; (0x101 + 3) & ~1 = 0x104 (aligned)
        LoadAndExecute(EncI(0b1100111, 1, 0b000, 5, 3));
        Assert.That(GetX(1), Is.EqualTo(4u));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x104u));
    }

    [Test]
    public void Lui_LoadsUpperImmediate()
    {
        LoadAndExecute(EncU(0b0110111, 5, 0x12345000));
        Assert.That(GetX(5), Is.EqualTo(0x12345000u));
    }

    [Test]
    public void Auipc_AddsPcRelative()
    {
        _bus.WriteMemory32(0x100, EncU(0b0010111, 5, 0x1000));
        _cpu.Registers.State.PC = 0x100;
        _cpu.ExecuteOne();
        Assert.That(GetX(5), Is.EqualTo(0x1100u));
    }
}
