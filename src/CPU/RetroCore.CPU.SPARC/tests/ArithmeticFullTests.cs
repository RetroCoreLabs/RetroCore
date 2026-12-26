// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Comprehensive tests for SPARC arithmetic instructions:
/// ADD(0x00), ADDcc(0x10), ADDX(0x08), ADDXcc(0x18),
/// SUB(0x04), SUBcc(0x14), SUBX(0x0C), SUBXcc(0x1C),
/// TADDcc(0x20), TADDccTV(0x22), TSUBcc(0x21), TSUBccTV(0x23),
/// MULScc(0x24).
///
/// Reference: SPARC v8 manual Appendix B, Appendix F (condition code tables).
/// v9 renames: ADDX→ADDC, ADDXcc→ADDCcc, SUBX→SUBC, SUBXcc→SUBCcc.
/// </summary>
[TestFixture]
public class ArithmeticFullTests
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

    private static uint F3Reg(int rd, int op3, int rs1, int rs2)
    {
        return (uint)((2 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | rs2);
    }

    private static uint F3Imm(int rd, int op3, int rs1, int simm13)
    {
        return (uint)((2 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | (1 << 13) | (simm13 & 0x1FFF));
    }

    #region ADD (op3=0x00)

    [Test]
    public void ADD_Register()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 200);
        Execute(F3Reg(3, 0x00, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(300u));
    }

    [Test]
    public void ADD_Immediate()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(F3Imm(2, 0x00, 1, 42));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(142u));
    }

    [Test]
    public void ADD_NegativeImmediate()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(F3Imm(2, 0x00, 1, -10));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(90u));
    }

    [Test]
    public void ADD_Overflow_Wraps()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(F3Imm(2, 0x00, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(1u));
    }

    [Test]
    public void ADD_DoesNotSetFlags()
    {
        _cpu.State.ICC_Z = 1;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Imm(2, 0x00, 1, 5));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1), "ADD must not modify flags");
    }

    [Test]
    public void ADD_DisassemblyV8()
    {
        // Use rs1=%g3, rs2=%g4 to avoid synthetic mov (rs1=0)
        uint instr = F3Reg(5, 0x00, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("add %g3, %g4, %g5"));
    }

    [Test]
    public void ADD_Synthetic_Inc()
    {
        // ADD %g3, 1, %g3 → synthetic "inc %g3"
        uint instr = F3Imm(3, 0x00, 3, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("inc %g3"));
    }

    [Test]
    public void ADD_Synthetic_Mov()
    {
        // ADD %g0, %g3, %g5 → synthetic "mov %g3, %g5"
        uint instr = F3Reg(5, 0x00, 0, 3);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("mov %g3, %g5"));
    }

    #endregion

    #region ADDcc (op3=0x10)

    [Test]
    public void ADDcc_ZeroResult_SetsZ()
    {
        Execute(F3Imm(1, 0x10, 0, 0)); // 0+0=0
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(0));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(0));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0));
    }

    [Test]
    public void ADDcc_NegativeResult_SetsN()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Imm(2, 0x10, 1, -1)); // 0 + (-1) = 0xFFFFFFFF
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(0));
    }

    [Test]
    public void ADDcc_CarryOut_SetsC()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(F3Imm(2, 0x10, 1, 1)); // 0xFFFFFFFF + 1 = 0, carry=1
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void ADDcc_SignedOverflow_SetsV()
    {
        // 0x7FFFFFFF + 1 = 0x80000000 — positive overflow to negative
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x7FFFFFFF);
        Execute(F3Imm(2, 0x10, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x80000000u));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
    }

    [Test]
    public void ADDcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x10, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("addcc %g3, %g4, %g5"));
    }

    #endregion

    #region ADDX (op3=0x08) — v8 name, v9=ADDC

    [Test]
    public void ADDX_WithCarryClear()
    {
        _cpu.State.ICC_C = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 10);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 20);
        Execute(F3Reg(3, 0x08, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(30u));
    }

    [Test]
    public void ADDX_WithCarrySet()
    {
        _cpu.State.ICC_C = 1;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 10);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 20);
        Execute(F3Reg(3, 0x08, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(31u));
    }

    [Test]
    public void ADDX_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x08, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("addx %g3, %g4, %g5"));
    }

    [Test]
    public void ADDX_DisassemblyV9_Renamed_ADDC()
    {
        uint instr = F3Reg(5, 0x08, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("addc %g3, %g4, %g5"));
    }

    #endregion

    #region ADDXcc (op3=0x18) — v8 name, v9=ADDCcc

    [Test]
    public void ADDXcc_CarryPropagation()
    {
        _cpu.State.ICC_C = 1;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(F3Reg(3, 0x18, 1, 2));
        // 0xFFFFFFFF + 0 + 1 = 0, carry=1
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void ADDXcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x18, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("addxcc %g3, %g4, %g5"));
    }

    [Test]
    public void ADDXcc_DisassemblyV9_Renamed_ADDCcc()
    {
        uint instr = F3Reg(5, 0x18, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("addccc %g3, %g4, %g5"));
    }

    #endregion

    #region SUB (op3=0x04)

    [Test]
    public void SUB_Register()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 200);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 100);
        Execute(F3Reg(3, 0x04, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(100u));
    }

    [Test]
    public void SUB_Immediate()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(F3Imm(2, 0x04, 1, 30));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(70u));
    }

    [Test]
    public void SUB_Underflow_Wraps()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Imm(2, 0x04, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void SUB_Synthetic_Neg_SameReg()
    {
        // SUB %g0, %g3, %g3 → synthetic "neg %g3"
        uint instr = F3Reg(3, 0x04, 0, 3);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("neg %g3"));
    }

    [Test]
    public void SUB_Synthetic_Dec()
    {
        // SUB %g3, 1, %g3 → synthetic "dec %g3"
        uint instr = F3Imm(3, 0x04, 3, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("dec %g3"));
    }

    [Test]
    public void SUB_DisassemblyV8_NonSynthetic()
    {
        // SUB %g3, %g4, %g5 — not synthetic (rs1!=0, not dec)
        uint instr = F3Reg(5, 0x04, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("sub %g3, %g4, %g5"));
    }

    #endregion

    #region SUBcc (op3=0x14)

    [Test]
    public void SUBcc_Equal_SetsZ()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 42);
        Execute(F3Imm(2, 0x14, 1, 42));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void SUBcc_Borrow_SetsC()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Imm(2, 0x14, 1, 1));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1), "Borrow sets C");
    }

    [Test]
    public void SUBcc_SignedOverflow_SetsV()
    {
        // 0x80000000 - 1 = 0x7FFFFFFF — negative underflow to positive
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Imm(2, 0x14, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x7FFFFFFFu));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(1));
    }

    [Test]
    public void SUBcc_Synthetic_Cmp()
    {
        // SUBcc %g3, %g4, %g0 → synthetic "cmp %g3, %g4"
        uint instr = F3Reg(0, 0x14, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("cmp %g3, %g4"));
    }

    [Test]
    public void SUBcc_DisassemblyV8_NonSynthetic()
    {
        // SUBcc %g3, %g4, %g5 — rd!=0 so not cmp
        uint instr = F3Reg(5, 0x14, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("subcc %g3, %g4, %g5"));
    }

    #endregion

    #region SUBX (op3=0x0C) — v8 name, v9=SUBC

    [Test]
    public void SUBX_WithBorrowClear()
    {
        _cpu.State.ICC_C = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 30);
        Execute(F3Reg(3, 0x0C, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(70u));
    }

    [Test]
    public void SUBX_WithBorrowSet()
    {
        _cpu.State.ICC_C = 1;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 30);
        Execute(F3Reg(3, 0x0C, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(69u));
    }

    [Test]
    public void SUBX_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x0C, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("subx %g3, %g4, %g5"));
    }

    [Test]
    public void SUBX_DisassemblyV9_Renamed_SUBC()
    {
        uint instr = F3Reg(5, 0x0C, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("subc %g3, %g4, %g5"));
    }

    #endregion

    #region SUBXcc (op3=0x1C) — v8 name, v9=SUBCcc

    [Test]
    public void SUBXcc_ZeroResult()
    {
        _cpu.State.ICC_C = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 42);
        Execute(F3Imm(2, 0x1C, 1, 42));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void SUBXcc_BorrowWithCarryIn()
    {
        _cpu.State.ICC_C = 1;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0);
        Execute(F3Reg(3, 0x1C, 1, 2));
        // 0 - 0 - 1 = 0xFFFFFFFF, borrow=1
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFFFFFFFFu));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
    }

    [Test]
    public void SUBXcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x1C, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("subxcc %g3, %g4, %g5"));
    }

    [Test]
    public void SUBXcc_DisassemblyV9_Renamed_SUBCcc()
    {
        uint instr = F3Reg(5, 0x1C, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("subccc %g3, %g4, %g5"));
    }

    #endregion

    #region TADDcc (op3=0x20)

    [Test]
    public void TADDcc_NoTagBits_NormalAdd()
    {
        // Both operands have tag bits = 00 → no tagged overflow
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(F3Imm(2, 0x20, 1, 200));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(300u));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(0));
    }

    [Test]
    public void TADDcc_TagBitsSet_SetsV()
    {
        // src1 has tag bit set (low 2 bits != 0) → tagged overflow
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00000001); // tag bit = 01
        Execute(F3Imm(2, 0x20, 1, 0));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(1), "Tag bits set → V=1");
    }

    [Test]
    public void TADDcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x20, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("taddcc %g3, %g4, %g5"));
    }

    #endregion

    #region TADDccTV (op3=0x22) — trap on tagged overflow

    [Test]
    public void TADDccTV_NoOverflow_Succeeds()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(F3Imm(2, 0x22, 1, 200));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(300u));
    }

    [Test]
    public void TADDccTV_TagOverflow_Traps()
    {
        _cpu.State.TBR = 0xFF000000;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00000003); // tag bits set
        Execute(F3Imm(2, 0x22, 1, 0));
        // Should trap — PC should jump to TBR + TT_TAG_OVERFLOW*16
        // TT_TAG_OVERFLOW = 0x0A
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF0000A0u));
    }

    [Test]
    public void TADDccTV_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x22, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("taddcctv %g3, %g4, %g5"));
    }

    #endregion

    #region TSUBcc (op3=0x21)

    [Test]
    public void TSUBcc_NoTagBits_NormalSub()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 300);
        Execute(F3Imm(2, 0x21, 1, 100));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(200u));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(0));
    }

    [Test]
    public void TSUBcc_TagBitsSet_SetsV()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00000002); // tag bit set
        Execute(F3Imm(2, 0x21, 1, 0));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(1));
    }

    [Test]
    public void TSUBcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x21, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("tsubcc %g3, %g4, %g5"));
    }

    #endregion

    #region TSUBccTV (op3=0x23)

    [Test]
    public void TSUBccTV_NoOverflow_Succeeds()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 300);
        Execute(F3Imm(2, 0x23, 1, 100));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(200u));
    }

    [Test]
    public void TSUBccTV_TagOverflow_Traps()
    {
        _cpu.State.TBR = 0xFF000000;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00000003); // tag bits set
        Execute(F3Imm(2, 0x23, 1, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF0000A0u));
    }

    [Test]
    public void TSUBccTV_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x23, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("tsubcctv %g3, %g4, %g5"));
    }

    #endregion

    #region MULScc (op3=0x24)

    [Test]
    public void MULScc_BasicStep()
    {
        // MULScc: multiply step using Y register
        // Set up: src1=0x0000000A, Y[0]=1 (so src2 is added)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x0000000A);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x00000003);
        _cpu.State.Y = 0x00000001; // Y[0]=1
        _cpu.State.ICC_N = 0;
        _cpu.State.ICC_V = 0;

        Execute(F3Reg(3, 0x24, 1, 2));

        // shifted = (0xA >> 1) | ((N^V) << 31) = 5 | 0 = 5
        // Y[0]=1, so addend = src2 = 3
        // result = 5 + 3 = 8
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(8u));
        // Y shifted: (1 >> 1) | (src1[0] << 31) = 0 | (0 << 31) = 0
        Assert.That(_cpu.State.Y, Is.EqualTo(0u));
    }

    [Test]
    public void MULScc_YBitZero_AddsZero()
    {
        // When Y[0]=0, the addend is 0 instead of src2
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x0000000A);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x00000003);
        _cpu.State.Y = 0x00000000; // Y[0]=0
        _cpu.State.ICC_N = 0;
        _cpu.State.ICC_V = 0;

        Execute(F3Reg(3, 0x24, 1, 2));

        // shifted = 5, addend = 0 (Y[0]=0), result = 5
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(5u));
    }

    [Test]
    public void MULScc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x24, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("mulscc %g3, %g4, %g5"));
    }

    #endregion

    #region g0-as-destination — writes discarded

    [Test]
    public void ADD_WriteToG0_Discarded()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(F3Imm(0, 0x00, 1, 42)); // ADD %g1, 42, %g0
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 0), Is.EqualTo(0u));
    }

    [Test]
    public void SUB_WriteToG0_Discarded()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(F3Imm(0, 0x04, 1, 30)); // SUB %g1, 30, %g0
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 0), Is.EqualTo(0u));
    }

    #endregion

    #region Negative immediate disassembly

    [Test]
    public void ADD_DisassemblyV8_NegativeImmediate()
    {
        // ADD %g3, -10, %g5
        uint instr = F3Imm(5, 0x00, 3, -10);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("add %g3, -0xA, %g5"));
    }

    [Test]
    public void SUB_DisassemblyV8_NegativeImmediate()
    {
        uint instr = F3Imm(5, 0x04, 3, -1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("sub %g3, -0x1, %g5"));
    }

    #endregion

    #region All v9 renamed instructions — verify v9 disassembly

    [Test]
    public void ADD_DisassemblyV9_SameName()
    {
        uint instr = F3Reg(5, 0x00, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("add %g3, %g4, %g5"));
    }

    [Test]
    public void SUB_DisassemblyV9_SameName()
    {
        uint instr = F3Reg(5, 0x04, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("sub %g3, %g4, %g5"));
    }

    [Test]
    public void ADDcc_DisassemblyV9_SameName()
    {
        uint instr = F3Reg(5, 0x10, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("addcc %g3, %g4, %g5"));
    }

    [Test]
    public void SUBcc_DisassemblyV9_SameName()
    {
        uint instr = F3Reg(5, 0x14, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("subcc %g3, %g4, %g5"));
    }

    #endregion
}
