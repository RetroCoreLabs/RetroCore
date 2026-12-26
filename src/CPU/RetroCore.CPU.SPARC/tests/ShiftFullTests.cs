// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Comprehensive tests for SPARC shift instructions: SLL, SRL, SRA.
/// Each instruction tested for execution (register + immediate modes, edge cases)
/// and disassembly (v8 + v9 naming).
///
/// Encoding: op=10, rd, op3, rs1, i=0 rs2 | i=1 simm13
///   SLL: op3=0x25, SRL: op3=0x26, SRA: op3=0x27
///   Shift count is low 5 bits of operand2 (v8) or low 6 bits (v9 with x-bit).
///
/// Reference: SPARC v8 manual Section B.12 (Shift), SPARC v9 manual Appendix A.
/// </summary>
[TestFixture]
public class ShiftFullTests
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

    // Format 3 register mode: op(2)|rd(5)|op3(6)|rs1(5)|i=0(1)|unused(8)|rs2(5)
    private static uint F3Reg(int rd, int op3, int rs1, int rs2)
    {
        return (uint)((2 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | rs2);
    }

    // Format 3 immediate mode: op(2)|rd(5)|op3(6)|rs1(5)|i=1(1)|simm13(13)
    private static uint F3Imm(int rd, int op3, int rs1, int simm13)
    {
        return (uint)((2 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | (1 << 13) | (simm13 & 0x1FFF));
    }

    #region SLL — Shift Left Logical (op3=0x25)

    [Test]
    public void SLL_Register_BasicShift()
    {
        // SLL %g1, %g2, %g3  — shift 0x00000001 left by 4 = 0x00000010
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00000001);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 4);
        Execute(F3Reg(3, 0x25, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x00000010u));
    }

    [Test]
    public void SLL_Immediate_BasicShift()
    {
        // SLL %g1, 8, %g3  — shift 0xFF left by 8 = 0xFF00
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF);
        Execute(F3Imm(3, 0x25, 1, 8));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x0000FF00u));
    }

    [Test]
    public void SLL_ShiftByZero()
    {
        // SLL %g1, 0, %g2  — no shift
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xDEADBEEF);
        Execute(F3Imm(2, 0x25, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void SLL_ShiftBy31()
    {
        // SLL %g1, 31, %g2  — shift 1 left by 31 = 0x80000000
        RegisterAccess.WriteReg(ref _cpu.State, 1, 1);
        Execute(F3Imm(2, 0x25, 1, 31));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x80000000u));
    }

    [Test]
    public void SLL_ShiftCountMaskedTo5Bits()
    {
        // SLL with shift count 33 — masked to 33 & 0x1F = 1
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00000001);
        Execute(F3Imm(2, 0x25, 1, 33));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x00000002u));
    }

    [Test]
    public void SLL_HighBitsShiftedOut()
    {
        // SLL 0xFFFFFFFF << 16 = 0xFFFF0000 (high bits lost)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(F3Imm(2, 0x25, 1, 16));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFF0000u));
    }

    [Test]
    public void SLL_DisassemblyV8_Register()
    {
        // SLL %g1, %g2, %g3: op=10, rd=3, op3=100101, rs1=1, i=0, rs2=2
        uint instr = F3Reg(3, 0x25, 1, 2);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Is.EqualTo("sll %g1, %g2, %g3"));
    }

    [Test]
    public void SLL_DisassemblyV8_Immediate()
    {
        // SLL %g1, 8, %g3: op=10, rd=3, op3=100101, rs1=1, i=1, simm13=8
        uint instr = F3Imm(3, 0x25, 1, 8);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Is.EqualTo("sll %g1, 0x8, %g3"));
    }

    [Test]
    public void SLL_DisassemblyV9_SameName()
    {
        // v9 SLL has the same mnemonic as v8 (no rename)
        uint instr = F3Reg(3, 0x25, 1, 2);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030);
        Assert.That(result, Is.EqualTo("sll %g1, %g2, %g3"));
    }

    #endregion

    #region SRL — Shift Right Logical (op3=0x26)

    [Test]
    public void SRL_Register_BasicShift()
    {
        // SRL %g1, %g2, %g3  — shift 0x80000000 right by 4 = 0x08000000
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 4);
        Execute(F3Reg(3, 0x26, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x08000000u));
    }

    [Test]
    public void SRL_Immediate_BasicShift()
    {
        // SRL %g1, 16, %g2  — shift 0xFFFF0000 right by 16 = 0x0000FFFF
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFF0000);
        Execute(F3Imm(2, 0x26, 1, 16));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x0000FFFFu));
    }

    [Test]
    public void SRL_ShiftByZero()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xDEADBEEF);
        Execute(F3Imm(2, 0x26, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void SRL_ShiftBy31()
    {
        // SRL 0x80000000 >> 31 = 1 (logical: zero-fill)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Imm(2, 0x26, 1, 31));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(1u));
    }

    [Test]
    public void SRL_NoSignExtension()
    {
        // SRL is logical — negative value shifted right does NOT sign-extend
        // 0xFFFFFFFF >> 1 = 0x7FFFFFFF (not 0xFFFFFFFF)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(F3Imm(2, 0x26, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x7FFFFFFFu));
    }

    [Test]
    public void SRL_ShiftCountMaskedTo5Bits()
    {
        // shift count 32 → masked to 0, no shift
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x12345678);
        Execute(F3Imm(2, 0x26, 1, 32));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x12345678u));
    }

    [Test]
    public void SRL_DisassemblyV8_Register()
    {
        uint instr = F3Reg(3, 0x26, 1, 2);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Is.EqualTo("srl %g1, %g2, %g3"));
    }

    [Test]
    public void SRL_DisassemblyV8_Immediate()
    {
        uint instr = F3Imm(3, 0x26, 1, 16);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Is.EqualTo("srl %g1, 0x10, %g3"));
    }

    #endregion

    #region SRA — Shift Right Arithmetic (op3=0x27)

    [Test]
    public void SRA_Register_PositiveValue()
    {
        // SRA %g1, %g2, %g3  — shift positive value, zero-fill
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x7FFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 4);
        Execute(F3Reg(3, 0x27, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x07FFFFFFu));
    }

    [Test]
    public void SRA_Immediate_NegativeValue_SignExtends()
    {
        // SRA 0x80000000 >> 4 = 0xF8000000 (sign-extended)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Imm(2, 0x27, 1, 4));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xF8000000u));
    }

    [Test]
    public void SRA_ShiftByZero()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Imm(2, 0x27, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x80000000u));
    }

    [Test]
    public void SRA_ShiftBy31_NegativeBecomesAllOnes()
    {
        // SRA 0x80000000 >> 31 = 0xFFFFFFFF (sign bit propagates to all positions)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Imm(2, 0x27, 1, 31));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void SRA_ShiftBy31_PositiveBecomesZero()
    {
        // SRA 0x7FFFFFFF >> 31 = 0x00000000
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x7FFFFFFF);
        Execute(F3Imm(2, 0x27, 1, 31));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
    }

    [Test]
    public void SRA_AllOnes_RemainsAllOnes()
    {
        // SRA 0xFFFFFFFF >> any = 0xFFFFFFFF (sign extends -1)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(F3Imm(2, 0x27, 1, 16));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void SRA_ShiftCountMaskedTo5Bits()
    {
        // shift count 33 → masked to 1
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Imm(2, 0x27, 1, 33));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xC0000000u));
    }

    [Test]
    public void SRA_DisassemblyV8_Register()
    {
        uint instr = F3Reg(3, 0x27, 1, 2);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Is.EqualTo("sra %g1, %g2, %g3"));
    }

    [Test]
    public void SRA_DisassemblyV8_Immediate()
    {
        uint instr = F3Imm(3, 0x27, 1, 4);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Is.EqualTo("sra %g1, 0x4, %g3"));
    }

    [Test]
    public void SRA_DisassemblyV9_SameName()
    {
        // v9 SRA has the same mnemonic as v8
        uint instr = F3Reg(3, 0x27, 1, 2);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030);
        Assert.That(result, Is.EqualTo("sra %g1, %g2, %g3"));
    }

    #endregion

    #region Shifts do NOT set condition codes

    [Test]
    public void SLL_DoesNotSetConditionCodes()
    {
        // Shifts never modify ICC — verify flags unchanged
        _cpu.State.ICC_N = 0;
        _cpu.State.ICC_Z = 1; // set Z before
        _cpu.State.ICC_V = 0;
        _cpu.State.ICC_C = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(F3Imm(2, 0x25, 1, 1));
        // Z should remain 1 (unchanged)
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1), "SLL must not modify condition codes");
    }

    [Test]
    public void SRL_DoesNotSetConditionCodes()
    {
        _cpu.State.ICC_N = 1; // set N before
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00000001);
        Execute(F3Imm(2, 0x26, 1, 1)); // result is 0, but N should stay 1
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1), "SRL must not modify condition codes");
    }

    #endregion

    #region Write to %g0 is discarded

    [Test]
    public void SLL_WriteToG0_Discarded()
    {
        // SLL %g1, 4, %g0 — result discarded, g0 stays 0
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x12345678);
        Execute(F3Imm(0, 0x25, 1, 4));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 0), Is.EqualTo(0u));
    }

    #endregion

    #region PC advances correctly

    [Test]
    public void SLL_PCAdvancesBy4()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 1);
        Execute(F3Imm(2, 0x25, 1, 1));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    #endregion
}
