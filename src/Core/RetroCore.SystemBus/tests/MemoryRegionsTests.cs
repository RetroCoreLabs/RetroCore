//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Pins <see cref="SystemBus.GetMemoryRegions"/>, the listing the host's Memory Map window is
    /// drawn from: fast RAM and ROM with their names, overlays with their live enabled state,
    /// memory-mapped devices, and per-space ranges on an MMU bus.
    /// </summary>
    [TestFixture]
    public class MemoryRegionsTests
    {
        private sealed class FakeDevice : IMemoryDevice
        {
            public string Name => "FAKE-VDC";
            public string ChipType => "VDC";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => 0xD000;
            public uint EndAddress => 0xD3FF;
            public uint Size => 0x400;
            public ushort MemoryType { get; set; }
            public byte ReadByte(uint address) => 0;

            public byte PeekByte(uint address) => ReadByte(address);
            public void WriteByte(uint address, byte value) { }
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public void Reset() { }
        }

        private static MemoryRegionInfo Find(IReadOnlyList<MemoryRegionInfo> regions, string name)
        {
            for (int i = 0; i < regions.Count; i++)
            {
                if (regions[i].Name == name) return regions[i];
            }

            Assert.Fail("no region named " + name);
            return default;
        }

        [Test]
        public void ListsFastRamAndRomWithTheirNames_RomMarkedReadOnly_SmallRomMarkedMirrored()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0x7FFF, new byte[0x8000], isReadOnly: false, "RAM");
            bus.InstallFastMemory(0xE000, 0xFFFF, new byte[0x800], isReadOnly: true, "BASIC");

            IReadOnlyList<MemoryRegionInfo> regions = bus.GetMemoryRegions();
            Assert.That(regions.Count, Is.EqualTo(2));

            MemoryRegionInfo ram = Find(regions, "RAM");
            Assert.That(ram.Kind, Is.EqualTo(MemoryRegionKind.Ram));
            Assert.That(ram.StartAddress, Is.EqualTo(0x0000U));
            Assert.That(ram.EndAddress, Is.EqualTo(0x7FFFU));
            Assert.That(ram.IsReadOnly, Is.False);
            Assert.That(ram.IsEnabled, Is.True);
            Assert.That(ram.BackingBytes, Is.EqualTo(0x8000));
            Assert.That(ram.IsMirrored, Is.False);

            MemoryRegionInfo rom = Find(regions, "BASIC");
            Assert.That(rom.Kind, Is.EqualTo(MemoryRegionKind.Rom));
            Assert.That(rom.IsReadOnly, Is.True);
            Assert.That(rom.Span, Is.EqualTo(0x2000UL));
            Assert.That(rom.BackingBytes, Is.EqualTo(0x800));
            Assert.That(rom.IsMirrored, Is.True, "2 KB of ROM in an 8 KB window repeats four times");
        }

        [Test]
        public void OverlaysComeFirstAndReportTheirLiveEnabledState()
        {
            SystemBus bus = new SystemBus();
            bus.InstallFastMemory(0x0000, 0xFFFF, new byte[0x10000], isReadOnly: false, "RAM");
            bus.InstallOverlay(0x0000, 0x0FFF, new byte[0x1000], readOnly: true, "BootRom", enabled: true);

            IReadOnlyList<MemoryRegionInfo> before = bus.GetMemoryRegions();
            Assert.That(before[0].Name, Is.EqualTo("BootRom"), "overlays are consulted first, so they are listed first");
            Assert.That(before[0].Kind, Is.EqualTo(MemoryRegionKind.Overlay));
            Assert.That(before[0].IsEnabled, Is.True);
            Assert.That(before[0].IsReadOnly, Is.True);

            bus.SetOverlayEnabled("BootRom", false);
            IReadOnlyList<MemoryRegionInfo> after = bus.GetMemoryRegions();
            Assert.That(after[0].IsEnabled, Is.False, "the listing must follow the overlay's state, not the state at install");
        }

        [Test]
        public void MemoryMappedDevicesAreListedWithTheirWindow()
        {
            SystemBus bus = new SystemBus();
            FakeDevice vdc = new FakeDevice();
            bus.AttachMemoryDevice(vdc);

            MemoryRegionInfo region = Find(bus.GetMemoryRegions(), "FAKE-VDC");
            Assert.That(region.Kind, Is.EqualTo(MemoryRegionKind.Device));
            Assert.That(region.StartAddress, Is.EqualTo(0xD000U));
            Assert.That(region.EndAddress, Is.EqualTo(0xD3FFU));
            Assert.That(region.BackingBytes, Is.EqualTo(0x400));
            Assert.That(region.IsEnabled, Is.True);
        }

        [Test]
        public void ManyFastRanges_KeepTheirNamesWhenTheArrayGrows()
        {
            // The bus starts with room for eight ranges; the ninth forces a resize, and the names
            // must grow with it or the listing would index past the end.
            SystemBus bus = new SystemBus();
            for (int i = 0; i < 12; i++)
            {
                uint start = (uint)(i * 0x1000);
                bus.InstallFastMemory(start, start + 0xFFF, new byte[0x1000], isReadOnly: false, "BANK" + i);
            }

            IReadOnlyList<MemoryRegionInfo> regions = bus.GetMemoryRegions();
            Assert.That(regions.Count, Is.EqualTo(12));
            Assert.That(regions[11].Name, Is.EqualTo("BANK11"));
            Assert.That(regions[11].StartAddress, Is.EqualTo(0xB000U));
        }

        [Test]
        public void PerSpaceRanges_CarryTheirSpaceName_AndSurviveRemoval()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("Control", "OBMEM");
            MemorySpace obmem = bus.GetSpace(1)!;
            obmem.InstallFastMemory(0x000000, 0x0FFFFF, new byte[0x100000], isReadOnly: false, "MainRAM");
            obmem.InstallFastMemory(0xFE0000, 0xFEFFFF, new byte[0x10000], isReadOnly: true, "PROM");
            obmem.InstallFastMemory(0xFF0000, 0xFF0FFF, new byte[0x1000], isReadOnly: false, "Scratch");

            // Remove the middle one: the names must compact with the ranges.
            Assert.That(obmem.RemoveFastMemory(0xFE0000), Is.EqualTo(1));

            IReadOnlyList<MemoryRegionInfo> regions = bus.GetMemoryRegions();
            MemoryRegionInfo main = Find(regions, "MainRAM");
            Assert.That(main.SpaceName, Is.EqualTo("OBMEM"));
            MemoryRegionInfo scratch = Find(regions, "Scratch");
            Assert.That(scratch.StartAddress, Is.EqualTo(0xFF0000U), "after compaction the name still sits on its own range");

            for (int i = 0; i < regions.Count; i++)
            {
                Assert.That(regions[i].Name, Is.Not.EqualTo("PROM"), "a removed range must not be listed");
            }
        }

        [Test]
        public void ABusWithNothingInstalledListsNothing()
        {
            Assert.That(new SystemBus().GetMemoryRegions(), Is.Empty);
        }
    }
}
