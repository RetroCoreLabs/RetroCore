// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// The microSPARC-II cycle costs <see cref="SPARCCpu.ExecuteOne"/> returns, checked against the
/// microSPARC-II User's Manual, revision 1.1, July 1994: Table 5 (page 36), branches (pages 24 to
/// 26 and 41), interlocks (pages 27 and 28), the floating-point examples (pages 29 and 30), multiply
/// and divide (page 40).
/// </summary>
[TestFixture]
public class MicroSparc2TimingTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;
    private bool _folding;

    private const uint Nop = 0x0100_0000u;
    private const int G0 = 0;
    private const int L0 = 16;
    private const int L1 = 17;
    private const int L2 = 18;
    private const int O7 = 15;

    private const int FAddD = 0x42;
    private const int FMulD = 0x4A;
    private const int FDivD = 0x4E;
    private const int FCmpD = 0x52;
    private const int FiToD = 0xC8;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.CY7C601);
        _cpu.Timing = SparcTimingModel.MicroSparc2;
        _folding = true;
        _cpu.BranchFolding = () => _folding;
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S | CpuState.PSR_EF;
        _cpu.State.TBR = 0x8000;
    }

    // ── Table 5 ──────────────────────────────────────────────────────

    [TestCase(0x00, 1)]   // LD
    [TestCase(0x01, 1)]   // LDUB
    [TestCase(0x03, 2)]   // LDD
    [TestCase(0x04, 1)]   // ST
    [TestCase(0x05, 1)]   // STB
    [TestCase(0x07, 2)]   // STD
    [TestCase(0x0D, 2)]   // LDSTUB
    [TestCase(0x0F, 2)]   // SWAP
    [TestCase(0x20, 1)]   // LDF
    [TestCase(0x23, 1)]   // LDDF
    [TestCase(0x24, 1)]   // STF
    [TestCase(0x27, 1)]   // STDF
    public void MemoryInstruction_CostsTheTableRow(int op3, int cycles)
    {
        Assert.That(Run(Mem(op3, L0, G0, 0x400)), Is.EqualTo(cycles));
    }

    [TestCase(0x10, 0x0B, 2)]   // LDA
    [TestCase(0x13, 0x0B, 2)]   // LDDA
    [TestCase(0x14, 0x0B, 2)]   // STA
    [TestCase(0x17, 0x0B, 2)]   // STDA
    [TestCase(0x14, 0x10, 3)]   // STA that flushes a cache line
    [TestCase(0x14, 0x14, 3)]
    public void AlternateSpaceInstruction_CostsTheTableRow(int op3, int asi, int cycles)
    {
        RegisterAccess.WriteReg(ref _cpu.State, L1, 0x400);
        Assert.That(Run((3u << 30) | ((uint)L0 << 25) | ((uint)op3 << 19) | ((uint)L1 << 14) | ((uint)asi << 5)), Is.EqualTo(cycles));
    }

    [Test]
    public void ControlTransfersAndTraps_CostTheTableRow()
    {
        Assert.That(Run(Alu(0x00, L0, G0, 5)), Is.EqualTo(1), "ADD");
        Assert.That(Run(Alu(0x3B, G0, G0, 0x400)), Is.EqualTo(3), "FLUSH");
        Assert.That(Run(0x4000_0010u), Is.EqualTo(1), "CALL");
        Run(Nop);
        Assert.That(Run(Alu(0x38, G0, G0, 0x800)), Is.EqualTo(2), "JMPL");
        Run(Nop);
        Assert.That(Run(Ticc(0x8)), Is.EqualTo(3), "TA");
        _cpu.State.PSR |= CpuState.PSR_ET;
        _cpu.RaiseInterrupt(15);
        Assert.That(_cpu.ExecuteOne(), Is.EqualTo(3), "interrupt");
    }

    // ── Multiply and divide (3.5, 3.6) ───────────────────────────────

    [TestCase(0x0A, 22)]   // UMUL
    [TestCase(0x1B, 22)]   // SMULcc
    [TestCase(0x0E, 42)]   // UDIV
    [TestCase(0x1F, 42)]   // SDIVcc
    public void MultiplyAndDivide_AreThreeShorter_WhenTheThreeBeforeWroteNoRegister(int op3, int cycles)
    {
        _cpu.State.Y = 0;
        RegisterAccess.WriteReg(ref _cpu.State, L1, 1000);
        Run(Alu(0x00, L0, G0, 5));
        Run(Nop);
        Run(Nop);
        Assert.That(Run(Alu(op3, L0, L1, 7)), Is.EqualTo(cycles), "the third before it wrote l0");
        _cpu.State.Y = 0;
        Run(Nop);
        Run(Nop);
        Run(Nop);
        Assert.That(Run(Alu(op3, L0, L1, 7)), Is.EqualTo(cycles - 3));
    }

    [Test]
    public void DivideThatOverflows_IsSixCycles()
    {
        _cpu.State.Y = 0x10;
        Assert.That(Run(Alu(0x0E, L0, L1, 2)), Is.EqualTo(6));
    }

    // ── Interlocks (page 27) ─────────────────────────────────────────

    [Test]
    public void UseOfARegisterJustMade_CostsOneMore()
    {
        Run(Mem(0x00, L0, G0, 0x400));
        Assert.That(Run(Alu(0x00, L1, L0, 1)), Is.EqualTo(2), "load, use");
        Run(Mem(0x00, L0, G0, 0x400));
        Assert.That(Run(Alu(0x00, L1, L2, 1)), Is.EqualTo(1), "load, another register");
        Run(Mem(0x00, L0, G0, 0x400));
        Assert.That(Run(Mem(0x04, L0, G0, 0x500)), Is.EqualTo(2), "load, store of it");
        Run(AluReg(0x28, L0, G0, G0));
        Assert.That(Run(Alu(0x00, L1, L0, 1)), Is.EqualTo(2), "read of Y, use");
        Run(0x4000_0010u);
        Assert.That(Run(Alu(0x00, L1, O7, 1)), Is.EqualTo(2), "CALL, use of r15");
    }

    // ── Branches (pages 24 to 26) ────────────────────────────────────

    [TestCase(0x8, 0)]   // BA
    [TestCase(0x0, 1)]   // BN
    public void FoldedBranch_IsFreeWhenTaken_OneWhenNot(int condition, int cycles)
    {
        Run(Nop);
        Run(Nop);
        Assert.That(Run(Bicc(condition, 4)), Is.EqualTo(cycles));
    }

    [Test]
    public void BranchWithTheFoldingBitOff_IsOneCycle()
    {
        _folding = false;
        Run(Nop);
        Run(Nop);
        Assert.That(Run(Bicc(0x8, 4)), Is.EqualTo(1));
    }

    [Test]
    public void BranchBehindAMulticycleInstruction_IsNotFolded_OneLaterItIs()
    {
        Run(Nop);
        Run(Mem(0x07, L0, G0, 0x400));
        Assert.That(Run(Bicc(0x8, 4)), Is.EqualTo(1), "std, bicc");
        Run(Nop);
        Run(Nop);
        Run(Nop);
        Run(Mem(0x07, L0, G0, 0x400));
        Run(Alu(0x00, L0, G0, 1));
        Assert.That(Run(Bicc(0x8, 4)), Is.EqualTo(0), "std, add, bicc");
    }

    [TestCase(0, 1)]
    [TestCase(1, 1)]
    [TestCase(2, 1)]
    [TestCase(3, 0)]
    public void BranchBehindAWriteOfY_FoldsWhenTheWriteLeftThePipe(int between, int cycles)
    {
        Run(Nop);
        Run(Alu(0x30, G0, G0, 0));
        for (int i = 0; i < between; i++)
        {
            Run(Nop);
        }
        Assert.That(Run(Bicc(0x8, 4)), Is.EqualTo(cycles));
    }

    [TestCase(4, 0, 1)]   // the target itself, even word
    [TestCase(4, 1, 0)]   // behind an even target
    [TestCase(5, 1, 1)]   // behind an odd target
    [TestCase(5, 2, 0)]
    public void BranchNearATarget_FoldsByTheAlignment(int displacement, int behind, int cycles)
    {
        Run(Nop);
        Run(Nop);
        Assert.That(Run(Bicc(0x8, displacement)), Is.EqualTo(0));      // at 0x1008
        Run(Nop);
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1008u + ((uint)displacement * 4)));
        for (int i = 0; i < behind; i++)
        {
            Run(Nop);
        }
        Assert.That(Run(Bicc(0x8, 4)), Is.EqualTo(cycles));
    }

    [Test]
    public void UntakenBranch_NotInTheQueue_IsTwoCycles()
    {
        Run(Nop);
        Run(Nop);
        Run(Bicc(0x8, 4));
        Run(Nop);
        Assert.That(Run(Bicc(0x0, 4)), Is.EqualTo(2));
    }

    // ── Floating point (pages 28 to 30) ──────────────────────────────

    // Each case is one example: the operations one after another, then a store of the last
    // result, whose wait shows the clock it was written at ("x" is the clock of the first one).
    [TestCase("1", new[] { FMulD, 0, 2, 4, FMulD, 6, 8, 10, FAddD, 12, 14, 16 }, 9)]
    [TestCase("2", new[] { FAddD, 0, 2, 2, FAddD, 2, 2, 0 }, 10)]
    [TestCase("3", new[] { FMulD, 0, 2, 4, FMulD, 6, 8, 10 }, 8)]
    [TestCase("4", new[] { FMulD, 0, 2, 2, FMulD, 0, 2, 2 }, 10)]
    [TestCase("5", new[] { FAddD, 0, 2, 4, FMulD, 6, 8, 10, FAddD, 0, 2, 4, FMulD, 6, 8, 10 }, 11)]
    [TestCase("6", new[] { FAddD, 0, 2, 4, FMulD, 4, 6, 8, FAddD, 0, 2, 4, FMulD, 4, 6, 8 }, 16)]
    [TestCase("6b", new[] { FMulD, 0, 2, 4, FAddD, 4, 6, 8, FMulD, 0, 2, 4, FAddD, 4, 6, 8 }, 16)]
    [TestCase("7", new[] { FAddD, 0, 2, 4, FMulD, 4, 6, 0, FAddD, 0, 2, 4, FMulD, 4, 6, 8 }, 20)]
    [TestCase("8", new[] { FDivD, 0, 2, 4, FMulD, 6, 8, 10, FMulD, 12, 14, 16 }, 41)]
    // Not examples of the manual but its rules: an add waits for the earlier result in its own
    // result register (from example 6b), and two that wait for f4 do not start in one clock.
    [TestCase("same result register", new[] { FMulD, 0, 2, 4, FAddD, 0, 2, 4 }, 10)]
    [TestCase("one start a clock", new[] { FDivD, 0, 2, 4, FMulD, 4, 2, 6, FiToD, 0, 4, 8 }, 42)]
    public void ManualExample_LastResultIsWrittenAtItsClock(string example, int[] operations, int writtenAt)
    {
        Settle();
        long begin = _cpu.State.TotalCycles;
        int result = 0;
        for (int i = 0; i < operations.Length; i += 4)
        {
            result = operations[i + 3];
            Run(Fp(operations[i], result, operations[i + 1], operations[i + 2]));
        }
        Run(Mem(0x27, result, G0, 0x600));
        // The store itself takes the clock after its wait.
        Assert.That(_cpu.State.TotalCycles - begin, Is.EqualTo(writtenAt + 1), "example " + example);
    }

    [Test]
    public void FourthOperation_WaitsForAFreeEntry()
    {
        Settle();
        Assert.That(Run(Fp(FDivD, 4, 0, 2)), Is.EqualTo(1));
        Assert.That(Run(Fp(FAddD, 6, 0, 2)), Is.EqualTo(1));
        Assert.That(Run(Fp(FAddD, 8, 0, 2)), Is.EqualTo(1));
        // The divide began at x and is written at x+35; this one came at x+3.
        Assert.That(Run(Fp(FAddD, 10, 0, 2)), Is.EqualTo(1 + 32));
    }

    [TestCase(0, 5)]    // an operand
    [TestCase(4, 5)]    // the result
    [TestCase(10, 1)]   // no part of it
    public void FloatingPointLoad_WaitsForAnOperationWithItsRegister(int register, int cycles)
    {
        Settle();
        Run(Fp(FAddD, 4, 0, 2));
        Assert.That(Run(Mem(0x23, register, G0, 0x400)), Is.EqualTo(cycles));
    }

    [TestCase(2, 4, 2)]   // even, even
    [TestCase(2, 5, 1)]   // even, odd
    public void FloatingPointLoadThenStore_CostsOneMore_ForTheSameRegisterModuloTwo(int loaded, int stored, int cycles)
    {
        Settle();
        Run(Mem(0x20, loaded, G0, 0x400));
        Assert.That(Run(Mem(0x24, stored, G0, 0x500)), Is.EqualTo(cycles));
    }

    [Test]
    public void FloatingPointLoadThenOperation_DoesNotWait()
    {
        Settle();
        Run(Mem(0x23, 0, G0, 0x400));
        Assert.That(Run(Fp(FAddD, 4, 0, 2)), Is.EqualTo(1));
    }

    [Test]
    public void StatusRegisterLoad_WaitsForTheQueue_AndHoldsTheNextOneClock()
    {
        Settle();
        Run(Fp(FAddD, 4, 0, 2));
        Assert.That(Run(Mem(0x21, 0, G0, 0x400)), Is.EqualTo(5));
        Assert.That(Run(Fp(FAddD, 4, 0, 2)), Is.EqualTo(2));
    }

    [Test]
    public void FloatingPointBranch_WaitsForTheCompare_AndIsNeverFolded()
    {
        Settle();
        Run(FpCompare(FCmpD, 0, 2));
        Assert.That(Run(0x1180_0004u), Is.EqualTo(5), "FBA straight behind FCMPd: 4 clocks wait");
        Settle();
        Assert.That(Run(0x1180_0004u), Is.EqualTo(1), "FBA with nothing in the queue");
    }

    [Test]
    public void Reset_EmptiesTheQueue()
    {
        Settle();
        Run(Fp(FDivD, 4, 0, 2));
        _cpu.Reset();
        _cpu.State.PSR |= CpuState.PSR_EF;
        Assert.That(StoreCost(4), Is.EqualTo(1));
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

    private static uint Fp(int opf, int rd, int rs1, int rs2)
    {
        return (2u << 30) | ((uint)rd << 25) | (0x34u << 19) | ((uint)rs1 << 14) | ((uint)opf << 5) | (uint)rs2;
    }

    private static uint FpCompare(int opf, int rs1, int rs2)
    {
        return (2u << 30) | (0x35u << 19) | ((uint)rs1 << 14) | ((uint)opf << 5) | (uint)rs2;
    }

    // Runs FNOP-like integer instructions until every floating-point operation is long finished.
    private void Settle()
    {
        for (int i = 0; i < 100; i++)
        {
            Run(Nop);
        }
    }

    // The clocks a store of the register waits, straight after the operations: when it was written.
    private int StoreCost(int register)
    {
        return Run(Mem(0x27, register, G0, 0x600));
    }
}
