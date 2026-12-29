// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// The floating-point unit of the SuperSPARC, against "The Viking Microprocessor (T.I. TMS390Z50) User
/// Documentation", Sun 800-4510-02, 4.6 (pages 65 to 68).
/// </summary>
[TestFixture]
public class SuperSparcFpuTests : FpuTestBase
{
    private const int FttSequence = 4;
    private const uint One = 0x3F80_0000;
    private const uint Two = 0x4000_0000;
    private const uint SmallestNormal = 0x0080_0000;
    private const uint OwnNaN = 0x7FC0_0000;
    private const uint AnotherQuietNaN = 0x7FD2_3456;
    private const uint FsrNonStandard = 1u << 22;
    private const uint Ufc = 1u << 2;
    private const uint Nxc = 1u << 0;

    /// <summary>
    /// Creates the tests of the SuperSPARC.
    /// </summary>
    public SuperSparcFpuTests()
        : base(SparcFpuModel.SuperSparc)
    {
    }

    [Test]
    public void Version_IsZero()
    {
        // 4.6.1, page 66.
        Assert.That((_cpu.State.FSR >> 17) & 7, Is.EqualTo(0u));
    }

    [Test]
    public void Ldfsr_KeepsNonStandard()
    {
        // 4.6.5: NS "can be read or written, but has no effect".
        _bus.WriteInstruction(0x2000, FsrNonStandard);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(Load(0x21, 0, 1, 0));
        Assert.That(_cpu.State.FSR & FsrNonStandard, Is.Not.EqualTo(0u));
    }

    [TestCase(0x41, TestName = "NaNOperand_FADDs")]
    [TestCase(0x49, TestName = "NaNOperand_FMULs")]
    [TestCase(0x4D, TestName = "NaNOperand_FDIVs")]
    public void AQuietNaNOperand_GivesTheChipsOwnNaN(int opf)
    {
        // Table 4-4, page 66.
        WriteS(1, AnotherQuietNaN);
        WriteS(2, One);
        Execute(FPop1(4, 1, opf, 2));
        Assert.That(ReadS(4), Is.EqualTo(OwnNaN));
    }

    [Test]
    public void ANaNToInteger_GivesZero()
    {
        // 4.6.2.1.
        WriteS(2, AnotherQuietNaN);
        WriteS(4, 0x1234_5678);
        Execute(FPop1(4, 0, 0xD1, 2));
        Assert.That(ReadS(4), Is.EqualTo(0u));
    }

    [Test]
    public void FsMuld_MultipliesTwoSinglesToADouble()
    {
        WriteS(1, 0x4040_0000);                                   // 3
        WriteS(2, 0x3F00_0000);                                   // 0.5
        Execute(FPop1(4, 1, 0x69, 2));
        Assert.That(ReadD(4), Is.EqualTo(0x3FF8_0000_0000_0000UL)); // 1.5
    }

    [Test]
    public void Underflow_IsFoundAfterRounding()
    {
        // 4.6.2.3: (1 - 2^-23) times (1 + 2^-23) 2^-126 is 2^-46 of it below the smallest normal number
        // and rounds up to it in 24 bits, so nothing has underflowed; about half of it has.
        WriteS(1, 0x3F7F_FFFE);
        WriteS(2, SmallestNormal + 1);
        Execute(FPop1(4, 1, 0x49, 2));
        Assert.That(ReadS(4), Is.EqualTo(SmallestNormal));
        Assert.That(_cpu.State.FSR & (Ufc | Nxc), Is.EqualTo(Nxc));

        WriteS(1, 0x3F00_0001);
        Execute(FPop1(4, 1, 0x49, 2));
        Assert.That(_cpu.State.FSR & (Ufc | Nxc), Is.EqualTo(Ufc | Nxc));
    }

    [Test]
    public void AnFPopInExceptionMode_TakesTheSequenceErrorItself()
    {
        // 4.6.4: "reported to the instruction causing the sequence error".
        _cpu.State.FSR = WithVersion(FsrNvm);
        WriteS(1, 0x7F80_0001);                                   // a signaling NaN
        WriteS(2, One);
        Execute(FPop1(4, 1, 0x41, 2));
        RunAt(0x1100, Store(0x24, 4, 0, 0x100));                  // stf: the trap of the FADDs
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)));

        _cpu.State.PSR |= CpuState.PSR_ET;
        RunAt(0x1200, FPop1(6, 2, 0x41, 2));
        Assert.That(_cpu.State.PC, Is.EqualTo(Tbr | (0x08u << 4)));
        Assert.That(Ftt(), Is.EqualTo(FttSequence));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 17), Is.EqualTo(0x1200u), "l1 holds the PC of the FPop itself");
    }

    [Test]
    public void OnePlusOne_IsTwo()
    {
        WriteS(1, One);
        WriteS(2, One);
        Execute(FPop1(4, 1, 0x41, 2));
        Assert.That(ReadS(4), Is.EqualTo(Two));
        Assert.That(_cpu.State.FSR & 0x1F, Is.EqualTo(0u));
    }
}
