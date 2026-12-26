//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Debugger.Models;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;
using RetroCore.Desktop.Debugger.Views;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Covers what the debugger's Memory panel got back from the legacy Memory window: bytes per
    /// row, row count, word units in the CPU's byte order, octal and decimal bases, and a hex or
    /// text search that moves the dump to the hit.
    ///
    /// <para>Every assertion is on the rows the session produces from a bus holding known bytes,
    /// not on the panel having opened. A dump that shows the wrong bytes renders perfectly.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MemoryPanelTests
    {
        /// <summary>
        /// A 64 KB bus whose debugger reads come straight from an array the test fills.
        /// </summary>
        private sealed class RamBus : ISystemBus
        {
            public readonly byte[] Ram = new byte[0x10000];

            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public byte ReadMemory(uint address) => Ram[address & 0xFFFF];
            public void WriteMemory(uint address, byte value) { Ram[address & 0xFFFF] = value; }
            public ushort ReadMemory16(uint address) => 0;
            public void WriteMemory16(uint address, ushort value) { }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) { WriteMemory(address, value); }
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { }
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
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
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void SetEndian(Endian bigEndian) { }
            public Endian GetEndian() => Endian.LittleEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }

        private static (EmulationEngine engine, RamBus bus, DapSession dap) Session()
        {
            RamBus bus = new RamBus();
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new StubMachine(bus));
            DapSession dap = new DapSession(engine);
            return (engine, bus, dap);
        }

        private static void TearDown(EmulationEngine engine, DapSession dap)
        {
            dap.Shutdown();
            engine.DetachMachine();
        }

        [AvaloniaTest]
        public void TheDumpShowsTheBytesTheBusHolds_AndHonoursBytesPerRowAndRowCount()
        {
            (EmulationEngine engine, RamBus bus, DapSession dap) = Session();
            try
            {
                for (int i = 0; i < 64; i++) bus.Ram[0x0400 + i] = (byte)i;

                dap.MemoryAddressText = "0400";
                dap.MemoryBytesPerRow = 8;
                dap.MemoryRowCount = 32;
                dap.ReadMemory();

                Assert.That(dap.MemoryRows.Count, Is.EqualTo(32));
                Assert.That(dap.MemoryRows[0].Address, Is.EqualTo("0400"));
                Assert.That(dap.MemoryRows[0].Hex, Is.EqualTo("00 01 02 03 04 05 06 07"));
                Assert.That(dap.MemoryRows[1].Address, Is.EqualTo("0408"), "eight bytes per row moves the next row by eight");
                Assert.That(dap.MemoryRows[1].Hex, Is.EqualTo("08 09 0A 0B 0C 0D 0E 0F"));
            }
            finally
            {
                TearDown(engine, dap);
            }
        }

        [AvaloniaTest]
        public void WordUnitsJoinBytesInTheCpuByteOrder()
        {
            (EmulationEngine engine, RamBus bus, DapSession dap) = Session();
            try
            {
                bus.Ram[0x1000] = 0x34;
                bus.Ram[0x1001] = 0x12;
                dap.MemoryAddressText = "1000";
                dap.MemoryBytesPerRow = 8;
                dap.MemoryWidth = MemoryWidthChoice.Word;
                dap.ReadMemory();

                // The stub CPU is little endian, so the low byte comes first in memory.
                Assert.That(dap.MemoryRows[0].Hex, Does.StartWith("1234 "));
            }
            finally
            {
                TearDown(engine, dap);
            }
        }

        [AvaloniaTest]
        public void OctalAndDecimalBasesFormatValuesAndAddresses()
        {
            (EmulationEngine engine, RamBus bus, DapSession dap) = Session();
            try
            {
                bus.Ram[0x0200] = 0xFF;
                bus.Ram[0x0201] = 0x08;
                dap.MemoryAddressText = "0200";
                dap.MemoryBytesPerRow = 8;

                dap.MemoryRadix = MemoryRadixChoice.Octal;
                dap.ReadMemory();
                Assert.That(dap.MemoryRows[0].Hex, Does.StartWith("377 010 "), "0xFF is 377 octal, 8 is 010");
                Assert.That(dap.MemoryRows[0].Address, Is.EqualTo("001000"), "0x200 is 1000 octal, padded for 16 address bits");

                dap.MemoryRadix = MemoryRadixChoice.Decimal;
                dap.ReadMemory();
                Assert.That(dap.MemoryRows[0].Hex, Does.StartWith("255 008 "));
                Assert.That(dap.MemoryRows[0].Address, Is.EqualTo("00512"));
            }
            finally
            {
                TearDown(engine, dap);
            }
        }

        [AvaloniaTest]
        public void HexSearchMovesTheDumpToTheRowHoldingTheHit_AndNextContinuesPastIt()
        {
            (EmulationEngine engine, RamBus bus, DapSession dap) = Session();
            try
            {
                bus.Ram[0x1234] = 0xDE;
                bus.Ram[0x1235] = 0xAD;
                bus.Ram[0x2004] = 0xDE;
                bus.Ram[0x2005] = 0xAD;

                dap.MemoryAddressText = "0000";
                dap.MemoryBytesPerRow = 16;
                dap.MemorySearchKind = MemorySearchKind.Hex;
                dap.MemorySearchText = "DE AD";

                dap.MemorySearchNext();
                Assert.That(dap.MemorySearchStatus, Is.EqualTo("Found at 0x1234"));
                Assert.That(dap.MemoryAddressText, Is.EqualTo("1230"), "the dump starts at the row that holds the hit");

                dap.MemorySearchNext();
                Assert.That(dap.MemorySearchStatus, Is.EqualTo("Found at 0x2004"), "Next must not find the same hit again");
                Assert.That(dap.MemoryAddressText, Is.EqualTo("2000"));

                dap.MemorySearchPrevious();
                Assert.That(dap.MemorySearchStatus, Is.EqualTo("Found at 0x1234"), "Prev walks back to the earlier hit");
            }
            finally
            {
                TearDown(engine, dap);
            }
        }

        [AvaloniaTest]
        public void TextSearchFindsAsciiBytes_AndABadHexPatternIsExplained()
        {
            (EmulationEngine engine, RamBus bus, DapSession dap) = Session();
            try
            {
                string word = "HELLO";
                for (int i = 0; i < word.Length; i++) bus.Ram[0x0F00 + i] = (byte)word[i];

                dap.MemoryAddressText = "0000";
                dap.MemorySearchKind = MemorySearchKind.Text;
                dap.MemorySearchText = "HELLO";
                dap.MemorySearchNext();
                Assert.That(dap.MemorySearchStatus, Is.EqualTo("Found at 0xF00"));

                dap.MemorySearchKind = MemorySearchKind.Hex;
                dap.MemorySearchText = "XYZ";
                dap.MemorySearchNext();
                Assert.That(dap.MemorySearchStatus, Does.Contain("not a hex digit"));
            }
            finally
            {
                TearDown(engine, dap);
            }
        }

        [AvaloniaTest]
        public void ANotFoundSearchSaysWhereItLooked()
        {
            (EmulationEngine engine, RamBus _, DapSession dap) = Session();
            try
            {
                dap.MemoryAddressText = "0000";
                dap.MemorySearchText = "CAFE";
                dap.MemorySearchNext();
                Assert.That(dap.MemorySearchStatus, Does.StartWith("Not found in 0x0..0xFFFF"));
            }
            finally
            {
                TearDown(engine, dap);
            }
        }

        [AvaloniaTest]
        public void ThePanelOffersTheOptionsAsDropdowns()
        {
            DapSession dap = new DapSession();
            MemoryFullToolView view = new MemoryFullToolView { DataContext = new MemoryFullToolViewModel(dap) };
            Window window = new Window { Content = view, Width = 900, Height = 400 };
            try
            {
                window.Show();
                window.Measure(new global::Avalonia.Size(900, 400));
                window.Arrange(new global::Avalonia.Rect(0, 0, 900, 400));

                List<ComboBox> combos = new List<ComboBox>();
                LogicalTreeSearch.Collect(view, combos);
                // Rows, bytes per row, width, base, search kind.
                Assert.That(combos.Count, Is.EqualTo(5));
                for (int i = 0; i < combos.Count; i++)
                {
                    Assert.That(combos[i].ItemCount, Is.GreaterThan(1), "every dropdown must list its choices");
                    Assert.That(combos[i].SelectedItem, Is.Not.Null, "every dropdown must show the current choice");
                }
            }
            finally
            {
                window.Close();
            }
        }
    }
}
