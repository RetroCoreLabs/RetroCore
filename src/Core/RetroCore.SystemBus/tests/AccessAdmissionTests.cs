//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// <see cref="MemorySpace.AdmissionCheck"/>: an address decoder in front of the devices that
    /// refuses an access before any byte of it moves, and reports it to the machine.
    /// </summary>
    [TestFixture]
    public class AccessAdmissionTests
    {
        private const uint DeviceBase = 0x7100_0000u;

        [Test]
        public void ARefusedWordRead_MovesNoByte_AndIsReportedOnceAsFourBytes()
        {
            SystemBus bus = BusWith(out ByteDevice device, out Decoder decoder, out RefusalLog log);
            decoder.RefuseWidth = 4;

            uint value = bus.ReadPhysical32(DeviceBase, 0);

            Assert.That(value, Is.EqualTo(0xFFFF_FFFFu), "the unmapped default in every lane");
            Assert.That(device.ByteReads, Is.EqualTo(0));
            Assert.That(decoder.Asked, Is.EqualTo(1), "one 4-byte access, asked once before it is split");
            Assert.That(decoder.LastWidth, Is.EqualTo(4));
            Assert.That(log.Count, Is.EqualTo(1));
            Assert.That(log.Width, Is.EqualTo(4));
            Assert.That(log.IsRead, Is.True);
        }

        [Test]
        public void ARefusedByteOrHalfwordWrite_MovesNoByte()
        {
            SystemBus bus = BusWith(out ByteDevice device, out Decoder decoder, out RefusalLog log);
            decoder.RefuseWidth = 2;

            bus.WritePhysical16(DeviceBase, 0, 0x1234);
            decoder.RefuseWidth = 1;
            bus.WritePhysical(DeviceBase + 3, 0, 0x56);

            Assert.That(device.ByteWrites, Is.EqualTo(0));
            Assert.That(log.Count, Is.EqualTo(2));
            Assert.That(log.Width, Is.EqualTo(1));
            Assert.That(log.IsRead, Is.False);
        }

        [Test]
        public void AnAdmittedAccess_ReachesTheDevice()
        {
            SystemBus bus = BusWith(out ByteDevice device, out Decoder decoder, out RefusalLog log);
            decoder.RefuseWidth = 2;

            bus.WritePhysical32(DeviceBase, 0, 0xA1B2_C3D4u);

            Assert.That(bus.ReadPhysical32(DeviceBase, 0), Is.EqualTo(0xA1B2_C3D4u));
            Assert.That(bus.ReadPhysical(DeviceBase + 1, 0), Is.EqualTo(0xB2));
            Assert.That(log.Count, Is.EqualTo(0));
        }

        [Test]
        public void ARefusedAccessToAnAddressNoDeviceAnswers_GoesToTheRefusal_NotTheUnmappedPolicy()
        {
            SystemBus bus = BusWith(out _, out Decoder decoder, out RefusalLog log);
            int unmapped = 0;
            bus.GetSpace(0)!.UnmappedSizedHandler = (a, s, w, r) => unmapped++;
            decoder.RefuseWidth = 4;

            bus.ReadPhysical32(0x7180_0000u, 0);

            Assert.That(log.Count, Is.EqualTo(1));
            Assert.That(unmapped, Is.EqualTo(0));
        }

        [Test]
        public void FastMemory_IsNeverAsked()
        {
            SystemBus bus = BusWith(out _, out Decoder decoder, out _);
            byte[] ram = new byte[16];
            bus.GetSpace(0)!.InstallFastMemory(0, 15, ram, isReadOnly: false, "RAM");
            decoder.RefuseWidth = 4;

            bus.WritePhysical32(4, 0, 0x0102_0304u);

            Assert.That(bus.ReadPhysical32(4, 0), Is.EqualTo(0x0102_0304u));
            Assert.That(decoder.Asked, Is.EqualTo(0));
        }

        [Test]
        public void ARefusalWithNoHandler_Throws()
        {
            SystemBus bus = BusWith(out _, out Decoder decoder, out _);
            bus.GetSpace(0)!.WrongWidthHandler = null;
            decoder.RefuseWidth = 1;

            Assert.Throws<InvalidOperationException>(() => bus.ReadPhysical(DeviceBase, 0));
        }

        private static SystemBus BusWith(out ByteDevice device, out Decoder decoder, out RefusalLog log)
        {
            SystemBus bus = new SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("A");
            device = new ByteDevice(DeviceBase);
            bus.GetSpaceMapper(0).InstallDevice(device, device.Name);
            decoder = new Decoder();
            bus.GetSpace(0)!.AdmissionCheck = decoder.Admits;
            log = new RefusalLog();
            bus.GetSpace(0)!.WrongWidthHandler = log.OnRefused;
            return bus;
        }

        private sealed class Decoder
        {
            public int RefuseWidth;
            public int Asked;
            public int LastWidth;

            public bool Admits(uint address, int space, int widthBytes, bool isRead)
            {
                Asked++;
                LastWidth = widthBytes;
                return widthBytes != RefuseWidth;
            }
        }

        private sealed class RefusalLog
        {
            public int Count;
            public int Width;
            public bool IsRead;

            public void OnRefused(uint address, int space, int widthBytes, bool isRead)
            {
                Count++;
                Width = widthBytes;
                IsRead = isRead;
            }
        }

        private sealed class ByteDevice : IMemoryDevice
        {
            private readonly byte[] _bytes = new byte[16];
            public int ByteReads;
            public int ByteWrites;

            public ByteDevice(uint start)
            {
                StartAddress = start;
            }

            public string Name => "ByteDevice";
            public string ChipType => "ByteDevice";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress { get; }
            public uint EndAddress => StartAddress + 15;
            public uint Size => 16;
            public ushort MemoryType { get; set; }

            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

            public byte ReadByte(uint address)
            {
                ByteReads++;
                return _bytes[address - StartAddress];
            }

            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
                ByteWrites++;
                _bytes[address - StartAddress] = value;
            }

            public void Reset() => Array.Clear(_bytes, 0, _bytes.Length);
        }
    }
}
