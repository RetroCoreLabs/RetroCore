// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

/// <summary>
/// Tests for all CR logical operations and MCRF.
/// </summary>
[TestFixture]
public class ConditionRegisterTests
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
    public void CRAND_BothSet()
    {
        _cpu.State.CR = 0xC0000000; // Bits 0 and 1 set
        Execute(PPCEncoder.XL(19, 2, 0, 1, 257)); // crand 2, 0, 1
        Assert.That(RegisterAccess.ReadCRBit(ref _cpu.State, 2), Is.EqualTo(1)); // 1 & 1 = 1
    }

    [Test]
    public void CRAND_OneClear()
    {
        _cpu.State.CR = 0x80000000; // Only bit 0 set
        Execute(PPCEncoder.XL(19, 2, 0, 1, 257)); // crand 2, 0, 1
        Assert.That(RegisterAccess.ReadCRBit(ref _cpu.State, 2), Is.EqualTo(0)); // 1 & 0 = 0
    }

    [Test]
    public void CRANDC_ANDWithComplement()
    {
        _cpu.State.CR = 0x80000000; // Bit 0 set, bit 1 clear
        Execute(PPCEncoder.XL(19, 2, 0, 1, 129)); // crandc 2, 0, 1 → 1 & ~0 = 1
        Assert.That(RegisterAccess.ReadCRBit(ref _cpu.State, 2), Is.EqualTo(1));
    }

    [Test]
    public void CRNOR_NOR()
    {
        _cpu.State.CR = 0; // Both clear
        Execute(PPCEncoder.XL(19, 2, 0, 1, 33)); // crnor 2, 0, 1 → ~(0|0) = 1
        Assert.That(RegisterAccess.ReadCRBit(ref _cpu.State, 2), Is.EqualTo(1));
    }

    [Test]
    public void CRNAND_NAND()
    {
        _cpu.State.CR = 0xC0000000; // Both set
        Execute(PPCEncoder.XL(19, 2, 0, 1, 225)); // crnand 2, 0, 1 → ~(1&1) = 0
        Assert.That(RegisterAccess.ReadCRBit(ref _cpu.State, 2), Is.EqualTo(0));
    }

    [Test]
    public void CREQV_SameBits()
    {
        _cpu.State.CR = 0xC0000000; // Both set
        Execute(PPCEncoder.XL(19, 2, 0, 1, 289)); // creqv 2, 0, 1 → ~(1^1) = 1
        Assert.That(RegisterAccess.ReadCRBit(ref _cpu.State, 2), Is.EqualTo(1));
    }

    [Test]
    public void CREQV_DifferentBits()
    {
        _cpu.State.CR = 0x80000000; // Bit 0 set, bit 1 clear
        Execute(PPCEncoder.XL(19, 2, 0, 1, 289)); // creqv 2, 0, 1 → ~(1^0) = 0
        Assert.That(RegisterAccess.ReadCRBit(ref _cpu.State, 2), Is.EqualTo(0));
    }

    [Test]
    public void CRORC_ORWithComplement()
    {
        _cpu.State.CR = 0; // Both clear
        Execute(PPCEncoder.XL(19, 2, 0, 1, 417)); // crorc 2, 0, 1 → 0 | ~0 = 1
        Assert.That(RegisterAccess.ReadCRBit(ref _cpu.State, 2), Is.EqualTo(1));
    }

    [Test]
    public void MCRF_CopiesField()
    {
        RegisterAccess.WriteCRField(ref _cpu.State, 3, 0xB); // CR3 = 0xB
        // MCRF CR5, CR3: BF=5, BFA=3
        Execute(PPCEncoder.XL(19, 5 << 2, 3 << 2, 0, 0)); // mcrf cr5, cr3
        Assert.That(RegisterAccess.ReadCRField(ref _cpu.State, 5), Is.EqualTo(0xB));
        Assert.That(RegisterAccess.ReadCRField(ref _cpu.State, 3), Is.EqualTo(0xB)); // Unchanged
    }

    [Test]
    public void CMP_NonDefaultCRField()
    {
        // cmpw cr3, r5, r6 → compare into CR3, not CR0
        _cpu.State.GPR5 = 10;
        _cpu.State.GPR6 = 20;
        Execute(PPCEncoder.X(31, 3 << 2, 5, 6, 0)); // cmp cr3, r5, r6
        int cr3 = RegisterAccess.ReadCRField(ref _cpu.State, 3);
        Assert.That(cr3 & ConditionCodes.CR_LT, Is.Not.EqualTo(0), "LT should be set in CR3");
        Assert.That(RegisterAccess.ReadCRField(ref _cpu.State, 0), Is.EqualTo(0), "CR0 untouched");
    }

    [Test]
    public void MTCRF_AllFields()
    {
        _cpu.State.CR = 0;
        _cpu.State.GPR3 = 0xABCDEF12;
        Execute(PPCEncoder.MTCRF(3, 0xFF)); // mtcrf 0xFF, r3
        Assert.That(_cpu.State.CR, Is.EqualTo(0xABCDEF12u));
    }

    [Test]
    public void MTCRF_SingleField()
    {
        _cpu.State.CR = 0x12345678;
        _cpu.State.GPR3 = 0xA0000000;
        Execute(PPCEncoder.MTCRF(3, 0x80)); // mtcrf 0x80, r3 → only CR0
        Assert.That(RegisterAccess.ReadCRField(ref _cpu.State, 0), Is.EqualTo(0xA));
        Assert.That(RegisterAccess.ReadCRField(ref _cpu.State, 1), Is.EqualTo(0x2)); // Unchanged
    }
}
