//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Abstractions.Storage;
using NUnit.Framework;

namespace RetroCore.Chips.VirtIO.Tests;

/// <summary>
/// The virtio-mmio transport and the virtio-blk device, driven through the registers the way a
/// driver does: feature handshake, queue set-up, descriptor chains and the used ring.
/// </summary>
/// <remarks>
/// Rules from Virtual I/O Device (VIRTIO) Version 1.2, sections 2.1, 2.7, 4.2 and 5.2.
/// </remarks>
[TestFixture]
public class VirtioBlkTests
{
    private const uint Base = 0x1000_1000;
    private const ulong RamBase = 0x8000_0000;
    private const int RamSize = 0x10000;

    // Guest layout of one queue of 8, as xv6 lays it out: descriptors, available ring, used ring.
    private const uint QueueSize = 8;
    private const ulong Desc = RamBase + 0x1000;
    private const ulong Avail = RamBase + 0x2000;
    private const ulong Used = RamBase + 0x3000;
    private const ulong Header = RamBase + 0x4000;
    private const ulong Data = RamBase + 0x5000;
    private const ulong StatusByte = RamBase + 0x6000;

    // Registers (section 4.2.2).
    private const uint DeviceFeatures = 0x010, DeviceFeaturesSel = 0x014, DriverFeatures = 0x020, DriverFeaturesSel = 0x024;
    private const uint QueueSel = 0x030, QueueNumMax = 0x034, QueueNum = 0x038, QueueReady = 0x044, QueueNotify = 0x050;
    private const uint InterruptStatus = 0x060, InterruptAck = 0x064, Status = 0x070;
    private const uint QueueDescLow = 0x080, QueueDriverLow = 0x090, QueueDeviceLow = 0x0A0;

    private const ushort Next = 1, Write = 2, Indirect = 4;

    private byte[] _ram = null!;
    private byte[] _disk = null!;
    private bool _readOnly;
    private bool _mounted;
    private VirtioBlk _blk = null!;
    private VirtioMmio _mmio = null!;
    private int _lineChanges;

    [SetUp]
    public void SetUp()
    {
        _ram = new byte[RamSize];
        _disk = new byte[8 * VirtioBlk.SectorSize];
        for (int i = 0; i < _disk.Length; i++) _disk[i] = (byte)(i * 7 + (i >> 9));
        _readOnly = false;
        _mounted = true;
        _lineChanges = 0;
        _blk = new VirtioBlk();
        _blk.WireStorageCallbacks("vda", ReadBlock, WriteBlock, (id, unit) => _mounted, DeviceInfo);
        _mmio = new VirtioMmio(Base, _blk, DmaRead, DmaWrite);
        _mmio.OnInterruptChanged += asserted => _lineChanges++;
    }

    // ── Identity and empty slots ─────────────────────────────────────

    [Test]
    public void Identity_ReadsMagicVersion2BlockAndQemuVendor()
    {
        Assert.That(Reg(0x000), Is.EqualTo(0x74726976u), "magic");
        Assert.That(Reg(0x004), Is.EqualTo(2u), "version 2, no legacy");
        Assert.That(Reg(0x008), Is.EqualTo(2u), "block device");
        Assert.That(Reg(0x00C), Is.EqualTo(0x554D4551u), "vendor");
    }

    [Test]
    public void EmptySlot_ReadsDeviceIdZero_AndIgnoresWrites()
    {
        VirtioMmio empty = new VirtioMmio(Base, null, DmaRead, DmaWrite);
        Assert.That(Reg(empty, 0x000), Is.EqualTo(0x74726976u));
        Assert.That(Reg(empty, 0x008), Is.EqualTo(0u), "device ID 0: the driver ignores the slot");
        SetReg(empty, Status, 0xF);
        Assert.That(Reg(empty, Status), Is.EqualTo(0u));
        Assert.That(Reg(empty, QueueNumMax), Is.EqualTo(0u));
    }

    // ── Feature handshake ────────────────────────────────────────────

    [Test]
    public void DeviceFeatures_LowWordHasFlush_HighWordHasVersion1()
    {
        SetReg(DeviceFeaturesSel, 0);
        Assert.That(Reg(DeviceFeatures), Is.EqualTo((uint)VirtioBlk.FeatureFlush), "no RO on a writable disk");
        SetReg(DeviceFeaturesSel, 1);
        Assert.That(Reg(DeviceFeatures), Is.EqualTo(1u), "VIRTIO_F_VERSION_1 is bit 32");
        SetReg(DeviceFeaturesSel, 2);
        Assert.That(Reg(DeviceFeatures), Is.EqualTo(0u));
    }

    [Test]
    public void ReadOnlyDisk_OffersRo()
    {
        _readOnly = true;
        SetReg(DeviceFeaturesSel, 0);
        Assert.That(Reg(DeviceFeatures) & (uint)VirtioBlk.FeatureReadOnly, Is.Not.EqualTo(0u));
    }

    [Test]
    public void FeaturesOk_WithAnUnofferedBit_IsRefused()
    {
        SetReg(Status, 1 | 2);
        SetReg(DriverFeaturesSel, 0);
        SetReg(DriverFeatures, (uint)VirtioBlk.FeatureFlush | (1u << 28));   // INDIRECT_DESC, not offered
        SetReg(Status, 1 | 2 | 8);
        Assert.That(Reg(Status) & 8u, Is.EqualTo(0u), "FEATURES_OK reads back clear");
    }

    [Test]
    public void FeaturesOk_WithoutVersion1_IsAccepted_AsXv6Negotiates()
    {
        SetReg(Status, 1 | 2);
        SetReg(DriverFeatures, (uint)VirtioBlk.FeatureFlush);
        SetReg(Status, 1 | 2 | 8);
        Assert.That(Reg(Status) & 8u, Is.Not.EqualTo(0u));
        Assert.That(_blk.AcceptedFeatures, Is.EqualTo(VirtioBlk.FeatureFlush));
    }

    [Test]
    public void StatusZero_ResetsQueuesAndInterrupts()
    {
        Negotiate();
        SetupQueue();
        Run(ReadRequest(1));
        Assert.That(_mmio.IsInterruptAsserted, Is.True);
        SetReg(Status, 0);
        Assert.That(Reg(Status), Is.EqualTo(0u));
        Assert.That(Reg(QueueReady), Is.EqualTo(0u));
        Assert.That(Reg(QueueNum), Is.EqualTo(0u));
        Assert.That(_mmio.IsInterruptAsserted, Is.False);
    }

    // ── Queue registers ──────────────────────────────────────────────

    [Test]
    public void QueueNumMax_Is256ForQueue0_And0ForAQueueThatDoesNotExist()
    {
        SetReg(QueueSel, 0);
        Assert.That(Reg(QueueNumMax), Is.EqualTo(256u));
        SetReg(QueueSel, 1);
        Assert.That(Reg(QueueNumMax), Is.EqualTo(0u));
    }

    [Test]
    public void QueueFields_AreFixedWhileTheQueueIsReady()
    {
        Negotiate();
        SetupQueue();
        SetReg(QueueNum, 4);
        SetReg(QueueDescLow, 0x1234);
        Assert.That(Reg(QueueNum), Is.EqualTo(QueueSize));
        Assert.That(Reg(QueueDescLow), Is.EqualTo((uint)Desc));
    }

    [Test]
    public void ANarrowStore_ToARegister_IsIgnored()
    {
        _mmio.WriteByte(Base + QueueSel, 1);   // one byte: never reaches the top byte
        Assert.That(Reg(QueueSel), Is.EqualTo(0u));
    }

    // ── Requests ─────────────────────────────────────────────────────

    [Test]
    public void Read_ThreeDescriptors_CopiesTheSector_AndFillsTheUsedRing()
    {
        Negotiate();
        SetupQueue();
        Run(ReadRequest(3));
        Assert.That(_ram.AsSpan((int)(Data - RamBase), 512).ToArray(), Is.EqualTo(_disk.AsSpan(3 * 512, 512).ToArray()));
        Assert.That(Ram8(StatusByte), Is.EqualTo(VirtioBlk.StatusOk));
        Assert.That(Ram16(Used + 2), Is.EqualTo(1), "used idx");
        Assert.That(Ram32(Used + 4), Is.EqualTo(0u), "used id = the head descriptor");
        Assert.That(Ram32(Used + 8), Is.EqualTo(513u), "used len = data + status");
        Assert.That(Reg(InterruptStatus), Is.EqualTo(1u));
        Assert.That(_mmio.IsInterruptAsserted, Is.True);

        SetReg(InterruptAck, 1);
        Assert.That(_mmio.IsInterruptAsserted, Is.False);
        Assert.That(_lineChanges, Is.EqualTo(2));
    }

    [Test]
    public void Write_StoresTheSector_UsedLenIsTheStatusByte()
    {
        Negotiate();
        SetupQueue();
        for (int i = 0; i < 512; i++) _ram[(int)(Data - RamBase) + i] = (byte)(0xA0 ^ i);
        Run(WriteRequest(2));
        for (int i = 0; i < 512; i++) Assert.That(_disk[2 * 512 + i], Is.EqualTo((byte)(0xA0 ^ i)), "byte " + i);
        Assert.That(Ram8(StatusByte), Is.EqualTo(VirtioBlk.StatusOk));
        Assert.That(Ram32(Used + 8), Is.EqualTo(1u));
    }

    [Test]
    public void Write_HeaderAndDataInOneDescriptor_IsFramedTheSame()
    {
        Negotiate();
        SetupQueue();
        Header16(VirtioBlk.TypeOut, 1, Header);
        for (int i = 0; i < 512; i++) _ram[(int)(Header - RamBase) + 16 + i] = (byte)i;
        Descriptor(0, Header, 16 + 512, Next, 1);
        Descriptor(1, StatusByte, 1, Write, 0);
        Run(0);
        Assert.That(_disk[512 + 300], Is.EqualTo(unchecked((byte)300)));
        Assert.That(Ram8(StatusByte), Is.EqualTo(VirtioBlk.StatusOk));
    }

    [Test]
    public void Read_PastTheEndOfTheDisk_IsIoError()
    {
        Negotiate();
        SetupQueue();
        Run(ReadRequest(8));   // the disk has sectors 0 to 7
        Assert.That(Ram8(StatusByte), Is.EqualTo(VirtioBlk.StatusIoError));
        Assert.That(Ram32(Used + 8), Is.EqualTo(1u), "only the status byte was written");
    }

    [Test]
    public void Write_ToAReadOnlyDisk_IsIoError_AndLeavesItAlone()
    {
        _readOnly = true;
        Negotiate();
        SetupQueue();
        byte before = _disk[0];
        _ram[(int)(Data - RamBase)] = (byte)(before + 1);
        Run(WriteRequest(0));
        Assert.That(Ram8(StatusByte), Is.EqualTo(VirtioBlk.StatusIoError));
        Assert.That(_disk[0], Is.EqualTo(before));
    }

    [Test]
    public void Read_WithNoDisk_IsIoError()
    {
        _mounted = false;
        Negotiate();
        SetupQueue();
        Run(ReadRequest(0));
        Assert.That(Ram8(StatusByte), Is.EqualTo(VirtioBlk.StatusIoError));
    }

    [Test]
    public void AnUnknownType_IsUnsupported()
    {
        Negotiate();
        SetupQueue();
        Header16(99, 0, Header);
        Descriptor(0, Header, 16, Next, 1);
        Descriptor(1, StatusByte, 1, Write, 0);
        Run(0);
        Assert.That(Ram8(StatusByte), Is.EqualTo(VirtioBlk.StatusUnsupported));
    }

    [Test]
    public void GetId_WritesTwentyZeroBytes()
    {
        Negotiate();
        SetupQueue();
        for (int i = 0; i < 20; i++) _ram[(int)(Data - RamBase) + i] = 0xEE;
        Header16(VirtioBlk.TypeGetId, 0, Header);
        Descriptor(0, Header, 16, Next, 1);
        Descriptor(1, Data, 20, Write | Next, 2);
        Descriptor(2, StatusByte, 1, Write, 0);
        Run(0);
        Assert.That(Ram8(StatusByte), Is.EqualTo(VirtioBlk.StatusOk));
        for (int i = 0; i < 20; i++) Assert.That(_ram[(int)(Data - RamBase) + i], Is.EqualTo((byte)0));
        Assert.That(Ram32(Used + 8), Is.EqualTo(21u));
    }

    [Test]
    public void TwoRequests_InOneNotify_BothComplete()
    {
        Negotiate();
        SetupQueue();
        ReadRequest(0);
        Header16(VirtioBlk.TypeFlush, 0, Header + 0x100);
        Descriptor(3, Header + 0x100, 16, Next, 4);
        Descriptor(4, StatusByte + 0x10, 1, Write, 0);
        MakeAvailable(0, 0);
        MakeAvailable(1, 3);
        SetReg(QueueNotify, 0);
        Assert.That(Ram16(Used + 2), Is.EqualTo(2));
        Assert.That(Ram32(Used + 4 + 8), Is.EqualTo(3u), "second used element is the flush chain");
        Assert.That(Ram8(StatusByte + 0x10), Is.EqualTo(VirtioBlk.StatusOk));
    }

    [Test]
    public void NoInterruptFlag_UsesTheBuffer_WithoutAnInterrupt()
    {
        Negotiate();
        SetupQueue();
        Ram16Set(Avail, 1);   // VIRTQ_AVAIL_F_NO_INTERRUPT
        Run(ReadRequest(0));
        Assert.That(Ram16(Used + 2), Is.EqualTo(1));
        Assert.That(_mmio.IsInterruptAsserted, Is.False);
    }

    // ── Errors ───────────────────────────────────────────────────────

    [Test]
    public void DescriptorIndexPastTheQueue_SetsNeedsReset_AndStopsTheQueue()
    {
        Negotiate();
        SetupQueue();
        Run(QueueSize);   // head 8 in a queue of 8
        Assert.That(Reg(Status) & VirtioMmio.StatusNeedsReset, Is.Not.EqualTo(0u));
        Assert.That(Reg(InterruptStatus), Is.EqualTo(VirtioMmio.InterruptConfigChange));
        Assert.That(Ram16(Used + 2), Is.EqualTo(0), "nothing used");

        Run(ReadRequest(0));
        Assert.That(Ram16(Used + 2), Is.EqualTo(0), "the queue stays stopped until a reset");
    }

    [Test]
    public void IndirectDescriptor_NotOffered_SetsNeedsReset()
    {
        Negotiate();
        SetupQueue();
        Descriptor(0, Header, 16, Indirect, 0);
        Run(0);
        Assert.That(Reg(Status) & VirtioMmio.StatusNeedsReset, Is.Not.EqualTo(0u));
    }

    [Test]
    public void ALoopingChain_SetsNeedsReset()
    {
        Negotiate();
        SetupQueue();
        Descriptor(0, Header, 16, Next, 1);
        Descriptor(1, Data, 16, Next, 0);
        Run(0);
        Assert.That(Reg(Status) & VirtioMmio.StatusNeedsReset, Is.Not.EqualTo(0u));
    }

    [Test]
    public void ABufferOutsideGuestMemory_SetsNeedsReset()
    {
        Negotiate();
        SetupQueue();
        Header16(VirtioBlk.TypeIn, 0, Header);
        Descriptor(0, Header, 16, Next, 1);
        Descriptor(1, 0x1000, 512, Write | Next, 2);   // below RAM
        Descriptor(2, StatusByte, 1, Write, 0);
        Run(0);
        Assert.That(Reg(Status) & VirtioMmio.StatusNeedsReset, Is.Not.EqualTo(0u));
    }

    // ── Configuration space ──────────────────────────────────────────

    [Test]
    public void Config_HoldsTheCapacityInSectors()
    {
        uint low = 0;
        for (uint i = 0; i < 4; i++) low |= (uint)_mmio.ReadByte(Base + 0x100 + i) << (int)(8 * i);
        Assert.That(low, Is.EqualTo(8u));
        Assert.That(_mmio.ReadByte(Base + 0x104), Is.EqualTo((byte)0));
    }

    // ── Helpers ──────────────────────────────────────────────────────

    // ACKNOWLEDGE, DRIVER, the flush feature, FEATURES_OK, as a driver starts.
    private void Negotiate()
    {
        SetReg(Status, 1);
        SetReg(Status, 1 | 2);
        SetReg(DriverFeaturesSel, 0);
        SetReg(DriverFeatures, (uint)VirtioBlk.FeatureFlush);
        SetReg(Status, 1 | 2 | 8);
    }

    // Queue 0 of 8 at Desc/Avail/Used, ready, then DRIVER_OK.
    private void SetupQueue()
    {
        SetReg(QueueSel, 0);
        SetReg(QueueNum, QueueSize);
        SetReg(QueueDescLow, (uint)Desc);
        SetReg(QueueDescLow + 4, (uint)(Desc >> 32));
        SetReg(QueueDriverLow, (uint)Avail);
        SetReg(QueueDriverLow + 4, (uint)(Avail >> 32));
        SetReg(QueueDeviceLow, (uint)Used);
        SetReg(QueueDeviceLow + 4, (uint)(Used >> 32));
        SetReg(QueueReady, 1);
        SetReg(Status, 1 | 2 | 8 | 4);
    }

    // xv6's shape: header (readable), data (writable for IN), status (writable). Returns the head.
    private uint ReadRequest(ulong sector)
    {
        Header16(VirtioBlk.TypeIn, sector, Header);
        Descriptor(0, Header, 16, Next, 1);
        Descriptor(1, Data, 512, Write | Next, 2);
        Descriptor(2, StatusByte, 1, Write, 0);
        Ram8Set(StatusByte, 0xFF);
        return 0;
    }

    private uint WriteRequest(ulong sector)
    {
        Header16(VirtioBlk.TypeOut, sector, Header);
        Descriptor(0, Header, 16, Next, 1);
        Descriptor(1, Data, 512, Next, 2);
        Descriptor(2, StatusByte, 1, Write, 0);
        Ram8Set(StatusByte, 0xFF);
        return 0;
    }

    // Puts one chain on the available ring and notifies queue 0.
    private void Run(uint head)
    {
        ushort idx = Ram16(Avail + 2);
        MakeAvailable(idx, head);
        SetReg(QueueNotify, 0);
    }

    private void MakeAvailable(ushort idx, uint head)
    {
        Ram16Set(Avail + 4 + 2ul * (idx % QueueSize), (ushort)head);
        Ram16Set(Avail + 2, (ushort)(idx + 1));
    }

    private void Header16(uint type, ulong sector, ulong at)
    {
        Span<byte> h = _ram.AsSpan((int)(at - RamBase), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(h, type);
        BinaryPrimitives.WriteUInt32LittleEndian(h.Slice(4), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(h.Slice(8), sector);
    }

    private void Descriptor(uint index, ulong address, uint length, ushort flags, ushort next)
    {
        Span<byte> d = _ram.AsSpan((int)(Desc - RamBase + 16 * index), 16);
        BinaryPrimitives.WriteUInt64LittleEndian(d, address);
        BinaryPrimitives.WriteUInt32LittleEndian(d.Slice(8), length);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(12), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(14), next);
    }

    private byte Ram8(ulong at) => _ram[at - RamBase];

    private void Ram8Set(ulong at, byte value) => _ram[at - RamBase] = value;

    private ushort Ram16(ulong at) => BinaryPrimitives.ReadUInt16LittleEndian(_ram.AsSpan((int)(at - RamBase)));

    private void Ram16Set(ulong at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(_ram.AsSpan((int)(at - RamBase)), value);

    private uint Ram32(ulong at) => BinaryPrimitives.ReadUInt32LittleEndian(_ram.AsSpan((int)(at - RamBase)));

    private uint Reg(uint offset) => Reg(_mmio, offset);

    private void SetReg(uint offset, uint value) => SetReg(_mmio, offset, value);

    private static uint Reg(VirtioMmio mmio, uint offset)
    {
        uint value = 0;
        for (uint i = 0; i < 4; i++) value |= (uint)mmio.ReadByte(Base + offset + i) << (int)(8 * i);
        return value;
    }

    // A 32-bit store: four bytes, lowest address first, as the bus delivers it.
    private static void SetReg(VirtioMmio mmio, uint offset, uint value)
    {
        for (uint i = 0; i < 4; i++) mmio.WriteByte(Base + offset + i, (byte)(value >> (int)(8 * i)));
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

    private byte[] ReadBlock(string controllerId, int unit, long position, int count)
    {
        byte[] data = new byte[count];
        Array.Copy(_disk, position, data, 0, count);
        return data;
    }

    private void WriteBlock(string controllerId, int unit, long position, byte[] data)
    {
        Array.Copy(data, 0, _disk, position, data.Length);
    }

    private DeviceInfo? DeviceInfo(string controllerId, int unit)
        => _mounted ? new DeviceInfo { FilePath = "disk.img", Size = _disk.Length, IsReadOnly = _readOnly } : null;
}
