// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class LoadStoreTests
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

    // Format 3 memory: op=11, rd, op3, rs1, i=1, simm13
    private static uint EncodeMemImm(int rd, int op3, int rs1, int simm13)
    {
        return (uint)((3 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | (1 << 13) | (simm13 & 0x1FFF));
    }

    [Test]
    public void LD_LoadWord()
    {
        // Store a value at address 0x2000
        _bus.WriteMemory32(0x2000, 0xDEADBEEF);

        // Set g1 = 0x2000
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // LD [%g1 + 0], %g2 => op3=0x00
        Execute(EncodeMemImm(2, 0x00, 1, 0));

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void ST_StoreWord()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xCAFEBABE);

        // ST %g2, [%g1 + 0] => op3=0x04
        Execute(EncodeMemImm(2, 0x04, 1, 0));

        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xCAFEBABEu));
    }

    [Test]
    public void LDUB_LoadUnsignedByte()
    {
        _bus.WriteMemory(0x2000, 0xAB);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // LDUB [%g1 + 0], %g2 => op3=0x01
        Execute(EncodeMemImm(2, 0x01, 1, 0));

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xABu));
    }

    [Test]
    public void LDSB_LoadSignedByte()
    {
        _bus.WriteMemory(0x2000, 0x80); // -128 signed
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // LDSB [%g1 + 0], %g2 => op3=0x09
        Execute(EncodeMemImm(2, 0x09, 1, 0));

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFFFF80u)); // sign-extended
    }

    [Test]
    public void LDUH_LoadUnsignedHalfword()
    {
        _bus.WriteMemory16(0x2000, 0xABCD);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // LDUH [%g1 + 0], %g2 => op3=0x02
        Execute(EncodeMemImm(2, 0x02, 1, 0));

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xABCDu));
    }

    [Test]
    public void LDSH_LoadSignedHalfword()
    {
        _bus.WriteMemory16(0x2000, 0x8000); // -32768 signed
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // LDSH [%g1 + 0], %g2 => op3=0x0A
        Execute(EncodeMemImm(2, 0x0A, 1, 0));

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0xFFFF8000u));
    }

    [Test]
    public void STB_StoreByte()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x42);

        // STB %g2, [%g1 + 0] => op3=0x05
        Execute(EncodeMemImm(2, 0x05, 1, 0));

        Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo(0x42));
    }

    [Test]
    public void STH_StoreHalfword()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xABCD);

        // STH %g2, [%g1 + 0] => op3=0x06
        Execute(EncodeMemImm(2, 0x06, 1, 0));

        Assert.That(_bus.ReadMemory16(0x2000), Is.EqualTo(0xABCDu));
    }

    [Test]
    public void LD_WithOffset()
    {
        _bus.WriteMemory32(0x2010, 0x12345678);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // LD [%g1 + 16], %g2
        Execute(EncodeMemImm(2, 0x00, 1, 16));

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x12345678u));
    }

    [Test]
    public void LDD_LoadDoubleword()
    {
        _bus.WriteMemory32(0x2000, 0x11111111);
        _bus.WriteMemory32(0x2004, 0x22222222);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // LDD [%g1 + 0], %g2 => op3=0x03, rd=2 (even)
        Execute(EncodeMemImm(2, 0x03, 1, 0));

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x11111111u));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0x22222222u));
    }

    [Test]
    public void STD_StoreDoubleword()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xBBBBBBBB);

        // STD %g2, [%g1 + 0] => op3=0x07, rd=2
        Execute(EncodeMemImm(2, 0x07, 1, 0));

        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xAAAAAAAAu));
        Assert.That(_bus.ReadMemory32(0x2004), Is.EqualTo(0xBBBBBBBBu));
    }

    [Test]
    public void LDSTUB_AtomicLoadStore()
    {
        _bus.WriteMemory(0x2000, 0x42);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // LDSTUB [%g1 + 0], %g2 => op3=0x0D
        Execute(EncodeMemImm(2, 0x0D, 1, 0));

        // g2 should have old value
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(0x42u));
        // Memory should now be 0xFF
        Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo(0xFF));
    }
}
