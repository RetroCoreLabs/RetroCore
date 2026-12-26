// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Comprehensive tests for SPARC multiply and divide instructions.
/// v8: UMUL(0x0A), UMULcc(0x1A), SMUL(0x0B), SMULcc(0x1B),
///     UDIV(0x0E), UDIVcc(0x1E), SDIV(0x0F), SDIVcc(0x1F).
/// v9: MULX(0x09), UDIVX(0x0D), SDIVX(0x2D).
///
/// v8 multiply: 32x32 → 64-bit result in Y:rd.
/// v8 divide: Y:rs1 / rs2 → rd (quotient, saturated to 32 bits).
/// v9 multiply/divide: 64-bit operands, no Y register.
///
/// Reference: SPARC v8 manual Section B.18-B.21, SPARC v9 manual Appendix A.
/// </summary>
[TestFixture]
public class MultiplyDivideFullTests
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

    #region UMUL (op3=0x0A) — Unsigned 32x32→64

    [Test]
    public void UMUL_Basic()
    {
        // 100 * 200 = 20000 — fits in low 32 bits, Y=0
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 200);
        Execute(F3Reg(3, 0x0A, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(20000u));
        Assert.That(_cpu.State.Y, Is.EqualTo(0u));
    }

    [Test]
    public void UMUL_LargeResult_YRegister()
    {
        // 0x80000000 * 2 = 0x100000000 → Y=1, rd=0
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Imm(2, 0x0A, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.Y, Is.EqualTo(1u));
    }

    [Test]
    public void UMUL_MaxValues()
    {
        // 0xFFFFFFFF * 0xFFFFFFFF = 0xFFFFFFFE00000001
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xFFFFFFFF);
        Execute(F3Reg(3, 0x0A, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x00000001u));
        Assert.That(_cpu.State.Y, Is.EqualTo(0xFFFFFFFEu));
    }

    [Test]
    public void UMUL_Immediate()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 1000);
        Execute(F3Imm(2, 0x0A, 1, 7));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(7000u));
    }

    [Test]
    public void UMUL_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x0A, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("umul %g3, %g4, %g5"));
    }

    #endregion

    #region UMULcc (op3=0x1A)

    [Test]
    public void UMULcc_ZeroResult_SetsZ()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Imm(2, 0x1A, 1, 42));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void UMULcc_NegativeResult_SetsN()
    {
        // Result low word has MSB set
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        Execute(F3Imm(2, 0x1A, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x80000000u));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
    }

    [Test]
    public void UMULcc_VandC_AlwaysClear()
    {
        // UMULcc uses SetICCLogical which always clears V and C
        _cpu.State.ICC_V = 1;
        _cpu.State.ICC_C = 1;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 5);
        Execute(F3Imm(2, 0x1A, 1, 3));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(0));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0));
    }

    [Test]
    public void UMULcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x1A, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("umulcc %g3, %g4, %g5"));
    }

    #endregion

    #region SMUL (op3=0x0B) — Signed 32x32→64

    [Test]
    public void SMUL_PositiveTimesPositive()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 200);
        Execute(F3Reg(3, 0x0B, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(20000u));
        Assert.That(_cpu.State.Y, Is.EqualTo(0u));
    }

    [Test]
    public void SMUL_NegativeTimesPositive()
    {
        // -1 * 5 = -5 → Y=0xFFFFFFFF (sign extended), rd=0xFFFFFFFB
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF); // -1
        Execute(F3Imm(2, 0x0B, 1, 5));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFBu)); // -5 low
        Assert.That(_cpu.State.Y, Is.EqualTo(0xFFFFFFFFu)); // -5 high
    }

    [Test]
    public void SMUL_NegativeTimesNegative()
    {
        // -2 * -3 = 6
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFE); // -2
        Execute(F3Imm(2, 0x0B, 1, -3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(6u));
        Assert.That(_cpu.State.Y, Is.EqualTo(0u));
    }

    [Test]
    public void SMUL_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x0B, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("smul %g3, %g4, %g5"));
    }

    #endregion

    #region SMULcc (op3=0x1B)

    [Test]
    public void SMULcc_SetsFlags()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF); // -1
        Execute(F3Imm(2, 0x1B, 1, 1)); // -1 * 1 = -1
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFFu));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
    }

    [Test]
    public void SMULcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x1B, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("smulcc %g3, %g4, %g5"));
    }

    #endregion

    #region UDIV (op3=0x0E) — Unsigned Y:rs1 / rs2

    [Test]
    public void UDIV_Basic()
    {
        // Y:rs1 = 0x00000000:0x00001000 = 4096, / 4 = 1024
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x00001000);
        Execute(F3Imm(2, 0x0E, 1, 4));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(1024u));
    }

    [Test]
    public void UDIV_LargeDividend()
    {
        // Y:rs1 = 0x00000001:0x00000000 = 0x100000000, / 2 = 0x80000000
        _cpu.State.Y = 1;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Imm(2, 0x0E, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x80000000u));
    }

    [Test]
    public void UDIV_Saturates()
    {
        // Very large dividend / 1 → saturates to 0xFFFFFFFF
        _cpu.State.Y = 0x00000002;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Imm(2, 0x0E, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void UDIV_DivideByZero_Traps()
    {
        _cpu.State.TBR = 0xFF000000;
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(F3Imm(2, 0x0E, 1, 0));
        // TT_DIVISION_BY_ZERO = 0x2A → PC = TBR + 0x2A*16 = 0xFF0002A0
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF0002A0u));
    }

    [Test]
    public void UDIV_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x0E, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("udiv %g3, %g4, %g5"));
    }

    #endregion

    #region UDIVcc (op3=0x1E)

    [Test]
    public void UDIVcc_SetsFlags()
    {
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Imm(2, 0x1E, 1, 1)); // 0/1=0
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(0), "UDIV always clears C");
    }

    [Test]
    public void UDIVcc_Overflow_SetsV()
    {
        // Large dividend saturates → V=1
        _cpu.State.Y = 0x00000002;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Imm(2, 0x1E, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFFu));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(1));
    }

    [Test]
    public void UDIVcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x1E, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("udivcc %g3, %g4, %g5"));
    }

    #endregion

    #region SDIV (op3=0x0F) — Signed Y:rs1 / rs2

    [Test]
    public void SDIV_PositiveDivision()
    {
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(F3Imm(2, 0x0F, 1, 10));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(10u));
    }

    [Test]
    public void SDIV_NegativeDividend()
    {
        // Y:rs1 = 0xFFFFFFFF:0xFFFFFFFC = -4 (64-bit signed), / 2 = -2
        _cpu.State.Y = 0xFFFFFFFF;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFC);
        Execute(F3Imm(2, 0x0F, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFEu)); // -2
    }

    [Test]
    public void SDIV_SaturatesPositive()
    {
        // Large positive / 1 → saturates to 0x7FFFFFFF
        _cpu.State.Y = 0x00000001;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(F3Imm(2, 0x0F, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x7FFFFFFFu));
    }

    [Test]
    public void SDIV_DivideByZero_Traps()
    {
        _cpu.State.TBR = 0xFF000000;
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(F3Imm(2, 0x0F, 1, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF0002A0u));
    }

    [Test]
    public void SDIV_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x0F, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("sdiv %g3, %g4, %g5"));
    }

    #endregion

    #region SDIVcc (op3=0x1F)

    [Test]
    public void SDIVcc_SetsFlags()
    {
        _cpu.State.Y = 0xFFFFFFFF;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFF6); // -10 in 64-bit
        Execute(F3Imm(2, 0x1F, 1, 5));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFEu)); // -2
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
    }

    [Test]
    public void SDIVcc_DisassemblyV8()
    {
        uint instr = F3Reg(5, 0x1F, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("sdivcc %g3, %g4, %g5"));
    }

    #endregion

    private SPARCCpu CreateV9Cpu()
    {
        var cpu9 = new SPARCCpu(_bus, CpuLevel.STP1030);
        cpu9.State.PC = 0x1000;
        cpu9.State.NPC = 0x1004;
        cpu9.State.PSTATE |= CpuState.PSTATE_PEF;
        return cpu9;
    }

    #region v9 MULX (op3=0x09) — 64-bit multiply, no Y register

    [Test]
    public void MULX_SmallValues()
    {
        var cpu9 = CreateV9Cpu();
        RegisterAccess.WriteReg64(ref cpu9.State, 1, 7);
        RegisterAccess.WriteReg64(ref cpu9.State, 2, 6);
        _bus.WriteInstruction(0x1000, F3Reg(3, 0x09, 1, 2));
        cpu9.ExecuteOne();

        Assert.That(RegisterAccess.ReadReg64(ref cpu9.State, 3), Is.EqualTo(42UL));
    }

    [Test]
    public void MULX_DisassemblyV9()
    {
        uint instr = F3Reg(5, 0x09, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("mulx %g3, %g4, %g5"));
    }

    [Test]
    public void MULX_DisassemblyV8_IsIllegal()
    {
        // op3=0x09 is null in v8 ALU table → .word
        uint instr = F3Reg(5, 0x09, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Does.StartWith(".word"));
    }

    #endregion

    #region v9 UDIVX (op3=0x0D) — Unsigned 64-bit divide

    [Test]
    public void UDIVX_Basic()
    {
        var cpu9 = CreateV9Cpu();
        RegisterAccess.WriteReg64(ref cpu9.State, 1, 100);
        RegisterAccess.WriteReg64(ref cpu9.State, 2, 10);
        _bus.WriteInstruction(0x1000, F3Reg(3, 0x0D, 1, 2));
        cpu9.ExecuteOne();

        Assert.That(RegisterAccess.ReadReg64(ref cpu9.State, 3), Is.EqualTo(10UL));
    }

    [Test]
    public void UDIVX_DivideByZero_Traps()
    {
        var cpu9 = CreateV9Cpu();
        cpu9.State.TBA64 = 0x00040000;
        RegisterAccess.WriteReg64(ref cpu9.State, 1, 100);
        _bus.WriteInstruction(0x1000, F3Imm(2, 0x0D, 1, 0));
        cpu9.ExecuteOne();

        Assert.That(cpu9.State.TL, Is.GreaterThan(0u));
    }

    [Test]
    public void UDIVX_DisassemblyV9()
    {
        uint instr = F3Reg(5, 0x0D, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("udivx %g3, %g4, %g5"));
    }

    #endregion

    #region v9 SDIVX (op3=0x2D) — Signed 64-bit divide

    [Test]
    public void SDIVX_Basic()
    {
        var cpu9 = CreateV9Cpu();
        // Write -10 as sign-extended 64-bit
        RegisterAccess.WriteReg64(ref cpu9.State, 1, unchecked((ulong)-10L));
        RegisterAccess.WriteReg64(ref cpu9.State, 2, 5);
        _bus.WriteInstruction(0x1000, F3Reg(3, 0x2D, 1, 2));
        cpu9.ExecuteOne();

        // -10 / 5 = -2 (0xFFFFFFFFFFFFFFFE in 64-bit)
        Assert.That(RegisterAccess.ReadReg64(ref cpu9.State, 3), Is.EqualTo(unchecked((ulong)-2L)));
    }

    [Test]
    public void SDIVX_DisassemblyV9()
    {
        uint instr = F3Reg(5, 0x2D, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("sdivx %g3, %g4, %g5"));
    }

    #endregion

    #region v8/v9 disassembly — multiply/divide names are same in both

    [Test]
    public void UMUL_DisassemblyV9_SameName()
    {
        uint instr = F3Reg(5, 0x0A, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("umul %g3, %g4, %g5"));
    }

    [Test]
    public void SDIV_DisassemblyV9_SameName()
    {
        uint instr = F3Reg(5, 0x0F, 3, 4);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("sdiv %g3, %g4, %g5"));
    }

    #endregion
}
