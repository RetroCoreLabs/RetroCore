// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class TrapTests
{
    private TestBus _bus = null!;
    private PowerPCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new PowerPCCpu(_bus);
        _cpu.State.PC = 0x1000;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    [Test]
    public void RFI_RestoresPC_And_MSR()
    {
        _cpu.State.SRR0 = 0x2000;
        _cpu.State.SRR1 = 0x12345678;
        Execute(PPCEncoder.XL(19, 0, 0, 0, 50)); // rfi
        Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u));
        Assert.That(_cpu.State.MSR, Is.EqualTo(0x12345678u));
    }

    [Test]
    public void RFI_AlignsPC()
    {
        _cpu.State.SRR0 = 0x2003; // Misaligned
        _cpu.State.SRR1 = 0;
        Execute(PPCEncoder.XL(19, 0, 0, 0, 50));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u)); // Aligned to 4
    }

    [Test]
    public void MTMSR_WritesMSR()
    {
        _cpu.State.GPR3 = 0xABCD1234;
        Execute(PPCEncoder.X(31, 3, 0, 0, 146)); // mtmsr r3
        Assert.That(_cpu.State.MSR, Is.EqualTo(0xABCD1234u));
    }

    [Test]
    public void TW_Traps_OnEqual()
    {
        _cpu.State.GPR3 = 42;
        _cpu.State.GPR4 = 42;
        // TW 4, R3, R4 (TO=4: trap if EQ)
        Execute(PPCEncoder.X(31, 4, 3, 4, 4));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x00700u)); // Program exception
    }

    [Test]
    public void TW_NoTrap_WhenNotEqual()
    {
        _cpu.State.GPR3 = 42;
        _cpu.State.GPR4 = 99;
        Execute(PPCEncoder.X(31, 4, 3, 4, 4)); // TO=4 (EQ only)
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u)); // Falls through
    }

    [Test]
    public void TW_Unconditional_Trap()
    {
        _cpu.State.GPR3 = 0;
        _cpu.State.GPR4 = 0;
        // TW 31, R3, R4 → trap always (all conditions OR'd)
        Execute(PPCEncoder.X(31, 31, 3, 4, 4));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x00700u));
    }

    [Test]
    public void TWI_Traps_OnLessThan()
    {
        _cpu.State.GPR3 = 5;
        // TWI 16, R3, 10 (TO=16: trap if LT signed)
        Execute(PPCEncoder.D(3, 16, 3, 10));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x00700u));
    }

    [Test]
    public void TWI_NoTrap()
    {
        _cpu.State.GPR3 = 20;
        // TWI 16, R3, 10 (TO=16: trap if LT)
        Execute(PPCEncoder.D(3, 16, 3, 10));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
    }
}
