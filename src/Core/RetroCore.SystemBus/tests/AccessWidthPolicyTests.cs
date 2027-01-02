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
    /// The access-width rule a chip declares on its registers
    /// (<see cref="ChipRegisterAccessWidthAttribute"/>): the memory space refuses an access of
    /// another width before any byte reaches the chip, tells the chip, and tells the machine.
    /// </summary>
    [TestFixture]
    public class AccessWidthPolicyTests
    {
        private const uint Base = 0x7840_0010;

        [Test]
        public void WordRegister_TakesAWordAccess()
        {
            SystemBus bus = BusWith(out WidthDevice device, out RefusalLog log);

            bus.WritePhysical32(Base, 0, 0x1234_5678);

            Assert.That(device.Bytes[0], Is.EqualTo(0x12));
            Assert.That(device.Bytes[3], Is.EqualTo(0x78));
            Assert.That(bus.ReadPhysical32(Base, 0), Is.EqualTo(0x1234_5678u));
            Assert.That(device.Refusals, Is.EqualTo(0));
            Assert.That(log.Count, Is.EqualTo(0));
        }

        [Test]
        public void WordRegister_RefusesAByteWrite_NoByteReachesTheDevice()
        {
            SystemBus bus = BusWith(out WidthDevice device, out RefusalLog log);
            bus.WritePhysical32(Base, 0, 0x1111_1111);

            bus.WritePhysical(Base + 1, 0, 0x80);

            Assert.That(device.Bytes[1], Is.EqualTo(0x11), "a refused write changes nothing");
            Assert.That(device.ByteWrites, Is.EqualTo(4), "only the four bytes of the word write reached the device");
            Assert.That(device.Refusals, Is.EqualTo(1));
            Assert.That(device.LastRefusedAddress, Is.EqualTo(Base + 1));
            Assert.That(device.LastRefusedWidth, Is.EqualTo(1));
            Assert.That(device.LastRefusedWasWrite, Is.True);
            Assert.That(log.Count, Is.EqualTo(1));
            Assert.That(log.Address, Is.EqualTo(Base + 1));
            Assert.That(log.Width, Is.EqualTo(1));
            Assert.That(log.IsRead, Is.False);
        }

        [Test]
        public void WordRegister_RefusesAHalfWordRead_ReturnsTheUnmappedDefault()
        {
            SystemBus bus = BusWith(out WidthDevice device, out RefusalLog log);

            ushort value = bus.ReadPhysical16(Base, 0);

            Assert.That(value, Is.EqualTo((ushort)0xFFFF));
            Assert.That(device.ByteReads, Is.EqualTo(0));
            Assert.That(device.LastRefusedWidth, Is.EqualTo(2));
            Assert.That(device.LastRefusedWasWrite, Is.False);
            Assert.That(log.Count, Is.EqualTo(1));
            Assert.That(log.IsRead, Is.True);
        }

        [Test]
        public void WordAccess_IsCheckedAsFourBytes_NotAsTwoHalves()
        {
            // The register at +4 takes only 16-bit accesses; a 32-bit read there is one refused
            // access, not two accepted halves.
            SystemBus bus = BusWith(out WidthDevice device, out RefusalLog log);

            bus.ReadPhysical32(Base + 4, 0);

            Assert.That(device.LastRefusedWidth, Is.EqualTo(4));
            Assert.That(device.ByteReads, Is.EqualTo(0));
            Assert.That(log.Count, Is.EqualTo(1));
            Assert.That(bus.ReadPhysical16(Base + 4, 0), Is.EqualTo((ushort)0), "a 16-bit read there is taken");
        }

        [Test]
        public void OffsetWithoutARule_TakesEveryWidth()
        {
            SystemBus bus = BusWith(out WidthDevice device, out RefusalLog log);

            bus.WritePhysical(Base + 0xC, 0, 0xFF);

            Assert.That(device.Bytes[0xC], Is.EqualTo(0xFF));
            Assert.That(log.Count, Is.EqualTo(0));
        }

        [Test]
        public void RefusedAccess_WithNoHandler_Throws()
        {
            SystemBus bus = new SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("A");
            WidthDevice device = new WidthDevice(Base);
            bus.GetSpaceMapper(0).InstallDevice(device, device.Name);

            Assert.Throws<InvalidOperationException>(() => bus.WritePhysical(Base, 0, 0x80));
        }

        [Test]
        public void DeviceWithoutRules_IsUnchanged()
        {
            SystemBus bus = new SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("A");
            PlainDevice device = new PlainDevice(Base);
            bus.GetSpaceMapper(0).InstallDevice(device, device.Name);

            bus.WritePhysical(Base + 1, 0, 0x80);
            bus.WritePhysical16(Base + 2, 0, 0x1234);

            Assert.That(bus.ReadPhysical32(Base, 0), Is.EqualTo(0x0080_1234u));
            Assert.That(bus.GetSpaceMapper(0).HasWidthRules, Is.False);
        }

        [Test]
        public void FastRam_WordAccess_IsUnchanged()
        {
            SystemBus bus = new SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("A");
            byte[] ram = new byte[16];
            bus.GetSpace(0)!.InstallFastMemory(0, 15, ram, isReadOnly: false, "RAM");
            WidthDevice device = new WidthDevice(Base);
            bus.GetSpaceMapper(0).InstallDevice(device, device.Name);

            bus.WritePhysical32(4, 0, 0xA1B2_C3D4);

            Assert.That(ram[4], Is.EqualTo(0xA1));
            Assert.That(ram[7], Is.EqualTo(0xD4));
            Assert.That(bus.ReadPhysical32(4, 0), Is.EqualTo(0xA1B2_C3D4u));
            Assert.That(bus.ReadPhysical(5, 0), Is.EqualTo(0xB2), "RAM takes a byte access next to a device with rules");
        }

        private static SystemBus BusWith(out WidthDevice device, out RefusalLog log)
        {
            SystemBus bus = new SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("A");
            device = new WidthDevice(Base);
            bus.GetSpaceMapper(0).InstallDevice(device, device.Name);
            RefusalLog refusals = new RefusalLog();
            bus.GetSpace(0)!.WrongWidthHandler = refusals.OnRefused;
            log = refusals;
            return bus;
        }

        private sealed class RefusalLog
        {
            public int Count;
            public uint Address;
            public int Width;
            public bool IsRead;

            public void OnRefused(uint address, int space, int widthBytes, bool isRead)
            {
                Count++;
                Address = address;
                Width = widthBytes;
                IsRead = isRead;
            }
        }

        /// <summary>
        /// A 32-bit register at +0, a 16-bit register at +4, and bytes without rules after.
        /// </summary>
        public enum WidthRegister
        {
            [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
            Control = 0x0,

            [ChipRegisterAccessWidth(2, AccessWidths.Bits16)]
            Data = 0x4,

            Free = 0xC,
        }

        [ChipRegisterMap(typeof(WidthRegister))]
        private sealed class WidthDevice : IMemoryDevice, IWrongWidthAccessDevice
        {
            public readonly byte[] Bytes = new byte[16];
            public int ByteReads;
            public int ByteWrites;
            public int Refusals;
            public uint LastRefusedAddress;
            public int LastRefusedWidth;
            public bool LastRefusedWasWrite;

            public WidthDevice(uint start)
            {
                StartAddress = start;
            }

            public string Name => "WidthDevice";
            public string ChipType => "WidthDevice";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress { get; }
            public uint EndAddress => StartAddress + 15;
            public uint Size => 16;
            public ushort MemoryType { get; set; }

            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

            public byte ReadByte(uint address)
            {
                ByteReads++;
                return Bytes[address - StartAddress];
            }

            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
                ByteWrites++;
                Bytes[address - StartAddress] = value;
            }

            public void Reset() => Array.Clear(Bytes, 0, Bytes.Length);

            public void OnWrongWidthAccess(uint address, int widthBytes, bool isWrite)
            {
                Refusals++;
                LastRefusedAddress = address;
                LastRefusedWidth = widthBytes;
                LastRefusedWasWrite = isWrite;
            }
        }

        private sealed class PlainDevice : IMemoryDevice
        {

            public byte PeekByte(uint address) => ReadByte(address);
            private readonly byte[] _bytes = new byte[16];

            public PlainDevice(uint start)
            {
                StartAddress = start;
            }

            public string Name => "PlainDevice";
            public string ChipType => "PlainDevice";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress { get; }
            public uint EndAddress => StartAddress + 15;
            public uint Size => 16;
            public ushort MemoryType { get; set; }

            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public byte ReadByte(uint address) => _bytes[address - StartAddress];
            public void WriteByte(uint address, byte value) => _bytes[address - StartAddress] = value;
            public void Reset() => Array.Clear(_bytes, 0, _bytes.Length);
        }
    }
}
