// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class SystemTests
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
    public void MTSPR_MFSPR_LR_Roundtrip()
    {
        _cpu.State.GPR3 = 0xDEADBEEF;
        Execute(PPCEncoder.MTSPR(8, 3)); // mtspr LR, r3
        Assert.That(_cpu.State.LR, Is.EqualTo(0xDEADBEEFu));

        _cpu.State.PC = 0x1004;
        Execute(PPCEncoder.MFSPR(4, 8)); // mfspr r4, LR
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void MTSPR_MFSPR_CTR_Roundtrip()
    {
        _cpu.State.GPR3 = 100;
        Execute(PPCEncoder.MTSPR(9, 3)); // mtspr CTR, r3
        Assert.That(_cpu.State.CTR, Is.EqualTo(100u));

        _cpu.State.PC = 0x1004;
        Execute(PPCEncoder.MFSPR(4, 9)); // mfspr r4, CTR
        Assert.That(_cpu.State.GPR4, Is.EqualTo(100u));
    }

    [Test]
    public void MTSPR_MFSPR_XER_Roundtrip()
    {
        _cpu.State.XER_SO = 1;
        _cpu.State.XER_CA = 1;
        _cpu.State.XER_OV = 0;
        _cpu.State.XER_ByteCount = 15;

        Execute(PPCEncoder.MFSPR(3, 1)); // mfspr r3, XER
        uint xer = _cpu.State.GPR3;
        Assert.That(xer & 0x80000000, Is.Not.EqualTo(0u), "SO bit");
        Assert.That(xer & 0x20000000, Is.Not.EqualTo(0u), "CA bit");
        Assert.That(xer & 0x7F, Is.EqualTo(15u), "ByteCount");
    }

    [Test]
    public void MTCRF_SetsSingleField()
    {
        _cpu.State.CR = 0;
        _cpu.State.GPR3 = 0xA0000000;
        Execute(PPCEncoder.MTCRF(3, 0x80)); // mtcrf 0x80, r3
        Assert.That(RegisterAccess.ReadCRField(ref _cpu.State, 0), Is.EqualTo(0xA));
        Assert.That(RegisterAccess.ReadCRField(ref _cpu.State, 1), Is.EqualTo(0));
    }

    [Test]
    public void MFCR_ReadsFullCR()
    {
        _cpu.State.CR = 0x12345678;
        Execute(PPCEncoder.X(31, 3, 0, 0, 19)); // mfcr r3
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x12345678u));
    }

    [Test]
    public void CROR_SetsBit()
    {
        _cpu.State.CR = 0x80000000; // bit 0 set
        Execute(PPCEncoder.XL(19, 1, 0, 0, 449)); // cror 1, 0, 0
        Assert.That(RegisterAccess.ReadCRBit(ref _cpu.State, 1), Is.EqualTo(1));
    }

    [Test]
    public void CRXOR_SelfClearsBit()
    {
        _cpu.State.CR = 0x80000000; // bit 0 set
        Execute(PPCEncoder.XL(19, 0, 0, 0, 193)); // crxor 0, 0, 0
        Assert.That(RegisterAccess.ReadCRBit(ref _cpu.State, 0), Is.EqualTo(0));
    }

    [Test]
    public void SC_RaisesSystemCallException()
    {
        Execute(0x44000002); // sc
        Assert.That(_cpu.State.PC, Is.EqualTo(0x00C00u));
        Assert.That(_cpu.State.SRR0, Is.Not.EqualTo(0u));
    }

    [Test]
    public void MFMSR_ReadsMSR()
    {
        _cpu.State.MSR = 0x12345678;
        Execute(PPCEncoder.X(31, 3, 0, 0, 83)); // mfmsr r3
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x12345678u));
    }

    [Test]
    public void MFTB_ReadsTBL()
    {
        _cpu.State.TBL = 0xAABBCCDD;
        Execute(PPCEncoder.MFTB(3, 268)); // mftb r3 (TBL)
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0xAABBCCDDu));
    }

    [Test]
    public void MFTB_ReadsTBU()
    {
        _cpu.State.TBU = 0x11223344;
        Execute(PPCEncoder.MFTB(3, 269)); // mftbu r3
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x11223344u));
    }
}
