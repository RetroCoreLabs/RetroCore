// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

/// <summary>
/// Tests for FPSCR manipulation instructions: MFFS, MTFSF, MTFSFI, MTFSB0, MTFSB1, MCRFS.
/// </summary>
[TestFixture]
public class FPSCRTests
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
    public void MFFS_ReadsFPSCR()
    {
        _cpu.State.FPSCR = 0x12345678;
        Execute(PPCEncoder.X(63, 1, 0, 0, 583)); // mffs f1
        ulong bits = RegisterAccess.ReadFPR_Bits(ref _cpu.State, 1);
        Assert.That((uint)bits, Is.EqualTo(0x12345678u));
    }

    [Test]
    public void MTFSB1_SetsBit()
    {
        _cpu.State.FPSCR = 0;
        // MTFSB1 BT=30 → set bit 30 (rounding mode low bit)
        Execute(PPCEncoder.X(63, 30, 0, 0, 38)); // mtfsb1 30
        Assert.That(_cpu.State.FPSCR & (1u << (31 - 30)), Is.Not.EqualTo(0u));
    }

    [Test]
    public void MTFSB0_ClearsBit()
    {
        _cpu.State.FPSCR = 0xFFFFFFFF;
        // MTFSB0 BT=30 → clear bit 30
        Execute(PPCEncoder.X(63, 30, 0, 0, 70)); // mtfsb0 30
        Assert.That(_cpu.State.FPSCR & (1u << (31 - 30)), Is.EqualTo(0u));
    }

    [Test]
    public void MTFSFI_SetsField()
    {
        _cpu.State.FPSCR = 0;
        // MTFSFI BF=7, IMM=5 → set FPSCR field 7 to 5 (rounding mode field)
        // BF=7 in bits 6-8 (RT field), IMM in bits 16-19
        uint instr = PPCEncoder.X(63, 7 << 2, 0, 0, 134); // mtfsfi cr7, 5
        // Need to set the W field (bits 16-19) to 5
        instr |= (5u << 12); // IMM at bits 16-19 (really bits 12-15 of the instruction? Check encoding)
        Execute(instr);
        int field7 = (int)((_cpu.State.FPSCR >> 0) & 0xF); // Field 7 is bits 28-31
        Assert.That(field7, Is.EqualTo(5));
    }

    [Test]
    public void MTFSF_SetsMultipleFields()
    {
        _cpu.State.FPSCR = 0;
        // Write 0xABCDEF01 to FPSCR via MTFSF with FM=0xFF (all fields)
        RegisterAccess.WriteFPR_Bits(ref _cpu.State, 1, 0xABCDEF01);
        // MTFSF FM=0xFF, FRB=1: opcode=63, FM in bits 7-14, FRB=1 in bits 16-20, XO=711
        uint instr = (63u << 26) | (0xFFu << 17) | (1u << 11) | (711u << 1);
        Execute(instr);
        Assert.That(_cpu.State.FPSCR, Is.EqualTo(0xABCDEF01u));
    }

    [Test]
    public void MTFSF_SelectiveFields()
    {
        _cpu.State.FPSCR = 0x12345678;
        // Write with FM=0x80 (field 0 only)
        RegisterAccess.WriteFPR_Bits(ref _cpu.State, 1, 0xA0000000);
        uint instr = (63u << 26) | (0x80u << 17) | (1u << 11) | (711u << 1);
        Execute(instr);
        // Field 0 should be A, rest unchanged
        Assert.That(_cpu.State.FPSCR, Is.EqualTo(0xA2345678u));
    }

    [Test]
    public void MCRFS_CopiesFieldToCR_And_Clears()
    {
        _cpu.State.FPSCR = 0xF0000000; // Field 0 = 0xF
        _cpu.State.CR = 0;
        // MCRFS CR1, FPSCR field 0: BF=1, BFA=0 (in RA bits 11-13)
        uint instr = PPCEncoder.X(63, 1 << 2, 0 << 2, 0, 64); // mcrfs cr1, cr0(fpscr)
        Execute(instr);
        // CR1 should have 0xF
        Assert.That(RegisterAccess.ReadCRField(ref _cpu.State, 1), Is.EqualTo(0xF));
        // FPSCR field 0 should be cleared (it's an exception field)
        Assert.That((_cpu.State.FPSCR >> 28) & 0xF, Is.EqualTo(0u));
    }

    [Test]
    public void MCRXR_CopiesXER_And_Clears()
    {
        _cpu.State.XER_SO = 1;
        _cpu.State.XER_OV = 1;
        _cpu.State.XER_CA = 0;
        _cpu.State.CR = 0;
        // MCRXR CR2
        Execute(PPCEncoder.X(31, 2 << 2, 0, 0, 512)); // mcrxr cr2
        int cr2 = RegisterAccess.ReadCRField(ref _cpu.State, 2);
        Assert.That(cr2 & 8, Is.Not.EqualTo(0), "SO bit in CR"); // bit 0 = SO
        Assert.That(cr2 & 4, Is.Not.EqualTo(0), "OV bit in CR"); // bit 1 = OV
        Assert.That(cr2 & 2, Is.EqualTo(0), "CA bit clear");     // bit 2 = CA
        // XER SO/OV/CA should be cleared
        Assert.That(_cpu.State.XER_SO, Is.EqualTo(0));
        Assert.That(_cpu.State.XER_OV, Is.EqualTo(0));
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(0));
    }
}
