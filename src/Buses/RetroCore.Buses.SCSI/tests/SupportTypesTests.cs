//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Storage;
using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests;

/// <summary>
/// Round-trip tests for the small internal helper types (Buffer / sense_data
/// / Control) and the public DTOs (HdInfo / DeviceInfo). These are the
/// building blocks the FSM uses to pack INQUIRY / SENSE / mode pages.
/// </summary>
[TestFixture]
[Category("SCSI")]
public class SupportTypesTests
{
    [Test]
    public void Buffer_PutGet_BigEndian16_RoundTrips()
    {
        Buffer buf = new(8);
        buf.put_u16be(0, 0x1234);
        Assert.That(buf[0], Is.EqualTo(0x12));
        Assert.That(buf[1], Is.EqualTo(0x34));
        Assert.That(buf.get_u16be(0), Is.EqualTo(0x1234));
    }

    [Test]
    public void Buffer_PutGet_BigEndian24_RoundTrips()
    {
        Buffer buf = new(8);
        buf.put_u24be(0, 0xABCDEF);
        Assert.That(buf[0], Is.EqualTo(0xAB));
        Assert.That(buf[1], Is.EqualTo(0xCD));
        Assert.That(buf[2], Is.EqualTo(0xEF));
        Assert.That(buf.get_u24be(0), Is.EqualTo(0xABCDEFu));
    }

    [Test]
    public void Buffer_PutGet_BigEndian32_RoundTrips()
    {
        Buffer buf = new(8);
        buf.put_u32be(0, 0xDEADBEEFu);
        Assert.That(buf[0], Is.EqualTo(0xDE));
        Assert.That(buf[1], Is.EqualTo(0xAD));
        Assert.That(buf[2], Is.EqualTo(0xBE));
        Assert.That(buf[3], Is.EqualTo(0xEF));
        Assert.That(buf.get_u32be(0), Is.EqualTo(unchecked((int)0xDEADBEEF)));
    }

    [Test]
    public void Buffer_SetText_WritesAsciiBytes()
    {
        Buffer buf = new(16);
        buf.setText(0, "SCSI");
        Assert.That(buf[0], Is.EqualTo((byte)'S'));
        Assert.That(buf[1], Is.EqualTo((byte)'C'));
        Assert.That(buf[2], Is.EqualTo((byte)'S'));
        Assert.That(buf[3], Is.EqualTo((byte)'I'));
    }

    [Test]
    public void Buffer_FromByteArray_PreservesContent()
    {
        Buffer buf = new(new byte[] { 0x01, 0x02, 0x03 });
        Assert.That(buf.Length, Is.EqualTo(3));
        Assert.That(buf[0], Is.EqualTo(0x01));
        Assert.That(buf[2], Is.EqualTo(0x03));
    }

    [Test]
    public void SenseData_Default_HasAllFalse()
    {
        sense_data s = new();
        Assert.That(s.invalid, Is.False);
        Assert.That(s.deferred, Is.False);
        Assert.That(s.filemark, Is.False);
        Assert.That(s.eom, Is.False);
        Assert.That(s.bad_len, Is.False);
        Assert.That(s.sense_key, Is.EqualTo((byte)0));
        Assert.That(s.info, Is.EqualTo(0));
        Assert.That(s.sense_key_code, Is.EqualTo((ushort)0));
    }

    [Test]
    public void Control_Clear_ZeroesActionAndParams()
    {
        Control c = new();
        c.action = BC.BC_STATUS;
        c.param1 = 99;
        c.param2 = 77;
        c.clear();
        Assert.That(c.action, Is.EqualTo((BC)0));
        Assert.That(c.param1, Is.EqualTo(0));
        Assert.That(c.param2, Is.EqualTo(0));
    }

    [Test]
    public void Hdinfo_Default_Has1024SectorBytes()
    {
        HdInfo h = new();
        Assert.That(h.sectorbytes, Is.EqualTo(1024));
        Assert.That(h.DiskSizeInBytes, Is.GreaterThan(0));
    }

    [Test]
    public void Hdinfo_DiskSizeInBlocks_IsCHSMinusOne()
    {
        HdInfo h = new();
        // Defaults: 898 cyl × 8 heads × 18 sec - 1
        Assert.That(h.DiskSizeInBlocks, Is.EqualTo((uint)(898 * 8 * 18 - 1)));
    }

    [Test]
    public void DeviceInfo_PropertiesRoundTrip()
    {
        DeviceInfo info = new()
        {
            FilePath = "C:\\images\\hd0.img",
            Size = 132415488L,
            IsReadOnly = true
        };
        Assert.That(info.FilePath, Is.EqualTo("C:\\images\\hd0.img"));
        Assert.That(info.Size, Is.EqualTo(132415488L));
        Assert.That(info.IsReadOnly, Is.True);
    }
}
