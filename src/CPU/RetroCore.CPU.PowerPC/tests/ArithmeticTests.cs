// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class ArithmeticTests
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

    // ── ADDI Tests ─────────────────────────────────────────────────────────

    [Test]
    public void ADDI_BasicAdd()
    {
        // ADDI R3, R0, 42  →  R3 = 0 + 42 = 42 (R0 as zero)
        // opcode 14, RT=3, RA=0, SIMM=42
        _cpu.State.GPR0 = 0xDEAD; // should not be used (RA_or_0)
        Execute(0x38600000 | 42); // li r3, 42
        Assert.That(_cpu.State.GPR3, Is.EqualTo(42u));
    }

    [Test]
    public void ADDI_WithBaseRegister()
    {
        // ADDI R4, R3, 10  →  R4 = R3 + 10
        _cpu.State.GPR3 = 100;
        Execute(0x38830000 | 10); // addi r4, r3, 10
        Assert.That(_cpu.State.GPR4, Is.EqualTo(110u));
    }

    [Test]
    public void ADDI_NegativeImmediate()
    {
        // ADDI R3, R0, -1  →  R3 = 0xFFFFFFFF
        Execute(0x3860FFFF); // li r3, -1
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0xFFFFFFFFu));
    }

    // ── ADDIS Tests ────────────────────────────────────────────────────────

    [Test]
    public void ADDIS_LoadHighHalf()
    {
        // ADDIS R3, R0, 0x1234  →  R3 = 0x12340000
        Execute(0x3C601234); // lis r3, 0x1234
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x12340000u));
    }

    // ── ADD Tests ──────────────────────────────────────────────────────────

    [Test]
    public void ADD_BasicAdd()
    {
        // ADD R5, R3, R4
        _cpu.State.GPR3 = 100;
        _cpu.State.GPR4 = 200;
        // opcode 31, RT=5, RA=3, RB=4, XO=266, Rc=0
        // 011111 00101 00011 00100 0 100001010 0
        Execute(0x7CA32214); // add r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(300u));
    }

    [Test]
    public void ADD_Dot_SetsCR0()
    {
        // ADD. R5, R3, R4 (Rc=1, result is negative)
        _cpu.State.GPR3 = 0xFFFFFFFF; // -1
        _cpu.State.GPR4 = 0;
        Execute(0x7CA32215); // add. r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0xFFFFFFFFu));
        // CR0 should have LT set (negative result)
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & ConditionCodes.CR_LT, Is.Not.EqualTo(0), "LT should be set");
    }

    [Test]
    public void ADD_Dot_ZeroResult_SetsCR0_EQ()
    {
        _cpu.State.GPR3 = 5;
        _cpu.State.GPR4 = unchecked((uint)-5);
        Execute(0x7CA32215); // add. r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0u));
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & ConditionCodes.CR_EQ, Is.Not.EqualTo(0), "EQ should be set");
    }

    // ── SUBF Tests ─────────────────────────────────────────────────────────

    [Test]
    public void SUBF_SubtractFrom()
    {
        // SUBF R5, R3, R4  →  R5 = R4 - R3
        _cpu.State.GPR3 = 10;
        _cpu.State.GPR4 = 42;
        // opcode 31, RT=5, RA=3, RB=4, XO=40, Rc=0
        Execute(0x7CA32050); // subf r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(32u));
    }

    // ── NEG Tests ──────────────────────────────────────────────────────────

    [Test]
    public void NEG_Basic()
    {
        // NEG R3, R4  →  R3 = -R4
        _cpu.State.GPR4 = 42;
        // opcode 31, RT=3, RA=4, XO=104, Rc=0
        Execute(0x7C6400D0); // neg r3, r4
        Assert.That(_cpu.State.GPR3, Is.EqualTo(unchecked((uint)-42)));
    }

    [Test]
    public void NEG_Zero()
    {
        _cpu.State.GPR4 = 0;
        Execute(0x7C6400D0); // neg r3, r4
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0u));
    }

    // ── MULLW Tests ────────────────────────────────────────────────────────

    [Test]
    public void MULLW_Basic()
    {
        // MULLW R5, R3, R4
        _cpu.State.GPR3 = 6;
        _cpu.State.GPR4 = 7;
        // opcode 31, RT=5, RA=3, RB=4, XO=235, Rc=0
        Execute(0x7CA321D6); // mullw r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(42u));
    }

    [Test]
    public void MULLW_Signed()
    {
        _cpu.State.GPR3 = unchecked((uint)-3);
        _cpu.State.GPR4 = 7;
        Execute(0x7CA321D6); // mullw r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(unchecked((uint)-21)));
    }

    // ── DIVW Tests ─────────────────────────────────────────────────────────

    [Test]
    public void DIVW_Basic()
    {
        _cpu.State.GPR3 = 42;
        _cpu.State.GPR4 = 6;
        // opcode 31, RT=5, RA=3, RB=4, XO=491, Rc=0
        Execute(0x7CA323D6); // divw r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(7u));
    }

    [Test]
    public void DIVW_ByZero_ReturnsZero()
    {
        _cpu.State.GPR3 = 42;
        _cpu.State.GPR4 = 0;
        Execute(0x7CA323D6); // divw r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0u));
    }

    // ── CMPI Tests ─────────────────────────────────────────────────────────

    [Test]
    public void CMPI_LessThan()
    {
        // CMPI CR0, R3, 10
        _cpu.State.GPR3 = 5;
        Execute(0x2C030000 | 10); // cmpwi r3, 10
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & ConditionCodes.CR_LT, Is.Not.EqualTo(0), "LT should be set");
    }

    [Test]
    public void CMPI_Equal()
    {
        _cpu.State.GPR3 = 10;
        Execute(0x2C030000 | 10); // cmpwi r3, 10
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & ConditionCodes.CR_EQ, Is.Not.EqualTo(0), "EQ should be set");
    }

    [Test]
    public void CMPI_GreaterThan()
    {
        _cpu.State.GPR3 = 20;
        Execute(0x2C030000 | 10); // cmpwi r3, 10
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & ConditionCodes.CR_GT, Is.Not.EqualTo(0), "GT should be set");
    }
}
