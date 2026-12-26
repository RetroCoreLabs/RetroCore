// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class LoadStoreTests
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

    [Test]
    public void LWZ_LoadWord()
    {
        _bus.WriteMemory32(0x2000, 0xDEADBEEF);
        _cpu.State.GPR3 = 0x2000;
        // LWZ R4, 0(R3) → opcode 32, RT=4, RA=3, D=0
        Execute(0x80830000); // lwz r4, 0(r3)
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0xDEADBEEFu));
    }

    [Test]
    public void LWZ_WithDisplacement()
    {
        _bus.WriteMemory32(0x2010, 0x12345678);
        _cpu.State.GPR3 = 0x2000;
        Execute(0x80830010); // lwz r4, 16(r3)
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x12345678u));
    }

    [Test]
    public void LWZ_RA_Zero_UsesZero()
    {
        _bus.WriteMemory32(0x0100, 0xCAFEBABE);
        _cpu.State.GPR0 = 0xFFFF; // Should NOT be used
        Execute(0x80600100); // lwz r3, 0x100(r0)  →  r3 = MEM[0x100]
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0xCAFEBABEu));
    }

    [Test]
    public void LWZU_UpdatesRA()
    {
        _bus.WriteMemory32(0x2004, 0x11223344);
        _cpu.State.GPR3 = 0x2000;
        // LWZU R4, 4(R3) → loads MEM[0x2004], updates R3 to 0x2004
        Execute(0x84830004); // lwzu r4, 4(r3)
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x11223344u));
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x2004u));
    }

    [Test]
    public void STW_StoreWord()
    {
        _cpu.State.GPR3 = 0x2000;
        _cpu.State.GPR4 = 0xFEEDFACE;
        // STW R4, 0(R3)
        Execute(0x90830000); // stw r4, 0(r3)
        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xFEEDFACEu));
    }

    [Test]
    public void STWU_StoresAndUpdates()
    {
        _cpu.State.GPR1 = 0x3000; // Stack pointer
        _cpu.State.GPR5 = 0xAAAABBBB;
        // STWU R5, -16(R1) → store at 0x2FF0, update R1 to 0x2FF0
        Execute(0x94A1FFF0); // stwu r5, -16(r1)
        Assert.That(_bus.ReadMemory32(0x2FF0), Is.EqualTo(0xAAAABBBBu));
        Assert.That(_cpu.State.GPR1, Is.EqualTo(0x2FF0u));
    }

    [Test]
    public void LBZ_LoadByte_ZeroExtend()
    {
        _bus.WriteMemory(0x2000, 0xAB);
        _cpu.State.GPR3 = 0x2000;
        Execute(0x88830000); // lbz r4, 0(r3)
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0xABu)); // Zero extended
    }

    [Test]
    public void LHZ_LoadHalf_ZeroExtend()
    {
        _bus.WriteMemory16(0x2000, 0xBEEF);
        _cpu.State.GPR3 = 0x2000;
        Execute(0xA0830000); // lhz r4, 0(r3)
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0xBEEFu));
    }

    [Test]
    public void LHA_LoadHalf_SignExtend()
    {
        _bus.WriteMemory16(0x2000, 0xFF80); // -128 as signed short
        _cpu.State.GPR3 = 0x2000;
        Execute(0xA8830000); // lha r4, 0(r3)
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0xFFFFFF80u)); // Sign extended
    }

    [Test]
    public void STB_StoreByte()
    {
        _cpu.State.GPR3 = 0x2000;
        _cpu.State.GPR4 = 0x12345642;
        Execute(0x98830000); // stb r4, 0(r3)
        Assert.That(_bus.ReadMemory(0x2000), Is.EqualTo(0x42)); // Low byte only
    }

    [Test]
    public void STH_StoreHalf()
    {
        _cpu.State.GPR3 = 0x2000;
        _cpu.State.GPR4 = 0x1234ABCD;
        Execute(0xB0830000); // sth r4, 0(r3)
        Assert.That(_bus.ReadMemory16(0x2000), Is.EqualTo(0xABCDu)); // Low halfword
    }
}
