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
    /// Covers the chip inspector window against a machine whose bus carries two decorated fake
    /// chips.
    ///
    /// <para>It takes an engine in its constructor, so the reflection sweep in
    /// <see cref="WindowRenderSmokeTests"/> skips it. These tests check the CONTENT: that the chips
    /// found on the bus are listed, that selecting one shows its declared registers, and that the
    /// value shown is the value the chip holds. A window that opens and lists nothing would pass an
    /// opens-without-throwing check and be useless.</para>
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ChipInspectorWindowTests
    {
        [Chip(1_000_000, Name = "FAKE-CRTC", PartNumber = "MC6845-FAKE", Manufacturer = "TestCorp", Year = 1977)]
        [ChipRegisterMap(typeof(FakeCrtcRegister))]
        private sealed class FakeCrtc : IIODevice
        {
            private readonly byte[] _regs = new byte[16];

            public string Name => "FAKE-CRTC";
            public string ChipType => "CRTC";
            public bool IsEnabled { get; set; } = true;
            public uint StartPort => 0x100;
            public uint EndPort => 0x10F;

            public byte ReadPort(uint port) => _regs[port - StartPort];

            public byte PeekPort(uint port) => ReadPort(port);
            public void WritePort(uint port, byte value) => _regs[port - StartPort] = value;
            public bool IsMappedPort(uint port) => port >= StartPort && port <= EndPort;
            public void Reset() { Array.Clear(_regs, 0, _regs.Length); }
        }

        private enum FakeCrtcRegister
        {
            [System.ComponentModel.Description("Horizontal Total")]
            HTotal = 0,

            [System.ComponentModel.Description("Video Control Register")]
            [ChipRegisterBits(typeof(VideoControlBits), Access = RegisterAccess.ReadWrite)]
            VideoControl = 8,

            [System.ComponentModel.Description("Status")]
            [ChipRegisterBits(null, Access = RegisterAccess.ReadOnly)]
            Status = 10,
        }

        [Flags]
        private enum VideoControlBits : byte
        {
            [System.ComponentModel.Description("Display enable")]
            DEN = 1 << 0,
        }

        /// <summary>
        /// A chip with 32-bit registers, the middle one of which it cannot answer for.
        /// </summary>
        [Chip(0, Name = "FAKE-WIDE", Manufacturer = "TestCorp", Year = 1990)]
        [ChipRegisterMap(typeof(FakeWideRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
        private sealed class FakeWide : IMemoryDevice
        {
            public readonly uint[] Regs = new uint[] { 0x80ABCDEF, 0, 0x12345678 };

            public string Name => "FAKE-WIDE";
            public string ChipType => "WIDE";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => 0x400;
            public uint EndAddress => 0x40B;
            public uint Size => 12;
            public ushort MemoryType { get; set; }
            public byte ReadByte(uint address) => throw new InvalidOperationException("the inspector must never make a real read");
            public byte PeekByte(uint address)
            {
                uint offset = address - StartAddress;
                if (offset / 4 == 1) throw new NotSupportedException("nothing is plugged in");
                return (byte)(Regs[offset / 4] >> (int)(24 - 8 * (offset % 4)));
            }
            public void WriteByte(uint address, byte value) { }
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public void Reset() { }
        }

        private enum FakeWideRegister
        {
            [System.ComponentModel.Description("Control")]
            Control = 0,

            [System.ComponentModel.Description("Input")]
            Input = 4,

            [System.ComponentModel.Description("Address")]
            Address = 8,
        }

        /// <summary>
        /// A chip with identity metadata but no register map: must be listed, with no rows.
        /// </summary>
        [Chip(0, Name = "FAKE-PLAIN", Manufacturer = "TestCorp", Year = 1980)]
        private sealed class FakePlain : IChip
        {
            public string Name => "FAKE-PLAIN";
            public string ChipType => "PLAIN";
            public bool IsEnabled { get; set; } = true;
            public void Reset() { }
        }

        /// <summary>
        /// A bus that answers the device-list calls with the two fakes and returns defaults for
        /// everything else. Every test project keeps its own copy of this stub rather than a
        /// production package shipping a fake.
        /// </summary>
        private sealed class ChipBus : ISystemBus
        {
            public readonly FakeCrtc Crtc = new FakeCrtc();
            public readonly FakePlain Plain = new FakePlain();
            public readonly FakeWide Wide = new FakeWide();
            public bool WithWide;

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
            public IReadOnlyList<IIODevice> GetIODevices() => new IIODevice[] { Crtc };
            public IReadOnlyList<IChip> GetRegisteredDevices() => WithWide ? new IChip[] { Plain, Crtc, Wide } : new IChip[] { Plain, Crtc };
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

        /// <summary>
        /// Engine with the chip machine attached, and the bus for poking values.
        /// </summary>
        private static (EmulationEngine engine, ChipBus bus) EngineWithChips()
        {
            ChipBus bus = new ChipBus();
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new StubMachine(bus));
            return (engine, bus);
        }

        private static void Layout(Window window)
        {
            window.Show();
            window.Measure(new global::Avalonia.Size(1240, 720));
            window.Arrange(new global::Avalonia.Rect(0, 0, 1240, 720));
        }

        [AvaloniaTest]
        public void TheChipsOnTheBusAreListed()
        {
            (EmulationEngine engine, ChipBus bus) = EngineWithChips();
            ChipInspectorWindow window = new ChipInspectorWindow(engine);
            try
            {
                Layout(window);

                IReadOnlyList<object> listed = window.ListedChips;
                Assert.That(listed.Count, Is.EqualTo(2), "both fakes sit on the bus; the registered-devices list and the IO list overlap on the CRTC, which must be listed once");
                Assert.That(listed, Does.Contain(bus.Crtc));
                Assert.That(listed, Does.Contain(bus.Plain));
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void SelectingAChipShowsItsDeclaredRegistersWithTheValueTheChipHolds()
        {
            (EmulationEngine engine, ChipBus bus) = EngineWithChips();
            bus.Crtc.WritePort(0x108, 0xA5);

            ChipInspectorWindow window = new ChipInspectorWindow(engine);
            try
            {
                Layout(window);

                int crtcIndex = IndexOf(window.ListedChips, bus.Crtc);
                window.SelectChip(crtcIndex);

                Assert.That(window.RegisterRowCount, Is.EqualTo(3), "FakeCrtcRegister declares three registers");
                Assert.That(window.RegisterHexText(1), Is.EqualTo("0xA5"),
                    "the VideoControl row must show the byte the chip holds at offset 8");

                // The value moves under the window; a refresh must pick it up.
                bus.Crtc.WritePort(0x108, 0x3C);
                window.RefreshSelected();
                Assert.That(window.RegisterHexText(1), Is.EqualTo("0x3C"));
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void A32BitRegisterShowsAllItsDigitsAndOneThatCannotBeReadDoesNotStopTheOthers()
        {
            (EmulationEngine engine, ChipBus bus) = EngineWithChips();
            bus.WithWide = true;
            ChipInspectorWindow window = new ChipInspectorWindow(engine);
            try
            {
                Layout(window);
                window.SelectChip(IndexOf(window.ListedChips, bus.Wide));

                Assert.That(window.RegisterRowCount, Is.EqualTo(3));
                Assert.That(window.RegisterHexText(0), Is.EqualTo("0x80ABCDEF"));
                Assert.That(window.RegisterHexText(1), Is.EqualTo("not known"));
                Assert.That(window.RegisterHexText(2), Is.EqualTo("0x12345678"));
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        /// <summary>
        /// On a machine that counts in octal the first box shows and takes octal; a hex number with its prefix is still taken.
        /// </summary>
        [AvaloniaTest]
        public void TheEditWindowShowsAndTakesOctalOnAnOctalMachine()
        {
            ChipRegisterDescriptor register = new ChipRegisterDescriptor(null, "Status", "Status", 2, 2, false, 1, 2, RegisterAccess.ReadWrite, null);
            ChipRegisterEditWindow window = new ChipRegisterEditWindow("WORDS", register, 0x1234, octal: true);
            try
            {
                window.Show();
                List<TextBox> boxes = new List<TextBox>();
                IEnumerator<global::Avalonia.LogicalTree.ILogical> all = global::Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(window).GetEnumerator();
                while (all.MoveNext())
                {
                    if (all.Current is TextBox text) boxes.Add(text);
                }

                Assert.That(boxes[0].Text, Is.EqualTo("0o011064"));

                boxes[0].Text = "177777";
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.That(window.Value, Is.EqualTo(0xFFFFUL));

                boxes[0].Text = "200000";
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.That(window.Value, Is.EqualTo(0xFFFFUL), "17 bits do not fit and change nothing");

                boxes[0].Text = "0x1F";
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.That(window.Value, Is.EqualTo(0x1FUL));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void TheEditWindowTakesA32BitValueAndRefusesOneThatIsTooLarge()
        {
            ChipRegisterDescriptor register = ChipRegisterInspection.DescribeRegisters(new FakeWide())[0];
            ChipRegisterEditWindow window = new ChipRegisterEditWindow("FAKE-WIDE", register, 0x80ABCDEF);
            try
            {
                window.Show();
                List<TextBox> boxes = new List<TextBox>();
                List<CheckBox> bits = new List<CheckBox>();
                IEnumerator<global::Avalonia.LogicalTree.ILogical> all = global::Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(window).GetEnumerator();
                while (all.MoveNext())
                {
                    if (all.Current is TextBox text) boxes.Add(text);
                    if (all.Current is CheckBox bit) bits.Add(bit);
                }

                Assert.That(boxes[0].Text, Is.EqualTo("0x80ABCDEF"));
                Assert.That(boxes[1].Text, Is.EqualTo("10000000101010111100110111101111"));
                Assert.That(bits.Count, Is.EqualTo(32), "one box for each bit when the register has no bit list");
                Assert.That(bits[0].IsChecked, Is.True, "bit 31 comes first");

                bits[0].IsChecked = false;
                Assert.That(window.Value, Is.EqualTo(0x00ABCDEFUL));

                boxes[0].Text = "0xFFFFFFFF";
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();   // the text box tells of a change later
                Assert.That(window.Value, Is.EqualTo(0xFFFFFFFFUL));

                boxes[0].Text = "0x100000000";
                global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.That(window.Value, Is.EqualTo(0xFFFFFFFFUL), "33 bits do not fit and change nothing");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void AChipWithoutARegisterMapIsListedButHasNoRows()
        {
            (EmulationEngine engine, ChipBus bus) = EngineWithChips();
            ChipInspectorWindow window = new ChipInspectorWindow(engine);
            try
            {
                Layout(window);
                window.SelectChip(IndexOf(window.ListedChips, bus.Plain));
                Assert.That(window.RegisterRowCount, Is.EqualTo(0));
            }
            finally
            {
                window.Close();
                engine.DetachMachine();
            }
        }

        [AvaloniaTest]
        public void WithNoMachineTheWindowOpensEmptyRatherThanThrowing()
        {
            EmulationEngine engine = new EmulationEngine();
            ChipInspectorWindow window = new ChipInspectorWindow(engine);
            try
            {
                Layout(window);
                Assert.That(window.ListedChips.Count, Is.EqualTo(0));
                Assert.That(window.RegisterRowCount, Is.EqualTo(0));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void TheWindowBackgroundFollowsTheTheme()
        {
            // A render test cannot catch a hardcoded colour; comparing the same brush under two
            // themes can.
            Color dark = BackgroundUnder(BuiltInThemes.Dark);
            Color light = BackgroundUnder(BuiltInThemes.Light);
            Assert.That(dark, Is.Not.EqualTo(light), "the window background must come from the theme, not a literal colour");
        }

        private static Color BackgroundUnder(ThemeDefinition theme)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);
            EmulationEngine engine = new EmulationEngine();
            ChipInspectorWindow window = new ChipInspectorWindow(engine);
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

        private static int IndexOf(IReadOnlyList<object> list, object item)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], item)) return i;
            }

            Assert.Fail("chip not listed");
            return -1;
        }
    }
}
