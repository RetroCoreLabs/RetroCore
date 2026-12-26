//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>Branch instruction tests (BEQ / BNE / BLT / BGE / BLTU / BGEU).</summary>
[TestFixture]
public class CpuRiscV_Branch_Tests : CpuRiscVTestFixture
{
    private const uint BR = 0b1100011;

    [Test]
    public void Beq_TakenForward()
    {
        SetX(5, 7); SetX(6, 7);
        LoadAndExecute(EncB(BR, 0b000, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(16u));
    }

    [Test]
    public void Beq_NotTaken()
    {
        SetX(5, 7); SetX(6, 8);
        LoadAndExecute(EncB(BR, 0b000, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    [Test]
    public void Bne_Taken()
    {
        SetX(5, 7); SetX(6, 8);
        LoadAndExecute(EncB(BR, 0b001, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(16u));
    }

    [Test]
    public void Bne_NotTaken()
    {
        SetX(5, 7); SetX(6, 7);
        LoadAndExecute(EncB(BR, 0b001, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    [Test]
    public void Blt_TakenSignedNegative()
    {
        SetX(5, 0xFFFFFFFFu); SetX(6, 1);  // -1 < 1
        LoadAndExecute(EncB(BR, 0b100, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(16u));
    }

    [Test]
    public void Blt_NotTaken()
    {
        SetX(5, 5); SetX(6, 3);
        LoadAndExecute(EncB(BR, 0b100, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    [Test]
    public void Bge_TakenEqual()
    {
        SetX(5, 5); SetX(6, 5);
        LoadAndExecute(EncB(BR, 0b101, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(16u));
    }

    [Test]
    public void Bge_NotTakenSignedNegative()
    {
        SetX(5, 0xFFFFFFFFu); SetX(6, 1);
        LoadAndExecute(EncB(BR, 0b101, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    [Test]
    public void Bltu_TakenLargeUnsigned()
    {
        SetX(5, 1); SetX(6, 0xFFFFFFFFu);
        LoadAndExecute(EncB(BR, 0b110, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(16u));
    }

    [Test]
    public void Bltu_NotTaken()
    {
        SetX(5, 0xFFFFFFFFu); SetX(6, 1);
        LoadAndExecute(EncB(BR, 0b110, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    [Test]
    public void Bgeu_TakenEqual()
    {
        SetX(5, 5); SetX(6, 5);
        LoadAndExecute(EncB(BR, 0b111, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(16u));
    }

    [Test]
    public void Bgeu_NotTakenSmallUnsigned()
    {
        SetX(5, 1); SetX(6, 0xFFFFFFFFu);
        LoadAndExecute(EncB(BR, 0b111, 5, 6, 16));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    [Test]
    public void Beq_BackwardBranch()
    {
        // Put a branch at PC=0x10 that jumps backwards by 16.
        SetX(5, 1); SetX(6, 1);
        _bus.WriteMemory32(0x10, EncB(BR, 0b000, 5, 6, -16));
        _cpu.Registers.State.PC = 0x10;
        _cpu.ExecuteOne();
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0u));
    }
}
