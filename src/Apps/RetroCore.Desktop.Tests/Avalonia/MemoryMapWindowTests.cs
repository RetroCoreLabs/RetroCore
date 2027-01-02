//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Themes;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Covers the memory map window against a bus that reports a known layout: RAM, a mirrored
    /// ROM, a disabled overlay, a memory-mapped chip, a port-mapped chip and one scheduled chip.
    ///
    /// <para>The assertions are on what is listed and in what order, and on the totals in the
    /// header. A memory map that draws an empty table renders perfectly.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MemoryMapWindowTests
    {
        [Chip(1_000_000, Name = "FAKE-PIO", Manufacturer = "TestCorp", Year = 1976)]
        private sealed class FakePio : IIODevice
        {
            public string Name => "FAKE-PIO";
            public string ChipType => "PIO";
            public bool IsEnabled { get; set; } = true;
            public uint StartPort => 0x10;
            public uint EndPort => 0x13;
            public byte ReadPort(uint port) => 0;

            public byte PeekPort(uint port) => ReadPort(port);
            public void WritePort(uint port, byte value) { }
            public bool IsMappedPort(uint port) => port >= StartPort && port <= EndPort;
            public void Reset() { }
        }

        /// <summary>
        /// A bus that reports a fixed layout and defaults for everything else.
        /// </summary>
        private sealed class LayoutBus : ISystemBus
        {
            public readonly FakePio Pio = new FakePio();
            public bool OverlayEnabled;

            public IReadOnlyList<MemoryRegionInfo> GetMemoryRegions()
            {
                return new[]
                {
                    // Deliberately out of address order: the window must sort.
                    new MemoryRegionInfo("BootRom", 0x0000, 0x0FFF, MemoryRegionKind.Overlay, isReadOnly: true, OverlayEnabled, 0x1000, null),
                    new MemoryRegionInfo("KERNAL", 0xE000, 0xFFFF, MemoryRegionKind.Rom, isReadOnly: true, isEnabled: true, 0x800, null),
                    new MemoryRegionInfo("RAM", 0x0000, 0x7FFF, MemoryRegionKind.Ram, isReadOnly: false, isEnabled: true, 0x8000, null),
                    new MemoryRegionInfo("FAKE-VDC", 0xD000, 0xD3FF, MemoryRegionKind.Device, isReadOnly: false, isEnabled: true, 0x400, null),
                };
            }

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
            public IReadOnlyList<IIODevice> GetIODevices() => new IIODevice[] { Pio };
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
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips()
            {
                return new[] { new ScheduledChipInfo { Chip = Pio, Frequency = 1_000_000, Name = "FAKE-PIO", FrequencyExplicitlySet = true } };
            }
            public void SetEndian(Endian bigEndian) { }
            public Endian GetEndian() => Endian.LittleEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }

        private static (EmulationEngine engine, LayoutBus bus) EngineWithLayout()
        {
            LayoutBus bus = new LayoutBus();
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new StubMachine(bus));
            return (engine, bus);
        }

        private static void Layout(MemoryMapWindow window)
        {
            window.Show();
            window.Measure(new global::Avalonia.Size(1000, 680));
            window.Arrange(new global::Avalonia.Rect(0, 0, 1000, 680));
        }

        [AvaloniaTest]
        public void TheRegionsAreListedSortedByAddress_WithRamAndRomTotalsInTheHeader()
        {
            (EmulationEngine engine, LayoutBus _) = EngineWithLayout();
            MemoryMapWindow window = new MemoryMapWindow(engine);
            try
            {
                Layout(window);

                IReadOnlyList<MemoryRegionInfo> regions = window.ListedRegions;
                Assert.That(regions.Count, Is.EqualTo(4));
                Assert.That(regions[0].Name, Is.EqualTo("BootRom"), "two regions start at 0; the shorter overlay sorts first");
                Assert.That(regions[1].Name, Is.EqualTo("RAM"));
                Assert.That(regions[2].Name, Is.EqualTo("FAKE-VDC"));
                Assert.That(regions[3].Name, Is.EqualTo("KERNAL"));

                Assert.That(window.SummaryText, Does.Contain("RAM 32 KB"));
                Assert.That(window.SummaryText, Does.Contain("ROM 2 KB"), "the ROM total counts the 2 KB of backing, not the 8 KB window it is mirrored across");
                Assert.That(window.SummaryText, Does.Contain("1 memory-mapped device"));
                Assert.That(window.SummaryText, Does.Contain("1 port device"));
                Assert.That(window.SummaryText, Does.Contain("1 overlay"));

                Assert.That(window.IoPortRowCount, Is.EqualTo(1));
                Assert.That(window.ScheduledRowCount, Is.EqualTo(1));
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void ARefreshFollowsAnOverlayThatTheMachineSwitchesOn()
        {
            (EmulationEngine engine, LayoutBus bus) = EngineWithLayout();
            MemoryMapWindow window = new MemoryMapWindow(engine);
            try
            {
                Layout(window);
                Assert.That(window.ListedRegions[0].IsEnabled, Is.False);

                bus.OverlayEnabled = true;
                window.Refresh();
                Assert.That(window.ListedRegions[0].IsEnabled, Is.True, "the map must show the live state, not the state at open");
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void WithNoMachineTheWindowSaysSoRatherThanThrowing()
        {
            EmulationEngine engine = new EmulationEngine();
            MemoryMapWindow window = new MemoryMapWindow(engine);
            try
            {
                Layout(window);
                Assert.That(window.ListedRegions.Count, Is.EqualTo(0));
                Assert.That(window.IoPortRowCount, Is.EqualTo(0));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void TheWindowBackgroundFollowsTheTheme()
        {
            Color dark = BackgroundUnder(BuiltInThemes.Dark);
            Color light = BackgroundUnder(BuiltInThemes.Light);
            Assert.That(dark, Is.Not.EqualTo(light), "the window background must come from the theme, not a literal colour");
        }

        private static Color BackgroundUnder(ThemeDefinition theme)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);
            EmulationEngine engine = new EmulationEngine();
            MemoryMapWindow window = new MemoryMapWindow(engine);
            try
            {
                Layout(window);
                ISolidColorBrush? brush = window.Background as ISolidColorBrush;
                Assert.That(brush, Is.Not.Null);
                return brush!.Color;
            }
            finally
            {
                window.Close();
            }
        }
    }
}
