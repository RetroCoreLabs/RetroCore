//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Pins the shared MMU discovery and snapshot the Cli and the Avalonia MMU inspector use: the
    /// CPU is found before bus chips, a chip is found once, a snapshot copies the state and tells
    /// which rows changed since the last one, and the address box accepts the usual spellings.
    /// </summary>
    [TestFixture]
    public class MmuInspectionTests
    {
        private class FakeMmu : IMmuInspectable
        {
            public ulong Block0 = 0x38000;
            public bool On = true;
            public string MmuName => "Fake MMU";
            public bool MmuEnabled => On;

            public IReadOnlyList<MmuStatusEntry> GetMmuStatus()
            {
                return new[] { new MmuStatusEntry("Enabled", On ? "yes" : "no"), new MmuStatusEntry("Task", "0") };
            }

            public IReadOnlyList<MmuMappingEntry> GetMmuMappings()
            {
                return new[]
                {
                    new MmuMappingEntry(0x0000, 0x1FFF, Block0, "RAM", "block " + (Block0 >> 13)),
                    new MmuMappingEntry(0x2000, 0x3FFF, 0x3A000, "RAM", "block 29"),
                };
            }

            public bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result)
            {
                if (logicalAddress < 0x2000)
                {
                    result = new MmuTranslationResult(true, Block0 + logicalAddress, "RAM", "block 28");
                    return true;
                }

                result = new MmuTranslationResult(false, 0, "unmapped", string.Empty);
                return false;
            }
        }

        /// <summary>A chip that is also an MMU, as the CoCo 3 GIME is.</summary>
        private sealed class MmuChip : FakeMmu, IChip
        {
            public string Name => "MMU-CHIP";
            public string ChipType => "MMU";
            public bool IsEnabled { get; set; } = true;
            public void Reset() { }
        }

        private sealed class ChipBus : ISystemBus
        {
            public readonly MmuChip Chip = new MmuChip();
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public byte ReadMemory(uint address) => 0;
            public void WriteMemory(uint address, byte value) { }
            public ushort ReadMemory16(uint address) => 0;
            public void WriteMemory16(uint address, ushort value) { }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) { }
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { }
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => 0;
            public ushort ReadMemory16(uint address, ReadFlags flags) => 0;
            public uint ReadMemory32(uint address, ReadFlags flags) => 0;
            public byte ReadIO(ushort port) => 0;
            public void WriteIO(ushort port, byte value) { }
            public ushort ReadIO16(ushort port) => 0;
            public void WriteIO16(ushort port, ushort value) { }
            public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
            public bool WriteIOWord(uint port, ushort value) => false;
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            // The same chip twice through two lists: discovery must report it once.
            public IReadOnlyList<IChip> GetRegisteredDevices() => new IChip[] { Chip };
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => new[] { new ScheduledChipInfo { Chip = Chip, Frequency = 1, Name = "MMU-CHIP" } };
            public string GetDeviceName(uint address) => "";
            public string GetIODeviceName(ushort port) => "";
            public bool IsROM(uint address) => false;
            public bool IsMemoryMapped => true;
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
#pragma warning disable CS0067
            public event IOPortLogHandler? IOPortAccessed;
            public event MemoryAccessedHandler? MemoryAccessed;
            public event IOAccessedHandler? IOAccessed;
            public event CartridgeChangedHandler? CartridgeInserted;
            public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public ICartridge? CurrentCartridge => null;
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public void Reset() { }
            public void SetAddressBusMask(int addressBits) { }
            public IMemoryStreamer? MemoryStreamer { get; set; }
            public void SetEndian(Endian bigEndian) { }
            public Endian GetEndian() => Endian.LittleEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }

        [Test]
        public void FindsTheCpuFirstThenEachBusChipOnce()
        {
            ChipBus bus = new ChipBus();
            FakeMmu cpu = new FakeMmu();

            List<IMmuInspectable> found = MmuInspection.FindAll(cpu, bus);
            Assert.That(found.Count, Is.EqualTo(2));
            Assert.That(found[0], Is.SameAs(cpu));
            Assert.That(found[1], Is.SameAs(bus.Chip), "the chip appears in two bus lists but is reported once");

            Assert.That(MmuInspection.FindAll(new object(), bus).Count, Is.EqualTo(1), "a CPU without an MMU contributes nothing");
            Assert.That(MmuInspection.HasAny(null, null), Is.False);
            Assert.That(MmuInspection.HasAny(null, bus), Is.True);
        }

        [Test]
        public void SnapshotCopiesStateAndTellsWhatChanged()
        {
            FakeMmu mmu = new FakeMmu();
            MmuSnapshot before = new MmuSnapshot(mmu);
            Assert.That(before.Name, Is.EqualTo("Fake MMU"));
            Assert.That(before.Enabled, Is.True);
            Assert.That(before.Status.Count, Is.EqualTo(2));
            Assert.That(before.Mappings.Count, Is.EqualTo(2));
            Assert.That(before.AddressDigits, Is.EqualTo(6), "the physical addresses go past 0xFFFF");
            Assert.That(before.FormatAddress(0x38000), Is.EqualTo("0x038000"));

            mmu.Block0 = 0x3C000;
            mmu.On = false;
            MmuSnapshot after = new MmuSnapshot(mmu);

            Assert.That(after.MappingChangedSince(before, 0), Is.True, "block 0 moved");
            Assert.That(after.MappingChangedSince(before, 1), Is.False, "block 1 did not");
            Assert.That(after.StatusChangedSince(before, 0), Is.True, "Enabled flipped");
            Assert.That(after.StatusChangedSince(before, 1), Is.False);
            Assert.That(after.MappingChangedSince(null, 0), Is.False, "nothing to compare with on the first snapshot");

            Assert.That(before.Mappings[0].PhysicalStart, Is.EqualTo(0x38000UL), "the earlier snapshot is a copy, not a view");
        }

        [Test]
        public void AddressBoxAcceptsTheUsualSpellings()
        {
            Assert.That(MmuInspection.TryParseAddress("0x1F00", out ulong a) && a == 0x1F00, Is.True);
            Assert.That(MmuInspection.TryParseAddress("$1F00", out ulong b) && b == 0x1F00, Is.True);
            Assert.That(MmuInspection.TryParseAddress("1F00", out ulong c) && c == 0x1F00, Is.True, "bare digits are hex in an address box");
            Assert.That(MmuInspection.TryParseAddress("0o17", out ulong d) && d == 15, Is.True);
            Assert.That(MmuInspection.TryParseAddress("0b101", out ulong e) && e == 5, Is.True);
            Assert.That(MmuInspection.TryParseAddress("zz", out _), Is.False);
            Assert.That(MmuInspection.TryParseAddress("", out _), Is.False);
        }
    }
}
