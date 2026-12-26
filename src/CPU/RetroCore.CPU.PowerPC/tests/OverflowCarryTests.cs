// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class OverflowCarryTests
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

    // ── ADDIC carry tests ──────────────────────────────────────────────────

    [Test]
    public void ADDIC_SetsCarry()
    {
        _cpu.State.GPR3 = 0xFFFFFFFF;
        Execute(PPCEncoder.D(12, 4, 3, 1)); // addic r4, r3, 1
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0u));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(1));
    }

    [Test]
    public void ADDIC_ClearsCarry()
    {
        _cpu.State.GPR3 = 5;
        _cpu.State.XER_CA = 1;
        Execute(PPCEncoder.D(12, 4, 3, 3)); // addic r4, r3, 3
        Assert.That(_cpu.State.GPR4, Is.EqualTo(8u));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(0));
    }

    // ── ADDC ───────────────────────────────────────────────────────────────

    [Test]
    public void ADDC_SetsCarry()
    {
        _cpu.State.GPR3 = 0xFFFFFFFF;
        _cpu.State.GPR4 = 2;
        Execute(PPCEncoder.XO(31, 5, 3, 4, 0, 10)); // addc r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(1u));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(1));
    }

    // ── ADDE (add with carry input) ────────────────────────────────────────

    [Test]
    public void ADDE_UsesCarryInput()
    {
        _cpu.State.GPR3 = 10;
        _cpu.State.GPR4 = 20;
        _cpu.State.XER_CA = 1;
        Execute(PPCEncoder.XO(31, 5, 3, 4, 0, 138)); // adde r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(31u));
    }

    [Test]
    public void ADDE_ProducesCarry()
    {
        _cpu.State.GPR3 = 0xFFFFFFFF;
        _cpu.State.GPR4 = 0x00000001;
        _cpu.State.XER_CA = 1;
        Execute(PPCEncoder.XO(31, 5, 3, 4, 0, 138)); // adde r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(1u));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(1));
    }

    // ── ADDZE ──────────────────────────────────────────────────────────────

    [Test]
    public void ADDZE_AddsCarryOnly()
    {
        _cpu.State.GPR3 = 42;
        _cpu.State.XER_CA = 1;
        Execute(PPCEncoder.XO(31, 4, 3, 0, 0, 202)); // addze r4, r3
        Assert.That(_cpu.State.GPR4, Is.EqualTo(43u));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(0));
    }

    // ── SUBFIC ─────────────────────────────────────────────────────────────

    [Test]
    public void SUBFIC_BasicSubtract()
    {
        _cpu.State.GPR3 = 5;
        Execute(PPCEncoder.D(8, 4, 3, 10)); // subfic r4, r3, 10
        Assert.That(_cpu.State.GPR4, Is.EqualTo(5u));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(1)); // No borrow
    }

    [Test]
    public void SUBFIC_WithBorrow()
    {
        _cpu.State.GPR3 = 10;
        Execute(PPCEncoder.D(8, 4, 3, 5)); // subfic r4, r3, 5
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0xFFFFFFFBu));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(0));
    }

    // ── SUBFC ──────────────────────────────────────────────────────────────

    [Test]
    public void SUBFC_NoBorrow()
    {
        _cpu.State.GPR3 = 5;
        _cpu.State.GPR4 = 10;
        Execute(PPCEncoder.XO(31, 5, 3, 4, 0, 8)); // subfc r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(5u));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(1));
    }

    [Test]
    public void SUBFC_WithBorrow()
    {
        _cpu.State.GPR3 = 10;
        _cpu.State.GPR4 = 5;
        Execute(PPCEncoder.XO(31, 5, 3, 4, 0, 8));
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0xFFFFFFFBu));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(0));
    }

    // ── Overflow (OE=1) ────────────────────────────────────────────────────

    [Test]
    public void ADD_OE_Overflow()
    {
        _cpu.State.GPR3 = 0x7FFFFFFF;
        _cpu.State.GPR4 = 1;
        Execute(PPCEncoder.XO(31, 5, 3, 4, 1, 266)); // addo r5, r3, r4
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0x80000000u));
        Assert.That(_cpu.State.XER_OV, Is.EqualTo(1));
        Assert.That(_cpu.State.XER_SO, Is.EqualTo(1));
    }

    [Test]
    public void ADD_OE_NoOverflow()
    {
        _cpu.State.GPR3 = 100;
        _cpu.State.GPR4 = 200;
        _cpu.State.XER_SO = 0;
        Execute(PPCEncoder.XO(31, 5, 3, 4, 1, 266));
        Assert.That(_cpu.State.XER_OV, Is.EqualTo(0));
        Assert.That(_cpu.State.XER_SO, Is.EqualTo(0));
    }

    [Test]
    public void ADD_OE_SO_IsSticky()
    {
        _cpu.State.XER_SO = 1;
        _cpu.State.GPR3 = 1;
        _cpu.State.GPR4 = 2;
        Execute(PPCEncoder.XO(31, 5, 3, 4, 1, 266));
        Assert.That(_cpu.State.XER_OV, Is.EqualTo(0));
        Assert.That(_cpu.State.XER_SO, Is.EqualTo(1)); // Sticky
    }

    [Test]
    public void NEG_OE_OverflowOnMinInt()
    {
        _cpu.State.GPR4 = 0x80000000;
        Execute(PPCEncoder.XO(31, 3, 4, 0, 1, 104)); // nego r3, r4
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x80000000u));
        Assert.That(_cpu.State.XER_OV, Is.EqualTo(1));
    }
}
