//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Coprocessor instructions on a CPU with no coprocessor, and the ancillary state registers
/// other than Y, on v7 and v8.
/// </summary>
/// <remarks>
/// Sources:
///  - SPARC V8 manual, section 2.1: "If a CP is not present, or the enable_coprocessor (EC)
///    bit in the PSR is 0, a coprocessor instruction generates a cp_disabled trap"; the trap
///    lists of B.3, B.6, B.23 and B.34; Table 7-1 (cp_disabled = 0x24); Appendix C.
///  - L64801 Integer Unit data sheet, Table 2.2 (pages 2-19 and 2-20): "Coprocessor
///    Instructions cause a Coprocessor_Disabled trap and are implemented in the trap
///    handler"; STDCQ is marked privileged as well.
///  - SPARC V8 B.28 and B.29: ASRs other than Y are undefined (1-14 / 1-15) or
///    implementation-dependent (16-31). The L64801 sheet lists only RDY and WRY, so the
///    CPU fails loudly instead of inventing a result.
/// </remarks>
[TestFixture]
public class CoprocessorAndAsrTests
{
    private const uint TrapBase = 0xFF000000;
    private const uint TrapCpDisabled = 0x24;
    private const uint TrapPrivileged = 0x03;

    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.MB86900);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        _cpu.State.TBR = TrapBase;
    }

    // ── Coprocessor instructions: cp_disabled ───────────────────────

    [TestCase(0x36, TestName = "CPop1_TrapsCpDisabled")]
    [TestCase(0x37, TestName = "CPop2_TrapsCpDisabled")]
    public void CoprocessorOperate_TrapsCpDisabled(int op3)
    {
        Execute((2u << 30) | ((uint)op3 << 19));

        AssertTrapped(TrapCpDisabled);
    }

    [TestCase(0x30, TestName = "LDC_TrapsCpDisabled")]
    [TestCase(0x31, TestName = "LDCSR_TrapsCpDisabled")]
    [TestCase(0x33, TestName = "LDDC_TrapsCpDisabled")]
    [TestCase(0x34, TestName = "STC_TrapsCpDisabled")]
    [TestCase(0x35, TestName = "STCSR_TrapsCpDisabled")]
    [TestCase(0x37, TestName = "STDC_TrapsCpDisabled")]
    public void CoprocessorLoadStore_TrapsCpDisabled(int op3)
    {
        Execute(Mem(op3));

        AssertTrapped(TrapCpDisabled);
    }

    [Test]
    public void STDCQ_Supervisor_TrapsCpDisabled()
    {
        Execute(Mem(0x36));

        AssertTrapped(TrapCpDisabled);
    }

    [Test]
    public void STDCQ_User_TrapsPrivilegedFirst()
    {
        // Appendix C, "Store Instructions": the S = 0 test comes before the cp_disabled test.
        _cpu.State.PSR &= ~CpuState.PSR_S;
        Execute(Mem(0x36));

        AssertTrapped(TrapPrivileged);
    }

    [Test]
    public void CBccc_TrapsCpDisabled_EvenWhenNotTaken()
    {
        // cond 0 (never). The trap comes from dispatch, before the branch condition matters.
        Execute((0u << 25) | (7u << 22) | 4u);

        AssertTrapped(TrapCpDisabled);
    }

    // ── Ancillary state registers other than Y ──────────────────────

    [TestCase(1)]
    [TestCase(14)]
    [TestCase(16)]
    [TestCase(31)]
    public void RDASR_OtherThanY_IsNotModelled(int rs1)
    {
        _bus.WriteInstruction(_cpu.State.PC, (2u << 30) | (8u << 25) | (0x28u << 19) | ((uint)rs1 << 14));

        Assert.Throws<InvalidOperationException>(() => _cpu.ExecuteOne());
    }

    [TestCase(1)]
    [TestCase(15)]
    [TestCase(16)]
    [TestCase(31)]
    public void WRASR_OtherThanY_IsNotModelled(int rd)
    {
        _bus.WriteInstruction(_cpu.State.PC, (2u << 30) | ((uint)rd << 25) | (0x30u << 19));

        Assert.Throws<InvalidOperationException>(() => _cpu.ExecuteOne());
    }

    [Test]
    public void RDY_StillReadsY()
    {
        _cpu.State.Y = 0x1234_5678;
        Execute((2u << 30) | (8u << 25) | (0x28u << 19));

        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 8), Is.EqualTo(0x1234_5678u));
    }

    // ── Helpers ─────────────────────────────────────────────────────

    /// <summary>
    /// Format 3 memory instruction <c>op3 [g0 + 0], g8</c>.
    /// </summary>
    /// <param name="op3">
    /// The op3 field.
    /// </param>
    /// <returns>
    /// The instruction word.
    /// </returns>
    private static uint Mem(int op3) => (3u << 30) | (8u << 25) | ((uint)op3 << 19) | (1u << 13);

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    private void AssertTrapped(uint expectedTt)
    {
        Assert.That(_cpu.State.PSR & CpuState.PSR_ET, Is.EqualTo(0u), "a trap must have been entered (ET = 0)");
        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(expectedTt), "TBR.tt");
        Assert.That(_cpu.State.PC, Is.EqualTo(TrapBase | (expectedTt << 4)), "PC at the trap table entry");
    }
}
