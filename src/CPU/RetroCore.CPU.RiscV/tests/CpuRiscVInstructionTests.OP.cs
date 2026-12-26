//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>R-type ALU per-opcode tests (ADD, SUB, AND, OR, XOR, SLL, SRL, SRA, SLT, SLTU).</summary>
[TestFixture]
public class CpuRiscV_OP_Tests : CpuRiscVTestFixture
{
    private const uint OP = 0b0110011;

    [Test]
    public void Add_AddsTwoRegisters()
    {
        SetX(5, 7); SetX(6, 35);
        LoadAndExecute(EncR(OP, 7, 0b000, 5, 6, 0b0000000));
        Assert.That(GetX(7), Is.EqualTo(42u));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    [Test]
    public void Add_RdZeroDiscarded()
    {
        SetX(5, 1); SetX(6, 2);
        LoadAndExecute(EncR(OP, 0, 0b000, 5, 6, 0b0000000));
        Assert.That(GetX(0), Is.EqualTo(0u));
    }

    [Test]
    public void Add_OverflowWraps()
    {
        SetX(5, 0xFFFFFFFFu); SetX(6, 1);
        LoadAndExecute(EncR(OP, 7, 0b000, 5, 6, 0b0000000));
        Assert.That(GetX(7), Is.EqualTo(0u));
    }

    [Test]
    public void Sub_SubtractsTwoRegisters()
    {
        SetX(5, 50); SetX(6, 8);
        LoadAndExecute(EncR(OP, 7, 0b000, 5, 6, 0b0100000));
        Assert.That(GetX(7), Is.EqualTo(42u));
    }

    [Test]
    public void Sub_NegativeResult()
    {
        SetX(5, 3); SetX(6, 5);
        LoadAndExecute(EncR(OP, 7, 0b000, 5, 6, 0b0100000));
        Assert.That(GetX(7), Is.EqualTo(0xFFFFFFFEu));
    }

    [Test]
    public void Sub_RdZeroDiscarded()
    {
        SetX(5, 50); SetX(6, 8);
        LoadAndExecute(EncR(OP, 0, 0b000, 5, 6, 0b0100000));
        Assert.That(GetX(0), Is.EqualTo(0u));
    }

    [Test]
    public void And_BitwiseAnd()
    {
        SetX(5, 0xFF00FF00u); SetX(6, 0x0FF00FF0u);
        LoadAndExecute(EncR(OP, 7, 0b111, 5, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(0x0F000F00u));
    }

    [Test]
    public void Or_BitwiseOr()
    {
        SetX(5, 0xFF00FF00u); SetX(6, 0x0FF00FF0u);
        LoadAndExecute(EncR(OP, 7, 0b110, 5, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(0xFFF0FFF0u));
    }

    [Test]
    public void Xor_BitwiseXor()
    {
        SetX(5, 0xFF00FF00u); SetX(6, 0x0FF00FF0u);
        LoadAndExecute(EncR(OP, 7, 0b100, 5, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(0xF0F0F0F0u));
    }

    [Test]
    public void Sll_LogicalShiftLeft()
    {
        SetX(5, 0x1); SetX(6, 4);
        LoadAndExecute(EncR(OP, 7, 0b001, 5, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(0x10u));
    }

    [Test]
    public void Sll_ShiftBy33UsesLowFiveBits()
    {
        // Spec §2.4: shift amount uses only low 5 bits of rs2.
        SetX(5, 0x1); SetX(6, 33);  // == 1 mod 32
        LoadAndExecute(EncR(OP, 7, 0b001, 5, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(0x2u));
    }

    [Test]
    public void Srl_LogicalShiftRight()
    {
        SetX(5, 0x80000000u); SetX(6, 4);
        LoadAndExecute(EncR(OP, 7, 0b101, 5, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(0x08000000u));
    }

    [Test]
    public void Sra_ArithmeticShiftRight()
    {
        SetX(5, 0x80000000u); SetX(6, 4);
        LoadAndExecute(EncR(OP, 7, 0b101, 5, 6, 0b0100000));
        Assert.That(GetX(7), Is.EqualTo(0xF8000000u));
    }

    [Test]
    public void Slt_SignedLessThanTrue()
    {
        SetX(5, 0xFFFFFFFFu);  // -1
        SetX(6, 1);
        LoadAndExecute(EncR(OP, 7, 0b010, 5, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(1u));
    }

    [Test]
    public void Slt_SignedLessThanFalse()
    {
        SetX(5, 5); SetX(6, 3);
        LoadAndExecute(EncR(OP, 7, 0b010, 5, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(0u));
    }

    [Test]
    public void Sltu_UnsignedLessThanTrue()
    {
        SetX(5, 1); SetX(6, 0xFFFFFFFFu);
        LoadAndExecute(EncR(OP, 7, 0b011, 5, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(1u));
    }

    [Test]
    public void Sltu_UnsignedLessThanFalse()
    {
        SetX(5, 0xFFFFFFFFu); SetX(6, 1);
        LoadAndExecute(EncR(OP, 7, 0b011, 5, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(0u));
    }
}
