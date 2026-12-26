// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// The microSPARC FPU (<see cref="SparcFpuModel.MicroSparc"/>): IEEE exceptions, rounding,
/// the microSPARC NaN results and the deferred trap queue.
/// </summary>
/// <remarks>
/// Expected values come from the microSPARC Reference Guide section 3.0 (TMS390S10) and the
/// SPARC V8 manual section 4.4 and Appendices B, C.7 and N. The LX PROM's extended self-test
/// "FPU SP Invalid CEXC Test" failed with "No trap taken, expected 00000008" before this FPU
/// existed (measured 2026-11-01).
/// </remarks>
[TestFixture]
public class MicroSparcFpuTests
{
    private const uint Tbr = 0x0001_0000;
    private const uint FsrNvm = 1u << 27;
    private const uint FsrOfm = 1u << 26;
    private const uint FsrUfm = 1u << 25;
    private const uint FsrQne = 1u << 13;

    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.CY7C601);
        _cpu.Fpu = SparcFpuModel.MicroSparc;
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.TBR = Tbr;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_EF | CpuState.PSR_S;
    }

    // ── The deferred trap and its queue (guide 3.0.3) ──

    [Test]
    public void InvalidWithTrapEnabled_DefersTheTrapToTheNextFpInstruction()
    {
        _cpu.State.FSR = WithVersion(FsrNvm | (0x08u << 5)); // aexc holds ofa from before
        WriteS(1, 0);                            // 0.0
        WriteS(2, 0);                            // 0.0
        WriteS(3, 0x1234_5678);                  // destination keeps its value

        Execute(FPop1(3, 1, 0x4D, 2));           // fdivs %f1, %f2, %f3 : 0/0 is invalid

        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u), "no trap at the FPop itself");
        Assert.That(ReadS(3), Is.EqualTo(0x1234_5678u), "destination unchanged");
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x10u), "cexc = nvc only");
        Assert.That((_cpu.State.FSR >> 5) & 0x1F, Is.EqualTo(0x08u), "aexc unchanged");
        Assert.That(Ftt(), Is.EqualTo(1), "ftt = IEEE_754_exception");
        Assert.That(_cpu.State.FSR & FsrQne, Is.Not.Zero, "queue not empty");

        WriteS(5, 0x4000_0000);
        WriteS(6, 0);
        Execute(FPop1(6, 0, 0x01, 5));           // fmovs %f5, %f6 at 0x1004: takes the trap

        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)), "fp_exception, tt 8");
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 17), Is.EqualTo(0x1004u), "%l1 = the fmovs");
        Assert.That(ReadS(6), Is.Zero, "the trapping fmovs did not execute");
    }

    [Test]
    public void AfterTheTrap_StfsrRuns_StdfqEmptiesTheQueue_AndTheFpuRunsAgain()
    {
        TrapOnInvalidDivide();                   // FPop at 0x1000, trap taken at 0x1004

        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RunAt(Tbr + 0x80, Store(0x25, 0, 1, 0)); // stfsr [%g1]: runs in fp_exception
        uint fsr = _bus.ReadMemory32(0x2000);
        Assert.That((fsr >> 14) & 7, Is.EqualTo(1u), "ftt = IEEE_754_exception");
        Assert.That(fsr & FsrQne, Is.Not.Zero, "qne = 1");
        Assert.That((fsr >> 17) & 7, Is.EqualTo(4u), "FSR version 4 (guide Table 3.0)");

        RunAt(Tbr + 0x84, Store(0x26, 0, 1, 8)); // stdfq [%g1 + 8]
        Assert.That(_bus.ReadMemory32(0x2008), Is.EqualTo(0x1000u), "queued FPop address");
        Assert.That(_bus.ReadMemory32(0x200C), Is.EqualTo(FPop1(3, 1, 0x4D, 2)), "queued FPop");
        Assert.That(_cpu.State.FSR & FsrQne, Is.Zero, "queue empty");

        WriteS(5, 0x4000_0000);
        RunAt(Tbr + 0x88, FPop1(6, 0, 0x01, 5)); // fmovs executes again, and clears ftt
        Assert.That(ReadS(6), Is.EqualTo(0x4000_0000u));
        Assert.That(Ftt(), Is.Zero);
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr + 0x8Cu));
    }

    [Test]
    public void FpopInFpException_IsASequenceError_AndTheNextFpInstructionTraps()
    {
        TrapOnInvalidDivide();
        WriteS(5, 0x4000_0000);
        WriteS(6, 0);

        RunAt(Tbr + 0x80, FPop1(6, 0, 0x01, 5)); // fmovs before the queue was emptied
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr + 0x84u), "no trap at the sequence error");
        Assert.That(Ftt(), Is.EqualTo(4), "ftt = sequence_error");
        Assert.That(ReadS(6), Is.Zero, "the refused fmovs did not execute");

        _cpu.State.PSR |= CpuState.PSR_ET;
        RunAt(Tbr + 0x84, Store(0x25, 0, 1, 0)); // even a store traps now: pending again
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)));
    }

    // The LX PROM's "FPU SP Trap Priority <" self-test: fdivs by zero with every trap enabled,
    // then a store to an address two bytes off; it expects tt 7 there and tt 8 at the next
    // aligned store (V8 Table 7-1: mem_address_not_aligned 10 before fp_exception 11).
    [Test]
    public void MisalignedStoreWithATrapPending_TakesTheAlignmentTrapFirst()
    {
        _cpu.State.FSR = WithVersion(0x0F80_0000);
        WriteS(1, 0x41C8_0000);                  // 25.0
        WriteS(2, 0);
        Execute(FPop1(3, 1, 0x4D, 2));           // fdivs: division by zero, pending
        RegisterAccess.WriteReg(ref _cpu.State, 21, 0x2002);
        Execute(Store(0x24, 3, 21, 0));          // stf %f3, [%l5] with %l5 = 0x2002

        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x07u << 4)), "mem_address_not_aligned");
        Assert.That(_cpu.State.FpState, Is.EqualTo(MicroSparcFpu.StatePending), "the FP trap still waits");

        _cpu.State.PSR |= CpuState.PSR_ET;
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RunAt(0x1008, Store(0x24, 3, 1, 0));     // stf %f3, [%g1]: now the FP trap
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)), "fp_exception");
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x02u), "cexc = dzc");
    }

    [Test]
    public void StdfqWithTheQueueEmpty_TrapsAtOnce_WithSequenceError()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(Store(0x26, 0, 1, 0));

        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)), "immediate fp_exception");
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 17), Is.EqualTo(0x1000u), "%l1 = the stdfq");
        Assert.That(Ftt(), Is.EqualTo(4), "ftt = sequence_error");
        Assert.That(_cpu.State.FpState, Is.EqualTo(MicroSparcFpu.StateExecute), "stays in fp_execute");
    }

    [Test]
    public void FbfccTakesAPendingTrap_ButRunsInFpException()
    {
        _cpu.State.FSR = WithVersion(FsrNvm);
        WriteS(1, 0);
        WriteS(2, 0);
        Execute(FPop1(3, 1, 0x4D, 2));
        Execute(Fbfcc(8, 16));                   // fba: takes the trap
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)));

        RunAt(Tbr + 0x80, Fbfcc(8, 16));         // fba again, now in fp_exception: a branch
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr + 0x84u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(Tbr + 0x80u + 64u));
    }

    [Test]
    public void Fsmuld_IsUnimplemented_Deferred_AndLeavesCexc()
    {
        _cpu.State.FSR = WithVersion(0x05);                   // cexc from before
        WriteS(1, 0x3F80_0000);
        WriteS(2, 0x3F80_0000);
        Execute(FPop1(4, 1, 0x69, 2));           // fsmuld (guide 3.0.2: unimplemented)

        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(Ftt(), Is.EqualTo(3), "ftt = unimplemented_FPop");
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x05u), "cexc unchanged");

        Execute(FPop1(6, 0, 0x01, 5));
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)));
    }

    // ── The microSPARC-II FPU (User's Manual chapter 4) ──

    // The SS5 PROM's power-on self-test at PROM offset 0x2B78: every trap enabled, +infinity
    // plus -infinity (invalid), then an stf. It expects tt 8 at the stf.
    [Test]
    public void MicroSparc2_InfinityPlusMinusInfinity_TrapsAtTheNextFpInstruction()
    {
        _cpu.Fpu = SparcFpuModel.MicroSparc2;
        _cpu.State.FSR = WithVersion(0x0F80_0000);
        WriteS(1, 0x7F80_0000);                  // +infinity
        WriteS(2, 0xFF80_0000);                  // -infinity
        RegisterAccess.WriteReg(ref _cpu.State, 20, 0x2000);

        Execute(FPop1(3, 1, 0x41, 2));           // fadds %f1, %f2, %f3
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u), "no trap at the FPop itself");
        Assert.That(Ftt(), Is.EqualTo(1), "ftt = IEEE_754_exception");

        Execute(Store(0x24, 3, 20, 0));          // stf %f3, [%l4]
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)), "fp_exception, tt 8");
        Assert.That((_cpu.State.FSR >> 17) & 7, Is.EqualTo(4u), "FSR version 4 (Table 6)");
    }

    [Test]
    public void MicroSparc2_Fsmuld_Throws_BecauseItsUnfinishedCasesAreNotGiven()
    {
        _cpu.Fpu = SparcFpuModel.MicroSparc2;
        WriteS(1, 0x3F80_0000);
        WriteS(2, 0x3F80_0000);
        Assert.Throws<NotSupportedException>(() => Execute(FPop1(4, 1, 0x69, 2)));
    }

    [Test]
    public void TrappedExceptions_SetOnlyTheMostSignificantEnabledBit()
    {
        // max * 2 overflows: texc = of + nx; with OFM and NXM both enabled, cexc = ofc.
        _cpu.State.FSR = WithVersion(FsrOfm | (1u << 23));
        WriteS(1, 0x7F7F_FFFF);
        WriteS(2, 0x4000_0000);
        Execute(FPop1(3, 1, 0x49, 2));
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x08u));
        Assert.That(Ftt(), Is.EqualTo(1));
    }

    [Test]
    public void LdfsrLeavesVerFttAndQne()
    {
        TrapOnInvalidDivide();
        RunAt(Tbr + 0x80, Store(0x26, 0, 1, 8)); // empty the queue; FSR ftt stays 1
        _bus.WriteMemory32(0x3000, 0xFFFF_FFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0x3000);
        RunAt(Tbr + 0x84, Load(0x21, 0, 2, 0));  // ldfsr [%g2]

        Assert.That(_cpu.State.FSR, Is.EqualTo(MicroSparcFpu.LdfsrMask | (4u << 17) | (1u << 14)));
    }

    // ── Untrapped results ──

    [Test]
    public void UntrappedInvalid_ReturnsMeNaN_AndAccrues()
    {
        WriteS(1, 0);
        WriteS(2, 0);
        Execute(FPop1(3, 1, 0x4D, 2));
        Assert.That(ReadS(3), Is.EqualTo(0x7FFF_0000u));
        Assert.That(_cpu.State.FSR & 0x3FF, Is.EqualTo(0x10u | (0x10u << 5)));
    }

    [TestCase(0u, 0x3EAA_AAABu, TestName = "Divide_RoundNearest")]
    [TestCase(1u, 0x3EAA_AAAAu, TestName = "Divide_RoundToZero")]
    [TestCase(2u, 0x3EAA_AAABu, TestName = "Divide_RoundUp")]
    [TestCase(3u, 0x3EAA_AAAAu, TestName = "Divide_RoundDown")]
    public void OneThird_InEachRoundingDirection(uint rd, uint expected)
    {
        _cpu.State.FSR = WithVersion(rd << 30);
        WriteS(1, 0x3F80_0000);                  // 1.0
        WriteS(2, 0x4040_0000);                  // 3.0
        Execute(FPop1(3, 1, 0x4D, 2));
        Assert.That(ReadS(3), Is.EqualTo(expected));
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x01u), "inexact");
    }

    [TestCase(2u, 0xBEAA_AAAAu, TestName = "NegativeDivide_RoundUp")]
    [TestCase(3u, 0xBEAA_AAABu, TestName = "NegativeDivide_RoundDown")]
    public void MinusOneThird_RoundsTowardTheRightInfinity(uint rd, uint expected)
    {
        _cpu.State.FSR = WithVersion(rd << 30);
        WriteS(1, 0xBF80_0000);
        WriteS(2, 0x4040_0000);
        Execute(FPop1(3, 1, 0x4D, 2));
        Assert.That(ReadS(3), Is.EqualTo(expected));
    }

    [TestCase(0u, 0x7F80_0000u, TestName = "Overflow_RoundNearest_Infinity")]
    [TestCase(1u, 0x7F7F_FFFFu, TestName = "Overflow_RoundToZero_Max")]
    [TestCase(3u, 0x7F7F_FFFFu, TestName = "Overflow_RoundDown_Max")]
    public void Overflow_DependsOnTheRoundingDirection(uint rd, uint expected)
    {
        _cpu.State.FSR = WithVersion(rd << 30);
        WriteS(1, 0x7F7F_FFFF);
        WriteS(2, 0x4000_0000);
        Execute(FPop1(3, 1, 0x49, 2));
        Assert.That(ReadS(3), Is.EqualTo(expected));
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x09u), "overflow + inexact");
    }

    [Test]
    public void ExactTinyResult_UnderflowsOnlyWithTheTrapEnabled()
    {
        // The smallest normal number halved is exact; V8 4.4 FSR_underflow.
        WriteS(1, 0x0080_0000);
        WriteS(2, 0x4000_0000);
        Execute(FPop1(3, 1, 0x4D, 2));
        Assert.That(ReadS(3), Is.EqualTo(0x0040_0000u));
        Assert.That(_cpu.State.FSR & 0x1F, Is.Zero, "UFM = 0: exact, no underflow");

        _cpu.State.FSR = WithVersion(FsrUfm);
        RunAt(0x1004, FPop1(3, 1, 0x4D, 2));
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x04u), "UFM = 1: trapped underflow");
        Assert.That(Ftt(), Is.EqualTo(1));
    }

    [Test]
    public void InexactTinyResult_UnderflowsAndRoundsToEven()
    {
        WriteS(1, 0x0080_0001);                  // smallest normal + 1 ulp, halved: a tie
        WriteS(2, 0x4000_0000);
        Execute(FPop1(3, 1, 0x4D, 2));
        Assert.That(ReadS(3), Is.EqualTo(0x0040_0000u));
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x05u), "underflow + inexact");
    }

    [Test]
    public void DivideByZero_GivesInfinity()
    {
        WriteS(1, 0xBF80_0000);
        WriteS(2, 0);
        Execute(FPop1(3, 1, 0x4D, 2));
        Assert.That(ReadS(3), Is.EqualTo(0xFF80_0000u));
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x02u));
    }

    [TestCase(0xC02C_CCCDu, 0xFFFF_FFFEu, TestName = "Fstoi_MinusTwoPointSeven_IsMinusTwo")]
    [TestCase(0x4F00_0000u, 0x7FFF_FFFFu, TestName = "Fstoi_TwoToThe31_IsInvalid_PlusImax")]
    [TestCase(0xFF80_0000u, 0x8000_0000u, TestName = "Fstoi_MinusInfinity_IsInvalid_MinusImax")]
    public void Fstoi_AlwaysRoundsTowardZero(uint operand, uint expected)
    {
        _cpu.State.FSR = WithVersion(3u << 30);               // RD = toward minus infinity, ignored
        WriteS(2, operand);
        Execute(FPop1(3, 0, 0xD1, 2));
        Assert.That(ReadS(3), Is.EqualTo(expected));
    }

    [Test]
    public void SquareRoots()
    {
        WriteD(2, 0x4000_0000_0000_0000UL);      // 2.0
        Execute(FPop1(4, 0, 0x2A, 2));           // fsqrtd
        Assert.That(ReadD(4), Is.EqualTo(0x3FF6_A09E_667F_3BCDUL));

        WriteD(2, 0xBFF0_0000_0000_0000UL);      // -1.0
        RunAt(0x1004, FPop1(4, 0, 0x2A, 2));
        Assert.That(ReadD(4), Is.EqualTo(MicroSparcFpu.MeNaNDouble));
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x10u));
    }

    // ── The microSPARC NaN results (guide Figures 3.1 and 3.2) ──

    [TestCase(0xFFC0_0001u, 0x3F80_0000u, 0x7FC0_0001u, 0x00u, TestName = "NaN_QuietRs1_SignCleared")]
    [TestCase(0x3F80_0000u, 0xFFC0_0002u, 0x7FC0_0002u, 0x00u, TestName = "NaN_QuietRs2_SignCleared")]
    [TestCase(0x7FC0_0001u, 0x7FC0_0002u, 0x7FC0_0001u, 0x00u, TestName = "NaN_BothQuiet_GivesRs1")]
    [TestCase(0x3F80_0000u, 0x7F80_0001u, 0x7FFF_0000u, 0x10u, TestName = "NaN_SignalingRs2_MeNaN")]
    [TestCase(0x7F80_0001u, 0x7FC0_0002u, 0x7FFF_0000u, 0x10u, TestName = "NaN_SignalingRs1_MeNaN")]
    public void Fadds_NaNOperands(uint a, uint b, uint expected, uint cexc)
    {
        WriteS(1, a);
        WriteS(2, b);
        Execute(FPop1(3, 1, 0x41, 2));
        Assert.That(ReadS(3), Is.EqualTo(expected));
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(cexc));
    }

    [Test]
    public void ConversionsOfNaNs()
    {
        WriteS(2, 0xFFC1_2345);                  // -QNaN
        Execute(FPop1(4, 0, 0xC9, 2));           // fstod: (QNaN2), sign cleared
        Assert.That(ReadD(4), Is.EqualTo(0x7FF8_2468_A000_0000UL));

        WriteD(6, 0x7FF8_0000_0000_0001UL);
        RunAt(0x1004, FPop1(3, 0, 0xC6, 6));     // fdtos: ME_NaN, no exception
        Assert.That(ReadS(3), Is.EqualTo(0x7FFF_0000u));
        Assert.That(_cpu.State.FSR & 0x1F, Is.Zero);
    }

    [Test]
    public void FcmpeWithAQuietNaN_IsInvalid_FcmpIsNot()
    {
        WriteS(1, 0x7FC0_0000);
        WriteS(2, 0x3F80_0000);
        Execute(FPop2(0, 1, 0x51, 2));           // fcmps
        Assert.That((_cpu.State.FSR >> 10) & 3, Is.EqualTo(3u));
        Assert.That(_cpu.State.FSR & 0x1F, Is.Zero);

        RunAt(0x1004, FPop2(0, 1, 0x55, 2));     // fcmpes
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x10u));
    }

    // ── Round to nearest is exactly IEEE 754 ──

    // IEEE 754 defines one correctly rounded result for +, -, *, / and sqrt in round to
    // nearest, and the host's SSE arithmetic delivers it, so in that one mode the host is a
    // check of the standard. Operands mix normals, subnormals and nearby exponents so that
    // cancellation, ties and underflow all occur.
    [Test]
    public void RoundToNearest_MatchesIeee754_ForRandomOperands()
    {
        Random rng = new Random(20261101);
        int flags = 0;
        for (int i = 0; i < 200_000; i++)
        {
            uint a = RandomSingle(rng);
            uint b = RandomSingle(rng);
            float fa = BitConverter.UInt32BitsToSingle(a);
            float fb = BitConverter.UInt32BitsToSingle(b);
            CheckSingle(Ieee754.Add(a, b, false, Ieee754.Single, 0, false, ref flags, out _), fa + fb, a, b, "add");
            CheckSingle(Ieee754.Add(a, b, true, Ieee754.Single, 0, false, ref flags, out _), fa - fb, a, b, "sub");
            CheckSingle(Ieee754.Multiply(a, b, Ieee754.Single, 0, false, ref flags, out _), fa * fb, a, b, "mul");
            CheckSingle(Ieee754.Divide(a, b, Ieee754.Single, 0, false, ref flags, out _), fa / fb, a, b, "div");
            CheckSingle(Ieee754.SquareRoot(a & 0x7FFF_FFFF, Ieee754.Single, 0, ref flags, out _), MathF.Sqrt(Math.Abs(fa)), a, 0, "sqrt");

            ulong da = RandomDouble(rng);
            ulong db = RandomDouble(rng);
            double xa = BitConverter.UInt64BitsToDouble(da);
            double xb = BitConverter.UInt64BitsToDouble(db);
            CheckDouble(Ieee754.Add(da, db, false, Ieee754.Double, 0, false, ref flags, out _), xa + xb, da, db, "add");
            CheckDouble(Ieee754.Multiply(da, db, Ieee754.Double, 0, false, ref flags, out _), xa * xb, da, db, "mul");
            CheckDouble(Ieee754.Divide(da, db, Ieee754.Double, 0, false, ref flags, out _), xa / xb, da, db, "div");
            CheckDouble(Ieee754.SquareRoot(da & 0x7FFF_FFFF_FFFF_FFFFUL, Ieee754.Double, 0, ref flags, out _), Math.Sqrt(Math.Abs(xa)), da, 0, "sqrt");
            CheckSingle(Ieee754.Convert(da, Ieee754.Double, Ieee754.Single, 0, false, ref flags), (float)xa, (uint)(da >> 32), (uint)da, "dtos");
        }
    }

    // ── Helpers ──

    private void TrapOnInvalidDivide()
    {
        _cpu.State.FSR = WithVersion(FsrNvm);
        WriteS(1, 0);
        WriteS(2, 0);
        Execute(FPop1(3, 1, 0x4D, 2));
        Execute(FPop1(6, 0, 0x01, 5));
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)), "setup: trap taken");
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    private void RunAt(uint pc, uint instruction)
    {
        _cpu.State.PC = pc;
        _cpu.State.NPC = pc + 4;
        Execute(instruction);
    }

    // The FSR version field is read-only on the chip (guide Table 3.0); a test that writes the
    // FSR directly keeps it, as an LDFSR would.
    private static uint WithVersion(uint fsr) => fsr | (MicroSparcFpu.FsrVersion << 17);

    private int Ftt() => (int)((_cpu.State.FSR >> 14) & 7);

    private void WriteS(int reg, uint bits) => RegisterAccess.WriteFReg(ref _cpu.State, reg, bits);

    private uint ReadS(int reg) => RegisterAccess.ReadFReg(ref _cpu.State, reg);

    private void WriteD(int reg, ulong bits) => RegisterAccess.WriteFRegDouble(ref _cpu.State, reg, bits);

    private ulong ReadD(int reg) => RegisterAccess.ReadFRegDouble(ref _cpu.State, reg);

    private static uint FPop1(int rd, int rs1, int opf, int rs2)
        => (uint)((2 << 30) | (rd << 25) | (0x34 << 19) | (rs1 << 14) | ((opf & 0x1FF) << 5) | rs2);

    private static uint FPop2(int rd, int rs1, int opf, int rs2)
        => (uint)((2 << 30) | (rd << 25) | (0x35 << 19) | (rs1 << 14) | ((opf & 0x1FF) << 5) | rs2);

    private static uint Store(int op3, int rd, int rs1, int simm13)
        => (uint)((3 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | (1 << 13) | (simm13 & 0x1FFF));

    private static uint Load(int op3, int rd, int rs1, int simm13) => Store(op3, rd, rs1, simm13);

    // FBfcc: op 0, op2 6, cond in bits 28:25, displacement in words.
    private static uint Fbfcc(int cond, int dispWords)
        => (uint)((cond << 25) | (6 << 22) | (dispWords & 0x3F_FFFF));

    private static uint RandomSingle(Random rng)
    {
        uint sign = (uint)rng.Next(2) << 31;
        int kind = rng.Next(8);
        uint exp = kind == 0 ? 0u : kind == 1 ? (uint)rng.Next(1, 4) : kind == 2 ? (uint)rng.Next(250, 255) : (uint)rng.Next(100, 156);
        uint frac = (uint)rng.Next(1 << 23);
        return sign | (exp << 23) | frac;
    }

    private static ulong RandomDouble(Random rng)
    {
        ulong sign = (ulong)rng.Next(2) << 63;
        int kind = rng.Next(8);
        ulong exp = kind == 0 ? 0UL : kind == 1 ? (ulong)rng.Next(1, 4) : kind == 2 ? (ulong)rng.Next(2040, 2047) : (ulong)rng.Next(900, 1150);
        ulong frac = ((ulong)(uint)rng.Next() << 21 ^ (ulong)(uint)rng.Next()) & 0x000F_FFFF_FFFF_FFFFUL;
        return sign | (exp << 52) | frac;
    }

    private static void CheckSingle(ulong ours, float ieee, uint a, uint b, string op)
    {
        if (float.IsNaN(ieee))
        {
            return; // invalid: the FPU picks its own NaN
        }
        uint expected = BitConverter.SingleToUInt32Bits(ieee);
        if ((uint)ours != expected)
        {
            Assert.Fail($"{op} {a:X8} {b:X8}: ours {ours:X8}, IEEE {expected:X8}");
        }
    }

    private static void CheckDouble(ulong ours, double ieee, ulong a, ulong b, string op)
    {
        if (double.IsNaN(ieee))
        {
            return;
        }
        ulong expected = BitConverter.DoubleToUInt64Bits(ieee);
        if (ours != expected)
        {
            Assert.Fail($"{op} {a:X16} {b:X16}: ours {ours:X16}, IEEE {expected:X16}");
        }
    }
}
