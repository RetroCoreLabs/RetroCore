//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The F and D extensions where the official rv32uf/rv64uf/rv32ud/rv64ud tests do not look:
/// the reserved rounding modes, mstatus.FS, fflags making FS Dirty, NaN-boxing on input, and
/// the sign of FCVT.WU's result on RV64.
/// </summary>
/// <remarks>
/// Rules from the RISC-V ISA Manual, Vol I chapters "F" and "D", and Vol II "Extension Context
/// Status in mstatus Register". The values are worked by hand from IEEE 754-2008.
/// </remarks>
[TestFixture]
public class CpuRiscVFloatTests : CpuRiscVTestFixture
{
    private const uint OpFp = 0x53;
    private const uint Fmadd = 0x43, Fnmadd = 0x4F;
    private const uint IllegalInstruction = 2;

    // mstatus.FS, bits 14:13: Off 0, Initial 1, Clean 2, Dirty 3.
    private const uint FsMask = 0x3u << 13;
    private const uint FsClean = 0x2u << 13;
    private const uint FsDirty = 0x3u << 13;

    // fflags bits.
    private const byte NX = 1 << 0, NV = 1 << 4;

    // binary32 values.
    private const uint One = 0x3F80_0000u, OneUp = 0x3F80_0001u, TwoToMinus24 = 0x3380_0000u;
    private const uint Two = 0x4000_0000u, Three = 0x4040_0000u, MinusSeven = 0xC0E0_0000u;
    private const uint PlusZero = 0x0000_0000u, MinusZero = 0x8000_0000u;
    private const uint QuietNaN = 0x7FC0_0000u, SignalingNaN = 0x7F80_0001u;
    private const ulong Boxed = 0xFFFF_FFFF_0000_0000ul;

    // ── Rounding mode ────────────────────────────────────────────────

    [Test]
    public void FaddS_TieRoundsByRm_AndSetsNX()
    {
        // 1 + 2^-24 lies exactly half way between 1 and the next single, 1 + 2^-23.
        CpuRiscV cpu = Build(Xlen.Rv32);
        SetF32(cpu, 1, One);
        SetF32(cpu, 2, TwoToMinus24);
        Step(cpu, FR(0b0000000, 3, 1, 2, 0b000));   // fadd.s f3, f1, f2, rne
        Step(cpu, FR(0b0000000, 4, 1, 2, 0b011));   // fadd.s f4, f1, f2, rup
        Assert.That(GetF(cpu, 3), Is.EqualTo(Boxed | One), "ties to even: 1");
        Assert.That(GetF(cpu, 4), Is.EqualTo(Boxed | OneUp), "up: 1 + 2^-23");
        Assert.That(Csrs(cpu).Fflags, Is.EqualTo(NX));
    }

    [Test]
    public void Dyn_UsesFrm()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        Csrs(cpu).Frm = 0b011;                       // RUP
        SetF32(cpu, 1, One);
        SetF32(cpu, 2, TwoToMinus24);
        Step(cpu, FR(0b0000000, 3, 1, 2, 0b111));   // fadd.s f3, f1, f2, dyn
        Assert.That(GetF(cpu, 3), Is.EqualTo(Boxed | OneUp));
    }

    [TestCase(5u)]
    [TestCase(6u)]
    public void ReservedRm_IsIllegal_AndLeavesFdAlone(uint rm)
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        SetF32(cpu, 1, One);
        SetF(cpu, 3, 0x1234ul);
        Step(cpu, FR(0b0000000, 3, 1, 1, rm));
        Assert.That(Csrs(cpu).Mcause, Is.EqualTo((ulong)IllegalInstruction));
        Assert.That(GetF(cpu, 3), Is.EqualTo(0x1234ul));
    }

    [TestCase(5)]
    [TestCase(6)]
    [TestCase(7)]
    public void Dyn_WithReservedFrm_IsIllegal(int frm)
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        Csrs(cpu).Frm = (byte)frm;
        Step(cpu, FR(0b0000000, 3, 1, 1, 0b111));
        Assert.That(Csrs(cpu).Mcause, Is.EqualTo((ulong)IllegalInstruction));
    }

    [Test]
    public void ExactConversion_StillChecksRm()
    {
        // fcvt.d.w never rounds, but its rm field is checked like any other.
        CpuRiscV cpu = Build(Xlen.Rv32);
        Step(cpu, EncR(OpFp, 3, 0b101, 1, 0, 0b1101001));   // fcvt.d.w f3, x1, rm 5
        Assert.That(Csrs(cpu).Mcause, Is.EqualTo((ulong)IllegalInstruction));
    }

    // ── mstatus.FS ───────────────────────────────────────────────────

    [Test]
    public void FsOff_MakesArithmeticIllegal()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        Csrs(cpu).Mstatus &= ~FsMask;
        Step(cpu, FR(0b0000000, 3, 1, 2, 0b000));
        Assert.That(Csrs(cpu).Mcause, Is.EqualTo((ulong)IllegalInstruction));
    }

    [Test]
    public void FlagsOnly_MakeFsDirty()
    {
        // feq.s writes an x register, but the signaling NaN sets NV in fflags, which is
        // floating-point state.
        CpuRiscV cpu = Build(Xlen.Rv32);
        SetF32(cpu, 1, SignalingNaN);
        Csrs(cpu).Mstatus = (Csrs(cpu).Mstatus & ~FsMask) | FsClean;
        Step(cpu, EncR(OpFp, 5, 0b010, 1, 1, 0b1010000));   // feq.s x5, f1, f1
        Assert.That(GetX(cpu, 5), Is.EqualTo(0ul));
        Assert.That(Csrs(cpu).Fflags, Is.EqualTo(NV));
        Assert.That(Csrs(cpu).Mstatus & FsMask, Is.EqualTo(FsDirty));
    }

    [Test]
    public void NoFlags_LeaveFsClean()
    {
        // feq.s on quiet NaNs raises nothing and writes no f register.
        CpuRiscV cpu = Build(Xlen.Rv32);
        SetF32(cpu, 1, QuietNaN);
        Csrs(cpu).Mstatus = (Csrs(cpu).Mstatus & ~FsMask) | FsClean;
        Step(cpu, EncR(OpFp, 5, 0b010, 1, 1, 0b1010000));
        Assert.That(Csrs(cpu).Fflags, Is.EqualTo((byte)0));
        Assert.That(Csrs(cpu).Mstatus & FsMask, Is.EqualTo(FsClean));
    }

    // ── NaN-boxing ───────────────────────────────────────────────────

    [Test]
    public void UnboxedSingle_ReadsAsTheCanonicalNaN()
    {
        // 1.0 in the low half but the upper half not all ones: the operand is the canonical NaN,
        // a quiet NaN, so the sum is the canonical NaN and no flag is raised.
        CpuRiscV cpu = Build(Xlen.Rv32);
        SetF(cpu, 1, One);
        Step(cpu, FR(0b0000000, 3, 1, 1, 0b000));
        Assert.That(GetF(cpu, 3), Is.EqualTo(Boxed | QuietNaN));
        Assert.That(Csrs(cpu).Fflags, Is.EqualTo((byte)0));
    }

    // ── FMIN / FMAX ──────────────────────────────────────────────────

    [Test]
    public void FminS_MinusZeroIsBelowPlusZero_FmaxTheOtherWay()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        SetF32(cpu, 1, PlusZero);
        SetF32(cpu, 2, MinusZero);
        Step(cpu, FR(0b0010100, 3, 1, 2, 0b000));   // fmin.s
        Step(cpu, FR(0b0010100, 4, 1, 2, 0b001));   // fmax.s
        Assert.That(GetF(cpu, 3), Is.EqualTo(Boxed | MinusZero));
        Assert.That(GetF(cpu, 4), Is.EqualTo(Boxed | PlusZero));
    }

    [Test]
    public void FminS_OneSignalingNaN_GivesTheOtherOperand_AndNV()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        SetF32(cpu, 1, SignalingNaN);
        SetF32(cpu, 2, Three);
        Step(cpu, FR(0b0010100, 3, 1, 2, 0b000));
        Assert.That(GetF(cpu, 3), Is.EqualTo(Boxed | Three));
        Assert.That(Csrs(cpu).Fflags, Is.EqualTo(NV));
    }

    [Test]
    public void FmaxS_TwoNaNs_GiveTheCanonicalNaN()
    {
        CpuRiscV cpu = Build(Xlen.Rv32);
        SetF32(cpu, 1, 0xFFC0_1234u);
        SetF32(cpu, 2, 0x7FC0_5678u);
        Step(cpu, FR(0b0010100, 3, 1, 2, 0b001));
        Assert.That(GetF(cpu, 3), Is.EqualTo(Boxed | QuietNaN));
        Assert.That(Csrs(cpu).Fflags, Is.EqualTo((byte)0));
    }

    // ── Fused forms ──────────────────────────────────────────────────

    [Test]
    public void FmaddS_And_FnmaddS()
    {
        // fmadd: 2 * 3 + 1 = 7; fnmadd: -(2 * 3) - 1 = -7.
        CpuRiscV cpu = Build(Xlen.Rv32);
        SetF32(cpu, 1, Two);
        SetF32(cpu, 2, Three);
        SetF32(cpu, 4, One);
        Step(cpu, R4(Fmadd, 5, 1, 2, 4, 0b00));
        Step(cpu, R4(Fnmadd, 6, 1, 2, 4, 0b00));
        Assert.That(GetF(cpu, 5), Is.EqualTo(Boxed | (MinusSeven & 0x7FFF_FFFFu)));
        Assert.That(GetF(cpu, 6), Is.EqualTo(Boxed | MinusSeven));
        Assert.That(Csrs(cpu).Fflags, Is.EqualTo((byte)0));
    }

    // ── Conversions ──────────────────────────────────────────────────

    [Test]
    public void FcvtWuS_OnRv64_SignExtendsTheWord()
    {
        // 3e9 = 0xB2D05E00 fits in 32 unsigned bits; RV64 sign-extends the word into rd.
        CpuRiscV cpu = Build(Xlen.Rv64);
        SetF32(cpu, 1, 0x4F32_D05Eu);
        Step(cpu, EncR(OpFp, 5, 0b001, 1, 1, 0b1100000));   // fcvt.wu.s x5, f1, rtz
        Assert.That(GetX(cpu, 5), Is.EqualTo(0xFFFF_FFFF_B2D0_5E00ul));
        Assert.That(Csrs(cpu).Fflags, Is.EqualTo((byte)0));
    }

    [Test]
    public void FcvtWS_NaN_GivesTheLargestInt_AndNV()
    {
        CpuRiscV cpu = Build(Xlen.Rv64);
        SetF32(cpu, 1, QuietNaN);
        Step(cpu, EncR(OpFp, 5, 0b001, 1, 0, 0b1100000));   // fcvt.w.s x5, f1, rtz
        Assert.That(GetX(cpu, 5), Is.EqualTo(0x7FFF_FFFFul));
        Assert.That(Csrs(cpu).Fflags, Is.EqualTo(NV));
    }

    // ── Helpers ──────────────────────────────────────────────────────

    // OP-FP R-type: funct7 rs2 rs1 rm rd 1010011.
    private static uint FR(uint funct7, uint rd, uint rs1, uint rs2, uint rm) => EncR(OpFp, rd, rm, rs1, rs2, funct7);

    // R4-type: rs3 fmt rs2 rs1 rm(rne) rd opcode.
    private static uint R4(uint opcode, uint rd, uint rs1, uint rs2, uint rs3, uint fmt)
        => (rs3 << 27) | (fmt << 25) | (rs2 << 20) | (rs1 << 15) | (rd << 7) | opcode;

    // An F and D hart with FS Initial and mtvec at 0x1000.
    private static CpuRiscV Build(Xlen xlen)
    {
        CpuRiscV cpu = new CpuRiscV(new TestBus(64 * 1024), xlen, IsaExtensions.M | IsaExtensions.F | IsaExtensions.D);
        cpu.Reset();
        cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);
        cpu.Registers.State.Csrs.Mstatus |= 0x1u << 13;
        return cpu;
    }

    private static CSRFile Csrs(CpuRiscV cpu) => cpu.Registers.State.Csrs;

    private static void Step(CpuRiscV cpu, uint instruction)
    {
        cpu.Bus.WriteMemory32(0, instruction);
        cpu.Registers.State.PC = 0;
        cpu.ExecuteOne();
    }

    private static void SetF(CpuRiscV cpu, int idx, ulong value) => RegisterAccess.WriteF(ref cpu.Registers.State, idx, value);

    private static void SetF32(CpuRiscV cpu, int idx, uint value) => RegisterAccess.WriteF32(ref cpu.Registers.State, idx, value);

    private static ulong GetF(CpuRiscV cpu, int idx) => RegisterAccess.ReadF(ref cpu.Registers.State, idx);

    private static ulong GetX(CpuRiscV cpu, int idx) => RegisterAccess.ReadX(ref cpu.Registers.State, idx);
}
