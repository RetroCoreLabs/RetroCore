//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Storage;
using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// Round-trip tests for the small internal helper types (Buffer / SenseDetails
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
            ByteStore buf = new(8);
            buf.WriteUInt16BigEndian(0, 0x1234);
            Assert.That(buf[0], Is.EqualTo(0x12));
            Assert.That(buf[1], Is.EqualTo(0x34));
            Assert.That(buf.ReadUInt16BigEndian(0), Is.EqualTo(0x1234));
        }

        [Test]
        public void Buffer_PutGet_BigEndian24_RoundTrips()
        {
            ByteStore buf = new(8);
            buf.WriteUInt24BigEndian(0, 0xABCDEF);
            Assert.That(buf[0], Is.EqualTo(0xAB));
            Assert.That(buf[1], Is.EqualTo(0xCD));
            Assert.That(buf[2], Is.EqualTo(0xEF));
            Assert.That(buf.ReadUInt24BigEndian(0), Is.EqualTo(0xABCDEFu));
        }

        [Test]
        public void Buffer_PutGet_BigEndian32_RoundTrips()
        {
            ByteStore buf = new(8);
            buf.WriteUInt32BigEndian(0, 0xDEADBEEFu);
            Assert.That(buf[0], Is.EqualTo(0xDE));
            Assert.That(buf[1], Is.EqualTo(0xAD));
            Assert.That(buf[2], Is.EqualTo(0xBE));
            Assert.That(buf[3], Is.EqualTo(0xEF));
            Assert.That(buf.ReadInt32BigEndian(0), Is.EqualTo(unchecked((int)0xDEADBEEF)));
        }

        [Test]
        public void Buffer_SetText_WritesAsciiBytes()
        {
            ByteStore buf = new(16);
            buf.WriteText(0, "SCSI");
            Assert.That(buf[0], Is.EqualTo((byte)'S'));
            Assert.That(buf[1], Is.EqualTo((byte)'C'));
            Assert.That(buf[2], Is.EqualTo((byte)'S'));
            Assert.That(buf[3], Is.EqualTo((byte)'I'));
        }

        [Test]
        public void Buffer_FromByteArray_PreservesContent()
        {
            ByteStore buf = new(new byte[] { 0x01, 0x02, 0x03 });
            Assert.That(buf.Length, Is.EqualTo(3));
            Assert.That(buf[0], Is.EqualTo(0x01));
            Assert.That(buf[2], Is.EqualTo(0x03));
        }

        [Test]
        public void SenseData_Default_HasAllFalse()
        {
            SenseDetails s = new();
            Assert.That(s.InformationInvalid, Is.False);
            Assert.That(s.Deferred, Is.False);
            Assert.That(s.Filemark, Is.False);
            Assert.That(s.EndOfMedium, Is.False);
            Assert.That(s.IncorrectLength, Is.False);
            Assert.That(s.SenseKey, Is.EqualTo((byte)0));
            Assert.That(s.Information, Is.EqualTo(0));
            Assert.That(s.AdditionalSenseCode, Is.EqualTo((ushort)0));
        }

        [Test]
        public void Control_Clear_ZeroesActionAndParams()
        {
            TargetStep c = new();
            c.Kind = StepKind.Status;
            c.Value = 99;
            c.Length = 77;
            c.Clear();
            Assert.That(c.Kind, Is.EqualTo((StepKind)0));
            Assert.That(c.Value, Is.EqualTo(0));
            Assert.That(c.Length, Is.EqualTo(0));
        }

        [Test]
        public void Hdinfo_Default_Has1024SectorBytes()
        {
            HdInfo h = new();
            Assert.That(h.SectorBytes, Is.EqualTo(1024));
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
}
