// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class FloatingPointTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.MB86900);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_EF; // Enable FPU
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    // Encode FPop1: op=10, rd, op3=110100, rs1, opf(9 bits in 13-5), rs2
    private static uint EncodeFPop1(int rd, int rs1, int opf, int rs2)
    {
        return (uint)((2 << 30) | (rd << 25) | (0x34 << 19) | (rs1 << 14) | ((opf & 0x1FF) << 5) | rs2);
    }

    // Encode FPop2: op=10, rd, op3=110101, rs1, opf(9 bits in 13-5), rs2
    private static uint EncodeFPop2(int rd, int rs1, int opf, int rs2)
    {
        return (uint)((2 << 30) | (rd << 25) | (0x35 << 19) | (rs1 << 14) | ((opf & 0x1FF) << 5) | rs2);
    }

    // Encode LDF: op=11, rd, op3=100000, rs1, i=1, simm13
    private static uint EncodeLDF(int rd, int rs1, int offset)
    {
        return (uint)((3 << 30) | (rd << 25) | (0x20 << 19) | (rs1 << 14) | (1 << 13) | (offset & 0x1FFF));
    }

    // Encode STF: op=11, rd, op3=100100, rs1, i=1, simm13
    private static uint EncodeSTF(int rd, int rs1, int offset)
    {
        return (uint)((3 << 30) | (rd << 25) | (0x24 << 19) | (rs1 << 14) | (1 << 13) | (offset & 0x1FFF));
    }

    private static uint FloatToUint(float f)
    {
        return Unsafe.As<float, uint>(ref f);
    }

    private static float UintToFloat(uint u)
    {
        return Unsafe.As<uint, float>(ref u);
    }

    [Test]
    public void LDF_LoadSingleFloat()
    {
        // Store 3.14f at address 0x2000
        float val = 3.14f;
        _bus.WriteMemory32(0x2000, FloatToUint(val));
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        Execute(EncodeLDF(0, 1, 0)); // LDF [%g1], %f0
        Assert.That(RegisterAccess.ReadFReg(ref _cpu.State, 0), Is.EqualTo(FloatToUint(3.14f)));
    }

    [Test]
    public void STF_StoreSingleFloat()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 2, FloatToUint(2.718f));
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        Execute(EncodeSTF(2, 1, 0)); // STF %f2, [%g1]
        Assert.That(UintToFloat(_bus.ReadMemory32(0x2000)), Is.EqualTo(2.718f).Within(0.001f));
    }

    [Test]
    public void FADDs_AddSingle()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(1.5f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(2.5f));

        Execute(EncodeFPop1(2, 0, 0x41, 1)); // FADDs %f0, %f1, %f2
        float result = UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2));
        Assert.That(result, Is.EqualTo(4.0f));
    }

    [Test]
    public void FSUBs_SubtractSingle()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(10.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(3.0f));

        Execute(EncodeFPop1(2, 0, 0x45, 1)); // FSUBs %f0, %f1, %f2
        float result = UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2));
        Assert.That(result, Is.EqualTo(7.0f));
    }

    [Test]
    public void FMULs_MultiplySingle()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(3.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(4.0f));

        Execute(EncodeFPop1(2, 0, 0x49, 1)); // FMULs %f0, %f1, %f2
        float result = UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2));
        Assert.That(result, Is.EqualTo(12.0f));
    }

    [Test]
    public void FDIVs_DivideSingle()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(12.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(4.0f));

        Execute(EncodeFPop1(2, 0, 0x4D, 1)); // FDIVs %f0, %f1, %f2
        float result = UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2));
        Assert.That(result, Is.EqualTo(3.0f));
    }

    [Test]
    public void FMOVs_MoveFloat()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 5, FloatToUint(42.0f));

        Execute(EncodeFPop1(3, 0, 0x01, 5)); // FMOVs %f5, %f3
        Assert.That(RegisterAccess.ReadFReg(ref _cpu.State, 3), Is.EqualTo(FloatToUint(42.0f)));
    }

    [Test]
    public void FNEGs_NegateFloat()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(5.0f));

        Execute(EncodeFPop1(1, 0, 0x05, 0)); // FNEGs %f0, %f1
        float result = UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 1));
        Assert.That(result, Is.EqualTo(-5.0f));
    }

    [Test]
    public void FABSs_AbsoluteFloat()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(-7.5f));

        Execute(EncodeFPop1(1, 0, 0x09, 0)); // FABSs %f0, %f1
        float result = UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 1));
        Assert.That(result, Is.EqualTo(7.5f));
    }

    [Test]
    public void FCMPs_Equal()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(1.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(1.0f));

        Execute(EncodeFPop2(0, 0, 0x51, 1)); // FCMPs %f0, %f1
        int fcc = (int)((_cpu.State.FSR >> 10) & 0x3);
        Assert.That(fcc, Is.EqualTo(0)); // Equal
    }

    [Test]
    public void FCMPs_LessThan()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(1.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(2.0f));

        Execute(EncodeFPop2(0, 0, 0x51, 1));
        int fcc = (int)((_cpu.State.FSR >> 10) & 0x3);
        Assert.That(fcc, Is.EqualTo(1)); // Less
    }

    [Test]
    public void FCMPs_GreaterThan()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(5.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(2.0f));

        Execute(EncodeFPop2(0, 0, 0x51, 1));
        int fcc = (int)((_cpu.State.FSR >> 10) & 0x3);
        Assert.That(fcc, Is.EqualTo(2)); // Greater
    }

    [Test]
    public void FiTOs_IntToSingle()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, 42); // Integer 42

        Execute(EncodeFPop1(1, 0, 0xC4, 0)); // FiTOs %f0, %f1
        float result = UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 1));
        Assert.That(result, Is.EqualTo(42.0f));
    }

    [Test]
    public void FsTOi_SingleToInt()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(99.7f));

        Execute(EncodeFPop1(1, 0, 0xD1, 0)); // FsTOi %f0, %f1
        int result = (int)RegisterAccess.ReadFReg(ref _cpu.State, 1);
        Assert.That(result, Is.EqualTo(99)); // Truncated
    }

    [Test]
    public void FPU_Disabled_Traps()
    {
        // Disable FPU
        _cpu.State.PSR &= ~CpuState.PSR_EF;

        Execute(EncodeFPop1(2, 0, 0x41, 1)); // FADDs should trap

        // TBR.TT should be 0x04 (fp_disabled)
        Assert.That((_cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x04));
    }
}
