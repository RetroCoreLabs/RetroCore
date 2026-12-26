// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests;

/// <summary>
/// Comprehensive tests for MC68010+ miscellaneous instructions:
/// RTD — Return and Deallocate (68010+)
/// LINK.L — Link with 32-bit displacement (68020+)
/// BKPT — Breakpoint (68010+)
/// PACK — Pack BCD (68020+)
/// UNPK — Unpack BCD (68020+)
/// EXTB — tested in ArithmeticFullTests
///
/// Reference: M68000 Programmer's Reference Manual.
/// </summary>
[TestFixture]
public class MC68K_010MiscFullTests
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
        _bus.WriteLong(0x000030, 0x00006000); // Breakpoint vector (vector 12 = 0x30)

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

    #region RTD — Return and Deallocate (68010+)

    [Test]
    public void RTD_BasicReturn()
    {
        // Set up: push return address 0x2000 on stack, then RTD #8
        uint sp = RegisterAccess.ReadA(ref _cpu.State, 7);
        sp -= 4;
        _bus.WriteLong(sp, 0x00002000); // return address
        RegisterAccess.WriteA(ref _cpu.State, 7, sp);

        uint spBefore = sp;
        // RTD #8: opcode=0x4E74, displacement=8
        Execute(0x4E74, 0x0008);
        Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u), "PC = popped return address");
        // SP = old SP + 4 (pop) + 8 (displacement) = spBefore + 12
        Assert.That(RegisterAccess.ReadA(ref _cpu.State, 7), Is.EqualTo(spBefore + 12));
    }

    [Test]
    public void RTD_NegativeDisplacement()
    {
        uint sp = RegisterAccess.ReadA(ref _cpu.State, 7);
        sp -= 4;
        _bus.WriteLong(sp, 0x00002000);
        RegisterAccess.WriteA(ref _cpu.State, 7, sp);

        uint spBefore = sp;
        // RTD #-4: displacement = -4 (0xFFFC)
        Execute(0x4E74, 0xFFFC);
        Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u));
        // SP = spBefore + 4 (pop) + (-4) = spBefore
        Assert.That(RegisterAccess.ReadA(ref _cpu.State, 7), Is.EqualTo(spBefore));
    }

    [Test]
    public void RTD_ZeroDisplacement()
    {
        uint sp = RegisterAccess.ReadA(ref _cpu.State, 7);
        sp -= 4;
        _bus.WriteLong(sp, 0x00003000);
        RegisterAccess.WriteA(ref _cpu.State, 7, sp);

        uint spBefore = sp;
        Execute(0x4E74, 0x0000); // RTD #0 = same as RTS
        Assert.That(_cpu.State.PC, Is.EqualTo(0x3000u));
        Assert.That(RegisterAccess.ReadA(ref _cpu.State, 7), Is.EqualTo(spBefore + 4));
    }

    #endregion

    #region LINK.L — Link with 32-bit displacement (68020+)

    [Test]
    public void LINK_Long_BasicFrame()
    {
        // LINK.L A6,#-100
        uint spBefore = RegisterAccess.ReadA(ref _cpu.State, 7);
        _cpu.State.A6 = 0xAAAAAAAA;

        uint pc = _cpu.State.PC;
        _bus.WriteWord(pc, 0x480E); // LINK.L A6 (0x4808 | reg=6)
        _bus.WriteLong(pc + 2, unchecked((uint)-100)); // 32-bit displacement = -100
        _cpu.ExecuteOneSafe();

        // After LINK: old A6 pushed, A6 = SP (after push), SP += displacement
        uint expectedFP = spBefore - 4; // SP after push
        Assert.That(_cpu.State.A6, Is.EqualTo(expectedFP), "A6 = SP after pushing old A6");
        Assert.That(RegisterAccess.ReadA(ref _cpu.State, 7), Is.EqualTo((uint)((int)expectedFP - 100)),
            "SP = FP + displacement");
        // Old A6 should be on stack
        Assert.That(_bus.ReadMemory32(expectedFP), Is.EqualTo(0xAAAAAAAAu), "Old A6 pushed to stack");
    }

    [Test]
    public void LINK_Long_AdvancesPC_By6()
    {
        uint pcBefore = _cpu.State.PC;
        uint pc = pcBefore;
        _bus.WriteWord(pc, 0x480E);
        _bus.WriteLong(pc + 2, 0xFFFFFF00);
        _cpu.ExecuteOneSafe();
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 6));
    }

    #endregion

    #region BKPT — Breakpoint (68010+)

    [Test]
    public void BKPT_Traps()
    {
        // BKPT #3: opcode=0x484B (0x4848 | vector=3)
        Execute(0x484B);
        // BKPT generates illegal instruction exception on most implementations
        // (actual breakpoint hardware response is implementation-dependent)
        // PC should have changed (either to illegal vector or breakpoint vector)
        Assert.That(_cpu.State.PC, Is.Not.EqualTo(0x1002u),
            "BKPT should trap (not continue to next instruction)");
    }

    [Test]
    public void BKPT_AllVectors()
    {
        // BKPT #0 through #7: opcodes 0x4848 through 0x484F
        for (int v = 0; v < 8; v++)
        {
            _cpu.Reset();
            ushort opcode = (ushort)(0x4848 + v);
            Execute(opcode);
            Assert.That(_cpu.State.PC, Is.Not.EqualTo(0x1002u),
                $"BKPT #{v} should trap");
        }
    }

    #endregion

    #region PACK — Pack BCD, register-to-register (68020+)

    [Test]
    public void PACK_Reg_BasicPack()
    {
        // PACK D1,D0,#0: source=0x0305 → packed = ((0x0305 >> 4) & 0xF0) | (0x0305 & 0x0F) = 0x35
        _cpu.State.D1 = 0x00000305; // source: unpacked digits 3 and 5
        _cpu.State.D0 = 0xFFFFFF00; // destination (upper bytes preserved)
        // PACK D1,D0,#0: opcode = 0x8141 (0x8140 | Dy=1), Dx in bits 11:9 = 0 → 0x8141
        // Wait: encoding is 1000 xxx 10100 0yyy → Dx(9:11)=0, Dy(0:2)=1
        // 1000 000 10100 0001 = 0x8141
        Execute(0x8141, 0x0000); // adjustment = 0
        Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x35u), "Packed result");
        Assert.That(_cpu.State.D0 & 0xFFFFFF00, Is.EqualTo(0xFFFFFF00u), "Upper bytes preserved");
    }

    [Test]
    public void PACK_Reg_WithAdjustment()
    {
        // PACK D1,D0,#$30: adds 0x30 before packing (ASCII to BCD)
        _cpu.State.D1 = 0x00003135; // ASCII "15"
        _cpu.State.D0 = 0;
        // 0x3135 + 0x0030 = 0x3165 → ((0x3165 >> 4) & 0xF0) | (0x3165 & 0x0F) = 0x65
        // Hmm, that doesn't look right for ASCII→BCD. Let me just test the math.
        Execute(0x8141, 0x0030);
        uint packed = _cpu.State.D0 & 0xFF;
        // 0x3135 + 0x0030 = 0x3165
        // ((0x3165 >> 4) & 0xF0) | (0x3165 & 0x0F) = (0x0316 & 0xF0) | (0x0005) = 0x10 | 0x05 = 0x15
        Assert.That(packed, Is.EqualTo(0x15u));
    }

    [Test]
    public void PACK_Reg_NoFlagsAffected()
    {
        // PACK does not affect any condition codes
        _cpu.State.NotZFlag = 0; // Z=1
        _cpu.State.NFlag = 0x80; // N=1
        _cpu.State.D1 = 0x0305;
        _cpu.State.D0 = 0;
        Execute(0x8141, 0x0000);
        ushort sr = SRHelpers.GetSR(ref _cpu.State);
        Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z unchanged");
        Assert.That(sr & 0x08, Is.Not.EqualTo(0), "N unchanged");
    }

    #endregion

    #region UNPK — Unpack BCD, register-to-register (68020+)

    [Test]
    public void UNPK_Reg_BasicUnpack()
    {
        // UNPK D1,D0,#0: source byte 0x35 → unpacked = ((0x35 & 0xF0) << 4) | (0x35 & 0x0F) = 0x0305
        _cpu.State.D1 = 0x00000035;
        _cpu.State.D0 = 0;
        // UNPK D1,D0,#0: encoding 1000 xxx 11000 0yyy → 0x8181
        // 1000 000 11000 0001 = 0x8181
        Execute(0x8181, 0x0000);
        Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x0305u));
    }

    [Test]
    public void UNPK_Reg_WithAdjustment()
    {
        // UNPK with adjustment adds after unpacking (BCD to ASCII)
        _cpu.State.D1 = 0x00000015; // packed BCD 15
        _cpu.State.D0 = 0;
        // Unpack: ((0x15 & 0xF0) << 4) | (0x15 & 0x0F) = 0x0105
        // + 0x3030 = 0x3135 (ASCII "15")
        Execute(0x8181, 0x3030);
        Assert.That(_cpu.State.D0 & 0xFFFF, Is.EqualTo(0x3135u));
    }

    #endregion
}
