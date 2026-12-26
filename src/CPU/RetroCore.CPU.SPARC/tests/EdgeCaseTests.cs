// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Edge case tests found during code audit. Tests boundary conditions,
/// overflow/underflow, and corner cases that could hide bugs.
/// </summary>
[TestFixture]
public class EdgeCaseTests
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
        _cpu.State.PSR |= CpuState.PSR_ET;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    private static uint EncodeF3Imm(int op, int rd, int op3, int rs1, int simm13)
    {
        return (uint)(((uint)op << 30) | ((uint)rd << 25) | ((uint)op3 << 19)
            | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFF));
    }

    private static uint EncodeF3Reg(int op, int rd, int op3, int rs1, int rs2)
    {
        return (uint)(((uint)op << 30) | ((uint)rd << 25) | ((uint)op3 << 19)
            | ((uint)rs1 << 14) | (uint)rs2);
    }

    // ── ADDcc overflow detection ────────────────────────────────────

    [Test]
    public void ADDcc_OverflowPositive()
    {
        // 0x7FFFFFFF + 1 = 0x80000000 -> signed overflow
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x7FFFFFFF);
        Execute(EncodeF3Imm(2, 2, 0x10, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x80000000u));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(1), "Overflow should be set");
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1), "Result is negative");
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0), "No unsigned carry");
    }

    [Test]
    public void ADDcc_OverflowNegative()
    {
        // 0x80000000 + 0x80000000 = 0 -> signed overflow + carry
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0x80000000);
        Execute(EncodeF3Reg(2, 2, 0x10, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(1), "Overflow should be set");
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1), "Result is zero");
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1), "Unsigned carry");
    }

    // ── SUBcc borrow detection ──────────────────────────────────────

    [Test]
    public void SUBcc_OverflowPositive()
    {
        // 0x7FFFFFFF - (-1) = 0x80000000 -> signed overflow
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x7FFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xFFFFFFFF);
        Execute(EncodeF3Reg(2, 2, 0x14, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x80000000u));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(1));
    }

    [Test]
    public void SUBcc_NoBorrow()
    {
        // 100 - 50 = 50 -> no borrow
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 50);
        Execute(EncodeF3Reg(2, 2, 0x14, 1, 3));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0));
    }

    // ── SUBXcc with borrow overflow ─────────────────────────────────

    [Test]
    public void SUBXcc_BorrowWithMaxSrc2()
    {
        // src1=0, src2=0xFFFFFFFF, carry=1 -> 0 - 0xFFFFFFFF - 1 = 0
        // src2+carry = 0x100000000 (overflows 32 bits!)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xFFFFFFFF);
        _cpu.State.ICC_C = 1;
        RegisterAccess.SyncPSRFromICC(ref _cpu.State);

        Execute(EncodeF3Reg(2, 2, 0x1C, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1), "Result is zero");
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1), "Borrow occurred");
    }

    [Test]
    public void SUBXcc_NoBorrow()
    {
        // 100 - 50 - 0(carry) = 50
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 50);
        _cpu.State.ICC_C = 0;
        RegisterAccess.SyncPSRFromICC(ref _cpu.State);

        Execute(EncodeF3Reg(2, 2, 0x1C, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(50u));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0));
    }

    [Test]
    public void SUBXcc_BorrowWithCarryIn()
    {
        // 10 - 5 - 1(carry) = 4
        RegisterAccess.WriteReg(ref _cpu.State, 1, 10);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 5);
        _cpu.State.ICC_C = 1;
        RegisterAccess.SyncPSRFromICC(ref _cpu.State);

        Execute(EncodeF3Reg(2, 2, 0x1C, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(4u));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0), "No borrow");
    }

    // ── ADDXcc with carry overflow ──────────────────────────────────

    [Test]
    public void ADDXcc_CarryPropagation()
    {
        // 0xFFFFFFFF + 0 + 1(carry) = 0 with carry out
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0);
        _cpu.State.ICC_C = 1;
        RegisterAccess.SyncPSRFromICC(ref _cpu.State);

        Execute(EncodeF3Reg(2, 2, 0x18, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1), "Carry should propagate");
    }

    // ── Simm13 negative immediates ──────────────────────────────────

    [Test]
    public void ADD_NegativeImmediate()
    {
        // ADD %g1, -1, %g2 (simm13 = -1 = 0x1FFF sign extended)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(EncodeF3Imm(2, 2, 0x00, 1, -1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(99u));
    }

    [Test]
    public void ADD_MinNegativeImmediate()
    {
        // ADD %g1, -4096, %g2 (minimum simm13 = 0x1000 sign-extended)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 8192);
        Execute(EncodeF3Imm(2, 2, 0x00, 1, -4096));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(4096u));
    }

    // ── CALL backward ───────────────────────────────────────────────

    [Test]
    public void CALL_BackwardDisplacement()
    {
        // CALL to PC - 8 (backward): disp30 = -2 (words)
        // -2 in 30 bits = 0x3FFFFFFE, shifted left 2 = 0xFFFFFFF8
        // target = 0x1000 + 0xFFFFFFF8 = 0x0FF8 (wraps)
        uint callInstr = (1u << 30) | 0x3FFFFFFEu;
        Execute(callInstr);

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 15), Is.EqualTo(0x1000u)); // o7 = old PC
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x0FF8u)); // Backward target
    }

    // ── G0 as destination ───────────────────────────────────────────

    [Test]
    public void ADD_ToG0_Discarded()
    {
        // ADD %g1, 42, %g0 - result discarded
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(EncodeF3Imm(2, 0, 0x00, 1, 42));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 0), Is.EqualTo(0u)); // g0 still 0
    }

    // ── WRPSR changes CWP ───────────────────────────────────────────

    [Test]
    public void WRPSR_ChangesCWPAndUpdatesWindowBase()
    {
        // WRPSR %g1, 0, %psr with g1 having CWP=3
        uint newPSR = CpuState.PSR_S | CpuState.PSR_ET | 3; // Supervisor + traps enabled + CWP=3
        RegisterAccess.WriteReg(ref _cpu.State, 1, newPSR);

        // WRPSR: op=10, rd=0(unused), op3=110001, rs1=1, i=1, simm13=0
        Execute((2u << 30) | (0u << 25) | (0x31u << 19) | (1u << 14) | (1u << 13));

        Assert.That(_cpu.State.CWP, Is.EqualTo(3));
        Assert.That((_cpu.State.PSR & CpuState.PSR_S), Is.Not.EqualTo(0u));
    }

    // ── Division by zero ────────────────────────────────────────────

    [Test]
    public void UDIV_DivisionByZero_Traps()
    {
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0); // Divisor = 0

        Execute(EncodeF3Reg(2, 3, 0x0E, 1, 2));

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x2A)); // division_by_zero
    }

    [Test]
    public void SDIV_DivisionByZero_Traps()
    {
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);

        Execute(EncodeF3Reg(2, 3, 0x0F, 1, 2));

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x2A));
    }

    // ── LDD odd rd ──────────────────────────────────────────────────

    [Test]
    public void LDD_OddRd_MaskedToEven()
    {
        _bus.WriteMemory32(0x2000, 0x11111111);
        _bus.WriteMemory32(0x2004, 0x22222222);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // LDD [%g1], %g3 (rd=3, odd - should be masked to 2)
        Execute((3u << 30) | (3u << 25) | (0x03u << 19) | (1u << 14) | (1u << 13));

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x11111111u));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x22222222u));
    }

    // ── Alignment traps ─────────────────────────────────────────────

    [Test]
    public void LD_Misaligned_Traps()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2001); // Not word-aligned

        // LD [%g1], %g2
        Execute((3u << 30) | (2u << 25) | (0x00u << 19) | (1u << 14) | (1u << 13));

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x07)); // mem_address_not_aligned
    }

    [Test]
    public void LDUH_OddAddress_Traps()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2001); // Not halfword-aligned

        // LDUH [%g1], %g2
        Execute((3u << 30) | (2u << 25) | (0x02u << 19) | (1u << 14) | (1u << 13));

        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x07));
    }

    // ── Window edge: max CWP ────────────────────────────────────────

    [Test]
    public void SAVE_AtMaxCWP_WrapsToZero()
    {
        // CY7C601 has 8 windows (CWP 0-7)
        _cpu.State.CWP = 0;
        _cpu.State.WIM = 0;
        RegisterAccess.UpdateWindowBase(ref _cpu.State);

        Execute(0x81E00000); // SAVE

        // CWP should wrap: (0 - 1 + 8) % 8 = 7
        Assert.That(_cpu.State.CWP, Is.EqualTo(7));
    }

    [Test]
    public void RESTORE_AtMaxCWP_WrapsToZero()
    {
        _cpu.State.CWP = 7;
        _cpu.State.WIM = 0;
        RegisterAccess.UpdateWindowBase(ref _cpu.State);

        Execute(0x81E80000); // RESTORE

        // CWP should wrap: (7 + 1) % 8 = 0
        Assert.That(_cpu.State.CWP, Is.EqualTo(0));
    }

    // ── Condition code: all conditions ───────────────────────────────

    [Test]
    public void EvaluateICC_AllConditions_WithNZVC_0000()
    {
        _cpu.State.ICC_N = 0; _cpu.State.ICC_Z = 0; _cpu.State.ICC_V = 0; _cpu.State.ICC_C = 0;
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_N), Is.False);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_A), Is.True);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_E), Is.False);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_NE), Is.True);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_G), Is.True);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_GE), Is.True);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_L), Is.False);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_LE), Is.False);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_GU), Is.True);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_LEU), Is.False);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_CC), Is.True);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_CS), Is.False);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_POS), Is.True);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_NEG), Is.False);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_VC), Is.True);
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_VS), Is.False);
    }

    [Test]
    public void EvaluateICC_AllConditions_WithNZVC_1010()
    {
        // N=1, Z=0, V=1, C=0 => N^V=0
        _cpu.State.ICC_N = 1; _cpu.State.ICC_Z = 0; _cpu.State.ICC_V = 1; _cpu.State.ICC_C = 0;
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_L), Is.False, "N^V=0 => not less");
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_GE), Is.True, "~(N^V)=1 => GE");
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_NEG), Is.True, "N=1");
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_VS), Is.True, "V=1");
    }

    [Test]
    public void EvaluateICC_AllConditions_WithNZVC_0101()
    {
        // N=0, Z=1, V=0, C=1
        _cpu.State.ICC_N = 0; _cpu.State.ICC_Z = 1; _cpu.State.ICC_V = 0; _cpu.State.ICC_C = 1;
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_E), Is.True, "Z=1");
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_CS), Is.True, "C=1");
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_LE), Is.True, "Z=1 => LE");
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_LEU), Is.True, "C=1|Z=1 => LEU");
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_G), Is.False, "Z=1 => not G");
        Assert.That(ConditionCodes.EvaluateICC(ref _cpu.State, ConditionCodes.COND_GU), Is.False, "C=1 => not GU");
    }

    // ── Simm13 boundary values ──────────────────────────────────────

    [Test]
    public void Simm13_MaxPositive()
    {
        // simm13 = 4095 (0x0FFF, max positive 13-bit signed)
        Assert.That(FieldExtract.Simm13(0x0FFF), Is.EqualTo(4095));
    }

    [Test]
    public void Simm13_MinNegative()
    {
        // simm13 = -4096 (0x1000, min negative 13-bit signed)
        Assert.That(FieldExtract.Simm13(0x1000), Is.EqualTo(-4096));
    }

    [Test]
    public void Simm13_MinusOne()
    {
        // simm13 = -1 (0x1FFF)
        Assert.That(FieldExtract.Simm13(0x1FFF), Is.EqualTo(-1));
    }

    // ── OR %g0, imm, %rd = MOV synthetic instruction ────────────────

    [Test]
    public void MOV_Synthetic_ORG0Imm()
    {
        // OR %g0, 42, %g1 => %g1 = 42 (common "mov" pseudo-instruction)
        Execute(EncodeF3Imm(2, 1, 0x02, 0, 42));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(42u));
    }
}
