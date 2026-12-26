// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Comprehensive tests for SPARC logical instructions.
/// 12 instructions: AND, ANDcc, ANDN, ANDNcc, OR, ORcc, ORN, ORNcc, XOR, XORcc, XNOR, XNORcc.
///
/// For cc variants: C and V are always cleared. N = MSB of result. Z = (result == 0).
/// Reference: SPARC v8 manual Appendix B.
/// </summary>
[TestFixture]
public class LogicalFullTests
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

    #region AND (op3=0x01)

    [Test]
    public void AND_Register()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF00FF00);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x0F0F0F0F);
        Execute(F3Reg(3, 0x01, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x0F000F00u));
    }

    [Test]
    public void AND_Immediate()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(F3Imm(2, 0x01, 1, 0xFF));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x000000FFu));
    }

    [Test]
    public void AND_WithZero()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xDEADBEEF);
        Execute(F3Imm(2, 0x01, 1, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
    }

    [Test]
    public void AND_DisassemblyV8()
    {
        // Use rs1=%g3, rs2=%g4 to avoid synthetic match
        uint instr = F3Reg(5, 0x01, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("and %g3, %g4, %g5"));
    }

    #endregion

    #region ANDcc (op3=0x11)

    [Test]
    public void ANDcc_SetsZeroFlag()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF00FF00);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x00FF00FF);
        Execute(F3Reg(3, 0x11, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(0));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(0), "Logical ops always clear V");
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0), "Logical ops always clear C");
    }

    [Test]
    public void ANDcc_SetsNegativeFlag()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xFFFFFFFF);
        Execute(F3Reg(3, 0x11, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x80000000u));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(0));
    }

    [Test]
    public void ANDcc_ClearsVandC()
    {
        // Pre-set V and C, verify ANDcc clears them
        _cpu.State.ICC_V = 1;
        _cpu.State.ICC_C = 1;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xFFFFFFFF);
        Execute(F3Reg(3, 0x11, 1, 2));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(0));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0));
    }

    [Test]
    public void ANDcc_DisassemblyV8()
    {
        // ANDcc with rd!=0 and rs1!=0 to avoid btst synthetic
        uint instr = F3Reg(5, 0x11, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("andcc %g3, %g4, %g5"));
    }

    #endregion

    #region ANDN (op3=0x05)

    [Test]
    public void ANDN_Register()
    {
        // ANDN = rs1 AND NOT rs2 — clear bits
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x0000FF00);
        Execute(F3Reg(3, 0x05, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFFFF00FFu));
    }

    [Test]
    public void ANDN_Immediate()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(F3Imm(2, 0x05, 1, 0x0F));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFF0u));
    }

    [Test]
    public void ANDN_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x05, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("andn %g3, %g4, %g5"));
    }

    #endregion

    #region ANDNcc (op3=0x15)

    [Test]
    public void ANDNcc_SetsFlags()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x000000FF);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x000000FF);
        Execute(F3Reg(3, 0x15, 1, 2));
        // 0xFF AND NOT 0xFF = 0
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void ANDNcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x15, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("andncc %g3, %g4, %g5"));
    }

    #endregion

    #region OR (op3=0x02)

    [Test]
    public void OR_Register()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF000000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x000000FF);
        Execute(F3Reg(3, 0x02, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFF0000FFu));
    }

    [Test]
    public void OR_Immediate()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x12340000);
        Execute(F3Imm(2, 0x02, 1, 0x56));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x12340056u));
    }

    [Test]
    public void OR_DisassemblyV8_NonSynthetic()
    {
        // OR %g3, %g4, %g5 — rs1=3 (not 0), so not a synthetic mov
        uint instr = F3Reg(5, 0x02, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("or %g3, %g4, %g5"));
    }

    [Test]
    public void OR_Synthetic_Mov_Register()
    {
        // OR %g0, %g3, %g5 → synthetic "mov %g3, %g5"
        uint instr = F3Reg(5, 0x02, 0, 3);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("mov %g3, %g5"));
    }

    [Test]
    public void OR_Synthetic_Mov_Immediate()
    {
        // OR %g0, 42, %g5 → synthetic "mov 0x2A, %g5"
        uint instr = F3Imm(5, 0x02, 0, 42);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("mov 0x2A, %g5"));
    }

    [Test]
    public void OR_Synthetic_Clr()
    {
        // OR %g0, %g0, %g5 → synthetic "clr %g5"
        uint instr = F3Reg(5, 0x02, 0, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("clr %g5"));
    }

    #endregion

    #region ORcc (op3=0x12)

    [Test]
    public void ORcc_SetsZeroFlag()
    {
        Execute(F3Reg(3, 0x12, 0, 0)); // %g0 OR %g0 = 0
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void ORcc_SetsNegativeFlag()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Reg(3, 0x12, 1, 0));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
    }

    [Test]
    public void ORcc_Synthetic_Tst()
    {
        // ORcc %g0, %g3, %g0 → synthetic "tst %g3"
        uint instr = F3Reg(0, 0x12, 0, 3);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("tst %g3"));
    }

    [Test]
    public void ORcc_DisassemblyV8_NonSynthetic()
    {
        // ORcc %g3, %g4, %g5 — not synthetic (rd!=0, rs1!=0)
        uint instr = F3Reg(5, 0x12, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("orcc %g3, %g4, %g5"));
    }

    #endregion

    #region ORN (op3=0x06)

    [Test]
    public void ORN_Register()
    {
        // ORN = rs1 OR NOT rs2
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00000000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x0000FFFF);
        Execute(F3Reg(3, 0x06, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFFFF0000u));
    }

    [Test]
    public void ORN_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x06, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("orn %g3, %g4, %g5"));
    }

    #endregion

    #region ORNcc (op3=0x16)

    [Test]
    public void ORNcc_SetsFlags()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00000000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x00000000);
        Execute(F3Reg(3, 0x16, 1, 2));
        // 0 OR NOT 0 = 0xFFFFFFFF
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFFFFFFFFu));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(0));
    }

    [Test]
    public void ORNcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x16, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("orncc %g3, %g4, %g5"));
    }

    #endregion

    #region XOR (op3=0x03)

    [Test]
    public void XOR_Register()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF00FF00);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xFFFF0000);
        Execute(F3Reg(3, 0x03, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x00FFFF00u));
    }

    [Test]
    public void XOR_Immediate()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x000000FF);
        Execute(F3Imm(2, 0x03, 1, 0xFF));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
    }

    [Test]
    public void XOR_SelfXor_IsZero()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xDEADBEEF);
        Execute(F3Reg(2, 0x03, 1, 1)); // %g1 XOR %g1 = 0
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
    }

    [Test]
    public void XOR_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x03, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("xor %g3, %g4, %g5"));
    }

    #endregion

    #region XORcc (op3=0x13)

    [Test]
    public void XORcc_SetsZeroFlag()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x12345678);
        Execute(F3Reg(3, 0x13, 1, 1)); // XOR with self = 0
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void XORcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x13, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("xorcc %g3, %g4, %g5"));
    }

    #endregion

    #region XNOR (op3=0x07)

    [Test]
    public void XNOR_Register()
    {
        // XNOR = NOT(rs1 XOR rs2) = rs1 XNOR rs2
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF00FF00);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xFF00FF00);
        Execute(F3Reg(3, 0x07, 1, 2));
        // Same values → XOR=0 → XNOR=0xFFFFFFFF
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void XNOR_DifferentValues()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x00000000);
        Execute(F3Reg(3, 0x07, 1, 2));
        // All different → XOR=0xFFFFFFFF → XNOR=0x00000000
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0u));
    }

    [Test]
    public void XNOR_Synthetic_Not_SameReg()
    {
        // XNOR %g3, %g0, %g3 → synthetic "not %g3"
        uint instr = F3Reg(3, 0x07, 3, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("not %g3"));
    }

    [Test]
    public void XNOR_Synthetic_Not_DifferentRegs()
    {
        // XNOR %g3, %g0, %g5 → synthetic "not %g3, %g5"
        uint instr = F3Reg(5, 0x07, 3, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("not %g3, %g5"));
    }

    [Test]
    public void XNOR_DisassemblyV8_NonSynthetic()
    {
        // XNOR %g3, %g4, %g5 — rs2!=0, not synthetic
        uint instr = F3Reg(5, 0x07, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("xnor %g3, %g4, %g5"));
    }

    #endregion

    #region XNORcc (op3=0x17)

    [Test]
    public void XNORcc_SetsNegativeFlag()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x12345678);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x12345678);
        Execute(F3Reg(3, 0x17, 1, 2));
        // Same values → XNOR = 0xFFFFFFFF → N=1
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFFFFFFFFu));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
    }

    [Test]
    public void XNORcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x17, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("xnorcc %g3, %g4, %g5"));
    }

    #endregion

    #region g0-as-destination and negative immediate

    [Test]
    public void OR_WriteToG0_Discarded()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(F3Imm(0, 0x02, 1, 0xFF)); // OR %g1, 0xFF, %g0
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 0), Is.EqualTo(0u));
    }

    [Test]
    public void AND_DisassemblyV8_NegativeImmediate()
    {
        // AND %g3, -1, %g5 → simm13=-1 (0x1FFF = all ones in 13 bits)
        uint instr = F3Imm(5, 0x01, 3, -1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("and %g3, -0x1, %g5"));
    }

    #endregion

    #region v9 naming — logical ops have same names in v9

    [Test]
    public void AND_DisassemblyV9_SameName()
    {
        uint instr = F3Reg(5, 0x01, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("and %g3, %g4, %g5"));
    }

    [Test]
    public void ORcc_DisassemblyV9_SameName()
    {
        uint instr = F3Reg(5, 0x12, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("orcc %g3, %g4, %g5"));
    }

    [Test]
    public void XNORcc_DisassemblyV9_SameName()
    {
        uint instr = F3Reg(5, 0x17, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("xnorcc %g3, %g4, %g5"));
    }

    #endregion
}
