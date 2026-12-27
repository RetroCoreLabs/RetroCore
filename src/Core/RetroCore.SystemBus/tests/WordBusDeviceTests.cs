//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// A device with 16-bit registers (<see cref="IWordBusDevice"/>) sees a word on the flat bus as
    /// one access and a long as two; memory in front of it still wins.
    /// </summary>
    [TestFixture]
    public class WordBusDeviceTests
    {
        private const uint Base = 0xDFF000;

        private class Registers : IWordBusDevice
        {
            public readonly List<string> Log = new List<string>();
            public string Name => "registers";
            public string ChipType => "test";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => Base;
            public uint EndAddress => Base + 0x1FF;
            public uint Size => 0x200;
            public ushort MemoryType { get; set; }
            public void Reset() { }
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public byte ReadByte(uint address) { Log.Add($"R8 {address:X}"); return 0x5A; }
            public byte PeekByte(uint address) => 0x5A;
            public void WriteByte(uint address, byte value) => Log.Add($"W8 {address:X}={value:X2}");
            public ushort Read16(uint address, bool bigEndian) { Log.Add($"R16 {address:X}"); return 0x1234; }
            public void Write16(uint address, ushort value, bool bigEndian) => Log.Add($"W16 {address:X}={value:X4}");
        }

        private static SystemBus BusWith(Registers device)
        {
            SystemBus bus = new SystemBus();
            bus.SetEndian(Endian.BigEndian);
            bus.AttachMemoryDevice(device);
            return bus;
        }

        [Test]
        public void WordsAndLongs_ReachTheDeviceAsWords_BytesAsBytes()
        {
            Registers device = new Registers();
            SystemBus bus = BusWith(device);

            bus.WriteMemory16(Base + 0x180, 0x0F80);
            bus.WriteMemory32(Base + 0x80, 0x00012345);
            bus.WriteMemory(Base + 1, 0x77);
            Assert.That(bus.ReadMemory16(Base + 4), Is.EqualTo(0x1234));
            Assert.That(bus.ReadMemory32(Base + 4), Is.EqualTo(0x12341234u));

            Assert.That(device.Log, Is.EqualTo(new[]
            {
                "W16 DFF180=0F80", "W16 DFF080=0001", "W16 DFF082=2345", "W8 DFF001=77",
                "R16 DFF004", "R16 DFF004", "R16 DFF006",
            }));
        }

        [Test]
        public void MemoryInFrontOfTheDevice_AnswersTheWord()
        {
            Registers device = new Registers();
            SystemBus bus = BusWith(device);
            byte[] ram = new byte[0x200];
            bus.InstallFastMemory(Base, Base + 0x1FF, ram, false, "ram");
            byte[] rom = new byte[0x100];
            rom[0] = 0xAB;
            rom[1] = 0xCD;
            bus.InstallOverlay(Base, Base + 0xFF, rom, true, "rom", true);

            bus.WriteMemory16(Base + 0x100, 0xBEEF);
            Assert.That(bus.ReadMemory16(Base + 0x100), Is.EqualTo(0xBEEF));
            Assert.That(bus.ReadMemory16(Base), Is.EqualTo(0xABCD));
            Assert.That(device.Log, Is.Empty);
        }

        [Test]
        public void Watchpoints_StillSeeBothBytes()
        {
            Registers device = new Registers();
            SystemBus bus = BusWith(device);
            List<string> seen = new List<string>();
            bus.MemoryAccessed += (address, space, value, isWrite, region, type) => seen.Add($"{(isWrite ? "W" : "R")}{address:X}={value:X2}");

            bus.WriteMemory16(Base, 0x1122);
            bus.ReadMemory16(Base);

            Assert.That(seen, Is.EqualTo(new[] { "WDFF000=11", "WDFF001=22", "RDFF000=12", "RDFF001=34" }));
            Assert.That(device.Log, Is.EqualTo(new[] { "W16 DFF000=1122", "R16 DFF000" }));
        }
    }
}
