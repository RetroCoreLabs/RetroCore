// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class ArithmeticTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.MB86900);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    // SPARC instruction encoding helper for format 3:
    // op(2) | rd(5) | op3(6) | rs1(5) | i(1) | simm13(13) or rs2(5)
    private static uint EncodeF3Imm(int op, int rd, int op3, int rs1, int simm13)
    {
        return (uint)((op << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | (1 << 13) | (simm13 & 0x1FFF));
    }

    private static uint EncodeF3Reg(int op, int rd, int op3, int rs1, int rs2)
    {
        return (uint)((op << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | rs2);
    }

    [Test]
    public void ADD_RegisterPlusImmediate()
    {
        // ADD %g1, 42, %g2   (g1 + 42 -> g2)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(EncodeF3Imm(2, 2, 0x00, 1, 42));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(142u));
    }

    [Test]
    public void ADD_RegisterPlusRegister()
    {
        // ADD %g1, %g3, %g2
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 200);
        Execute(EncodeF3Reg(2, 2, 0x00, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(300u));
    }

    [Test]
    public void ADDcc_SetsZeroFlag()
    {
        // ADDcc %g0, 0, %g1  (0 + 0 = 0, Z flag set)
        Execute(EncodeF3Imm(2, 1, 0x10, 0, 0));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(0));
    }

    [Test]
    public void ADDcc_SetsNegativeFlag()
    {
        // ADDcc %g1, -1, %g2  (-1 is negative result)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        Execute(EncodeF3Imm(2, 2, 0x10, 1, -1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFFu));
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(0));
    }

    [Test]
    public void ADDcc_SetsCarryFlag()
    {
        // ADDcc %g1, 1, %g2 where g1 = 0xFFFFFFFF -> overflow
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        Execute(EncodeF3Imm(2, 2, 0x10, 1, 1));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void SUB_BasicSubtract()
    {
        // SUB %g1, 30, %g2
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        Execute(EncodeF3Imm(2, 2, 0x04, 1, 30));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(70u));
    }

    [Test]
    public void SUBcc_SetsBorrowFlag()
    {
        // SUBcc %g1, %g2, %g3 where g1=10, g2=20 -> borrow
        RegisterAccess.WriteReg(ref _cpu.State, 1, 10);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 20);
        Execute(EncodeF3Reg(2, 3, 0x14, 1, 2));
        Assert.That(_cpu.State.ICC_C, Is.EqualTo(1)); // Borrow
        Assert.That(_cpu.State.ICC_N, Is.EqualTo(1)); // Negative result
    }

    [Test]
    public void SLL_ShiftLeft()
    {
        // SLL %g1, 4, %g2
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x0F);
        Execute(EncodeF3Imm(2, 2, 0x25, 1, 4));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xF0u));
    }

    [Test]
    public void SRL_ShiftRightLogical()
    {
        // SRL %g1, 4, %g2
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xF0000000);
        Execute(EncodeF3Imm(2, 2, 0x26, 1, 4));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x0F000000u));
    }

    [Test]
    public void SRA_ShiftRightArithmetic()
    {
        // SRA %g1, 4, %g2 (sign-extending)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xF0000000);
        Execute(EncodeF3Imm(2, 2, 0x27, 1, 4));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFF000000u));
    }

    [Test]
    public void AND_BasicLogical()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF00FF00);
        Execute(EncodeF3Imm(2, 2, 0x01, 1, 0xFF));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x00000000u));
    }

    [Test]
    public void OR_BasicLogical()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFF000000);
        Execute(EncodeF3Imm(2, 2, 0x02, 1, 0xFF));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFF0000FFu));
    }

    [Test]
    public void XOR_BasicLogical()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0x55555555);
        Execute(EncodeF3Reg(2, 2, 0x03, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void XNOR_BasicLogical()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xAAAAAAAA);
        Execute(EncodeF3Reg(2, 2, 0x07, 1, 3));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFFFFu));
    }
}
