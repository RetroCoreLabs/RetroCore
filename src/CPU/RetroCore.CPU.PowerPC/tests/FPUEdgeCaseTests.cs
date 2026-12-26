// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class FPUEdgeCaseTests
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

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    // ── Infinity ───────────────────────────────────────────────────────────

    [Test]
    public void FDIV_ByZero_ProducesInfinity()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 1.0);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 0.0);
        Execute(PPCEncoder.A(63, 3, 1, 2, 0, 18)); // fdiv f3, f1, f2
        Assert.That(double.IsPositiveInfinity(RegisterAccess.ReadFPR(ref _cpu.State, 3)), Is.True);
    }

    [Test]
    public void FDIV_NegByZero_ProducesNegInfinity()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, -1.0);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 0.0);
        Execute(PPCEncoder.A(63, 3, 1, 2, 0, 18));
        Assert.That(double.IsNegativeInfinity(RegisterAccess.ReadFPR(ref _cpu.State, 3)), Is.True);
    }

    [Test]
    public void FADD_Infinity_PlusFinite_IsInfinity()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, double.PositiveInfinity);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 42.0);
        Execute(PPCEncoder.A(63, 3, 1, 2, 0, 21)); // fadd f3, f1, f2
        Assert.That(double.IsPositiveInfinity(RegisterAccess.ReadFPR(ref _cpu.State, 3)), Is.True);
    }

    // ── NaN ────────────────────────────────────────────────────────────────

    [Test]
    public void FADD_NaN_PlusFinite_IsNaN()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, double.NaN);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 42.0);
        Execute(PPCEncoder.A(63, 3, 1, 2, 0, 21));
        Assert.That(double.IsNaN(RegisterAccess.ReadFPR(ref _cpu.State, 3)), Is.True);
    }

    [Test]
    public void FDIV_Zero_ByZero_IsNaN()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 0.0);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 0.0);
        Execute(PPCEncoder.A(63, 3, 1, 2, 0, 18));
        Assert.That(double.IsNaN(RegisterAccess.ReadFPR(ref _cpu.State, 3)), Is.True);
    }

    // ── Signed Zero ────────────────────────────────────────────────────────

    [Test]
    public void FNEG_PositiveZero_ProducesNegativeZero()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 0.0);
        Execute(PPCEncoder.X(63, 2, 0, 1, 40)); // fneg f2, f1
        double result = RegisterAccess.ReadFPR(ref _cpu.State, 2);
        Assert.That(result, Is.EqualTo(0.0));
        // Check sign bit via bits
        ulong bits = RegisterAccess.ReadFPR_Bits(ref _cpu.State, 2);
        Assert.That(bits & 0x8000000000000000, Is.Not.EqualTo(0UL), "Should be -0.0");
    }

    [Test]
    public void FABS_NegativeZero_ProducesPositiveZero()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, -0.0);
        Execute(PPCEncoder.X(63, 2, 0, 1, 264)); // fabs f2, f1
        ulong bits = RegisterAccess.ReadFPR_Bits(ref _cpu.State, 2);
        Assert.That(bits & 0x8000000000000000, Is.EqualTo(0UL), "Should be +0.0");
    }

    // ── FSEL ───────────────────────────────────────────────────────────────

    [Test]
    public void FSEL_PositiveA_SelectsFRC()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 1.0);   // FRA >= 0
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 99.0);  // FRB (not selected)
        RegisterAccess.WriteFPR(ref _cpu.State, 3, 42.0);  // FRC (selected)
        Execute(PPCEncoder.A(63, 4, 1, 2, 3, 23)); // fsel f4, f1, f3, f2
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 4), Is.EqualTo(42.0));
    }

    [Test]
    public void FSEL_NegativeA_SelectsFRB()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, -1.0);  // FRA < 0
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 99.0);  // FRB (selected)
        RegisterAccess.WriteFPR(ref _cpu.State, 3, 42.0);  // FRC (not selected)
        Execute(PPCEncoder.A(63, 4, 1, 2, 3, 23));
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 4), Is.EqualTo(99.0));
    }

    [Test]
    public void FSEL_ZeroA_SelectsFRC()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 0.0);   // FRA = 0 >= 0
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 99.0);
        RegisterAccess.WriteFPR(ref _cpu.State, 3, 42.0);
        Execute(PPCEncoder.A(63, 4, 1, 2, 3, 23));
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 4), Is.EqualTo(42.0));
    }

    // ── FRES / FRSQRTE ────────────────────────────────────────────────────

    [Test]
    public void FRES_ReciprocalEstimate()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 4.0);
        Execute(PPCEncoder.A(59, 2, 0, 1, 0, 24)); // fres f2, f1
        double result = RegisterAccess.ReadFPR(ref _cpu.State, 2);
        Assert.That(result, Is.EqualTo(0.25).Within(0.01)); // Approximate
    }

    [Test]
    public void FRSQRTE_ReciprocalSqrtEstimate()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 4.0);
        Execute(PPCEncoder.A(63, 2, 0, 1, 0, 26)); // frsqrte f2, f1
        double result = RegisterAccess.ReadFPR(ref _cpu.State, 2);
        Assert.That(result, Is.EqualTo(0.5).Within(0.01)); // 1/sqrt(4) = 0.5
    }

    // ── FCTIW / FCTIWZ edge cases ─────────────────────────────────────────

    [Test]
    public void FCTIWZ_MaxInt()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 2147483647.0); // MAX_INT
        Execute(PPCEncoder.X(63, 2, 0, 1, 15)); // fctiwz f2, f1
        ulong bits = RegisterAccess.ReadFPR_Bits(ref _cpu.State, 2);
        Assert.That((int)(uint)bits, Is.EqualTo(int.MaxValue));
    }

    [Test]
    public void FCTIWZ_MinInt()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, -2147483648.0); // MIN_INT
        Execute(PPCEncoder.X(63, 2, 0, 1, 15));
        ulong bits = RegisterAccess.ReadFPR_Bits(ref _cpu.State, 2);
        Assert.That((int)(uint)bits, Is.EqualTo(int.MinValue));
    }

    [Test]
    public void FCTIWZ_NaN_ReturnsZero()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, double.NaN);
        Execute(PPCEncoder.X(63, 2, 0, 1, 15));
        ulong bits = RegisterAccess.ReadFPR_Bits(ref _cpu.State, 2);
        Assert.That((int)(uint)bits, Is.EqualTo(0));
    }

    [Test]
    public void FCTIWZ_Overflow_Clamps()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 1e18); // Way beyond MAX_INT
        Execute(PPCEncoder.X(63, 2, 0, 1, 15));
        ulong bits = RegisterAccess.ReadFPR_Bits(ref _cpu.State, 2);
        Assert.That((int)(uint)bits, Is.EqualTo(int.MaxValue));
    }

    // ── FNMSUB (fused negate multiply-subtract) ───────────────────────────

    [Test]
    public void FNMSUB_Correctness()
    {
        // fnmsub f4, f1, f3, f2 → f4 = -(f1 * f3 - f2)
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 3.0);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 1.0);  // FRB (subtracted from product)
        RegisterAccess.WriteFPR(ref _cpu.State, 3, 4.0);  // FRC (multiplier)
        Execute(PPCEncoder.A(63, 4, 1, 2, 3, 30)); // fnmsub f4, f1, f3, f2
        // -(3*4 - 1) = -(12-1) = -11
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 4), Is.EqualTo(-11.0));
    }

    // ── FCMPO NaN handling ────────────────────────────────────────────────

    [Test]
    public void FCMPO_NaN_SetsVXVC()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, double.NaN);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 1.0);
        _cpu.State.FPSCR = 0;
        Execute(PPCEncoder.X(63, 0, 1, 2, 32)); // fcmpo cr0, f1, f2
        Assert.That(_cpu.State.FPSCR & 0x00000080, Is.Not.EqualTo(0u), "VXVC should be set");
    }

    // ── Single-precision rounding ─────────────────────────────────────────

    [Test]
    public void FADDS_RoundsToSinglePrecision()
    {
        // Use values that differ in double but are same in single
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 1.0);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 1e-10);
        Execute(PPCEncoder.A(59, 3, 1, 2, 0, 21)); // fadds f3, f1, f2
        double result = RegisterAccess.ReadFPR(ref _cpu.State, 3);
        float expected = (float)(1.0 + 1e-10);
        Assert.That(result, Is.EqualTo((double)expected).Within(1e-15));
    }
}
