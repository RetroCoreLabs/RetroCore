// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests;

/// <summary>
/// Comprehensive tests for MC68020 arithmetic instructions:
/// MULL (MULS.L/MULU.L) — 32×32→32 or 32×32→64 multiply
/// DIVL (DIVS.L/DIVU.L) — 32÷32 or 64÷32 divide with remainder
/// EXTB — sign-extend byte to long (68020+)
///
/// Reference: M68000 Programmer's Reference Manual, Ghidra 68000.sinc.
/// </summary>
[TestFixture]
public class MC68K_020ArithmeticFullTests
{
    private MockSystemBus _bus = null!;
    private MC68KCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new MockSystemBus();
        _bus.WriteLong(0x000000, 0x00010000); // Initial SSP
        _bus.WriteLong(0x000004, 0x00001000); // Initial PC
        _bus.WriteLong(0x000010, 0x00002000); // Illegal instruction vector
        _bus.WriteLong(0x000014, 0x00003000); // Divide-by-zero vector

        _cpu = new MC68KCpu(_bus, CpuLevel.M68020);
        _cpu.Reset();
    }

    private int Execute(ushort opcode)
    {
        _bus.WriteWord(_cpu.State.PC, opcode);
        return _cpu.ExecuteOneSafe();
    }

    private int Execute(ushort opcode, ushort ext1)
    {
        uint pc = _cpu.State.PC;
        _bus.WriteWord(pc, opcode);
        _bus.WriteWord(pc + 2, ext1);
        return _cpu.ExecuteOneSafe();
    }

    // MULL extension word: Dd(3) in bits 14-12, signed(1) bit 11, 64bit(1) bit 10, Dr(3) in bits 2-0
    private static ushort MullExt(int dd, bool isSigned, bool is64bit, int dr = 0)
    {
        int ext = (dd & 7) << 12;
        if (isSigned) ext |= 0x0800;
        if (is64bit) ext |= 0x0400;
        ext |= (dr & 7);
        return (ushort)ext;
    }

    // DIVL extension word: Dq(3) in bits 14-12, signed(1) bit 11, 64bit(1) bit 10, Dr(3) in bits 2-0
    private static ushort DivlExt(int dq, bool isSigned, bool is64bit, int dr = 0)
    {
        int ext = (dq & 7) << 12;
        if (isSigned) ext |= 0x0800;
        if (is64bit) ext |= 0x0400;
        ext |= (dr & 7);
        return (ushort)ext;
    }

    #region MULU.L — Unsigned 32×32→32

    [Test]
    public void MULU_Long_32x32_Basic()
    {
        _cpu.State.D0 = 100;
        _cpu.State.D1 = 200;
        // MULU.L D1,D0: opcode=0x4C01, ext=D0 unsigned 32-bit
        Execute(0x4C01, MullExt(0, false, false));
        Assert.That(_cpu.State.D0, Is.EqualTo(20000u));
    }

    [Test]
    public void MULU_Long_32x32_Zero()
    {
        _cpu.State.D0 = 0;
        _cpu.State.D1 = 12345;
        Execute(0x4C01, MullExt(0, false, false));
        Assert.That(_cpu.State.D0, Is.EqualTo(0u));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z flag set for zero result");
    }

    [Test]
    public void MULU_Long_32x32_LargeValues()
    {
        _cpu.State.D0 = 0x10000;
        _cpu.State.D1 = 0x10000;
        Execute(0x4C01, MullExt(0, false, false));
        // 0x10000 * 0x10000 = 0x100000000 — truncated to 32 bits = 0
        Assert.That(_cpu.State.D0, Is.EqualTo(0u));
    }

    #endregion

    #region MULU.L — Unsigned 32×32→64

    [Test]
    public void MULU_Long_64bit_Basic()
    {
        _cpu.State.D0 = 0x10000;
        _cpu.State.D1 = 0x10000;
        // MULU.L D1,D2:D0 — 64-bit result in D2(high):D0(low)
        Execute(0x4C01, MullExt(0, false, true, 2));
        Assert.That(_cpu.State.D0, Is.EqualTo(0x00000000u), "Low 32 bits");
        Assert.That(_cpu.State.D2, Is.EqualTo(0x00000001u), "High 32 bits");
    }

    [Test]
    public void MULU_Long_64bit_MaxValues()
    {
        _cpu.State.D0 = 0xFFFFFFFF;
        _cpu.State.D1 = 0xFFFFFFFF;
        // 0xFFFFFFFF * 0xFFFFFFFF = 0xFFFFFFFE00000001
        Execute(0x4C01, MullExt(0, false, true, 2));
        Assert.That(_cpu.State.D0, Is.EqualTo(0x00000001u));
        Assert.That(_cpu.State.D2, Is.EqualTo(0xFFFFFFFEu));
    }

    #endregion

    #region MULS.L — Signed 32×32→32

    [Test]
    public void MULS_Long_32x32_PositiveTimesPositive()
    {
        _cpu.State.D0 = 7;
        _cpu.State.D1 = 6;
        Execute(0x4C01, MullExt(0, true, false)); // signed, 32-bit
        Assert.That(_cpu.State.D0, Is.EqualTo(42u));
    }

    [Test]
    public void MULS_Long_32x32_NegativeTimesPositive()
    {
        _cpu.State.D0 = unchecked((uint)-5);
        _cpu.State.D1 = 3;
        Execute(0x4C01, MullExt(0, true, false));
        Assert.That(_cpu.State.D0, Is.EqualTo(unchecked((uint)-15)));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x08, Is.Not.EqualTo(0), "N flag set for negative result");
    }

    [Test]
    public void MULS_Long_32x32_NegativeTimesNegative()
    {
        _cpu.State.D0 = unchecked((uint)-4);
        _cpu.State.D1 = unchecked((uint)-3);
        Execute(0x4C01, MullExt(0, true, false));
        Assert.That(_cpu.State.D0, Is.EqualTo(12u));
    }

    #endregion

    #region MULS.L — Signed 32×32→64

    [Test]
    public void MULS_Long_64bit_NegativeResult()
    {
        _cpu.State.D0 = unchecked((uint)-1);
        _cpu.State.D1 = 5;
        // -1 * 5 = -5 → 64-bit: 0xFFFFFFFFFFFFFFFB
        Execute(0x4C01, MullExt(0, true, true, 2));
        Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFFFBu), "Low 32 bits of -5");
        Assert.That(_cpu.State.D2, Is.EqualTo(0xFFFFFFFFu), "High 32 bits of -5");
    }

    #endregion

    #region MULL flags

    [Test]
    public void MULL_ClearsC()
    {
        _cpu.State.CFlag = 0x100; // set C before
        _cpu.State.D0 = 2;
        _cpu.State.D1 = 3;
        Execute(0x4C01, MullExt(0, false, false));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x01, Is.EqualTo(0), "C always cleared by MULL");
    }

    #endregion

    #region DIVU.L — Unsigned 32÷32

    [Test]
    public void DIVU_Long_Basic()
    {
        _cpu.State.D0 = 100;
        _cpu.State.D1 = 7;
        // DIVU.L D1,D0: opcode=0x4C41, ext=D0 unsigned 32-bit
        Execute(0x4C41, DivlExt(0, false, false, 0));
        Assert.That(_cpu.State.D0, Is.EqualTo(14u)); // 100/7=14
    }

    [Test]
    public void DIVU_Long_WithRemainder()
    {
        _cpu.State.D0 = 100;
        _cpu.State.D1 = 7;
        // DIVU.L D1,D2:D0 — quotient in D0, remainder in D2
        Execute(0x4C41, DivlExt(0, false, false, 2));
        Assert.That(_cpu.State.D0, Is.EqualTo(14u), "Quotient");
        Assert.That(_cpu.State.D2, Is.EqualTo(2u), "Remainder (100 - 14*7 = 2)");
    }

    [Test]
    public void DIVU_Long_ExactDivision()
    {
        _cpu.State.D0 = 42;
        _cpu.State.D1 = 6;
        Execute(0x4C41, DivlExt(0, false, false, 2));
        Assert.That(_cpu.State.D0, Is.EqualTo(7u));
        Assert.That(_cpu.State.D2, Is.EqualTo(0u), "No remainder");
    }

    [Test]
    public void DIVU_Long_DivideByZero_Traps()
    {
        _cpu.State.D0 = 100;
        _cpu.State.D1 = 0;
        Execute(0x4C41, DivlExt(0, false, false, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x3000u), "Should vector to divide-by-zero handler");
    }

    [Test]
    public void DIVU_Long_ZeroDividend()
    {
        _cpu.State.D0 = 0;
        _cpu.State.D1 = 42;
        Execute(0x4C41, DivlExt(0, false, false, 0));
        Assert.That(_cpu.State.D0, Is.EqualTo(0u));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z flag set");
    }

    #endregion

    #region DIVS.L — Signed 32÷32

    [Test]
    public void DIVS_Long_PositiveDivision()
    {
        _cpu.State.D0 = 100;
        _cpu.State.D1 = 7;
        Execute(0x4C41, DivlExt(0, true, false, 2)); // signed
        Assert.That(_cpu.State.D0, Is.EqualTo(14u));
        Assert.That(_cpu.State.D2, Is.EqualTo(2u));
    }

    [Test]
    public void DIVS_Long_NegativeDividend()
    {
        _cpu.State.D0 = unchecked((uint)-100);
        _cpu.State.D1 = 7;
        Execute(0x4C41, DivlExt(0, true, false, 2));
        Assert.That(_cpu.State.D0, Is.EqualTo(unchecked((uint)-14)));
        // Remainder: -100 - (-14 * 7) = -100 + 98 = -2
        Assert.That(_cpu.State.D2, Is.EqualTo(unchecked((uint)-2)));
    }

    [Test]
    public void DIVS_Long_NegativeDivisor()
    {
        _cpu.State.D0 = 100;
        _cpu.State.D1 = unchecked((uint)-7);
        Execute(0x4C41, DivlExt(0, true, false, 0));
        Assert.That(_cpu.State.D0, Is.EqualTo(unchecked((uint)-14)));
    }

    [Test]
    public void DIVS_Long_DivideByZero_Traps()
    {
        _cpu.State.D0 = unchecked((uint)-100);
        _cpu.State.D1 = 0;
        Execute(0x4C41, DivlExt(0, true, false, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x3000u));
    }

    #endregion

    #region DIVL flags

    [Test]
    public void DIVL_ClearsC()
    {
        _cpu.State.CFlag = 0x100;
        _cpu.State.D0 = 10;
        _cpu.State.D1 = 3;
        Execute(0x4C41, DivlExt(0, false, false, 0));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x01, Is.EqualTo(0), "C always cleared by DIVL");
    }

    #endregion

    #region EXTB — Sign-extend byte to long (68020+)

    [Test]
    public void EXTB_PositiveByte()
    {
        _cpu.State.D0 = 0xABCD007F;
        Execute(0x49C0); // EXTB.L D0
        Assert.That(_cpu.State.D0, Is.EqualTo(0x0000007Fu));
    }

    [Test]
    public void EXTB_NegativeByte()
    {
        _cpu.State.D0 = 0x00000080;
        Execute(0x49C0);
        Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFF80u));
    }

    [Test]
    public void EXTB_Zero()
    {
        _cpu.State.D0 = 0xFFFF0000;
        Execute(0x49C0);
        Assert.That(_cpu.State.D0, Is.EqualTo(0u));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z flag set");
    }

    [Test]
    public void EXTB_AllOnes()
    {
        _cpu.State.D0 = 0x000000FF;
        Execute(0x49C0);
        Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFFFFu));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x08, Is.Not.EqualTo(0), "N flag set");
    }

    [Test]
    public void EXTB_OtherRegisters()
    {
        // EXTB.L D3: opcode = 0x49C0 + 3 = 0x49C3
        _cpu.State.D3 = 0xABCDEF80;
        Execute(0x49C3);
        Assert.That(_cpu.State.D3, Is.EqualTo(0xFFFFFF80u));
    }

    [Test]
    public void EXTB_ClearsVC()
    {
        _cpu.State.VFlag = 0x80;
        _cpu.State.CFlag = 0x100;
        _cpu.State.D0 = 0x42;
        Execute(0x49C0);
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x01, Is.EqualTo(0), "C cleared");
        Assert.That(sr & 0x02, Is.EqualTo(0), "V cleared");
    }

    [Test]
    public void EXTB_IllegalOn68000()
    {
        var bus68k = new MockSystemBus();
        bus68k.WriteLong(0x000000, 0x00010000);
        bus68k.WriteLong(0x000004, 0x00001000);
        bus68k.WriteLong(0x000010, 0x00002000); // Illegal vector

        var cpu68k = new MC68KCpu(bus68k, CpuLevel.M68000);
        cpu68k.Reset();

        bus68k.WriteWord(cpu68k.State.PC, 0x49C0);
        cpu68k.ExecuteOneSafe();

        Assert.That(cpu68k.State.PC, Is.EqualTo(0x2000u), "EXTB should be illegal on 68000");
    }

    #endregion

    #region PC advancement

    [Test]
    public void EXTB_AdvancesPC_By2()
    {
        uint pcBefore = _cpu.State.PC;
        _cpu.State.D0 = 0x42;
        Execute(0x49C0);
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
    }

    [Test]
    public void MULL_AdvancesPC_By4()
    {
        uint pcBefore = _cpu.State.PC;
        _cpu.State.D0 = 2;
        _cpu.State.D1 = 3;
        Execute(0x4C01, MullExt(0, false, false));
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 4));
    }

    [Test]
    public void DIVL_AdvancesPC_By4()
    {
        uint pcBefore = _cpu.State.PC;
        _cpu.State.D0 = 10;
        _cpu.State.D1 = 3;
        Execute(0x4C41, DivlExt(0, false, false, 0));
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 4));
    }

    #endregion
}
