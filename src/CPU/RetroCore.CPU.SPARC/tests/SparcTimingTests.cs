// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// The L64801 cycle costs <see cref="SPARCCpu.ExecuteOne"/> returns, checked against the
/// L64801 Integer Unit data sheet, Table 2.2 and its footnotes (sheet pages 2-18 to 2-20),
/// and the same sheet's "Instruction Execution Times" in the SPARCstation 1 Programmer's Model.
/// </summary>
[TestFixture]
public class SparcTimingTests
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
        _cpu = new SPARCCpu(_bus, CpuLevel.MB86900);
        _cpu.Timing = SparcTimingModel.L64801;
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        _cpu.State.TBR = 0x8000;
    }

    // ── Table 2.2 rows ───────────────────────────────────────────────

    [Test]
    public void Add_IsOneCycle()
    {
        Assert.That(Run(Alu(0x00, L0, G0, 5)), Is.EqualTo(1));
    }

    [Test]
    public void Sethi_IsOneCycle()
    {
        Assert.That(Run((uint)((L0 << 25) | (0x4 << 22) | 0x1234)), Is.EqualTo(1));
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

    [Test]
    public void LoadWord_IsTwoCycles()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(2));
    }

    [Test]
    public void LoadUnsignedByte_IsTwoCycles()
    {
        Assert.That(Run(Mem(0x01, L0, G0, 0x400)), Is.EqualTo(2));
    }

    [Test]
    public void LoadDouble_IsThreeCycles()
    {
        Assert.That(Run(Mem(0x03, L0, G0, 0x400)), Is.EqualTo(3));
    }

    [Test]
    public void StoreWord_IsThreeCycles()
    {
        Assert.That(Run(Mem(0x04, L0, G0, 0x400)), Is.EqualTo(3));
    }

    [Test]
    public void StoreHalfword_IsThreeCycles()
    {
        Assert.That(Run(Mem(0x06, L0, G0, 0x400)), Is.EqualTo(3));
    }

    [Test]
    public void StoreDouble_IsFourCycles()
    {
        Assert.That(Run(Mem(0x07, L0, G0, 0x400)), Is.EqualTo(4));
    }

    [Test]
    public void Ldstub_IsFourCycles()
    {
        Assert.That(Run(Mem(0x0D, L0, G0, 0x400)), Is.EqualTo(4));
    }

    [Test]
    public void BranchTaken_IsOneCycle()
    {
        // BA +8
        Assert.That(Run(Bicc(0x8, 2)), Is.EqualTo(1));
    }

    [Test]
    public void BranchUntaken_IsTwoCycles()
    {
        // BN +8
        Assert.That(Run(Bicc(0x0, 2)), Is.EqualTo(2));
    }

    [Test]
    public void TiccUntaken_IsOneCycle()
    {
        // TN 0
        Assert.That(Run(Ticc(0x0)), Is.EqualTo(1));
    }

    [Test]
    public void TiccTaken_IsFourCycles()
    {
        // TA 0
        Assert.That(Run(Ticc(0x8)), Is.EqualTo(4));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x8800u), "TA 0 enters trap 0x80");
    }

    // ── Footnotes ────────────────────────────────────────────────────

    [Test]
    public void LoadThenUseOfTheLoadedRegister_CostsOneMore()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(2));
        Assert.That(Run(Alu(0x00, L1, L0, 1)), Is.EqualTo(2), "note 4: add uses l0 just loaded");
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
    public void LoadIntoG0_NeverInterlocks()
    {
        Assert.That(Run(Mem(0x00, G0, G0, 0x400)), Is.EqualTo(2));
        Assert.That(Run(Alu(0x00, L1, G0, 1)), Is.EqualTo(1));
    }

    [Test]
    public void LoadDoubleThenUseOfTheSecondWord_CostsOneMore()
    {
        Assert.That(Run(Mem(0x03, L0, G0, 0x400)), Is.EqualTo(3));
        Assert.That(Run(Alu(0x00, L2, L1, 1)), Is.EqualTo(2), "note 2: l1 is the second word");
    }

    [Test]
    public void LoadDoubleThenUseOfTheFirstWord_CostsNothingMore()
    {
        Assert.That(Run(Mem(0x03, L0, G0, 0x400)), Is.EqualTo(3));
        Assert.That(Run(Alu(0x00, L2, L0, 1)), Is.EqualTo(1));
    }

    [Test]
    public void LoadThenStoreOfTheLoadedRegister_CostsOneMore()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(2));
        Assert.That(Run(Mem(0x04, L0, G0, 0x500)), Is.EqualTo(4));
    }

    [Test]
    public void AnnulledDelaySlot_IsOneCycle_AndBreaksTheInterlock()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(2));
        // BN,a: untaken, delay slot annulled
        Assert.That(Run(Bicc(0x0, 2, annul: 1)), Is.EqualTo(2));
        Assert.That(Run(Alu(0x00, L1, L0, 1)), Is.EqualTo(1), "the annulled slot");
        Assert.That(Run(Alu(0x00, L1, L0, 1)), Is.EqualTo(1));
    }

    [Test]
    public void InterruptEntry_IsFourCycles()
    {
        _cpu.RaiseInterrupt(10);
        Assert.That(_cpu.ExecuteOne(), Is.EqualTo(4));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x8000u + (0x1Au << 4)));
    }

    [Test]
    public void DefaultModel_IsOneCyclePerInstruction()
    {
        _cpu.Timing = SparcTimingModel.OneCyclePerInstruction;
        Assert.That(Run(Mem(0x07, L0, G0, 0x400)), Is.EqualTo(1));
        Assert.That(Run(Ticc(0x8)), Is.EqualTo(1));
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
