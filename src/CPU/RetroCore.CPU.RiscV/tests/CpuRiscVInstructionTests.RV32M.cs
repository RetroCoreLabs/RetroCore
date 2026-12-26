//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// RV32M extension per-opcode tests (MUL / MULH / MULHSU / MULHU /
/// DIV / DIVU / REM / REMU). Covers normal operation, signed/unsigned
/// edge cases, division-by-zero, and the signed-overflow corner per
/// RISC-V spec §7.2.
/// </summary>
[TestFixture]
public class CpuRiscV_RV32M_Tests : CpuRiscVTestFixture
{
    private const uint OP = 0b0110011;
    private const uint M_FUNCT7 = 0b0000001;

    public override void SetUp()
    {
        _bus = new TestBus(64 * 1024);
        _cpu = new CpuRiscV(_bus, CpuLevel.RV32IM);
        _cpu.Reset();
    }

    // ── MUL ────────────────────────────────────────────────────
    [Test]
    public void Mul_PositiveOperands()
    {
        SetX(5, 6); SetX(6, 7);
        LoadAndExecute(EncR(OP, 7, 0b000, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(42u));
    }

    [Test]
    public void Mul_TakesLower32Bits()
    {
        // 0x10000 * 0x10000 = 0x100000000 → lower 32 = 0
        SetX(5, 0x10000u); SetX(6, 0x10000u);
        LoadAndExecute(EncR(OP, 7, 0b000, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0u));
    }

    [Test]
    public void Mul_NegativeSignedAndUnsignedAgreeOnLower32()
    {
        // -1 * -1 = 1 (lower 32 bits same for signed/unsigned)
        SetX(5, 0xFFFFFFFFu); SetX(6, 0xFFFFFFFFu);
        LoadAndExecute(EncR(OP, 7, 0b000, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(1u));
    }

    // ── MULH ───────────────────────────────────────────────────
    [Test]
    public void Mulh_PositiveOperandsUpperBitsZero()
    {
        SetX(5, 6); SetX(6, 7);
        LoadAndExecute(EncR(OP, 7, 0b001, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0u));
    }

    [Test]
    public void Mulh_NegativeOneTimesNegativeOneIsZero()
    {
        // signed: -1 * -1 = 1 → upper 32 = 0
        SetX(5, 0xFFFFFFFFu); SetX(6, 0xFFFFFFFFu);
        LoadAndExecute(EncR(OP, 7, 0b001, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0u));
    }

    [Test]
    public void Mulh_LargeSignedProduct()
    {
        // 0x7FFFFFFF * 0x7FFFFFFF = 0x3FFFFFFF00000001 → upper 32 = 0x3FFFFFFF
        SetX(5, 0x7FFFFFFFu); SetX(6, 0x7FFFFFFFu);
        LoadAndExecute(EncR(OP, 7, 0b001, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0x3FFFFFFFu));
    }

    // ── MULHSU ─────────────────────────────────────────────────
    [Test]
    public void Mulhsu_NegativeSignedAndUnsignedMaxGivesAllOnesUpper()
    {
        // signed(-1) * unsigned(0xFFFFFFFF) = -0xFFFFFFFF = 0xFFFFFFFF00000001 (sign-extended)
        // upper 32 = 0xFFFFFFFF
        SetX(5, 0xFFFFFFFFu);   // -1 signed
        SetX(6, 0xFFFFFFFFu);   // 4_294_967_295 unsigned
        LoadAndExecute(EncR(OP, 7, 0b010, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void Mulhsu_PositiveSignedAndUnsignedMaxIsLargeUpper()
    {
        SetX(5, 2);                // signed +2
        SetX(6, 0x80000000u);      // unsigned 2_147_483_648
        // 2 * 0x80000000 = 0x100000000 → upper 32 = 1
        LoadAndExecute(EncR(OP, 7, 0b010, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(1u));
    }

    // ── MULHU ──────────────────────────────────────────────────
    [Test]
    public void Mulhu_TwoLargeUnsigned()
    {
        // 0xFFFFFFFF * 0xFFFFFFFF = 0xFFFFFFFE00000001 → upper 32 = 0xFFFFFFFE
        SetX(5, 0xFFFFFFFFu); SetX(6, 0xFFFFFFFFu);
        LoadAndExecute(EncR(OP, 7, 0b011, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0xFFFFFFFEu));
    }

    // ── DIV ────────────────────────────────────────────────────
    [Test]
    public void Div_NormalSigned()
    {
        SetX(5, 84); SetX(6, 2);
        LoadAndExecute(EncR(OP, 7, 0b100, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(42u));
    }

    [Test]
    public void Div_NegativeDividend()
    {
        // -84 / 2 = -42
        SetX(5, unchecked((uint)-84)); SetX(6, 2);
        LoadAndExecute(EncR(OP, 7, 0b100, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(unchecked((uint)-42)));
    }

    [Test]
    public void Div_ByZeroReturnsMinusOne()
    {
        SetX(5, 42); SetX(6, 0);
        LoadAndExecute(EncR(OP, 7, 0b100, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void Div_SignedOverflowReturnsDividend()
    {
        // INT_MIN / -1 overflow → result = INT_MIN
        SetX(5, 0x80000000u); SetX(6, 0xFFFFFFFFu);
        LoadAndExecute(EncR(OP, 7, 0b100, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0x80000000u));
    }

    // ── DIVU ───────────────────────────────────────────────────
    [Test]
    public void Divu_NormalUnsigned()
    {
        SetX(5, 100); SetX(6, 7);
        LoadAndExecute(EncR(OP, 7, 0b101, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(14u));
    }

    [Test]
    public void Divu_ByZeroReturnsAllOnes()
    {
        SetX(5, 42); SetX(6, 0);
        LoadAndExecute(EncR(OP, 7, 0b101, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0xFFFFFFFFu));
    }

    // ── REM ────────────────────────────────────────────────────
    [Test]
    public void Rem_NormalSigned()
    {
        SetX(5, 100); SetX(6, 7);
        LoadAndExecute(EncR(OP, 7, 0b110, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(2u));   // 100 = 14*7 + 2
    }

    [Test]
    public void Rem_NegativeDividendSignOfResultMatchesDividend()
    {
        // -100 % 7 = -2
        SetX(5, unchecked((uint)-100)); SetX(6, 7);
        LoadAndExecute(EncR(OP, 7, 0b110, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(unchecked((uint)-2)));
    }

    [Test]
    public void Rem_ByZeroReturnsDividend()
    {
        SetX(5, 42); SetX(6, 0);
        LoadAndExecute(EncR(OP, 7, 0b110, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(42u));
    }

    [Test]
    public void Rem_SignedOverflowReturnsZero()
    {
        // INT_MIN % -1 → 0
        SetX(5, 0x80000000u); SetX(6, 0xFFFFFFFFu);
        LoadAndExecute(EncR(OP, 7, 0b110, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0u));
    }

    // ── REMU ───────────────────────────────────────────────────
    [Test]
    public void Remu_NormalUnsigned()
    {
        SetX(5, 100); SetX(6, 7);
        LoadAndExecute(EncR(OP, 7, 0b111, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(2u));
    }

    [Test]
    public void Remu_ByZeroReturnsDividend()
    {
        SetX(5, 0xFFFFFFFFu); SetX(6, 0);
        LoadAndExecute(EncR(OP, 7, 0b111, 5, 6, M_FUNCT7));
        Assert.That(GetX(7), Is.EqualTo(0xFFFFFFFFu));
    }

    // ── Extension gating ───────────────────────────────────────
    [Test]
    public void RV32IBase_MulTrapsAsIllegalInstruction()
    {
        // Default CpuLevel.RV32I_MAFD_None does NOT enable M.
        TestBus bus = new TestBus(64 * 1024);
        CpuRiscV cpu = new CpuRiscV(bus, CpuLevel.RV32I_MAFD_None);
        cpu.Reset();
        cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);

        uint mul = EncR(OP, 7, 0b000, 5, 6, M_FUNCT7);
        bus.WriteMemory32(0, mul);
        cpu.Registers.State.PC = 0;
        cpu.ExecuteOne();

        // Illegal instruction (cause = 2) routed to mtvec.
        Assert.That(cpu.Registers.State.PC, Is.EqualTo(0x1000u));
        Assert.That(cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(2u));
    }

    // ── misa CSR ───────────────────────────────────────────────
    [Test]
    public void Misa_RV32IM_HasMBitSet()
    {
        ulong misa = _cpu.Registers.State.Csrs.Read(CSRFile.MISA);
        Assert.That(misa & (1u << ('I' - 'A')), Is.Not.EqualTo(0u), "I bit must be set");
        Assert.That(misa & (1u << ('M' - 'A')), Is.Not.EqualTo(0u), "M bit must be set on RV32IM");
    }

    [Test]
    public void Misa_RV32IOnly_HasNoMBit()
    {
        TestBus bus = new TestBus(64 * 1024);
        CpuRiscV cpu = new CpuRiscV(bus, CpuLevel.RV32I_MAFD_None);
        cpu.Reset();
        ulong misa = cpu.Registers.State.Csrs.Read(CSRFile.MISA);
        Assert.That(misa & (1u << ('I' - 'A')), Is.Not.EqualTo(0u), "I bit must be set");
        Assert.That(misa & (1u << ('M' - 'A')), Is.EqualTo(0u), "M bit must NOT be set on base RV32I");
    }
}
