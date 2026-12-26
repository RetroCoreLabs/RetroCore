// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class MultiplyDivideTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        // Use CY7C601 (v8) for multiply/divide support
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
        return (uint)((op << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | (1 << 13) | (simm13 & 0x1FFF));
    }

    private static uint EncodeF3Reg(int op, int rd, int op3, int rs1, int rs2)
    {
        return (uint)((op << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | rs2);
    }

    [Test]
    public void UMUL_BasicMultiply()
    {
        // UMUL %g1, %g2, %g3: g3 = low(g1 * g2), Y = high(g1 * g2)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 100);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 200);
        Execute(EncodeF3Reg(2, 3, 0x0A, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(20000u));
        Assert.That(_cpu.State.Y, Is.EqualTo(0u));
    }

    [Test]
    public void UMUL_LargeResult()
    {
        // 0x80000000 * 2 = 0x100000000 -> Y=1, rd=0
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x80000000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 2);
        Execute(EncodeF3Reg(2, 3, 0x0A, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0u));
        Assert.That(_cpu.State.Y, Is.EqualTo(1u));
    }

    [Test]
    public void SMUL_SignedMultiply()
    {
        // SMUL: (-10) * 20 = -200
        RegisterAccess.WriteReg(ref _cpu.State, 1, unchecked((uint)-10));
        RegisterAccess.WriteReg(ref _cpu.State, 2, 20);
        Execute(EncodeF3Reg(2, 3, 0x0B, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(unchecked((uint)-200)));
        Assert.That(_cpu.State.Y, Is.EqualTo(0xFFFFFFFFu)); // Sign extension
    }

    [Test]
    public void SMUL_PositiveResult()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 7);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 6);
        Execute(EncodeF3Reg(2, 3, 0x0B, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(42u));
        Assert.That(_cpu.State.Y, Is.EqualTo(0u));
    }

    [Test]
    public void UDIV_BasicDivide()
    {
        // UDIV: Y:g1 / g2 -> g3. Y=0, g1=200, g2=10 => 200/10=20
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 200);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 10);
        Execute(EncodeF3Reg(2, 3, 0x0E, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(20u));
    }

    [Test]
    public void UDIV_LargeDividend()
    {
        // Y=1, g1=0 => dividend = 0x100000000, divisor=2 => 0x80000000
        _cpu.State.Y = 1;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 2);
        Execute(EncodeF3Reg(2, 3, 0x0E, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x80000000u));
    }

    [Test]
    public void UDIV_Saturates()
    {
        // Y=0xFFFFFFFF, g1=0xFFFFFFFF, g2=1 => quotient > 0xFFFFFFFF -> saturates
        _cpu.State.Y = 0xFFFFFFFF;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xFFFFFFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 1);
        Execute(EncodeF3Reg(2, 3, 0x0E, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void SDIV_BasicDivide()
    {
        // SDIV: Y=0xFFFFFFFF, g1=-200 signed => dividend = -200, divisor=10 => -20
        _cpu.State.Y = 0xFFFFFFFF; // Sign extension for negative
        RegisterAccess.WriteReg(ref _cpu.State, 1, unchecked((uint)-200));
        RegisterAccess.WriteReg(ref _cpu.State, 2, 10);
        Execute(EncodeF3Reg(2, 3, 0x0F, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(unchecked((uint)-20)));
    }

    [Test]
    public void SDIV_PositiveDivide()
    {
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 42);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 6);
        Execute(EncodeF3Reg(2, 3, 0x0F, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(7u));
    }

    [Test]
    public void UMULcc_SetsFlags()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 100);
        Execute(EncodeF3Reg(2, 3, 0x1A, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0u));
        Assert.That(_cpu.State.ICC_Z, Is.EqualTo(1));
    }

    [Test]
    public void UDIVcc_SetsOverflow()
    {
        // Large quotient -> overflow
        _cpu.State.Y = 1;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 1);
        Execute(EncodeF3Reg(2, 3, 0x1E, 1, 2));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xFFFFFFFFu));
        Assert.That(_cpu.State.ICC_V, Is.EqualTo(1));
    }
}
