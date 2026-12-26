// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

/// <summary>
/// Tests for multi-word arithmetic using carry chain (ADDC/ADDE, SUBFC/SUBFE).
/// This is how PPC does 64-bit arithmetic on 32-bit hardware.
/// </summary>
[TestFixture]
public class CarryChainTests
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

    private void LoadAndRun(uint[] code)
    {
        for (int i = 0; i < code.Length; i++)
            _bus.WriteInstruction(0x1000 + (uint)(i * 4), code[i]);
        _cpu.State.PC = 0x1000;
        for (int i = 0; i < code.Length; i++)
            _cpu.ExecuteOne();
    }

    [Test]
    public void Add64_NoCarry()
    {
        // 64-bit add: {R3:R4} = {R5:R6} + {R7:R8}
        // 0x00000001_00000002 + 0x00000003_00000004 = 0x00000004_00000006
        _cpu.State.GPR5 = 0x00000001; _cpu.State.GPR6 = 0x00000002; // hi:lo
        _cpu.State.GPR7 = 0x00000003; _cpu.State.GPR8 = 0x00000004;

        LoadAndRun(new[] {
            PPCEncoder.XO(31, 4, 6, 8, 0, 10),  // addc r4, r6, r8 (low + carry out)
            PPCEncoder.XO(31, 3, 5, 7, 0, 138),  // adde r3, r5, r7 (high + carry in)
        });

        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x00000006u)); // Low
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x00000004u)); // High
    }

    [Test]
    public void Add64_WithCarry()
    {
        // 0x00000001_FFFFFFFF + 0x00000000_00000001 = 0x00000002_00000000
        _cpu.State.GPR5 = 0x00000001; _cpu.State.GPR6 = 0xFFFFFFFF;
        _cpu.State.GPR7 = 0x00000000; _cpu.State.GPR8 = 0x00000001;

        LoadAndRun(new[] {
            PPCEncoder.XO(31, 4, 6, 8, 0, 10),
            PPCEncoder.XO(31, 3, 5, 7, 0, 138),
        });

        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x00000000u)); // Low overflowed
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x00000002u)); // High got carry
    }

    [Test]
    public void Sub64_NoBorrow()
    {
        // {R3:R4} = {R5:R6} - {R7:R8}
        // 0x00000005_00000010 - 0x00000002_00000005 = 0x00000003_0000000B
        _cpu.State.GPR5 = 0x00000005; _cpu.State.GPR6 = 0x00000010;
        _cpu.State.GPR7 = 0x00000002; _cpu.State.GPR8 = 0x00000005;

        LoadAndRun(new[] {
            PPCEncoder.XO(31, 4, 8, 6, 0, 8),   // subfc r4, r8, r6 (low: r6-r8)
            PPCEncoder.XO(31, 3, 7, 5, 0, 136),  // subfe r3, r7, r5 (high: r5-r7-borrow)
        });

        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x0000000Bu));
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x00000003u));
    }

    [Test]
    public void Sub64_WithBorrow()
    {
        // 0x00000005_00000000 - 0x00000002_00000001 = 0x00000002_FFFFFFFF
        _cpu.State.GPR5 = 0x00000005; _cpu.State.GPR6 = 0x00000000;
        _cpu.State.GPR7 = 0x00000002; _cpu.State.GPR8 = 0x00000001;

        LoadAndRun(new[] {
            PPCEncoder.XO(31, 4, 8, 6, 0, 8),
            PPCEncoder.XO(31, 3, 7, 5, 0, 136),
        });

        Assert.That(_cpu.State.GPR4, Is.EqualTo(0xFFFFFFFFu)); // Low borrowed
        Assert.That(_cpu.State.GPR3, Is.EqualTo(0x00000002u)); // High adjusted
    }

    [Test]
    public void ADDME_WithCarry()
    {
        // ADDME R4, R3: R4 = R3 + CA - 1
        _cpu.State.GPR3 = 10;
        _cpu.State.XER_CA = 1;
        _cpu.State.PC = 0x1000;
        _bus.WriteInstruction(0x1000, PPCEncoder.XO(31, 4, 3, 0, 0, 234));
        _cpu.ExecuteOne();
        Assert.That(_cpu.State.GPR4, Is.EqualTo(10u)); // 10 + 1 - 1 = 10
    }

    [Test]
    public void ADDME_WithoutCarry()
    {
        _cpu.State.GPR3 = 10;
        _cpu.State.XER_CA = 0;
        _cpu.State.PC = 0x1000;
        _bus.WriteInstruction(0x1000, PPCEncoder.XO(31, 4, 3, 0, 0, 234));
        _cpu.ExecuteOne();
        Assert.That(_cpu.State.GPR4, Is.EqualTo(9u)); // 10 + 0 - 1 = 9
    }

    [Test]
    public void SUBFZE_Basic()
    {
        // SUBFZE R4, R3: R4 = ~R3 + CA
        _cpu.State.GPR3 = 0;
        _cpu.State.XER_CA = 1;
        _cpu.State.PC = 0x1000;
        _bus.WriteInstruction(0x1000, PPCEncoder.XO(31, 4, 3, 0, 0, 200));
        _cpu.ExecuteOne();
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0x00000000u)); // ~0 + 1 = 0 (overflow)
        Assert.That(_cpu.State.XER_CA, Is.EqualTo(1)); // Carry produced
    }

    [Test]
    public void SUBFME_Basic()
    {
        // SUBFME R4, R3: R4 = ~R3 + CA - 1
        _cpu.State.GPR3 = 5;
        _cpu.State.XER_CA = 1;
        _cpu.State.PC = 0x1000;
        _bus.WriteInstruction(0x1000, PPCEncoder.XO(31, 4, 3, 0, 0, 232));
        _cpu.ExecuteOne();
        // ~5 = 0xFFFFFFFA, + 1 - 1 = 0xFFFFFFFA = -6
        Assert.That(_cpu.State.GPR4, Is.EqualTo(0xFFFFFFFAu));
    }
}
