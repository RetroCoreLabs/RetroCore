// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class FloatingPointTests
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

    [Test]
    public void LFD_LoadDouble()
    {
        double val = 3.14159;
        ulong bits = Unsafe.As<double, ulong>(ref val);
        _bus.WriteMemory32(0x2000, (uint)(bits >> 32));
        _bus.WriteMemory32(0x2004, (uint)bits);
        _cpu.State.GPR3 = 0x2000;
        // LFD F1, 0(R3)  opcode=50, FRT=1, RA=3, D=0
        Execute(0xC8230000);
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 1), Is.EqualTo(3.14159).Within(1e-10));
    }

    [Test]
    public void STFD_StoreDouble()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 2.71828);
        _cpu.State.GPR3 = 0x3000;
        // STFD F2, 0(R3)  opcode=54, FRS=2, RA=3, D=0
        Execute(0xD8430000);
        ulong hi = (ulong)_bus.ReadMemory32(0x3000) << 32;
        ulong lo = _bus.ReadMemory32(0x3004);
        ulong storedBits = hi | lo;
        double stored = Unsafe.As<ulong, double>(ref storedBits);
        Assert.That(stored, Is.EqualTo(2.71828).Within(1e-10));
    }

    [Test]
    public void LFS_LoadSingle_ConvertsToDouble()
    {
        float single = 1.5f;
        uint bits32 = Unsafe.As<float, uint>(ref single);
        _bus.WriteMemory32(0x2000, bits32);
        _cpu.State.GPR3 = 0x2000;
        // LFS F1, 0(R3)  opcode=48
        Execute(0xC0230000);
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 1), Is.EqualTo(1.5).Within(1e-7));
    }

    [Test]
    public void STFS_StoreAsSingle()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 2.5);
        _cpu.State.GPR3 = 0x3000;
        // STFS F1, 0(R3)  opcode=52
        Execute(0xD0230000);
        uint bits32 = _bus.ReadMemory32(0x3000);
        float stored = Unsafe.As<uint, float>(ref bits32);
        Assert.That(stored, Is.EqualTo(2.5f));
    }

    [Test]
    public void FADD_Basic()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 1.5);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 2.5);
        // FADD F3, F1, F2  opcode=63, FRT=3, FRA=1, FRB=2, XO5=21, Rc=0
        // 111111 00011 00001 00010 00000 10101 0
        Execute(0xFC61102A);
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 3), Is.EqualTo(4.0));
    }

    [Test]
    public void FSUB_Basic()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 10.0);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 3.0);
        // FSUB F3, F1, F2  XO5=20
        Execute(0xFC611028);
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 3), Is.EqualTo(7.0));
    }

    [Test]
    public void FMUL_Basic()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 3.0);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 7.0);
        // FMUL F3, F1, F2  Note: FMUL uses FRC (bits 21-25), not FRB
        // 111111 00011 00001 00000 00010 11001 0
        // FRT=3(00011) FRA=1(00001) FRB=0(00000) FRC=2(00010) XO5=25(11001) Rc=0
        Execute(0xFC6100B2);
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 3), Is.EqualTo(21.0));
    }

    [Test]
    public void FDIV_Basic()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 21.0);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 3.0);
        // FDIV F3, F1, F2  XO5=18
        Execute(0xFC611024);
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 3), Is.EqualTo(7.0));
    }

    [Test]
    public void FNEG_TogglesSign()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 5.0);
        // FNEG F2, F1  opcode=63, XO10=40
        // 111111 00010 00000 00001 00000101000
        Execute(0xFC400850);
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 2), Is.EqualTo(-5.0));
    }

    [Test]
    public void FABS_ClearsSign()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, -42.0);
        // FABS F2, F1  XO10=264
        Execute(0xFC400A10);
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 2), Is.EqualTo(42.0));
    }

    [Test]
    public void FMR_CopiesRegister()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 5, 99.99);
        // FMR F6, F5  XO10=72
        Execute(0xFCC02890);
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 6), Is.EqualTo(99.99));
    }

    [Test]
    public void FCMPU_LessThan()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 1.0);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 2.0);
        // FCMPU CR0, F1, F2  opcode=63, BF=0, FRA=1, FRB=2, XO10=0
        // 111111 000 00 00001 00010 0000000000 0
        Execute(0xFC011000);
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & 8, Is.Not.EqualTo(0), "FL bit should be set (less than)");
    }

    [Test]
    public void FCMPU_Equal()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 3.14);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 3.14);
        Execute(0xFC011000);
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & 2, Is.Not.EqualTo(0), "FE bit should be set (equal)");
    }

    [Test]
    public void FCMPU_NaN_Unordered()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, double.NaN);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 1.0);
        Execute(0xFC011000);
        int cr0 = RegisterAccess.ReadCRField(ref _cpu.State, 0);
        Assert.That(cr0 & 1, Is.Not.EqualTo(0), "FU bit should be set (unordered)");
    }

    [Test]
    public void FCTIWZ_TruncatesToInteger()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 3.7);
        // FCTIWZ F2, F1  XO10=15
        Execute(0xFC40081E);
        ulong bits = RegisterAccess.ReadFPR_Bits(ref _cpu.State, 2);
        Assert.That((uint)bits, Is.EqualTo(3u)); // Truncated toward zero
    }

    [Test]
    public void FCTIWZ_NegativeTruncation()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, -3.7);
        Execute(0xFC40081E);
        ulong bits = RegisterAccess.ReadFPR_Bits(ref _cpu.State, 2);
        Assert.That((int)(uint)bits, Is.EqualTo(-3));
    }

    [Test]
    public void FMADD_FusedMultiplyAdd()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 2.0);  // FRA
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 3.0);  // FRB (addend)
        RegisterAccess.WriteFPR(ref _cpu.State, 3, 4.0);  // FRC (multiplier)
        // FMADD F4, F1, F3, F2  → F4 = F1*F3 + F2 = 2*4+3 = 11
        // 111111 00100 00001 00010 00011 11101 0
        Execute(0xFC8110FA);
        Assert.That(RegisterAccess.ReadFPR(ref _cpu.State, 4), Is.EqualTo(11.0));
    }

    [Test]
    public void FADDS_RoundsToSingle()
    {
        RegisterAccess.WriteFPR(ref _cpu.State, 1, 1.0000001);
        RegisterAccess.WriteFPR(ref _cpu.State, 2, 0.0000001);
        // FADDS F3, F1, F2  opcode=59, XO5=21
        Execute(0xEC61102A);
        double result = RegisterAccess.ReadFPR(ref _cpu.State, 3);
        // Should be rounded to single precision
        Assert.That(result, Is.EqualTo((float)(1.0000001 + 0.0000001)).Within(1e-15));
    }
}
