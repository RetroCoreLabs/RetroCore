//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>I-type ALU per-opcode tests (ADDI/SLTI/SLTIU/XORI/ORI/ANDI/SLLI/SRLI/SRAI).</summary>
[TestFixture]
public class CpuRiscV_OPI_Tests : CpuRiscVTestFixture
{
    private const uint OPI = 0b0010011;

    [Test]
    public void Addi_AddsImmediate()
    {
        SetX(5, 10);
        LoadAndExecute(EncI(OPI, 6, 0b000, 5, 32));
        Assert.That(GetX(6), Is.EqualTo(42u));
    }

    [Test]
    public void Addi_NegativeImmediate()
    {
        SetX(5, 10);
        LoadAndExecute(EncI(OPI, 6, 0b000, 5, -4));
        Assert.That(GetX(6), Is.EqualTo(6u));
    }

    [Test]
    public void Addi_RdZeroDiscarded()
    {
        SetX(5, 10);
        LoadAndExecute(EncI(OPI, 0, 0b000, 5, 32));
        Assert.That(GetX(0), Is.EqualTo(0u));
    }

    [Test]
    public void Andi_BitwiseAndImmediate()
    {
        SetX(5, 0xFFFu);
        LoadAndExecute(EncI(OPI, 6, 0b111, 5, 0x0F0));
        Assert.That(GetX(6), Is.EqualTo(0x0F0u));
    }

    [Test]
    public void Ori_BitwiseOrImmediate()
    {
        SetX(5, 0x0F0u);
        LoadAndExecute(EncI(OPI, 6, 0b110, 5, 0x00F));
        Assert.That(GetX(6), Is.EqualTo(0x0FFu));
    }

    [Test]
    public void Xori_BitwiseXorImmediate()
    {
        SetX(5, 0xFFFu);
        LoadAndExecute(EncI(OPI, 6, 0b100, 5, 0x0F0));
        Assert.That(GetX(6), Is.EqualTo(0xF0Fu));
    }

    [Test]
    public void Slli_ShiftLeft()
    {
        SetX(5, 1);
        // funct7 == 0 for SLLI
        LoadAndExecute(EncI(OPI, 6, 0b001, 5, 4));
        Assert.That(GetX(6), Is.EqualTo(0x10u));
    }

    [Test]
    public void Srli_ShiftRightLogical()
    {
        SetX(5, 0x80000000u);
        LoadAndExecute(EncI(OPI, 6, 0b101, 5, 4));   // funct7 == 0
        Assert.That(GetX(6), Is.EqualTo(0x08000000u));
    }

    [Test]
    public void Srai_ShiftRightArithmetic()
    {
        SetX(5, 0x80000000u);
        // For SRAI funct7 = 0b0100000 (bit 30 set in imm field).
        uint instr = EncI(OPI, 6, 0b101, 5, 4) | (0b0100000u << 25);
        LoadAndExecute(instr);
        Assert.That(GetX(6), Is.EqualTo(0xF8000000u));
    }

    [Test]
    public void Slti_SignedLessThanTrue()
    {
        SetX(5, 0xFFFFFFFFu);  // -1
        LoadAndExecute(EncI(OPI, 6, 0b010, 5, 1));
        Assert.That(GetX(6), Is.EqualTo(1u));
    }

    [Test]
    public void Slti_SignedLessThanFalse()
    {
        SetX(5, 5);
        LoadAndExecute(EncI(OPI, 6, 0b010, 5, 3));
        Assert.That(GetX(6), Is.EqualTo(0u));
    }

    [Test]
    public void Sltiu_UnsignedLessThanTrue()
    {
        SetX(5, 1);
        LoadAndExecute(EncI(OPI, 6, 0b011, 5, -1));  // -1 sign-extends to 0xFFFFFFFF
        Assert.That(GetX(6), Is.EqualTo(1u));
    }

    [Test]
    public void Sltiu_UnsignedLessThanFalse()
    {
        SetX(5, 0xFFFFFFFFu);
        LoadAndExecute(EncI(OPI, 6, 0b011, 5, 1));
        Assert.That(GetX(6), Is.EqualTo(0u));
    }
}
