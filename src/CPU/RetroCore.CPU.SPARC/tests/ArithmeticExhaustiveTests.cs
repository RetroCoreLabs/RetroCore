// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Exhaustive arithmetic instruction edge cases covering boundary values
/// that real PROM and OS code depends on.
/// </summary>
[TestFixture]
public class ArithmeticExhaustiveTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.CY7C601);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    private static uint F3Imm(int rd, int op3, int rs1, int simm13)
    {
        return (uint)((2u << 30) | ((uint)rd << 25) | ((uint)op3 << 19)
            | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFF));
    }

    private static uint F3Reg(int rd, int op3, int rs1, int rs2)
    {
        return (uint)((2u << 30) | ((uint)rd << 25) | ((uint)op3 << 19)
            | ((uint)rs1 << 14) | (uint)rs2);
    }

    // ── ADDcc exhaustive flag tests ─────────────────────────────────

    [Test]
    public void ADDcc_MaxUnsigned_PlusMaxUnsigned()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xFFFFFFFF);
        Execute(F3Reg(2, 0x10, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFEu));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1), "Carry from max+max");
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(0), "No signed overflow (-1 + -1 = -2)");
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1), "Result is negative");
    }

    [Test]
    public void ADDcc_Zero_PlusZero()
    {
        Execute(F3Reg(2, 0x10, 0, 0)); // ADDcc %g0, %g0, %g2
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(0));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(0));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0));
    }

    // ── SUBcc as CMP (destination is %g0) ───────────────────────────

    [Test]
    public void SUBcc_AsCMP_Equal()
    {
        // CMP is SUBcc with rd=%g0: subcc %g1, %g2, %g0
        RegisterAccess.WriteReg(ref _cpu.State, 1, 42);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 42);
        Execute(F3Reg(0, 0x14, 1, 3)); // SUBcc %g1, %g3, %g0
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1), "Equal values -> Z=1");
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0), "No borrow for equal");
    }

    [Test]
    public void SUBcc_AsCMP_GreaterSigned()
    {
        // 100 > 50 (signed)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 50);
        Execute(F3Reg(0, 0x14, 1, 3));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(0));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(0), "Positive result");
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0), "No borrow");
    }

    [Test]
    public void SUBcc_AsCMP_LessSigned()
    {
        // 50 < 100 (signed)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 50);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 100);
        Execute(F3Reg(0, 0x14, 1, 3));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1), "Negative result (50-100)");
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1), "Borrow (unsigned 50 < 100)");
    }

    [Test]
    public void SUBcc_AsCMP_NegativeValues()
    {
        // -1 (0xFFFFFFFF) vs -2 (0xFFFFFFFE): -1 > -2
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xFFFFFFFE);
        Execute(F3Reg(0, 0x14, 1, 3));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(0));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(0), "Result is positive (1)");
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(0), "No overflow");
    }

    // ── ORcc as TST (rs1=%g0) ───────────────────────────────────────

    [Test]
    public void ORcc_AsTST_Zero()
    {
        // TST is ORcc %g0, %reg, %g0: tests if reg is zero
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Reg(0, 0x12, 0, 1)); // ORcc %g0, %g1, %g0
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void ORcc_AsTST_Negative()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Reg(0, 0x12, 0, 1));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(0));
    }

    // ── ANDcc as BTST ───────────────────────────────────────────────

    [Test]
    public void ANDcc_AsBTST_BitSet()
    {
        // BTST is ANDcc %reg, mask, %g0: tests if bits are set
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF);
        Execute(F3Imm(0, 0x11, 1, 0x04)); // ANDcc %g1, 4, %g0
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(0), "Bit 2 is set");
    }

    [Test]
    public void ANDcc_AsBTST_BitClear()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFB); // bit 2 clear
        Execute(F3Imm(0, 0x11, 1, 0x04));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1), "Bit 2 is clear");
    }

    // ── UMUL edge cases ─────────────────────────────────────────────

    [Test]
    public void UMUL_MaxTimesMax()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xFFFFFFFF);
        Execute(F3Reg(2, 0x0A, 1, 3));
        // 0xFFFFFFFF * 0xFFFFFFFF = 0xFFFFFFFE00000001
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x00000001u), "Low word");
        Assert.That(_cpu.State.Y, Is.EqualTo(0xFFFFFFFEu), "High word (Y)");
    }

    [Test]
    public void SMUL_NegOneTimesNegOne()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF); // -1
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xFFFFFFFF); // -1
        Execute(F3Reg(2, 0x0B, 1, 3));
        // (-1) * (-1) = 1
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(1u));
        Assert.That(_cpu.State.Y, Is.EqualTo(0u));
    }

    // ── MULScc 32-step multiply validation ──────────────────────────

    [Test]
    public void MULScc_FullMultiply_3Times5()
    {
        // Perform 3 * 5 using 32 MULScc steps
        // Setup: Y = multiplier (5), g1 = multiplicand (3)
        // Clear ICC first
        _cpu.State.Y = 5;
        _cpu.State.ICC_N = 0;
        _cpu.State.ICC_Z = 0;
        _cpu.State.ICC_V = 0;
        _cpu.State.ICC_C = 0;
        RegisterAccess.SyncPSRFromICC(ref _cpu.State);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 3); // multiplicand
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0); // accumulator starts at 0

        // Execute 32 MULScc steps: MULScc %g2, %g1, %g2
        for (int i = 0; i < 32; i++)
        {
            _bus.WriteInstruction(_cpu.State.PC, F3Reg(2, 0x24, 2, 1));
            _cpu.ExecuteOne();
        }

        // MULScc produces a 64-bit result in g2:Y, but shifted left by 1.
        // A final right shift of the 64-bit value is needed to get the true product.
        // Per SPARC v8 manual: the extra bit comes from the N^V shift into bit 31.
        ulong rawProduct = ((ulong)RegisterAccess.ReadReg(ref _cpu.State, 2) << 32) | _cpu.State.Y;
        ulong product = rawProduct >> 1;
        Assert.That(product, Is.EqualTo(15UL), "3 * 5 should equal 15 (after final right shift)");
    }

    // ── UDIV saturation ─────────────────────────────────────────────

    [Test]
    public void UDIV_ExactDivision()
    {
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 10);
        Execute(F3Reg(2, 0x0E, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(10u));
    }

    [Test]
    public void UDIV_Remainder_Truncated()
    {
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 7);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 2);
        Execute(F3Reg(2, 0x0E, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(3u), "7/2 truncates to 3");
    }

    [Test]
    public void SDIV_NegativeDividend()
    {
        // -100 / 10 = -10
        // Y:rs1 must represent -100 as 64-bit signed
        _cpu.State.Y = 0xFFFFFFFF; // sign extension
        RegisterAccess.WriteReg(ref _cpu.State, 1, unchecked((uint)-100));
        RegisterAccess.WriteReg(ref _cpu.State, 3, 10);
        Execute(F3Reg(2, 0x0F, 1, 3));
        Assert.That((int)RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(-10));
    }

    // ── SRA sign extension ──────────────────────────────────────────

    [Test]
    public void SRA_NegativeValue_SignExtends()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000); // -2147483648
        Execute(F3Imm(2, 0x27, 1, 1)); // SRA %g1, 1, %g2
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xC0000000u),
            "SRA should sign-extend from the left");
    }

    [Test]
    public void SRA_PositiveValue_ZeroExtends()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x7FFFFFFF);
        Execute(F3Imm(2, 0x27, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x3FFFFFFFu));
    }

    [Test]
    public void SLL_ShiftBy0_NoChange()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xDEADBEEF);
        Execute(F3Imm(2, 0x25, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void SRL_ShiftBy31_KeepsOnlyMSB()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Imm(2, 0x26, 1, 31));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(1u));
    }

    // ── Shift count masking (only low 5 bits used) ──────────────────

    [Test]
    public void SLL_ShiftCountMaskedTo5Bits()
    {
        // Shift by 33 should be same as shift by 1 (33 & 0x1F = 1)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 1);
        Execute(F3Imm(2, 0x25, 1, 33));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(2u),
            "Shift count should be masked to 5 bits");
    }
}
