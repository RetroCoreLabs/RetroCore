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
/// The virtio-net device behind the virtio-mmio transport, driven through the registers the
/// way a driver does: receive buffers posted before and after frames arrive, transmit chains,
/// both header lengths, and the frames that are dropped.
/// </summary>
/// <remarks>
/// Rules from Virtual I/O Device (VIRTIO) Version 1.2, sections 2.7, 4.2 and 5.1.
/// </remarks>
[TestFixture]
public class VirtioNetTests
{
    private const uint Base = 0x1000_2000;
    private const ulong RamBase = 0x8000_0000;
    private const int RamSize = 0x20000;

    // Two queues of 8: receiveq1 and transmitq1, each with its descriptors and rings.
    private const uint QueueSize = 8;
    private static readonly ulong[] Desc = { RamBase + 0x1000, RamBase + 0x4000 };
    private static readonly ulong[] Avail = { RamBase + 0x2000, RamBase + 0x5000 };
    private static readonly ulong[] Used = { RamBase + 0x3000, RamBase + 0x6000 };
    private const ulong RxBuffer = RamBase + 0x8000;
    private const ulong TxHeader = RamBase + 0xA000;
    private const ulong TxFrame = RamBase + 0xB000;

    // Registers (section 4.2.2).
    private const uint DeviceFeatures = 0x010, DeviceFeaturesSel = 0x014, DriverFeatures = 0x020, DriverFeaturesSel = 0x024;
    private const uint QueueSel = 0x030, QueueNum = 0x038, QueueReady = 0x044, QueueNotify = 0x050;
    private const uint Status = 0x070;
    private const uint QueueDescLow = 0x080, QueueDriverLow = 0x090, QueueDeviceLow = 0x0A0;

    private const ushort Next = 1, Write = 2;

    private byte[] _ram = null!;
    private VirtioNet _net = null!;
    private VirtioMmio _mmio = null!;
    private byte[]? _sent;

    [SetUp]
    public void SetUp()
    {
        _ram = new byte[RamSize];
        _sent = null;
        _net = new VirtioNet("eth0", VirtioNet.DefaultMac);
        _mmio = new VirtioMmio(Base, _net, DmaRead, DmaWrite);
        _net.OnQueueWaiting += queue => _mmio.ServeQueue(queue);
        _net.FrameTransmitted += (frame, offset, length) => _sent = frame.AsSpan(offset, length).ToArray();
    }

    [Test]
    public void Identity_IsANetworkDevice_OfferingMacStatusAndVersion1()
    {
        Assert.That(Reg(0x008), Is.EqualTo(1u), "device ID 1");
        SetReg(DeviceFeaturesSel, 0);
        Assert.That(Reg(DeviceFeatures), Is.EqualTo((1u << 5) | (1u << 16)), "MAC and STATUS, no offloads");
        SetReg(DeviceFeaturesSel, 1);
        Assert.That(Reg(DeviceFeatures), Is.EqualTo(1u), "VIRTIO_F_VERSION_1");
    }

    [Test]
    public void Config_HoldsTheMac_AndLinkUp()
    {
        byte[] mac = { 0x52, 0x54, 0x00, 0x12, 0x34, 0x56 };
        for (uint i = 0; i < 6; i++)
        {
            Assert.That(_mmio.ReadByte(Base + 0x100 + i), Is.EqualTo(mac[i]), "mac[" + i + "]");
        }
        Assert.That(_mmio.ReadByte(Base + 0x106) | (_mmio.ReadByte(Base + 0x107) << 8), Is.EqualTo(1), "VIRTIO_NET_S_LINK_UP");
    }

    [Test]
    public void StationAddress_IsTheConfigMac_FromTheStart()
    {
        // The machine's Ethernet manager reads this to tell a pcap backend which unicast
        // frames are the card's before the card has sent anything.
        System.Span<byte> mac = stackalloc byte[6];
        Assert.That(_net.TryGetStationAddress(mac), Is.True);
        Assert.That(mac.ToArray(), Is.EqualTo(new byte[] { 0x52, 0x54, 0x00, 0x12, 0x34, 0x56 }));
    }

    [Test]
    public void Transmit_SkipsTheHeader_AndSendsTheFrame()
    {
        Start(version1: true);
        byte[] frame = Frame(60, 0x11);
        frame.CopyTo(_ram, (int)(TxFrame - RamBase));
        Descriptor(1, 0, TxHeader, 12, Next, 1);
        Descriptor(1, 1, TxFrame, 60, 0, 0);
        Post(1, 0);

        Assert.That(_sent, Is.EqualTo(frame));
        Assert.That(Ram16(Used[1] + 2), Is.EqualTo(1), "used idx");
        Assert.That(Ram32(Used[1] + 8), Is.EqualTo(0u), "nothing written into a transmit chain");
        Assert.That(_mmio.IsInterruptAsserted, Is.True);
    }

    [Test]
    public void Receive_BufferPostedFirst_WaitsForTheFrame()
    {
        Start(version1: true);
        Descriptor(0, 0, RxBuffer, 1526, Write, 0);
        Post(0, 0);
        Assert.That(Ram16(Used[0] + 2), Is.EqualTo(0), "no frame yet: the buffer stays with the device");
        Assert.That(_mmio.IsInterruptAsserted, Is.False);

        byte[] frame = Frame(60, 0x22);
        _net.DeliverFrame(frame, 0, frame.Length);

        Assert.That(Ram16(Used[0] + 2), Is.EqualTo(1));
        Assert.That(Ram32(Used[0] + 8), Is.EqualTo(12u + 60u), "header plus frame");
        Assert.That(_ram.AsSpan((int)(RxBuffer - RamBase), 10).ToArray(), Is.EqualTo(new byte[10]), "flags, gso and checksum fields 0");
        Assert.That(Ram16(RxBuffer + 10), Is.EqualTo(1), "num_buffers 1");
        Assert.That(_ram.AsSpan((int)(RxBuffer - RamBase) + 12, 60).ToArray(), Is.EqualTo(frame));
        Assert.That(_mmio.IsInterruptAsserted, Is.True);
    }

    [Test]
    public void Receive_FrameFirst_IsHandedOverWhenABufferIsPosted()
    {
        Start(version1: true);
        byte[] frame = Frame(100, 0x33);
        _net.DeliverFrame(frame, 0, frame.Length);
        Assert.That(_net.ReceiveWaiting, Is.EqualTo(1));

        Descriptor(0, 0, RxBuffer, 1526, Write, 0);
        Post(0, 0);

        Assert.That(Ram16(Used[0] + 2), Is.EqualTo(1));
        Assert.That(_ram.AsSpan((int)(RxBuffer - RamBase) + 12, 100).ToArray(), Is.EqualTo(frame));
        Assert.That(_net.ReceiveWaiting, Is.EqualTo(0));
    }

    [Test]
    public void WithoutVersion1_TheHeaderIs10Bytes_BothWays()
    {
        Start(version1: false);
        Descriptor(0, 0, RxBuffer, 1526, Write, 0);
        Post(0, 0);
        byte[] frame = Frame(60, 0x44);
        _net.DeliverFrame(frame, 0, frame.Length);
        Assert.That(Ram32(Used[0] + 8), Is.EqualTo(10u + 60u));
        Assert.That(_ram.AsSpan((int)(RxBuffer - RamBase) + 10, 60).ToArray(), Is.EqualTo(frame));

        byte[] tx = Frame(64, 0x55);
        tx.CopyTo(_ram, (int)(TxFrame - RamBase));
        Descriptor(1, 0, TxHeader, 10, Next, 1);
        Descriptor(1, 1, TxFrame, 64, 0, 0);
        Post(1, 0);
        Assert.That(_sent, Is.EqualTo(tx));
    }

    [Test]
    public void FrameTooLongForTheBuffer_IsDropped_AndTheNextOneFits()
    {
        Start(version1: true);
        byte[] big = Frame(1000, 0x66);
        byte[] small = Frame(60, 0x77);
        _net.DeliverFrame(big, 0, big.Length);
        _net.DeliverFrame(small, 0, small.Length);

        Descriptor(0, 0, RxBuffer, 200, Write, 0);
        Post(0, 0);

        Assert.That(_net.DroppedFrames, Is.EqualTo(1));
        Assert.That(Ram32(Used[0] + 8), Is.EqualTo(12u + 60u));
        Assert.That(_ram.AsSpan((int)(RxBuffer - RamBase) + 12, 60).ToArray(), Is.EqualTo(small));
    }

    [Test]
    public void AnAnswerArrivingDuringTheTransmit_IsReceivedAfterIt()
    {
        // A wire that answers inside the transmit: the receive walk waits for the transmit walk.
        Start(version1: true);
        byte[] answer = Frame(60, 0x5A);
        _net.FrameTransmitted += (frame, offset, length) => _net.DeliverFrame(answer, 0, answer.Length);
        Descriptor(0, 0, RxBuffer, 1526, Write, 0);
        Post(0, 0);

        byte[] tx = Frame(60, 0x6B);
        tx.CopyTo(_ram, (int)(TxFrame - RamBase));
        Descriptor(1, 0, TxHeader, 12, Next, 1);
        Descriptor(1, 1, TxFrame, 60, 0, 0);
        Post(1, 0);

        Assert.That(_sent, Is.EqualTo(tx));
        Assert.That(Ram16(Used[1] + 2), Is.EqualTo(1), "transmit used");
        Assert.That(Ram32(Used[1] + 4), Is.EqualTo(0u), "transmit used id is its own head");
        Assert.That(Ram16(Used[0] + 2), Is.EqualTo(1), "receive used");
        Assert.That(Ram32(Used[0] + 8), Is.EqualTo(12u + 60u));
        Assert.That(_ram.AsSpan((int)(RxBuffer - RamBase) + 12, 60).ToArray(), Is.EqualTo(answer));
    }

    [Test]
    public void FullWaitingRing_DropsTheNextFrame()
    {
        Start(version1: true);
        byte[] frame = Frame(60, 0x01);
        for (int i = 0; i < VirtioNet.ReceiveSlots + 1; i++)
        {
            _net.DeliverFrame(frame, 0, frame.Length);
        }
        Assert.That(_net.ReceiveWaiting, Is.EqualTo(VirtioNet.ReceiveSlots));
        Assert.That(_net.DroppedFrames, Is.EqualTo(1));
    }

    [Test]
    public void DeviceReset_DropsTheWaitingFrames()
    {
        Start(version1: true);
        byte[] frame = Frame(60, 0x02);
        _net.DeliverFrame(frame, 0, frame.Length);
        SetReg(Status, 0);
        Assert.That(_net.ReceiveWaiting, Is.EqualTo(0));
    }

    // ── Helpers ──────────────────────────────────────────────────────

    // A frame of the given length: broadcast destination, the device's MAC as source, then a fill byte.
    private static byte[] Frame(int length, byte fill)
    {
        byte[] f = new byte[length];
        for (int i = 0; i < length; i++) f[i] = (byte)(fill + i);
        for (int i = 0; i < 6; i++) f[i] = 0xFF;
        return f;
    }

    // ACKNOWLEDGE, DRIVER, the features, FEATURES_OK, both queues, DRIVER_OK.
    private void Start(bool version1)
    {
        SetReg(Status, 1);
        SetReg(Status, 1 | 2);
        SetReg(DriverFeaturesSel, 0);
        SetReg(DriverFeatures, (1u << 5) | (1u << 16));
        SetReg(DriverFeaturesSel, 1);
        SetReg(DriverFeatures, version1 ? 1u : 0u);
        SetReg(Status, 1 | 2 | 8);
        for (uint q = 0; q < 2; q++)
        {
            SetReg(QueueSel, q);
            SetReg(QueueNum, QueueSize);
            SetReg(QueueDescLow, (uint)Desc[q]);
            SetReg(QueueDescLow + 4, 0);
            SetReg(QueueDriverLow, (uint)Avail[q]);
            SetReg(QueueDriverLow + 4, 0);
            SetReg(QueueDeviceLow, (uint)Used[q]);
            SetReg(QueueDeviceLow + 4, 0);
            SetReg(QueueReady, 1);
        }
        SetReg(Status, 1 | 2 | 8 | 4);
    }

    // Puts one chain on the queue's available ring and notifies the queue.
    private void Post(int queue, uint head)
    {
        ushort idx = Ram16(Avail[queue] + 2);
        Ram16Set(Avail[queue] + 4 + 2ul * (idx % QueueSize), (ushort)head);
        Ram16Set(Avail[queue] + 2, (ushort)(idx + 1));
        SetReg(QueueNotify, (uint)queue);
    }

    private void Descriptor(int queue, uint index, ulong address, uint length, ushort flags, ushort next)
    {
        Span<byte> d = _ram.AsSpan((int)(Desc[queue] - RamBase + 16 * index), 16);
        BinaryPrimitives.WriteUInt64LittleEndian(d, address);
        BinaryPrimitives.WriteUInt32LittleEndian(d.Slice(8), length);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(12), flags);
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

    // A 32-bit store: four bytes, lowest address first, as the bus delivers it.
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
