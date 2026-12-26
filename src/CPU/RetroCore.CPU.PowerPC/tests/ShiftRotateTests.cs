// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class ShiftRotateTests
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
    public void RLWINM_ExtractLowHalf()
    {
        _cpu.State.GPR3 = 0xDEAD1234;
        // rlwinm r4, r3, 0, 16, 31 → r4 = r3 & 0x0000FFFF
        Execute(PPCEncoder.M(21, 3, 4, 0, 16, 31));
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x00001234u));
    }

    [Test]
    public void RLWINM_RotateAndMask()
    {
        _cpu.State.GPR3 = 0x12345678;
        // rlwinm r4, r3, 8, 0, 31 → rotate left 8, full mask
        Execute(PPCEncoder.M(21, 3, 4, 8, 0, 31));
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x34567812u));
    }

    [Test]
    public void RLWINM_MaskMBgtME_WrapAround()
    {
        _cpu.State.GPR3 = 0x12345678;
        // rlwinm r4, r3, 0, 28, 3 → wrap-around mask (bits 28-31 and 0-3)
        Execute(PPCEncoder.M(21, 3, 4, 0, 28, 3));
        // Mask = 0xF000000F → result = 0x10000008
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x10000008u));
    }

    [Test]
    public void RLWIMI_InsertIntoExisting()
    {
        _cpu.State.GPR3 = 0x0000ABCD;
        _cpu.State.GPR4 = 0x12340000;
        // rlwimi r4, r3, 0, 16, 31 → insert low 16 bits
        Execute(PPCEncoder.M(20, 3, 4, 0, 16, 31));
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x1234ABCDu));
    }

    [Test]
    public void RLWNM_RotateByRegister()
    {
        _cpu.State.GPR3 = 0x12345678;
        _cpu.State.GPR4 = 16;
        // rlwnm r5, r3, r4, 0, 31 → rotate left by r4, full mask
        Execute(PPCEncoder.M(23, 3, 5, 4, 0, 31)); // RB=4 (register containing shift amount)
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0x56781234u));
    }

    [Test]
    public void SLW_BasicShift()
    {
        _cpu.State.GPR3 = 1;
        _cpu.State.GPR4 = 4;
        Execute(PPCEncoder.X(31, 3, 5, 4, 24)); // slw r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(16u));
    }

    [Test]
    public void SRW_LogicalRightShift()
    {
        _cpu.State.GPR3 = 0x80000000;
        _cpu.State.GPR4 = 4;
        Execute(PPCEncoder.X(31, 3, 5, 4, 536)); // srw r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0x08000000u));
    }

    [Test]
    public void SRW_Shift32_ReturnsZero()
    {
        _cpu.State.GPR3 = 0xFFFFFFFF;
        _cpu.State.GPR4 = 32;
        Execute(PPCEncoder.X(31, 3, 5, 4, 536));
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0u));
    }

    [Test]
    public void SRAW_SignExtends()
    {
        _cpu.State.GPR3 = 0x80000003;
        _cpu.State.GPR4 = 2;
        Execute(PPCEncoder.X(31, 3, 5, 4, 792)); // sraw r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0xE0000000u));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(1));
    }

    [Test]
    public void SRAWI_ArithmeticShift_Negative()
    {
        _cpu.State.GPR3 = 0xFF000000;
        // srawi r5, r3, 8 → SH=8 is in RB field position (bits 16-20)
        Execute(PPCEncoder.X(31, 3, 5, 8, 824)); // srawi r5, r3, 8
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0xFFFF0000u));
    }

    [Test]
    public void SRAWI_SetsCA_WhenNegativeWithLowBitsSet()
    {
        _cpu.State.GPR3 = 0x80000007; // Negative, low 3 bits set
        Execute(PPCEncoder.X(31, 3, 5, 4, 824)); // srawi r5, r3, 4
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(1)); // Low bits were shifted out
    }
}
