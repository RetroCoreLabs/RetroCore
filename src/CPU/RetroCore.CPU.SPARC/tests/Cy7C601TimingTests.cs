// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// The CY7C601 cycle costs <see cref="SPARCCpu.ExecuteOne"/> returns, checked against the
/// Cypress SPARC RISC User's Guide: Table 2-17 "SPARC Instruction Set" (pages 2-30 and 2-31)
/// and chapter 3 "Pipeline Operation" (Register Load Interlocks, Delayed Branch Instructions).
/// </summary>
[TestFixture]
public class Cy7C601TimingTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    // Register numbers: g0 0, g1 1, l0 16, l1 17, l2 18.
    private const int G0 = 0;
    private const int G1 = 1;
    private const int L0 = 16;
    private const int L1 = 17;
    private const int L2 = 18;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.CY7C601);
        _cpu.Timing = SparcTimingModel.CY7C601;
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S | CpuState.PSR_EF;
        _cpu.State.TBR = 0x8000;
    }

    // ── Table 2-17 rows ──────────────────────────────────────────────

    [Test]
    public void Add_IsOneCycle()
    {
        Assert.That(Run(Alu(0x00, L0, G0, 5)), Is.EqualTo(1));
    }

    [Test]
    public void Call_IsOneCycle()
    {
        Assert.That(Run(0x4000_0010u), Is.EqualTo(1));
    }

    [Test]
    public void Jmpl_IsTwoCycles()
    {
        Assert.That(Run(Alu(0x38, G0, G0, 0x2000)), Is.EqualTo(2));
    }

    [TestCase(0x00, 2)]   // LD
    [TestCase(0x01, 2)]   // LDUB
    [TestCase(0x02, 2)]   // LDUH
    [TestCase(0x09, 2)]   // LDSB
    [TestCase(0x0A, 2)]   // LDSH
    [TestCase(0x03, 3)]   // LDD
    [TestCase(0x04, 3)]   // ST
    [TestCase(0x05, 3)]   // STB
    [TestCase(0x06, 3)]   // STH
    [TestCase(0x07, 4)]   // STD
    [TestCase(0x0D, 4)]   // LDSTUB
    [TestCase(0x0F, 4)]   // SWAP
    public void MemoryInstruction_CostsTheTableRow(int op3, int cycles)
    {
        Assert.That(Run(Mem(op3, L0, G0, 0x400)), Is.EqualTo(cycles));
    }

    [Test]
    public void BranchTaken_IsOneCycle()
    {
        // BA +8
        Assert.That(Run(Bicc(0x8, 2)), Is.EqualTo(1));
    }

    [Test]
    public void BranchUntaken_IsOneCycle()
    {
        // BN +8. The L64801 charges 2 here; the CY7C601 row is 1 taken or not.
        Assert.That(Run(Bicc(0x0, 2)), Is.EqualTo(1));
    }

    [Test]
    public void TiccUntaken_IsOneCycle()
    {
        Assert.That(Run(Ticc(0x0)), Is.EqualTo(1));
    }

    [Test]
    public void TiccTaken_IsFourCycles()
    {
        Assert.That(Run(Ticc(0x8)), Is.EqualTo(4));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x8800u), "TA 0 enters trap 0x80");
    }

    [Test]
    public void FPop_IsOneCycleToLaunch()
    {
        // FMOVs f1, f0. The L64801 charges 2 here.
        uint fmovs = (2u << 30) | (0u << 25) | (0x34u << 19) | (0x01u << 5) | 1u;
        Assert.That(Run(fmovs), Is.EqualTo(1));
    }

    // ── Register load interlock (chapter 3, figure 3-5) ─────────────

    [Test]
    public void LoadThenUseOfTheLoadedRegister_CostsOneMore()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(2));
        Assert.That(Run(Alu(0x00, L1, L0, 1)), Is.EqualTo(2));
    }

    [Test]
    public void LoadThenUseInRs2_CostsOneMore()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(2));
        Assert.That(Run(AluReg(0x00, L1, G1, L0)), Is.EqualTo(2));
    }

    [Test]
    public void LoadThenOtherRegister_CostsNothingMore()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(2));
        Assert.That(Run(Alu(0x00, L1, L2, 1)), Is.EqualTo(1));
    }

    [Test]
    public void LoadThenStoreOfTheLoadedRegister_CostsOneMore()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(2));
        Assert.That(Run(Mem(0x04, L0, G0, 0x500)), Is.EqualTo(4));
    }

    [Test]
    public void LoadDoubleThenUseOfTheSecondWord_CostsOneMore()
    {
        // The sheet does not say which register of a load double interlocks; rd + 1 is charged.
        Assert.That(Run(Mem(0x03, L0, G0, 0x400)), Is.EqualTo(3));
        Assert.That(Run(Alu(0x00, L2, L1, 1)), Is.EqualTo(2));
    }

    [Test]
    public void InterruptEntry_IsFourCycles()
    {
        _cpu.RaiseInterrupt(10);
        Assert.That(_cpu.ExecuteOne(), Is.EqualTo(4));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x8000u + (0x1Au << 4)));
    }

    [Test]
    public void ErrorModeEntry_IsOneCycle_AndDoesNotThrow()
    {
        // 0xFFFFFFFF is op3 0x3F, a reserved memory op: illegal_instruction with ET clear puts
        // the CPU in error mode. The SS2 with no PROM fetches it at reset.
        _cpu.State.PSR &= ~CpuState.PSR_ET;
        Assert.That(Run(0xFFFF_FFFFu), Is.EqualTo(1));
        Assert.That(_cpu.State.HaltedFlag, Is.Not.Zero, "error mode");
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private int Run(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        return _cpu.ExecuteOne();
    }

    private static uint Alu(int op3, int rd, int rs1, int simm13)
    {
        return (2u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFF);
    }

    private static uint AluReg(int op3, int rd, int rs1, int rs2)
    {
        return (2u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (uint)rs2;
    }

    private static uint Mem(int op3, int rd, int rs1, int simm13)
    {
        return (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFF);
    }

    private static uint Bicc(int cond, int disp22Words, int annul = 0)
    {
        return ((uint)annul << 29) | ((uint)cond << 25) | (0x2u << 22) | ((uint)disp22Words & 0x3FFFFF);
    }

    private static uint Ticc(int cond)
    {
        // Ticc cond, %g0 + 0
        return (2u << 30) | ((uint)cond << 25) | (0x3Au << 19) | (1u << 13);
    }
}
