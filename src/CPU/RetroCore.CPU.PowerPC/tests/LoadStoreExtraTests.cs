// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class LoadStoreExtraTests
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

    // ── Atomic tests ───────────────────────────────────────────────────────

    [Test]
    public void LWARX_SetsReservation()
    {
        _bus.WriteMemory32(0x2000, 0x12345678);
        _cpu.State.GPR3 = 0x2000;
        _cpu.State.GPR4 = 0;
        // LWARX R5, R0, R3  opcode=31, RT=5, RA=0, RB=3, XO=20
        Execute(0x7CA01828);
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0x12345678u));
        Assert.That(_cpu.State.ReservationValid, Is.Not.EqualTo(0));
        Assert.That(_cpu.State.ReservationAddr, Is.EqualTo(0x2000u));
    }

    [Test]
    public void STWCX_Success_WhenReserved()
    {
        _cpu.State.GPR3 = 0x2000;
        _cpu.State.GPR5 = 0xDEADBEEF;
        _cpu.State.ReservationAddr = 0x2000;
        _cpu.State.ReservationValid = 1;
        // STWCX. R5, R0, R3  opcode=31, RS=5, RA=0, RB=3, XO=150, Rc=1
        Execute(0x7CA0192D);
        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xDEADBEEFu));
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & ConditionCodes.CR_EQ, Is.Not.EqualTo(0), "EQ set = success");
        Assert.That(_cpu.State.ReservationValid, Is.EqualTo(0));
    }

    [Test]
    public void STWCX_Fails_WhenNoReservation()
    {
        _cpu.State.GPR3 = 0x2000;
        _cpu.State.GPR5 = 0xDEADBEEF;
        _cpu.State.ReservationValid = 0;
        Execute(0x7CA0192D);
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & ConditionCodes.CR_EQ, Is.EqualTo(0), "EQ clear = failure");
    }

    // ── Byte-reversed tests ────────────────────────────────────────────────

    [Test]
    public void LWBRX_ByteReversed()
    {
        _bus.WriteMemory32(0x2000, 0x12345678); // Big-endian in memory
        _cpu.State.GPR3 = 0x2000;
        // LWBRX R4, R0, R3  opcode=31, XO=534
        Execute(0x7C801C2C);
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x78563412u)); // Reversed
    }

    [Test]
    public void LHBRX_ByteReversed()
    {
        _bus.WriteMemory16(0x2000, 0xABCD);
        _cpu.State.GPR3 = 0x2000;
        // LHBRX R4, R0, R3  opcode=31, XO=790
        Execute(0x7C801E2C);
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0xCDABu));
    }

    // ── Load/Store Multiple tests ──────────────────────────────────────────

    [Test]
    public void LMW_LoadMultipleWords()
    {
        for (int i = 28; i < 32; i++)
            _bus.WriteMemory32(0x3000 + (uint)((i - 28) * 4), (uint)(0x100 + i));
        _cpu.State.GPR3 = 0x3000;
        // LMW R28, 0(R3)  opcode=46, RT=28, RA=3, D=0
        Execute(0xBB830000);
        Assert.That(_cpu.State.GPR28, Is.EqualTo(0x11Cu));
        Assert.That(_cpu.State.GPR29, Is.EqualTo(0x11Du));
        Assert.That(_cpu.State.GPR30, Is.EqualTo(0x11Eu));
        Assert.That(_cpu.State.GPR31, Is.EqualTo(0x11Fu));
    }

    [Test]
    public void STMW_StoreMultipleWords()
    {
        RegisterAccess.WriteGPR(ref _cpu.State, 30, 0xAAAA);
        RegisterAccess.WriteGPR(ref _cpu.State, 31, 0xBBBB);
        _cpu.State.GPR3 = 0x4000;
        // STMW R30, 0(R3)  opcode=47, RS=30
        Execute(0xBFC30000);
        Assert.That(_bus.ReadMemory32(0x4000), Is.EqualTo(0xAAAAu));
        Assert.That(_bus.ReadMemory32(0x4004), Is.EqualTo(0xBBBBu));
    }

    // ── String load/store ──────────────────────────────────────────────────

    [Test]
    public void LSWI_LoadString()
    {
        _bus.WriteMemory(0x2000, 0x41); // 'A'
        _bus.WriteMemory(0x2001, 0x42); // 'B'
        _bus.WriteMemory(0x2002, 0x43); // 'C'
        _bus.WriteMemory(0x2003, 0x44); // 'D'
        _cpu.State.GPR3 = 0x2000;
        // LSWI R5, R3, 4  opcode=31, RT=5, RA=3, NB=4, XO=597
        Execute(0x7CA324AA);
        Assert.That(_cpu.State.GPR5, Is.EqualTo(0x41424344u)); // "ABCD" packed big-endian
    }

    // ── Indexed store variants ─────────────────────────────────────────────

    [Test]
    public void STWBRX_StoreByteReversed()
    {
        _cpu.State.GPR3 = 0x2000;
        _cpu.State.GPR5 = 0x12345678;
        // STWBRX R5, R0, R3  opcode=31, XO=662
        Execute(0x7CA01D2C);
        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0x78563412u));
    }
}
