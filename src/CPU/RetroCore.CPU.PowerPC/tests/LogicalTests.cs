// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class LogicalTests
{
    private TestBus _bus = null!;
    private PowerPCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x10000);
        _cpu = new PowerPCCpu(_bus);
        _cpu.State.PC = 0x1000;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    // ── AND ────────────────────────────────────────────────────────────────

    [Test]
    public void AND_Basic()
    {
        _cpu.State.GPR3 = 0xFFFFFFFF;
        _cpu.State.GPR4 = 0x0000FFFF;
        Execute(0x7C632038); // and r3, r3, r4
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x0000FFFFu));
    }

    [Test]
    public void AND_Dot_SetsCR0()
    {
        _cpu.State.GPR3 = 0;
        _cpu.State.GPR4 = 0;
        Execute(0x7C632039); // and. r3, r3, r4
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & ConditionCodes.CR_EQ, Is.Not.EqualTo(0));
    }

    // ── OR, XOR ────────────────────────────────────────────────────────────

    [Test]
    public void OR_Basic()
    {
        _cpu.State.GPR3 = 0x00FF00FF;
        _cpu.State.GPR4 = 0xFF00FF00;
        Execute(0x7C632378); // or r3, r3, r4
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0xFFFFFFFFu));
    }

    [Test]
    public void XOR_Basic()
    {
        _cpu.State.GPR3 = 0xFFFFFFFF;
        _cpu.State.GPR4 = 0xAAAAAAAA;
        Execute(0x7C632278); // xor r3, r3, r4  XO=316, 316<<1=632
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x55555555u));
    }

    // ── NAND, NOR, EQV ──────────────────────────────────────────────────────

    [Test]
    public void NAND_AllOnes_ReturnsZero()
    {
        _cpu.State.GPR3 = 0xFFFFFFFF;
        _cpu.State.GPR4 = 0xFFFFFFFF;
        Execute(PPCEncoder.X(31, 3, 3, 4, 476)); // nand r3, r3, r4
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0u));
    }

    [Test]
    public void NOR_AllOnes_ReturnsZero()
    {
        _cpu.State.GPR3 = 0xFFFFFFFF;
        _cpu.State.GPR4 = 0xFFFFFFFF;
        Execute(PPCEncoder.X(31, 3, 3, 4, 124)); // nor r3, r3, r4
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0u));
    }

    [Test]
    public void EQV_SameInput_AllOnes()
    {
        _cpu.State.GPR3 = 0x12345678;
        _cpu.State.GPR4 = 0x12345678;
        Execute(PPCEncoder.X(31, 3, 3, 4, 284)); // eqv r3, r3, r4
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0xFFFFFFFFu));
    }

    // ── ANDC ───────────────────────────────────────────────────────────────

    [Test]
    public void ANDC_ClearsBits()
    {
        _cpu.State.GPR3 = 0xFFFFFFFF;
        _cpu.State.GPR4 = 0x0000FFFF;
        Execute(0x7C632078); // andc r3, r3, r4  XO=60
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0xFFFF0000u));
    }

    // ── CNTLZW ──────────────────────────────────────────────────────────────
    // PowerPC CNTLZW counts leading zeros; 0 returns 32, all-ones returns 0

    [Test]
    public void CNTLZW_Zero_Returns32()
    {
        _cpu.State.GPR3 = 0;
        Execute(PPCEncoder.X(31, 3, 3, 0, 26)); // cntlzw r3, r3
        Assert.That(_cpu.State.GPR3, Is.EqualTo(32u));
    }

    [Test]
    public void CNTLZW_MSBSet_ReturnsZero()
    {
        _cpu.State.GPR3 = 0x80000000;
        Execute(PPCEncoder.X(31, 3, 3, 0, 26));
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0u));
    }

    [Test]
    public void CNTLZW_AllOnes_ReturnsZero()
    {
        _cpu.State.GPR3 = 0xFFFFFFFF;
        Execute(PPCEncoder.X(31, 3, 3, 0, 26));
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0u));
    }

    // ── EXTSB, EXTSH ────────────────────────────────────────────────────────

    [Test]
    public void EXTSB_NegativeByte()
    {
        _cpu.State.GPR3 = 0xFFFFFF80;
        Execute(0x7C631774); // extsb r3, r3
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0xFFFFFF80u));
    }

    [Test]
    public void EXTSB_PositiveByte()
    {
        _cpu.State.GPR3 = 0x0000007F;
        Execute(0x7C631774);
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x0000007Fu));
    }

    [Test]
    public void EXTSH_NegativeHalfword()
    {
        _cpu.State.GPR3 = 0xFFFF8000;
        Execute(0x7C631734); // extsh r3, r3
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0xFFFF8000u));
    }

    [Test]
    public void EXTSH_PositiveHalfword()
    {
        _cpu.State.GPR3 = 0x00007FFF;
        Execute(0x7C631734);
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x00007FFFu));
    }

    // ── ORI, ORIS, XORI, ANDI. ─────────────────────────────────────────────

    [Test]
    public void ORI_LoadImmediate()
    {
        _cpu.State.GPR0 = 0;
        Execute(0x600000FF); // ori r0, r0, 0xFF
        Assert.That(_cpu.State.GPR0, Is.EqualTo(0xFFu));
    }

    [Test]
    public void ORIS_LoadHighHalf()
    {
        _cpu.State.GPR0 = 0;
        Execute(0x64001234); // oris r0, r0, 0x1234
        Assert.That(_cpu.State.GPR0, Is.EqualTo(0x12340000u));
    }

    [Test]
    public void ANDI_Dot_SetsCR0()
    {
        _cpu.State.GPR3 = 0x12345678;
        Execute(0x7063000F); // andi. r3, r3, 0xF
        Assert.That(_cpu.State.GPR3, Is.EqualTo(8u));
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & ConditionCodes.CR_GT, Is.Not.EqualTo(0));
    }
}
