//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using NUnit.Framework;

namespace RetroCore.Chips.VirtIO.Tests;

/// <summary>
/// The virtio-rng device behind the virtio-mmio transport, driven through the registers the
/// way a driver does.
/// </summary>
/// <remarks>
/// Rules from Virtual I/O Device (VIRTIO): split virtqueues, the virtio-mmio registers, and the Entropy Device chapter.
/// </remarks>
[TestFixture]
public class VirtioRngTests
{
    private const uint Base = 0x1000_3000;
    private const ulong RamBase = 0x8000_0000;
    private const int RamSize = 0x10000;

    private const uint QueueSize = 8;
    private const ulong Desc = RamBase + 0x1000;
    private const ulong Avail = RamBase + 0x2000;
    private const ulong Used = RamBase + 0x3000;
    private const ulong Buffer1 = RamBase + 0x8000;
    private const ulong Buffer2 = RamBase + 0x9000;

    // Registers (section 4.2.2).
    private const uint DeviceFeatures = 0x010, DeviceFeaturesSel = 0x014, DriverFeatures = 0x020, DriverFeaturesSel = 0x024;
    private const uint QueueSel = 0x030, QueueNum = 0x038, QueueReady = 0x044, QueueNotify = 0x050;
    private const uint Status = 0x070;
    private const uint QueueDescLow = 0x080, QueueDriverLow = 0x090, QueueDeviceLow = 0x0A0;

    private const ushort Next = 1, Write = 2;

    private byte[] _ram = null!;
    private VirtioRng _rng = null!;
    private VirtioMmio _mmio = null!;
    private byte _counter;

    [SetUp]
    public void SetUp()
    {
        _ram = new byte[RamSize];
        _counter = 0;
        _rng = new VirtioRng(Counting);
        _mmio = new VirtioMmio(Base, _rng, DmaRead, DmaWrite);
    }

    [Test]
    public void Identity_IsAnEntropySource_WithOnlyVersion1()
    {
        Assert.That(Reg(0x008), Is.EqualTo(4u), "device ID 4");
        SetReg(DeviceFeaturesSel, 0);
        Assert.That(Reg(DeviceFeatures), Is.EqualTo(0u), "no device feature bits");
        SetReg(DeviceFeaturesSel, 1);
        Assert.That(Reg(DeviceFeatures), Is.EqualTo(1u), "VIRTIO_F_VERSION_1");
        Assert.That(_mmio.ReadByte(Base + 0x100), Is.EqualTo(0), "no configuration space");
    }

    [Test]
    public void Request_FillsTheWholeBuffer_FromTheSource()
    {
        Start();
        Descriptor(0, Buffer1, 600, Write, 0);
        Post(0);

        Assert.That(Ram16(Used + 2), Is.EqualTo(1), "used idx");
        Assert.That(Ram32(Used + 8), Is.EqualTo(600u), "len: every byte written");
        for (int i = 0; i < 600; i++)
        {
            Assert.That(_ram[(int)(Buffer1 - RamBase) + i], Is.EqualTo((byte)i), "byte " + i);
        }
        Assert.That(_ram[(int)(Buffer1 - RamBase) + 600], Is.EqualTo(0), "nothing past the buffer");
        Assert.That(_rng.BytesSupplied, Is.EqualTo(600));
        Assert.That(_mmio.IsInterruptAsserted, Is.True);
    }

    [Test]
    public void Request_SpanningTwoDescriptors_FillsBoth_InOrder()
    {
        Start();
        Descriptor(0, Buffer1, 10, Write | Next, 1);
        Descriptor(1, Buffer2, 20, Write, 0);
        Post(0);

        Assert.That(Ram32(Used + 8), Is.EqualTo(30u));
        Assert.That(_ram[(int)(Buffer1 - RamBase) + 9], Is.EqualTo(9));
        Assert.That(_ram[(int)(Buffer2 - RamBase)], Is.EqualTo(10), "the second buffer carries on");
        Assert.That(_ram[(int)(Buffer2 - RamBase) + 19], Is.EqualTo(29));
    }

    [Test]
    public void DefaultSource_FillsTheBuffer()
    {
        _rng = new VirtioRng();
        _mmio = new VirtioMmio(Base, _rng, DmaRead, DmaWrite);
        Start();
        Descriptor(0, Buffer1, 64, Write, 0);
        Post(0);

        Assert.That(Ram32(Used + 8), Is.EqualTo(64u));
        Assert.That(_rng.BytesSupplied, Is.EqualTo(64));
    }

    // ── Helpers ──────────────────────────────────────────────────────

    // A source that counts up, so the bytes can be checked.
    private void Counting(Span<byte> destination)
    {
        for (int i = 0; i < destination.Length; i++) destination[i] = _counter++;
    }

    // ACKNOWLEDGE, DRIVER, VERSION_1, FEATURES_OK, the queue, DRIVER_OK.
    private void Start()
    {
        SetReg(Status, 1);
        SetReg(Status, 1 | 2);
        SetReg(DriverFeaturesSel, 0);
        SetReg(DriverFeatures, 0);
        SetReg(DriverFeaturesSel, 1);
        SetReg(DriverFeatures, 1);
        SetReg(Status, 1 | 2 | 8);
        SetReg(QueueSel, 0);
        SetReg(QueueNum, QueueSize);
        SetReg(QueueDescLow, (uint)Desc);
        SetReg(QueueDescLow + 4, 0);
        SetReg(QueueDriverLow, (uint)Avail);
        SetReg(QueueDriverLow + 4, 0);
        SetReg(QueueDeviceLow, (uint)Used);
        SetReg(QueueDeviceLow + 4, 0);
        SetReg(QueueReady, 1);
        SetReg(Status, 1 | 2 | 8 | 4);
    }

    private void Post(uint head)
    {
        ushort idx = Ram16(Avail + 2);
        Ram16Set(Avail + 4 + 2ul * (idx % QueueSize), (ushort)head);
        Ram16Set(Avail + 2, (ushort)(idx + 1));
        SetReg(QueueNotify, 0);
    }

    private void Descriptor(uint index, ulong address, uint length, int flags, ushort next)
    {
        Span<byte> d = _ram.AsSpan((int)(Desc - RamBase + 16 * index), 16);
        BinaryPrimitives.WriteUInt64LittleEndian(d, address);
        BinaryPrimitives.WriteUInt32LittleEndian(d.Slice(8), length);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(12), (ushort)flags);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(14), next);
    }

    private ushort Ram16(ulong at) => BinaryPrimitives.ReadUInt16LittleEndian(_ram.AsSpan((int)(at - RamBase)));

    private void Ram16Set(ulong at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(_ram.AsSpan((int)(at - RamBase)), value);

    private uint Ram32(ulong at) => BinaryPrimitives.ReadUInt32LittleEndian(_ram.AsSpan((int)(at - RamBase)));

    private uint Reg(uint offset)
    {
        uint value = 0;
        for (uint i = 0; i < 4; i++) value |= (uint)_mmio.ReadByte(Base + offset + i) << (int)(8 * i);
        return value;
    }

    private void SetReg(uint offset, uint value)
    {
        for (uint i = 0; i < 4; i++) _mmio.WriteByte(Base + offset + i, (byte)(value >> (int)(8 * i)));
    }

    private bool DmaRead(ulong address, Span<byte> destination)
    {
        if (address < RamBase || address - RamBase + (ulong)destination.Length > RamSize) return false;
        _ram.AsSpan((int)(address - RamBase), destination.Length).CopyTo(destination);
        return true;
    }

    private bool DmaWrite(ulong address, ReadOnlySpan<byte> source)
    {
        if (address < RamBase || address - RamBase + (ulong)source.Length > RamSize) return false;
        source.CopyTo(_ram.AsSpan((int)(address - RamBase)));
        return true;
    }
}
