// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// What the Cypress CY7C602 does otherwise than the microSPARC's FPU.
/// </summary>
/// <remarks>
/// Page numbers are those of the Cypress SPARC RISC User's Guide, February 1990.
/// </remarks>
[TestFixture]
public class Cy7C602FpuTests : FpuTestBase
{
    private const int FttIeee754 = 1;
    private const int FttUnfinished = 2;
    private const int FttUnimplemented = 3;
    private const uint One = 0x3F80_0000;
    private const uint SmallestNormal = 0x0080_0000;
    private const uint Denormal = 0x0000_0001;
    private const uint QuietNaN = 0x7FC0_0000;
    private const uint FsrNonStandard = 1u << 22;

    /// <summary>
    /// Creates the tests of the CY7C602.
    /// </summary>
    public Cy7C602FpuTests()
        : base(SparcFpuModel.Cy7C602)
    {
    }

    [Test]
    public void Version_IsThree()
    {
        // Page 3-14, "set to 011 (3H) for the CY7C602, and is read-only".
        Assert.That((_cpu.State.FSR >> 17) & 7, Is.EqualTo(3u));
    }

    [Test]
    public void Ldfsr_WritesTheFieldsTheChipLoads()
    {
        // Table 3-5, page 3-15: all but version, ftt, qne and the reserved bits 21, 20 and 12.
        _bus.WriteInstruction(0x2000, 0xFFFF_FFFF);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(Load(0x21, 0, 1, 0));
        Assert.That(_cpu.State.FSR, Is.EqualTo(0xFFC0_0FFFu | (3u << 17)));
    }

    [TestCase(0x41, Denormal, One, TestName = "Unfinished_DenormalOperand")]
    [TestCase(0x41, One, QuietNaN, TestName = "Unfinished_NaNOperand")]
    [TestCase(0x49, SmallestNormal, SmallestNormal, TestName = "Unfinished_ResultTooSmall")]
    [TestCase(0x4D, SmallestNormal, 0x4000_0000u, TestName = "Unfinished_ExactDenormalResult")]
    [TestCase(0x29, 0u, Denormal, TestName = "Unfinished_SquareRootOfADenormal")]
    [TestCase(0xD1, 0u, 0x4F00_0000u, TestName = "Unfinished_ConversionToIntegerOverflows")]
    [TestCase(0xC9, 0u, Denormal, TestName = "Unfinished_ConversionOfADenormal")]
    public void WhatTheChipCannotFinish_TrapsForSoftware_WithEveryEnableOff(int opf, uint first, uint second)
    {
        // Page 3-22, "Unfinished FPop".
        _cpu.State.FSR = WithVersion(0x0000_0001);               // cexc = nxc from before
        WriteS(1, first);
        WriteS(2, second);
        WriteS(4, 0x1234_5678);
        Execute(FPop1(4, 1, opf, 2));
        Assert.That(Ftt(), Is.EqualTo(FttUnfinished));
        Assert.That(ReadS(4), Is.EqualTo(0x1234_5678u), "the destination keeps its value");
        Assert.That(_cpu.State.FSR & 0x3FF, Is.EqualTo(1u), "cexc and aexc are unchanged (V8 manual, N.3)");

        Execute(Store(0x24, 4, 0, 0x100));                        // stf
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)), "fp_exception at the next FP instruction");
    }

    [Test]
    public void CompareWithANaN_IsUnfinished()
    {
        WriteS(1, One);
        WriteS(2, QuietNaN);
        Execute(FPop2(0, 1, 0x51, 2));
        Assert.That(Ftt(), Is.EqualTo(FttUnfinished));
        Assert.That((_cpu.State.FSR >> 10) & 3, Is.Zero, "fcc is unchanged");
    }

    [TestCase(0x01, TestName = "Move_NeverTraps")]
    [TestCase(0x05, TestName = "Negate_NeverTraps")]
    [TestCase(0x09, TestName = "Absolute_NeverTraps")]
    public void MovesTakeEveryBitPattern(int opf)
    {
        // Page 3-16, "Move operations do not cause exceptions".
        WriteS(2, Denormal);
        Execute(FPop1(4, 0, opf, 2));
        Assert.That(Ftt(), Is.Zero);
        Assert.That(ReadS(4) & 0x7FFF_FFFF, Is.EqualTo(Denormal));
    }

    [Test]
    public void NonStandardMode_TakesAndGivesZeroForDenormals()
    {
        // Page 3-14, NS: denormalized operands are zero, and so are denormalized results.
        _cpu.State.FSR = WithVersion(FsrNonStandard);
        WriteS(1, One);
        WriteS(2, 0x8000_0001);
        Execute(FPop1(4, 1, 0x4D, 2));                            // 1 / -denormal = 1 / -0
        Assert.That(ReadS(4), Is.EqualTo(0xFF80_0000u), "minus infinity");
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x02u), "division by zero");

        WriteS(1, 0x8080_0000);
        WriteS(2, 0x4000_0000);
        Execute(FPop1(4, 1, 0x4D, 2));                            // -smallest / 2
        Assert.That(ReadS(4), Is.EqualTo(0x8000_0000u), "minus zero");
        Assert.That(Ftt(), Is.Zero);
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0x01u), "inexact, no underflow");
    }

    [Test]
    public void SingleTimesSingleToDouble_IsNotBuilt()
    {
        // Table 3-7, page 3-17, has no FsMULd; page 3-22, "Unimplemented FPop".
        WriteS(1, One);
        WriteS(2, One);
        Execute(FPop1(4, 1, 0x69, 2));
        Assert.That(Ftt(), Is.EqualTo(FttUnimplemented));
    }

    [TestCase(0x41, 0x7F80_0000u, 0xFF80_0000u, 0x10u, TestName = "Trap_Invalid")]
    [TestCase(0x41, 0x7F7F_FFFFu, 0x7F7F_FFFFu, 0x08u, TestName = "Trap_Overflow")]
    [TestCase(0x4D, 0x41C8_0000u, 0u, 0x02u, TestName = "Trap_DivideByZero")]
    [TestCase(0x41, 0x3F7F_FFFFu, 0x3400_4000u, 0x01u, TestName = "Trap_Inexact")]
    public void EnabledExceptions_TrapAsIeee754(int opf, uint first, uint second, uint cexc)
    {
        // The operands of the power-on tests of the SPARCstation 2 PROM, from 0xFFE85894.
        _cpu.State.FSR = WithVersion(0x0F80_0000);
        WriteS(1, first);
        WriteS(2, second);
        Execute(FPop1(3, 1, opf, 2));
        Assert.That(Ftt(), Is.EqualTo(FttIeee754));
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(cexc));
    }

    [Test]
    public void InvalidWithoutATrap_GivesTheQuietNaNOfTheArchitecture()
    {
        // V8 manual, N.4: sign 0, exponent and fraction all ones. The guide says "a quiet NaN".
        WriteS(1, 0);
        WriteS(2, 0);
        Execute(FPop1(4, 1, 0x4D, 2));
        Assert.That(ReadS(4), Is.EqualTo(0x7FFF_FFFFu));
        WriteD(2, 0xBFF0_0000_0000_0000UL);
        Execute(FPop1(4, 0, 0x2A, 2));                            // the square root of -1
        Assert.That(ReadD(4), Is.EqualTo(0x7FFF_FFFF_FFFF_FFFFUL));
    }
}
