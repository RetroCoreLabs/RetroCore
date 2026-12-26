// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class RegisterTests
{
    private CpuState _state;

    [SetUp]
    public void SetUp() => _state = default;

    [Test]
    public void GPR_ReadWrite_AllRegisters()
    {
        for (int i = 0; i < 32; i++)
        {
            uint val = (uint)(0xDEAD0000 | i);
            RegisterAccess.WriteGPR(ref _state, i, val);
            Assert.That(RegisterAccess.ReadGPR(ref _state, i), Is.EqualTo(val), $"GPR{i}");
        }
    }

    [Test]
    public void GPR_or_0_ReturnsZero_ForR0()
    {
        RegisterAccess.WriteGPR(ref _state, 0, 0x12345678);
        Assert.That(RegisterAccess.ReadGPR_or_0(ref _state, 0), Is.EqualTo(0u));
    }

    [Test]
    public void GPR_or_0_ReturnsValue_ForNonR0()
    {
        RegisterAccess.WriteGPR(ref _state, 3, 0xABCD1234);
        Assert.That(RegisterAccess.ReadGPR_or_0(ref _state, 3), Is.EqualTo(0xABCD1234u));
    }

    [Test]
    public void CR_FieldReadWrite_AllFields()
    {
        for (int field = 0; field < 8; field++)
        {
            RegisterAccess.WriteCRField(ref _state, field, 0xA); // LT | EQ
            Assert.That(RegisterAccess.ReadCRField(ref _state, field), Is.EqualTo(0xA), $"CR{field}");
        }
    }

    [Test]
    public void CR_FieldIndependence()
    {
        RegisterAccess.WriteCRField(ref _state, 0, 0xF);
        RegisterAccess.WriteCRField(ref _state, 7, 0x5);
        Assert.That(RegisterAccess.ReadCRField(ref _state, 0), Is.EqualTo(0xF));
        Assert.That(RegisterAccess.ReadCRField(ref _state, 7), Is.EqualTo(0x5));
        Assert.That(RegisterAccess.ReadCRField(ref _state, 3), Is.EqualTo(0x0));
    }

    [Test]
    public void CR_BitReadWrite()
    {
        RegisterAccess.WriteCRBit(ref _state, 0, 1);
        Assert.That(RegisterAccess.ReadCRBit(ref _state, 0), Is.EqualTo(1));
        Assert.That(RegisterAccess.ReadCRBit(ref _state, 1), Is.EqualTo(0));

        RegisterAccess.WriteCRBit(ref _state, 31, 1);
        Assert.That(RegisterAccess.ReadCRBit(ref _state, 31), Is.EqualTo(1));
    }

    [Test]
    public void XER_PackUnpack_RoundTrip()
    {
        _state.XER_SO = 1;
        _state.XER_OV = 0;
        _state.XER_CA = 1;
        _state.XER_ByteCount = 42;

        uint packed = RegisterAccess.PackXER(ref _state);
        Assert.That(packed & 0x80000000, Is.EqualTo(0x80000000u)); // SO
        Assert.That(packed & 0x40000000, Is.EqualTo(0u));           // OV=0
        Assert.That(packed & 0x20000000, Is.EqualTo(0x20000000u)); // CA
        Assert.That(packed & 0x7F, Is.EqualTo(42u));                // ByteCount

        _state.XER_SO = 0;
        _state.XER_CA = 0;
        _state.XER_ByteCount = 0;
        RegisterAccess.UnpackXER(ref _state, packed);
        Assert.That(_state.XER_SO, Is.EqualTo(1));
        Assert.That(_state.XER_OV, Is.EqualTo(0));
        Assert.That(_state.XER_CA, Is.EqualTo(1));
        Assert.That(_state.XER_ByteCount, Is.EqualTo(42));
    }

    [Test]
    public void FPR_ReadWrite_BitExact()
    {
        RegisterAccess.WriteFPR(ref _state, 0, 3.14);
        double val = RegisterAccess.ReadFPR(ref _state, 0);
        Assert.That(val, Is.EqualTo(3.14));
    }

    [Test]
    public void FPR_BitManipulation()
    {
        RegisterAccess.WriteFPR_Bits(ref _state, 5, 0x4009_21FB_5444_2D18); // pi approx
        ulong bits = RegisterAccess.ReadFPR_Bits(ref _state, 5);
        Assert.That(bits, Is.EqualTo(0x4009_21FB_5444_2D18ul));
    }

    [Test]
    public void SPR_ReadWrite_LR()
    {
        RegisterAccess.WriteSPR(ref _state, 8, 0x1234);
        Assert.That(RegisterAccess.ReadSPR(ref _state, 8), Is.EqualTo(0x1234u));
        Assert.That(_state.LR, Is.EqualTo(0x1234u));
    }

    [Test]
    public void SPR_ReadWrite_CTR()
    {
        RegisterAccess.WriteSPR(ref _state, 9, 100);
        Assert.That(RegisterAccess.ReadSPR(ref _state, 9), Is.EqualTo(100u));
        Assert.That(_state.CTR, Is.EqualTo(100u));
    }
}
