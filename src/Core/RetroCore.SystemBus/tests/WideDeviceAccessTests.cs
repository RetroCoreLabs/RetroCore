//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// A 2- or 4-byte access that one device answers reaches that device in one call
    /// (<see cref="IMemoryDevice.Read32"/> and the others); every byte still goes where it went
    /// when the bus split each access into bytes.
    /// </summary>
    [TestFixture]
    public class WideDeviceAccessTests
    {
        private const uint DeviceBase = 0x7200_0000u;

        [Test]
        public void WordRead_OfOneDevice_IsOneCall()
        {
            SystemBus bus = BigEndianBus();
            WideDevice device = new WideDevice(DeviceBase, 32);
            Install(bus, device);
            device.Fill(0x10);

            uint value = bus.ReadPhysical32(DeviceBase + 4, 0);

            Assert.That(value, Is.EqualTo(0x1415_1617u));
            Assert.That(device.WideReads, Is.EqualTo(new[] { "R32 0x72000004" }));
            Assert.That(device.ByteLog.Count, Is.EqualTo(0), "no byte reads");
        }

        [Test]
        public void HalfwordAndWordWrites_OfOneDevice_AreOneCallEach()
        {
            SystemBus bus = BigEndianBus();
            WideDevice device = new WideDevice(DeviceBase, 32);
            Install(bus, device);

            bus.WritePhysical16(DeviceBase + 2, 0, 0xBEEF);
            bus.WritePhysical32(DeviceBase + 8, 0, 0xCAFE_F00Du);

            Assert.That(device.WideWrites, Is.EqualTo(new[] { "W16 0x72000002=0xBEEF", "W32 0x72000008=0xCAFEF00D" }));
            Assert.That(device.ByteLog.Count, Is.EqualTo(0));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DeviceWithoutWideMethods_SeesItsBytes_LowestAddressFirst(bool bigEndian)
        {
            SystemBus bus = new SystemBus();
            bus.SetEndian(bigEndian ? Endian.BigEndian : Endian.LittleEndian);
            bus.ConfigureMemorySpaces("A");
            ByteOnlyDevice device = new ByteOnlyDevice(DeviceBase, 32);
            Install(bus, device);
            device.Fill(0x20);

            uint value = bus.ReadPhysical32(DeviceBase, 0);
            bus.WritePhysical32(DeviceBase + 4, 0, 0x0102_0304u);

            Assert.That(value, Is.EqualTo(bigEndian ? 0x2021_2223u : 0x2322_2120u));
            Assert.That(device.ByteLog, Is.EqualTo(new[]
            {
                "R 0x72000000", "R 0x72000001", "R 0x72000002", "R 0x72000003",
                bigEndian ? "W 0x72000004=0x01" : "W 0x72000004=0x04",
                bigEndian ? "W 0x72000005=0x02" : "W 0x72000005=0x03",
                bigEndian ? "W 0x72000006=0x03" : "W 0x72000006=0x02",
                bigEndian ? "W 0x72000007=0x04" : "W 0x72000007=0x01",
            }));
        }

        [Test]
        public void WordRead_AcrossTwoDevices_IsAHalfToEach()
        {
            // The bus splits a word into halves; each half lies in one device here.
            SystemBus bus = BigEndianBus();
            WideDevice low = new WideDevice(DeviceBase, 16);
            WideDevice high = new WideDevice(DeviceBase + 16, 16);
            Install(bus, low);
            Install(bus, high);
            low.Fill(0x30);
            high.Fill(0x40);

            uint value = bus.ReadPhysical32(DeviceBase + 14, 0);

            Assert.That(value, Is.EqualTo(0x3E3F_4041u));
            Assert.That(low.WideReads, Is.EqualTo(new[] { "R16 0x7200000E" }));
            Assert.That(high.WideReads, Is.EqualTo(new[] { "R16 0x72000010" }));
            Assert.That(low.ByteLog.Count + high.ByteLog.Count, Is.EqualTo(0));
        }

        [Test]
        public void ByteClaimedByAnEarlierDevice_KeepsGoingToIt()
        {
            // First installed wins, byte by byte: the small device installed first takes byte 2 of
            // a word the big device also covers.
            SystemBus bus = BigEndianBus();
            WideDevice small = new WideDevice(DeviceBase + 2, 1);
            WideDevice big = new WideDevice(DeviceBase, 32);
            Install(bus, small);
            Install(bus, big);
            small.Fill(0xA0);
            big.Fill(0x50);

            uint value = bus.ReadPhysical32(DeviceBase, 0);

            Assert.That(value, Is.EqualTo(0x5051_A053u));
            // The first half is all the big device's; the second half's bytes go one each way.
            Assert.That(big.WideReads, Is.EqualTo(new[] { "R16 0x72000000" }));
            Assert.That(small.ByteLog, Is.EqualTo(new[] { "R 0x72000002" }));
            Assert.That(big.ByteLog, Is.EqualTo(new[] { "R 0x72000003" }));
        }

        [Test]
        public void HalfInARamRegion_ComesFromTheRegion_TheOtherHalfIsOneDeviceCall()
        {
            // The device covers 32 bytes, a RAM region the first 16 of them; the region wins.
            SystemBus bus = BigEndianBus();
            WideDevice device = new WideDevice(DeviceBase, 32);
            Install(bus, device);
            device.Fill(0x60);
            byte[] ram = new byte[16];
            for (int i = 0; i < ram.Length; i++) ram[i] = (byte)(0xC0 + i);
            bus.GetSpace(0)!.InstallFastMemory(DeviceBase, DeviceBase + 15, ram, isReadOnly: false, "RAM");

            uint value = bus.ReadPhysical32(DeviceBase + 14, 0);

            Assert.That(value, Is.EqualTo(0xCECF_7071u));
            Assert.That(device.WideReads, Is.EqualTo(new[] { "R16 0x72000010" }));
        }

        [Test]
        public void WithTheAccessEventOn_EveryByteIsReported()
        {
            SystemBus bus = BigEndianBus();
            WideDevice device = new WideDevice(DeviceBase, 32);
            Install(bus, device);
            MemoryMapper mapper = bus.GetSpaceMapper(0);
            List<uint> seen = new List<uint>();
            mapper.MemoryAccessed += (address, value, isWrite) => seen.Add(address);
            mapper.DebuggingEnabled = true;

            bus.ReadPhysical32(DeviceBase, 0);

            Assert.That(seen, Is.EqualTo(new[] { DeviceBase, DeviceBase + 1, DeviceBase + 2, DeviceBase + 3 }));
        }

        private static SystemBus BigEndianBus()
        {
            SystemBus bus = new SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.ConfigureMemorySpaces("A");
            return bus;
        }

        private static void Install(SystemBus bus, IMemoryDevice device)
        {
            bus.GetSpaceMapper(0).InstallDevice(device, device.Name + device.StartAddress.ToString("X8"));
        }

        // Answers bytes only: the bus's default for a wide access applies.
        private class ByteOnlyDevice : IMemoryDevice
        {
            protected readonly byte[] Bytes;
            public readonly List<string> ByteLog = new List<string>();

            public ByteOnlyDevice(uint start, uint size)
            {
                StartAddress = start;
                Size = size;
                Bytes = new byte[size];
            }

            public string Name => GetType().Name;
            public string ChipType => GetType().Name;
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress { get; }
            public uint EndAddress => StartAddress + Size - 1;
            public uint Size { get; }
            public ushort MemoryType { get; set; }

            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

            public byte ReadByte(uint address)
            {
                ByteLog.Add($"R 0x{address:X8}");
                return Bytes[address - StartAddress];
            }

            public byte PeekByte(uint address) => ReadByte(address);

            public void WriteByte(uint address, byte value)
            {
                ByteLog.Add($"W 0x{address:X8}=0x{value:X2}");
                Bytes[address - StartAddress] = value;
            }

            public void Fill(int first)
            {
                for (int i = 0; i < Bytes.Length; i++) Bytes[i] = (byte)(first + i);
            }

            public void Reset() { }
        }

        // Answers 2- and 4-byte accesses itself, big-endian, and logs them.
        // Named again as an IMemoryDevice so its own Read16/Read32/Write16/Write32 take the
        // interface's place.
        private sealed class WideDevice : ByteOnlyDevice, IMemoryDevice
        {
            public readonly List<string> WideReads = new List<string>();
            public readonly List<string> WideWrites = new List<string>();

            public WideDevice(uint start, uint size) : base(start, size) { }

            public ushort Read16(uint address, bool bigEndian)
            {
                WideReads.Add($"R16 0x{address:X8}");
                uint o = address - StartAddress;
                return (ushort)((Bytes[o] << 8) | Bytes[o + 1]);
            }

            public uint Read32(uint address, bool bigEndian)
            {
                WideReads.Add($"R32 0x{address:X8}");
                uint o = address - StartAddress;
                return ((uint)Bytes[o] << 24) | ((uint)Bytes[o + 1] << 16) | ((uint)Bytes[o + 2] << 8) | Bytes[o + 3];
            }

            public void Write16(uint address, ushort value, bool bigEndian)
            {
                WideWrites.Add($"W16 0x{address:X8}=0x{value:X4}");
            }

            public void Write32(uint address, uint value, bool bigEndian)
            {
                WideWrites.Add($"W32 0x{address:X8}=0x{value:X8}");
            }
        }
    }
}
