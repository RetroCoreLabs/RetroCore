// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests;

/// <summary>
/// Comprehensive tests for MC68020 control flow and bounds instructions:
/// TRAPcc — Trap on condition (vector 7), no-operand/word/long variants
/// CHK2/CMP2 — Check/Compare register against bounds (byte/word/long)
/// CALLM/RTM — Module call/return (stubbed)
///
/// Reference: M68000 Programmer's Reference Manual, Ghidra 68000.sinc.
/// </summary>
[TestFixture]
public class MC68K_020ControlFullTests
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
        _bus.WriteLong(0x00001C, 0x00004000); // TRAPV vector (vector 7)
        _bus.WriteLong(0x000018, 0x00005000); // CHK vector (vector 6)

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

    #region TRAPcc — No operand (2 bytes)

    // TRAPcc no-operand: 0101cccc11111100 → 0x50FC | (cond << 8)
    private static ushort TrapccNone(int cond) => (ushort)(0x50FC | ((cond & 0xF) << 8));

    // TRAPcc word operand: 0101cccc11111010 → 0x50FA | (cond << 8)
    private static ushort TrapccWord(int cond) => (ushort)(0x50FA | ((cond & 0xF) << 8));

    [Test]
    public void TRAPcc_True_AlwaysTraps()
    {
        // TRAPT (condition=0, but True = always trap... wait, let me check)
        // Condition 0 = True (always), 1 = False (never) for TRAPcc
        // Actually: condition codes are same as Scc/Bcc:
        //   0=T(always), 1=F(never), 2=HI, 3=LS, 4=CC, 5=CS, 6=NE, 7=EQ, etc.
        Execute(TrapccNone(0)); // TRAPT — always true
        Assert.That(_cpu.State.PC, Is.EqualTo(0x4000u), "TRAPT should trap to vector 7");
    }

    [Test]
    public void TRAPcc_False_NeverTraps()
    {
        uint pcBefore = _cpu.State.PC;
        Execute(TrapccNone(1)); // TRAPF — never true
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2), "TRAPF should not trap");
    }

    [Test]
    public void TRAPcc_EQ_Taken_WhenZSet()
    {
        _cpu.State.NotZFlag = 0; // Z=1
        Execute(TrapccNone(7)); // TRAPEQ
        Assert.That(_cpu.State.PC, Is.EqualTo(0x4000u));
    }

    [Test]
    public void TRAPcc_EQ_NotTaken_WhenZClear()
    {
        _cpu.State.NotZFlag = 1; // Z=0
        uint pcBefore = _cpu.State.PC;
        Execute(TrapccNone(7)); // TRAPEQ
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
    }

    [Test]
    public void TRAPcc_NE_Taken_WhenZClear()
    {
        _cpu.State.NotZFlag = 1; // Z=0
        Execute(TrapccNone(6)); // TRAPNE
        Assert.That(_cpu.State.PC, Is.EqualTo(0x4000u));
    }

    [Test]
    public void TRAPcc_CS_Taken_WhenCSet()
    {
        _cpu.State.CFlag = 0x100; // C=1
        Execute(TrapccNone(5)); // TRAPCS
        Assert.That(_cpu.State.PC, Is.EqualTo(0x4000u));
    }

    [Test]
    public void TRAPcc_CC_NotTaken_WhenCSet()
    {
        _cpu.State.CFlag = 0x100; // C=1
        uint pcBefore = _cpu.State.PC;
        Execute(TrapccNone(4)); // TRAPCC (carry clear)
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
    }

    #endregion

    #region TRAPcc — Word operand (4 bytes)

    [Test]
    public void TRAPcc_Word_True_Traps()
    {
        Execute(TrapccWord(0), 0x1234); // TRAPT.W #$1234
        Assert.That(_cpu.State.PC, Is.EqualTo(0x4000u));
    }

    [Test]
    public void TRAPcc_Word_False_SkipsOperand()
    {
        uint pcBefore = _cpu.State.PC;
        Execute(TrapccWord(1), 0x1234); // TRAPF.W #$1234
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 4), "Should skip past word operand");
    }

    #endregion

    #region TRAPcc — Long operand (6 bytes)

    [Test]
    public void TRAPcc_Long_False_SkipsOperand()
    {
        // TRAPF.L: 0x51FB followed by 4 bytes
        uint pc = _cpu.State.PC;
        _bus.WriteWord(pc, 0x51FB); // TRAPF.L
        _bus.WriteLong(pc + 2, 0xDEADBEEF);
        _cpu.ExecuteOneSafe();
        Assert.That(_cpu.State.PC, Is.EqualTo(pc + 6), "Should skip past long operand");
    }

    #endregion

    #region CHK2/CMP2 — Byte bounds checking

    // CHK2/CMP2 extension word: register(4) in bits 15:12, CHK2 flag in bit 11
    private static ushort Chk2Ext(int reg, bool isChk2)
    {
        return (ushort)(((reg & 0xF) << 12) | (isChk2 ? 0x0800 : 0));
    }

    [Test]
    public void CMP2_Byte_InBounds_ClearC()
    {
        // Bounds at (A0): lower=10, upper=20. D0=15 → in bounds
        _cpu.State.A0 = 0x3000;
        _bus.WriteMemory(0x3000, 10);  // lower bound
        _bus.WriteMemory(0x3001, 20);  // upper bound
        _cpu.State.D0 = 15;
        // CMP2.B (A0),D0: opcode=0x00D0 (0x00C0 | mode=2,reg=0), ext=CMP2 D0
        Execute(0x00D0, Chk2Ext(0, false));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x01, Is.EqualTo(0), "C clear (in bounds)");
    }

    [Test]
    public void CMP2_Byte_OutOfBounds_SetC()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteMemory(0x3000, 10);
        _bus.WriteMemory(0x3001, 20);
        _cpu.State.D0 = 25; // out of bounds
        Execute(0x00D0, Chk2Ext(0, false));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x01, Is.EqualTo(0x01), "C set (out of bounds)");
    }

    [Test]
    public void CMP2_Byte_EqualLower_SetZ()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteMemory(0x3000, 10);
        _bus.WriteMemory(0x3001, 20);
        _cpu.State.D0 = 10; // equals lower bound
        Execute(0x00D0, Chk2Ext(0, false));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z set (equals bound)");
        Assert.That(sr & 0x01, Is.EqualTo(0), "C clear (on boundary = in bounds)");
    }

    [Test]
    public void CMP2_Byte_EqualUpper_SetZ()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteMemory(0x3000, 10);
        _bus.WriteMemory(0x3001, 20);
        _cpu.State.D0 = 20;
        Execute(0x00D0, Chk2Ext(0, false));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z set (equals bound)");
    }

    [Test]
    public void CHK2_Byte_OutOfBounds_Traps()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteMemory(0x3000, 10);
        _bus.WriteMemory(0x3001, 20);
        _cpu.State.D0 = 5; // below lower bound
        Execute(0x00D0, Chk2Ext(0, true)); // CHK2 (bit 11 set)
        Assert.That(_cpu.State.PC, Is.EqualTo(0x5000u), "CHK2 out of bounds → CHK trap (vector 6)");
    }

    [Test]
    public void CHK2_Byte_InBounds_NoTrap()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteMemory(0x3000, 10);
        _bus.WriteMemory(0x3001, 20);
        _cpu.State.D0 = 15;
        uint pcBefore = _cpu.State.PC;
        Execute(0x00D0, Chk2Ext(0, true));
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 4), "CHK2 in bounds → no trap");
    }

    #endregion

    #region CHK2/CMP2 — Long bounds checking

    [Test]
    public void CMP2_Long_InBounds()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteLong(0x3000, 0x00001000); // lower
        _bus.WriteLong(0x3004, 0x00002000); // upper
        _cpu.State.D0 = 0x00001500;
        // CMP2.L (A0),D0: opcode=0x04D0 (0x04C0 | mode=2,reg=0)
        Execute(0x04D0, Chk2Ext(0, false));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x01, Is.EqualTo(0), "C clear (in bounds)");
    }

    [Test]
    public void CMP2_Long_OutOfBounds()
    {
        _cpu.State.A0 = 0x3000;
        _bus.WriteLong(0x3000, 0x00001000);
        _bus.WriteLong(0x3004, 0x00002000);
        _cpu.State.D0 = 0x00003000; // above upper
        Execute(0x04D0, Chk2Ext(0, false));
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x01, Is.EqualTo(0x01), "C set (out of bounds)");
    }

    #endregion

    #region CALLM/RTM — Module call/return (stubbed)

    [Test]
    public void CALLM_DoesNotCrash()
    {
        // CALLM #8,(A0): opcode=0x06D0, ext=0x0008
        _cpu.State.A0 = 0x3000;
        uint pcBefore = _cpu.State.PC;
        Execute(0x06D0, 0x0008);
        // Stubbed — should just advance PC past opcode + ext + EA
        Assert.That(_cpu.State.PC, Is.Not.EqualTo(pcBefore), "PC should advance");
    }

    [Test]
    public void RTM_DoesNotCrash()
    {
        // RTM D0: opcode=0x06C0
        uint pcBefore = _cpu.State.PC;
        Execute(0x06C0);
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2), "RTM should advance PC by 2");
    }

    #endregion
}
