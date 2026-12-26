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
/// The virtio-input device behind the virtio-mmio transport: the select/subsel configuration
/// the driver queries, events on eventq one per buffer, whole updates kept or dropped, and
/// status events on statusq.
/// </summary>
/// <remarks>
/// Rules from Virtual I/O Device (VIRTIO): split virtqueues, the virtio-mmio registers, and the
/// Input Device chapter.
/// </remarks>
[TestFixture]
public class VirtioInputTests
{
    private const uint Base = 0x1000_4000;
    private const ulong RamBase = 0x8000_0000;
    private const int RamSize = 0x20000;

    private const uint QueueSize = 8;
    private static readonly ulong[] Desc = { RamBase + 0x1000, RamBase + 0x4000 };
    private static readonly ulong[] Avail = { RamBase + 0x2000, RamBase + 0x5000 };
    private static readonly ulong[] Used = { RamBase + 0x3000, RamBase + 0x6000 };
    private const ulong Buffers = RamBase + 0x8000;
    private const ulong StatusBuffer = RamBase + 0xA000;

    // Registers (virtio-mmio) and the configuration space.
    private const uint DriverFeatures = 0x020, DriverFeaturesSel = 0x024;
    private const uint QueueSel = 0x030, QueueNum = 0x038, QueueReady = 0x044, QueueNotify = 0x050;
    private const uint Status = 0x070;
    private const uint QueueDescLow = 0x080, QueueDriverLow = 0x090, QueueDeviceLow = 0x0A0;
    private const uint Config = 0x100;

    private const ushort Write = 2;

    // evdev numbers (input-event-codes.h).
    private const ushort EvKey = 0x01, EvAbs = 0x03, EvLed = 0x11;
    private const ushort KeyA = 30, BtnLeft = 0x110, AbsX = 0, AbsY = 1, LedCapsLock = 1;

    private byte[] _ram = null!;
    private VirtioInput _input = null!;
    private VirtioMmio _mmio = null!;

    [SetUp]
    public void SetUp()
    {
        _ram = new byte[RamSize];
        _input = new VirtioInput("RetroCore tablet", "0001", 0x06, 0x0627, 0x0003, 0x0001, new byte[] { 0x02 });
        _input.SetEventCodes(EvKey, new ushort[] { KeyA, BtnLeft });
        _input.SetEventCodes(EvAbs, new ushort[] { AbsX, AbsY });
        _input.SetAbsInfo(AbsX, 0, 32767, 0, 0, 0);
        _mmio = new VirtioMmio(Base, _input, DmaRead, DmaWrite);
        _input.OnQueueWaiting += queue => _mmio.ServeQueue(queue);
    }

    [Test]
    public void Identity_IsAnInputDevice()
    {
        Assert.That(Reg(0x008), Is.EqualTo(18u), "device ID 18");
    }

    [Test]
    public void Config_Name_HasNoTerminator_AndItsSize()
    {
        Select(VirtioInput.SelectName, 0);
        Assert.That(ConfigByte(2), Is.EqualTo(16), "size of \"RetroCore tablet\"");
        Assert.That(ConfigText(16), Is.EqualTo("RetroCore tablet"));
        Assert.That(ConfigByte(8 + 16), Is.EqualTo(0));
    }

    [Test]
    public void Config_DeviceIds_AreFourLittleEndianShorts()
    {
        Select(VirtioInput.SelectDeviceIds, 0);
        Assert.That(ConfigByte(2), Is.EqualTo(8));
        Assert.That(ConfigByte(8) | (ConfigByte(9) << 8), Is.EqualTo(0x06), "bustype");
        Assert.That(ConfigByte(10) | (ConfigByte(11) << 8), Is.EqualTo(0x0627), "vendor");
        Assert.That(ConfigByte(12) | (ConfigByte(13) << 8), Is.EqualTo(0x0003), "product");
        Assert.That(ConfigByte(14) | (ConfigByte(15) << 8), Is.EqualTo(0x0001), "version");
    }

    [Test]
    public void Config_EventBits_SetTheCodeBits_PerType()
    {
        Select(VirtioInput.SelectEventBits, EvKey);
        Assert.That(ConfigByte(2), Is.EqualTo(0x110 / 8 + 1), "bitmap up to BTN_LEFT");
        Assert.That(ConfigByte(8 + KeyA / 8), Is.EqualTo(1 << (KeyA % 8)), "KEY_A");
        Assert.That(ConfigByte(8 + BtnLeft / 8), Is.EqualTo(1 << (BtnLeft % 8)), "BTN_LEFT");

        Select(VirtioInput.SelectEventBits, EvLed);
        Assert.That(ConfigByte(2), Is.EqualTo(0), "a type the device does not send has size 0");
    }

    [Test]
    public void Config_AbsInfo_ForAnAxis_AndSizeZeroForOneWithout()
    {
        Select(VirtioInput.SelectAbsInfo, AbsX);
        Assert.That(ConfigByte(2), Is.EqualTo(20));
        Assert.That(Config32(8), Is.EqualTo(0u), "min");
        Assert.That(Config32(12), Is.EqualTo(32767u), "max");

        Select(VirtioInput.SelectAbsInfo, AbsY);
        Assert.That(ConfigByte(2), Is.EqualTo(0), "no ABS_INFO set for ABS_Y");
    }

    [Test]
    public void Config_PropertyBits_AndAnUnknownSelect()
    {
        Select(VirtioInput.SelectPropertyBits, 0);
        Assert.That(ConfigByte(2), Is.EqualTo(1));
        Assert.That(ConfigByte(8), Is.EqualTo(0x02));
        Select(0x7F, 0);
        Assert.That(ConfigByte(2), Is.EqualTo(0));
    }

    [Test]
    public void Update_PostedBuffersFirst_TakeOneEventEach_EndingWithSyn()
    {
        Start();
        for (uint i = 0; i < 3; i++) Descriptor(0, i, Buffers + 16 * i, 8, Write);
        for (uint i = 0; i < 3; i++) Post(0, i);
        Assert.That(Ram16(Used[0] + 2), Is.EqualTo(0), "no event yet: the buffers wait");

        _input.Send(EvAbs, AbsX, 1000);
        _input.Send(EvAbs, AbsY, 2000);
        _input.Commit();

        Assert.That(Ram16(Used[0] + 2), Is.EqualTo(3));
        AssertEvent(Buffers, EvAbs, AbsX, 1000);
        AssertEvent(Buffers + 16, EvAbs, AbsY, 2000);
        AssertEvent(Buffers + 32, 0, 0, 0);
        Assert.That(Ram32(Used[0] + 8), Is.EqualTo(8u), "len of the first used entry");
        Assert.That(_input.EventsDelivered, Is.EqualTo(3));
        Assert.That(_mmio.IsInterruptAsserted, Is.True);
    }

    [Test]
    public void Update_BeforeBuffers_Waits_AndIsDeliveredInOrder()
    {
        Start();
        _input.Send(EvKey, KeyA, 1);
        _input.Commit();
        _input.Send(EvKey, KeyA, 0);
        _input.Commit();
        Assert.That(_input.EventsWaiting, Is.EqualTo(4));

        for (uint i = 0; i < 4; i++)
        {
            Descriptor(0, i, Buffers + 16 * i, 8, Write);
            Post(0, i);
        }
        AssertEvent(Buffers, EvKey, KeyA, 1);
        AssertEvent(Buffers + 16, 0, 0, 0);
        AssertEvent(Buffers + 32, EvKey, KeyA, 0);
        AssertEvent(Buffers + 48, 0, 0, 0);
        Assert.That(_input.EventsWaiting, Is.EqualTo(0));
    }

    [Test]
    public void Update_ThatDoesNotFit_IsDroppedWhole()
    {
        // Fill the ring to one short of full with two-event updates, then try a three-event one.
        int updates = (VirtioInput.EventSlots - 1) / 2;
        for (int i = 0; i < updates; i++)
        {
            _input.Send(EvKey, KeyA, 1);
            _input.Commit();
        }
        int before = _input.EventsWaiting;
        _input.Send(EvAbs, AbsX, 1);
        _input.Send(EvAbs, AbsY, 1);
        _input.Commit();

        Assert.That(_input.EventsWaiting, Is.EqualTo(before), "no part of it queued");
        Assert.That(_input.UpdatesDropped, Is.EqualTo(1));
    }

    [Test]
    public void StatusEvent_FromTheDriver_IsReported()
    {
        Start();
        ushort type = 0, code = 0;
        uint value = 0;
        _input.OnStatus += (t, c, v) => { type = t; code = c; value = v; };
        Span<byte> e = _ram.AsSpan((int)(StatusBuffer - RamBase), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(e, EvLed);
        BinaryPrimitives.WriteUInt16LittleEndian(e.Slice(2), LedCapsLock);
        BinaryPrimitives.WriteUInt32LittleEndian(e.Slice(4), 1);
        Descriptor(1, 0, StatusBuffer, 8, 0);
        Post(1, 0);

        Assert.That(type, Is.EqualTo(EvLed));
        Assert.That(code, Is.EqualTo(LedCapsLock));
        Assert.That(value, Is.EqualTo(1u));
        Assert.That(Ram16(Used[1] + 2), Is.EqualTo(1), "status buffer returned");
    }

    [Test]
    public void DeviceReset_DropsWaitingEvents()
    {
        _input.Send(EvKey, KeyA, 1);
        _input.Commit();
        SetReg(Status, 0);
        Assert.That(_input.EventsWaiting, Is.EqualTo(0));
    }

    [Test]
    public void KeyMap_GivesThePcPositions_FromTheEvdevHeader()
    {
        // KEY_ESC 1, KEY_A 30, KEY_ENTER 28, KEY_LEFTBRACE 26 (right of P), KEY_102ND 86, KEY_DELETE 111.
        Assert.That(EvdevKeyMap.TryMap(RetroCore.Abstractions.Input.HostKey.Escape, out ushort code) ? code : -1, Is.EqualTo(1));
        Assert.That(EvdevKeyMap.TryMap(RetroCore.Abstractions.Input.HostKey.A, out code) ? code : -1, Is.EqualTo(30));
        Assert.That(EvdevKeyMap.TryMap(RetroCore.Abstractions.Input.HostKey.Return, out code) ? code : -1, Is.EqualTo(28));
        Assert.That(EvdevKeyMap.TryMap(RetroCore.Abstractions.Input.HostKey.Oem4, out code) ? code : -1, Is.EqualTo(26));
        Assert.That(EvdevKeyMap.TryMap(RetroCore.Abstractions.Input.HostKey.NordicAA, out code) ? code : -1, Is.EqualTo(26), "the same key on a Nordic keyboard");
        Assert.That(EvdevKeyMap.TryMap(RetroCore.Abstractions.Input.HostKey.Oem102, out code) ? code : -1, Is.EqualTo(86));
        Assert.That(EvdevKeyMap.TryMap(RetroCore.Abstractions.Input.HostKey.Delete, out code) ? code : -1, Is.EqualTo(111));
        Assert.That(EvdevKeyMap.TryMap(RetroCore.Abstractions.Input.HostKey.F13, out _), Is.False, "no PC position");
    }

    [Test]
    public void Keyboard_ReportsItsKeysLedsAndRepeat()
    {
        VirtioInput keyboard = VirtioInput.CreateKeyboard();
        keyboard.WriteConfig(0, VirtioInput.SelectEventBits);
        keyboard.WriteConfig(1, (byte)VirtioInput.EvKey);
        Assert.That(keyboard.ReadConfig(2), Is.EqualTo(128 / 8), "codes up to KEY_COMPOSE 127");
        Assert.That(keyboard.ReadConfig(8 + 30 / 8) & (1 << (30 % 8)), Is.Not.Zero, "KEY_A");
        keyboard.WriteConfig(1, (byte)VirtioInput.EvLed);
        Assert.That(keyboard.ReadConfig(8), Is.EqualTo(0x07), "Num, Caps, Scroll Lock");
        keyboard.WriteConfig(1, (byte)VirtioInput.EvRep);
        Assert.That(keyboard.ReadConfig(2), Is.Not.Zero);
        keyboard.WriteConfig(1, (byte)VirtioInput.EvAbs);
        Assert.That(keyboard.ReadConfig(2), Is.EqualTo(0), "no axes");
    }

    [Test]
    public void Tablet_ReportsTwoAxesToTabletMax_AndThreeButtons()
    {
        VirtioInput tablet = VirtioInput.CreateTablet();
        tablet.WriteConfig(0, VirtioInput.SelectAbsInfo);
        tablet.WriteConfig(1, (byte)VirtioInput.AbsY);
        Assert.That(tablet.ReadConfig(2), Is.EqualTo(20));
        Assert.That(tablet.ReadConfig(12) | (tablet.ReadConfig(13) << 8), Is.EqualTo(0x7FFF), "max");
        tablet.WriteConfig(0, VirtioInput.SelectEventBits);
        tablet.WriteConfig(1, (byte)VirtioInput.EvKey);
        Assert.That(tablet.ReadConfig(8 + 0x110 / 8), Is.EqualTo(0x07), "BTN_LEFT, BTN_RIGHT, BTN_MIDDLE");
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private void AssertEvent(ulong at, ushort type, ushort code, uint value)
    {
        Assert.That(Ram16(at), Is.EqualTo(type), "type at 0x" + at.ToString("X"));
        Assert.That(Ram16(at + 2), Is.EqualTo(code), "code at 0x" + at.ToString("X"));
        Assert.That(Ram32(at + 4), Is.EqualTo(value), "value at 0x" + at.ToString("X"));
    }

    // select then subsel, as two byte writes.
    private void Select(byte select, ushort subsel)
    {
        _mmio.WriteByte(Base + Config, select);
        _mmio.WriteByte(Base + Config + 1, (byte)subsel);
    }

    private byte ConfigByte(uint offset) => _mmio.ReadByte(Base + Config + offset);

    private uint Config32(uint offset)
    {
        uint value = 0;
        for (uint i = 0; i < 4; i++) value |= (uint)ConfigByte(offset + i) << (int)(8 * i);
        return value;
    }

    private string ConfigText(int length)
    {
        char[] text = new char[length];
        for (int i = 0; i < length; i++) text[i] = (char)ConfigByte(8 + (uint)i);
        return new string(text);
    }

    private void Start()
    {
        SetReg(Status, 1);
        SetReg(Status, 1 | 2);
        SetReg(DriverFeaturesSel, 0);
        SetReg(DriverFeatures, 0);
        SetReg(DriverFeaturesSel, 1);
        SetReg(DriverFeatures, 1);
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

    private void Post(int queue, uint head)
    {
        ushort idx = Ram16(Avail[queue] + 2);
        Ram16Set(Avail[queue] + 4 + 2ul * (idx % QueueSize), (ushort)head);
        Ram16Set(Avail[queue] + 2, (ushort)(idx + 1));
        SetReg(QueueNotify, (uint)queue);
    }

    private void Descriptor(int queue, uint index, ulong address, uint length, ushort flags)
    {
        Span<byte> d = _ram.AsSpan((int)(Desc[queue] - RamBase + 16 * index), 16);
        BinaryPrimitives.WriteUInt64LittleEndian(d, address);
        BinaryPrimitives.WriteUInt32LittleEndian(d.Slice(8), length);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(12), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(d.Slice(14), 0);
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
