// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// The microSPARC cycle costs <see cref="SPARCCpu.ExecuteOne"/> returns, checked against the
/// microSPARC Reference Guide (TMS390S10, revision 02) section 2.0: Table 2.0 "Cycles per
/// Instruction", 2.0.5 integer multiply, 2.0.6 integer divide, 2.0.7 branches and 2.0.10
/// interlocks.
/// </summary>
[TestFixture]
public class MicroSparcTimingTests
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
        _cpu.Timing = SparcTimingModel.MicroSparc;
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S | CpuState.PSR_EF;
        _cpu.State.TBR = 0x8000;
    }

    // ── Table 2.0 rows ───────────────────────────────────────────────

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

    [TestCase(0x00, 1)]   // LD
    [TestCase(0x01, 1)]   // LDUB
    [TestCase(0x02, 1)]   // LDUH
    [TestCase(0x09, 1)]   // LDSB
    [TestCase(0x0A, 1)]   // LDSH
    [TestCase(0x03, 2)]   // LDD
    [TestCase(0x04, 2)]   // ST
    [TestCase(0x05, 2)]   // STB
    [TestCase(0x06, 2)]   // STH
    [TestCase(0x07, 3)]   // STD
    [TestCase(0x0D, 2)]   // LDSTUB
    [TestCase(0x0F, 2)]   // SWAP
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
        // BN +8: "no penalty for taken vs. untaken branches" (2.0.7).
        Assert.That(Run(Bicc(0x0, 2)), Is.EqualTo(1));
    }

    [Test]
    public void TiccTaken_IsThreeCycles()
    {
        Assert.That(Run(Ticc(0x8)), Is.EqualTo(3));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x8800u), "TA 0 enters trap 0x80");
    }

    [Test]
    public void InterruptEntry_IsThreeCycles()
    {
        _cpu.RaiseInterrupt(10);
        Assert.That(_cpu.ExecuteOne(), Is.EqualTo(3));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x8000u + (0x1Au << 4)));
    }

    // ── Multiply and divide (2.0.5, 2.0.6) ──────────────────────────

    [TestCase(0x0A)]   // UMUL
    [TestCase(0x0B)]   // SMUL
    [TestCase(0x1A)]   // UMULcc
    [TestCase(0x1B)]   // SMULcc
    public void Multiply_IsNineteenCycles(int op3)
    {
        RegisterAccess.WriteReg(ref _cpu.State, L1, 1234);
        Assert.That(Run(Alu(op3, L0, L1, 77)), Is.EqualTo(19));
    }

    [Test]
    public void MultiplyStep_IsOneCycle()
    {
        // MULScc is an ALU operation, not the 19-cycle multiply.
        Assert.That(Run(Alu(0x24, L0, L1, 3)), Is.EqualTo(1));
    }

    [TestCase(0x0E)]   // UDIV
    [TestCase(0x0F)]   // SDIV
    [TestCase(0x1E)]   // UDIVcc
    [TestCase(0x1F)]   // SDIVcc
    public void Divide_IsThirtyNineCycles(int op3)
    {
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, L1, 1000);
        Assert.That(Run(Alu(op3, L0, L1, 7)), Is.EqualTo(39));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, L0), Is.EqualTo(142u));
    }

    [TestCase(0x0E)]   // UDIV
    [TestCase(0x0F)]   // SDIV
    [TestCase(0x1E)]   // UDIVcc
    [TestCase(0x1F)]   // SDIVcc
    public void DivideThatOverflows_StopsAfterSixCycles(int op3)
    {
        // Y:rs1 = 0x00000010_00000000 divided by 2 does not fit in 32 bits.
        _cpu.State.Y = 0x10;
        RegisterAccess.WriteReg(ref _cpu.State, L1, 0);
        Assert.That(Run(Alu(op3, L0, L1, 2)), Is.EqualTo(6));
    }

    [Test]
    public void DivideAfterAnOverflowedOne_IsThirtyNineCyclesAgain()
    {
        _cpu.State.Y = 0x10;
        RegisterAccess.WriteReg(ref _cpu.State, L1, 0);
        Assert.That(Run(Alu(0x0E, L0, L1, 2)), Is.EqualTo(6));
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, L1, 100);
        Assert.That(Run(Alu(0x0E, L0, L1, 3)), Is.EqualTo(39));
    }

    [Test]
    public void DivideByZero_IsChargedAsATrap()
    {
        RegisterAccess.WriteReg(ref _cpu.State, L1, 100);
        Assert.That(Run(Alu(0x0E, L0, L1, 0)), Is.EqualTo(3));
    }

    // ── Interlocks (2.0.10) ──────────────────────────────────────────

    [Test]
    public void LoadThenUseOfTheLoadedRegister_CostsOneMore()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(1));
        Assert.That(Run(Alu(0x00, L1, L0, 1)), Is.EqualTo(2));
    }

    [Test]
    public void LoadThenUseInRs2_CostsOneMore()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(1));
        Assert.That(Run(AluReg(0x00, L1, G1, L0)), Is.EqualTo(2));
    }

    [Test]
    public void LoadThenOtherRegister_CostsNothingMore()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(1));
        Assert.That(Run(Alu(0x00, L1, L2, 1)), Is.EqualTo(1));
    }

    [Test]
    public void LoadThenStoreOfTheLoadedRegister_CostsOneMore()
    {
        Assert.That(Run(Mem(0x00, L0, G0, 0x400)), Is.EqualTo(1));
        Assert.That(Run(Mem(0x04, L0, G0, 0x500)), Is.EqualTo(3));
    }

    [Test]
    public void LoadDoubleThenUseOfTheSecondWord_CostsOneMore()
    {
        // The guide does not say which register of a load double interlocks; rd + 1 is charged.
        Assert.That(Run(Mem(0x03, L0, G0, 0x400)), Is.EqualTo(2));
        Assert.That(Run(Alu(0x00, L2, L1, 1)), Is.EqualTo(2));
    }

    [TestCase(0x28)]   // RDY
    [TestCase(0x29)]   // RDPSR
    [TestCase(0x2A)]   // RDWIM
    [TestCase(0x2B)]   // RDTBR
    public void SpecialRegisterReadThenUse_CostsOneMore(int op3)
    {
        // rd = l0, rs1 = 0 (for RDY rs1 0 is Y itself).
        Assert.That(Run(AluReg(op3, L0, G0, G0)), Is.EqualTo(1));
        Assert.That(Run(Alu(0x00, L1, L0, 1)), Is.EqualTo(2));
    }

    [Test]
    public void SpecialRegisterReadThenOtherRegister_CostsNothingMore()
    {
        Assert.That(Run(AluReg(0x28, L0, G0, G0)), Is.EqualTo(1));
        Assert.That(Run(Alu(0x00, L1, L2, 1)), Is.EqualTo(1));
    }

    [Test]
    public void ErrorModeEntry_IsOneCycle_AndDoesNotThrow()
    {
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
