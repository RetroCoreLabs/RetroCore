// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests;

/// <summary>
/// Tests for MC68040-specific instructions:
/// MOVE16 — 16-byte aligned block transfer
/// CINV — Cache invalidate (NOP in emulation)
/// CPUSH — Cache push (NOP in emulation)
///
/// Reference: MC68040 User's Manual, Ghidra 68000.sinc.
/// </summary>
[TestFixture]
public class MC68K_040CacheFullTests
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

        _cpu = new MC68KCpu(_bus, CpuLevel.M68040);
        _cpu.Reset();
    }

    private int Execute(ushort opcode)
    {
        _bus.WriteWord(_cpu.State.PC, opcode);
        return _cpu.ExecuteOneSafe();
    }

    #region CINV — Cache Invalidate (NOP in emulation)

    [Test]
    public void CINV_DoesNotCrash()
    {
        // CINVL DC,(A0): opcode = 0xF408 (scope=line, cache=DC, reg=0)
        // 1111 0100 0000 1000
        _cpu.State.A0 = 0x3000;
        uint pcBefore = _cpu.State.PC;
        Execute(0xF408);
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
    }

    [Test]
    public void CINV_AllCaches()
    {
        // CINVA BC: scope=all, both caches
        // 1111 0100 0001 1000 = 0xF418
        uint pcBefore = _cpu.State.PC;
        Execute(0xF418);
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
    }

    #endregion

    #region CPUSH — Cache Push (NOP in emulation)

    [Test]
    public void CPUSH_DoesNotCrash()
    {
        // CPUSHL DC,(A0): opcode = 0xF428
        // 1111 0100 0010 1000
        _cpu.State.A0 = 0x3000;
        uint pcBefore = _cpu.State.PC;
        Execute(0xF428);
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
    }

    [Test]
    public void CPUSH_AllCaches()
    {
        // CPUSHA BC: 0xF438
        uint pcBefore = _cpu.State.PC;
        Execute(0xF438);
        Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2));
    }

    #endregion

    #region MOVE16 — 16-byte block transfer (68040+)

    [Test]
    public void MOVE16_PostIncrement()
    {
        // MOVE16 (A0)+,(A1)+: opcode=0xF620 | reg=0, ext word has A1 reg
        // Write 16 bytes at 0x3000 (aligned)
        for (int i = 0; i < 16; i++)
            _bus.WriteMemory((uint)(0x3000 + i), (byte)(0x10 + i));

        _cpu.State.A0 = 0x3000;
        _cpu.State.A1 = 0x4000;

        uint pc = _cpu.State.PC;
        _bus.WriteWord(pc, 0xF620);   // MOVE16 (A0)+,...
        _bus.WriteWord(pc + 2, 0x9800); // ext: A1 post-increment (bit 15=1, reg=1 in bits 14:12, bit 11=1 → 1 001 1 000 0000 0000)
        _cpu.ExecuteOneSafe();

        // Verify 16 bytes copied
        for (int i = 0; i < 16; i++)
        {
            Assert.That(_bus.ReadMemory((uint)(0x4000 + i)), Is.EqualTo((byte)(0x10 + i)),
                $"Byte {i} should be copied");
        }
    }

    #endregion

    #region 68040 instructions illegal on 68000/68020

    [Test]
    public void CINV_IllegalOn68020()
    {
        var bus020 = new MockSystemBus();
        bus020.WriteLong(0x000000, 0x00010000);
        bus020.WriteLong(0x000004, 0x00001000);
        bus020.WriteLong(0x000010, 0x00002000);

        var cpu020 = new MC68KCpu(bus020, CpuLevel.M68020);
        cpu020.Reset();

        bus020.WriteWord(cpu020.State.PC, 0xF408);
        cpu020.ExecuteOneSafe();
        // F-line instructions on 68020 without coprocessor → line-F emulator trap
        // The exact behavior depends on whether the 68020 has FPU configured
        Assert.That(cpu020.State.PC, Is.Not.EqualTo(0x1002u),
            "CINV should not execute normally on 68020");
    }

    #endregion
}
