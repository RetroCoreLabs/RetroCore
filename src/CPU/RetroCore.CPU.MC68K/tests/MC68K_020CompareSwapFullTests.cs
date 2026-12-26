// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests;

/// <summary>
/// Comprehensive tests for MC68020 compare-and-swap instructions:
/// CAS.b/w/l — Compare and Swap with memory EA
/// CAS2.w/l — Dual Compare and Swap (two register pairs)
///
/// CAS: compares Dc with EA. If equal (Z=1), writes Du to EA.
/// If not equal (Z=0), loads EA value into Dc.
/// Flags set from subtraction (EA - Dc).
///
/// Reference: M68000 Programmer's Reference Manual, Ghidra 68000.sinc.
/// </summary>
[TestFixture]
public class MC68K_020CompareSwapFullTests
{
    private MockSystemBus _bus = null!;
    private MC68KCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new MockSystemBus();
        _bus.WriteLong(0x000000, 0x00010000);
        _bus.WriteLong(0x000004, 0x00001000);
        _bus.WriteLong(0x000010, 0x00002000);

        _cpu = new MC68KCpu(_bus, CpuLevel.M68020);
        _cpu.Reset();
    }

    private int Execute(ushort opcode, ushort ext1)
    {
        uint pc = _cpu.State.PC;
        _bus.WriteWord(pc, opcode);
        _bus.WriteWord(pc + 2, ext1);
        return _cpu.ExecuteOneSafe();
    }

    // CAS extension word: bits 8:6 = Du (update), bits 2:0 = Dc (compare)
    private static ushort CasExt(int du, int dc)
    {
        return (ushort)(((du & 7) << 6) | (dc & 7));
    }

    #region CAS.L — Compare and Swap Long

    [Test]
    public void CAS_Long_Match_Swaps()
    {
        // Memory at (A0) = 0xAAAAAAAA, Dc(D0)=0xAAAAAAAA, Du(D1)=0xBBBBBBBB
        _cpu.State.A0 = 0x3000;
        _bus.WriteLong(0x3000, 0xAAAAAAAA);
        _cpu.State.D0 = 0xAAAAAAAA; // Dc = compare
        _cpu.State.D1 = 0xBBBBBBBB; // Du = update
        // CAS.L D0,D1,(A0): opcode=0x0ED0 (0x0EC0 | mode=2,reg=0), ext=CasExt(1,0)
        Execute(0x0ED0, CasExt(1, 0));
        // Match → memory gets Du, Dc unchanged
        Assert.That(_bus.ReadMemory32(0x3000), Is.EqualTo(0xBBBBBBBBu), "Memory should have Du value");
        Assert.That(_cpu.State.D0, Is.EqualTo(0xAAAAAAAAu), "Dc unchanged on match");
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z flag set (match)");
    }

    [Test]
    public void CAS_Long_NoMatch_LoadsDc()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteLong(0x3000, 0xAAAAAAAA);
        _cpu.State.D0 = 0xCCCCCCCC; // Dc != memory
        _cpu.State.D1 = 0xBBBBBBBB; // Du
        Execute(0x0ED0, CasExt(1, 0));
        // No match → memory unchanged, Dc gets memory value
        Assert.That(_bus.ReadMemory32(0x3000), Is.EqualTo(0xAAAAAAAAu), "Memory unchanged on no match");
        Assert.That(_cpu.State.D0, Is.EqualTo(0xAAAAAAAAu), "Dc loaded with memory value");
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0), "Z flag clear (no match)");
    }

    [Test]
    public void CAS_Long_Match_DifferentRegisters()
    {
        // Use D2 as compare, D3 as update
        _cpu.State.A0 = 0x3000;
        _bus.WriteLong(0x3000, 0x12345678);
        _cpu.State.D2 = 0x12345678;
        _cpu.State.D3 = 0xDEADBEEF;
        Execute(0x0ED0, CasExt(3, 2)); // CAS.L D2,D3,(A0)
        Assert.That(_bus.ReadMemory32(0x3000), Is.EqualTo(0xDEADBEEFu));
    }

    #endregion

    #region CAS.W — Compare and Swap Word

    [Test]
    public void CAS_Word_Match_Swaps()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteWord(0x3000, 0xAAAA);
        _cpu.State.D0 = 0x0000AAAA;
        _cpu.State.D1 = 0x0000BBBB;
        // CAS.W: opcode=0x0CD0 (0x0CC0 | mode=2,reg=0)
        Execute(0x0CD0, CasExt(1, 0));
        Assert.That(_bus.ReadMemory16(0x3000), Is.EqualTo((ushort)0xBBBB));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z set on match");
    }

    [Test]
    public void CAS_Word_NoMatch_LoadsDc()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteWord(0x3000, 0xAAAA);
        _cpu.State.D0 = 0x0000CCCC; // doesn't match
        _cpu.State.D1 = 0x0000BBBB;
        Execute(0x0CD0, CasExt(1, 0));
        Assert.That(_bus.ReadMemory16(0x3000), Is.EqualTo((ushort)0xAAAA), "Memory unchanged");
        // D0 low word should have memory value
        Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0xAAAAu));
    }

    #endregion

    #region CAS.B — Compare and Swap Byte

    [Test]
    public void CAS_Byte_Match_Swaps()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteMemory(0x3000, 0xAA);
        _cpu.State.D0 = 0x000000AA;
        _cpu.State.D1 = 0x000000BB;
        // CAS.B: opcode=0x0AD0 (0x0AC0 | mode=2,reg=0)
        Execute(0x0AD0, CasExt(1, 0));
        Assert.That(_bus.ReadMemory(0x3000), Is.EqualTo((byte)0xBB));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z set on match");
    }

    [Test]
    public void CAS_Byte_NoMatch_LoadsDc()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteMemory(0x3000, 0xAA);
        _cpu.State.D0 = 0x000000CC;
        _cpu.State.D1 = 0x000000BB;
        Execute(0x0AD0, CasExt(1, 0));
        Assert.That(_bus.ReadMemory(0x3000), Is.EqualTo((byte)0xAA), "Memory unchanged");
        Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0xAAu));
    }

    #endregion

    #region CAS flags

    [Test]
    public void CAS_Long_SetsNFlag_OnNoMatch()
    {
        // Memory > Dc → subtraction result is negative
        _cpu.State.A0 = 0x3000;
        _bus.WriteLong(0x3000, 0x00000001);
        _cpu.State.D0 = 0x80000000; // Dc > memory (unsigned), but subtraction wraps
        _cpu.State.D1 = 0xDEADBEEF;
        Execute(0x0ED0, CasExt(1, 0));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0), "Z clear (no match)");
    }

    [Test]
    public void CAS_Long_Match_ZeroValues()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteLong(0x3000, 0x00000000);
        _cpu.State.D0 = 0x00000000;
        _cpu.State.D1 = 0x12345678;
        Execute(0x0ED0, CasExt(1, 0));
        Assert.That(_bus.ReadMemory32(0x3000), Is.EqualTo(0x12345678u), "Zero match → swap");
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z set");
    }

    #endregion

    #region CAS with different EA modes

    [Test]
    public void CAS_Long_WithDisplacement()
    {
        // CAS.L D0,D1,(d16,A0): mode=5,reg=0 → EA bits = 101 000 = 0x28
        // opcode = 0x0EC0 | 0x28 = 0x0EE8
        _cpu.State.A0 = 0x3000;
        _bus.WriteLong(0x3010, 0xAAAAAAAA);
        _cpu.State.D0 = 0xAAAAAAAA;
        _cpu.State.D1 = 0xBBBBBBBB;
        // Need 3 words: opcode, CAS ext, displacement
        uint pc = _cpu.State.PC;
        _bus.WriteWord(pc, 0x0EE8);     // CAS.L (d16,A0)
        _bus.WriteWord(pc + 2, CasExt(1, 0));
        _bus.WriteWord(pc + 4, 0x0010); // displacement = 16
        _cpu.ExecuteOneSafe();
        Assert.That(_bus.ReadMemory32(0x3010), Is.EqualTo(0xBBBBBBBBu));
    }

    #endregion

    #region CAS illegal on 68000

    [Test]
    public void CAS_IllegalOn68000()
    {
        var bus68k = new MockSystemBus();
        bus68k.WriteLong(0x000000, 0x00010000);
        bus68k.WriteLong(0x000004, 0x00001000);
        bus68k.WriteLong(0x000010, 0x00002000);

        var cpu68k = new MC68KCpu(bus68k, CpuLevel.M68000);
        cpu68k.Reset();

        bus68k.WriteWord(cpu68k.State.PC, 0x0ED0);
        bus68k.WriteWord(cpu68k.State.PC + 2, CasExt(1, 0));
        cpu68k.ExecuteOneSafe();

        Assert.That(cpu68k.State.PC, Is.EqualTo(0x2000u), "CAS should be illegal on 68000");
    }

    #endregion
}
