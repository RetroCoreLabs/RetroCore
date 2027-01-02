//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// Round-trip test for the metadata-driven chip browser. A fake chip
    /// decorated with <see cref="ChipAttribute"/>, <see cref="ChipRegisterMapAttribute"/>,
    /// <see cref="ChipRegisterBitsAttribute"/>, and <see cref="System.ComponentModel.DescriptionAttribute"/>
    /// gets exercised through <c>chip.list</c>, <c>chip.info</c>,
    /// <c>chip.ports</c>, <c>chip.read</c>, <c>chip.write</c>,
    /// <c>chip.decode</c>, and <c>chip.bits</c>; output is verified against
    /// the metadata directly so changes to the decoder break the test.
    /// </summary>
    [TestFixture]
    public sealed class ChipBrowserCommandModuleTests
    {
        // ─── fake chip and its register map ─────────────────────────────────

        [Chip(0, Name = "FAKE-CRTC", PartNumber = "MC6845-FAKE", Manufacturer = "TestCorp", Year = 1977)]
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

            [System.ComponentModel.Description("Status — read clears pending interrupt")]
            [ChipRegisterBits(typeof(StatusBits), Access = RegisterAccess.ReadHasSideEffects)]
            Status = 10,
        }

        [Flags]
        private enum VideoControlBits : byte
        {
            [System.ComponentModel.Description("Display enable — output active when set")]
            DEN = 1 << 0,

            [System.ComponentModel.Description("Cursor blink rate: 0=solid, 1=blink")]
            CB = 1 << 5,
        }

        [Flags]
        private enum StatusBits : byte
        {
            [System.ComponentModel.Description("Vertical blanking interrupt pending")]
            VBlank = 1 << 7,
        }

        // Strided / based fake — registers occupy 16-bit lanes (Stride 2)
        // starting 0x40 into the window (BaseOffset 0x40). Exercises the
        // ChipRegisterMapAttribute.Stride / BaseOffset resolution.
        [Chip(0, Name = "FAKE-STRIDED", PartNumber = "RTC-FAKE", Manufacturer = "TestCorp", Year = 1982)]
        [ChipRegisterMap(typeof(FakeStridedRegister), Stride = 2, BaseOffset = 0x40)]
        private sealed class FakeStrided : IMemoryDevice
        {
            private readonly byte[] _regs = new byte[0x80];

            public string Name => "FAKE-STRIDED";
            public string ChipType => "RTC";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => 0x200;
            public uint EndAddress => 0x27F;
            public uint Size => 0x80;
            public ushort MemoryType { get; set; }

            public byte ReadByte(uint address) => _regs[address - StartAddress];

            public byte PeekByte(uint address) => ReadByte(address);
            public void WriteByte(uint address, byte value) => _regs[address - StartAddress] = value;
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public void Reset() { Array.Clear(_regs, 0, _regs.Length); }
        }

        private enum FakeStridedRegister
        {
            [System.ComponentModel.Description("Register A")]
            RegA = 0,
            [System.ComponentModel.Description("Register B")]
            RegB = 1,
            [System.ComponentModel.Description("Register C")]
            RegC = 2,
        }

        // A chip with 32-bit registers on the bus, one it cannot answer for, and 32-bit registers behind it.
        [Chip(0, Name = "FAKE-WIDE", PartNumber = "WIDE", Manufacturer = "TestCorp", Year = 1990)]
        [ChipRegisterMap(typeof(FakeWideRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
        [ChipIndirectRegisterMap(typeof(FakeInnerRegister), RegisterWidthBytes = 4)]
        private sealed class FakeWide : IMemoryDevice, IIndirectRegisterFile
        {
            private readonly byte[] _regs = new byte[8];

            public string Name => "FAKE-WIDE";
            public string ChipType => "WIDE";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => 0x300;
            public uint EndAddress => 0x307;
            public uint Size => 8;
            public ushort MemoryType { get; set; }

            public byte ReadByte(uint address) => _regs[address - StartAddress];

            public byte PeekByte(uint address)
            {
                if (address >= StartAddress + 4) throw new NotSupportedException("nothing is plugged in");
                return _regs[address - StartAddress];
            }

            public void WriteByte(uint address, byte value) => _regs[address - StartAddress] = value;
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public void Reset() { }
            public byte PeekIndirectRegister(int channel, int registerIndex) => 0;
            public uint PeekIndirectRegister32(int channel, int registerIndex) => 0x89ABCDEF;
        }

        private enum FakeWideRegister
        {
            [System.ComponentModel.Description("Control")]
            [ChipRegisterBits(typeof(WideControlBits), Access = RegisterAccess.ReadWrite)]
            WideControl = 0,

            [System.ComponentModel.Description("Interrupt")]
            WideInterrupt = 4,
        }

        private enum FakeInnerRegister
        {
            [System.ComponentModel.Description("Fault address")]
            FaultAddress = 4,
        }

        [Flags]
        private enum WideControlBits : uint
        {
            [System.ComponentModel.Description("Highest bit")]
            Top = 1u << 31,
        }

        // Two channels that the chip's data sheet calls A and B.
        [Chip(0, Name = "FAKE-LETTERED")]
        [ChipIndirectRegisterMap(typeof(FakeChannelRegister), ChannelCount = 2, ChannelNames = new[] { "channel A", "channel B" })]
        private sealed class FakeLettered : IIndirectRegisterFile
        {
            public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)(0x10 * (channel + 1) + registerIndex);
        }

        // Two channels that the chip gives no names.
        [Chip(0, Name = "FAKE-NUMBERED")]
        [ChipIndirectRegisterMap(typeof(FakeChannelRegister), ChannelCount = 2)]
        private sealed class FakeNumbered : IIndirectRegisterFile
        {
            public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)(0x10 * (channel + 1) + registerIndex);
        }

        private enum FakeChannelRegister
        {
            [System.ComponentModel.Description("Status")]
            Status = 3,
        }

        // ─── tests ──────────────────────────────────────────────────────────

        [Test]
        public void A_wide_register_is_written_and_read_whole_by_name()
        {
            FakeWide chip = new FakeWide();
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(chip));
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();

            module.Write("FAKE-WIDE", "WideControl", "0x80ABCDEF", ctx);
            Assert.That(chip.ReadByte(0x300), Is.EqualTo((byte)0x80));
            Assert.That(chip.ReadByte(0x303), Is.EqualTo((byte)0xEF));

            module.Read("FAKE-WIDE", "WideControl", 0, false, ctx);
            Assert.That(ContainsLine(ctx.Sink.Lines, "= 0x80ABCDEF  [peek]"), Is.True);
            Assert.That(ctx.Sink.Tables[0].Cell(0, 2), Is.EqualTo("1"), "bit 31");

            module.Write("FAKE-WIDE", "WideControl", "0x100000000", ctx);
            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1), "a value of 33 bits is refused");
            Assert.That(chip.ReadByte(0x300), Is.EqualTo((byte)0x80));
        }

        /// <summary>
        /// Four word ports; a real read of one empties it.
        /// </summary>
        [Chip(0, Name = "FAKE-WORDS", Manufacturer = "TestCorp", Year = 1975)]
        [ChipRegisterMap(typeof(FakeWordRegister))]
        private sealed class FakeWords : IIODevice16
        {
            public readonly ushort[] Words = new ushort[4];
            public string Name => "FAKE-WORDS";
            public string ChipType => "WORDS";
            public bool IsEnabled { get; set; } = true;
            public uint IOBase => 0x180;
            public uint IOLength => 4;
            public ushort InterruptBits => 0;
            public ushort IdentCode => 0;
            public void Reset() { }
            public void Clock() { }
            public ushort Identify(ushort level) => 0;
            public bool IsMappedPort(uint port) => port >= 0x180 && port < 0x184;
            public ushort PeekPort16(uint port) => Words[port - 0x180];
            public ushort ReadPort16(uint port)
            {
                ushort word = Words[port - 0x180];
                Words[port - 0x180] = 0;
                return word;
            }
            public void WritePort16(uint port, ushort value) => Words[port - 0x180] = value;
        }

        /// <summary>
        /// Two of the four ports have a name.
        /// </summary>
        private enum FakeWordRegister
        {
            /// <summary>
            /// The data port.
            /// </summary>
            [System.ComponentModel.Description("Data")]
            WordData = 0,

            /// <summary>
            /// The status port.
            /// </summary>
            [System.ComponentModel.Description("Status")]
            WordStatus = 2,
        }

        /// <summary>
        /// On a chip with word ports a name and a bare port number both mean one 16-bit word, and a look leaves it.
        /// </summary>
        [Test]
        public void A_word_port_is_read_and_written_by_name_and_by_number()
        {
            FakeWords chip = new FakeWords();
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(chip));
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();

            module.Write("FAKE-WORDS", "WordStatus", "0xBEEF", ctx);
            module.Write("FAKE-WORDS", "3", "0x1234", ctx);
            Assert.That(chip.Words, Is.EqualTo(new ushort[] { 0, 0, 0xBEEF, 0x1234 }));

            module.Read("FAKE-WORDS", "WordStatus", 0, false, ctx);
            module.Read("FAKE-WORDS", "3", 0, false, ctx);
            Assert.That(ContainsLine(ctx.Sink.Lines, "WordStatus = 0xBEEF"), Is.True);
            Assert.That(ContainsLine(ctx.Sink.Lines, ".3 = 0x1234"), Is.True);
            Assert.That(chip.Words[2], Is.EqualTo(0xBEEF), "a look leaves the word");

            module.Read("FAKE-WORDS", "WordStatus", 0, true, ctx);
            Assert.That(chip.Words[2], Is.Zero, "a live read is the program's read");

            module.Read("FAKE-WORDS", "4", 0, false, ctx);
            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1), "there is no fifth port");
        }

        [Test]
        public void A_register_read_by_name_shows_the_name_the_chip_gives_the_channel()
        {
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(new FakeLettered()));
            new ChipBrowserCommandModule().Read("FAKE-LETTERED", "Status", 1, false, ctx);
            Assert.That(ctx.Sink.Lines, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Lines[0], Is.EqualTo("FAKE-LETTERED channel B.Status = 0x23  [indirect peek]"));
        }

        [Test]
        public void A_register_read_by_number_shows_the_name_the_chip_gives_the_channel()
        {
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(new FakeLettered()));
            new ChipBrowserCommandModule().Read("FAKE-LETTERED", "3", 0, false, ctx);
            Assert.That(ctx.Sink.Lines, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Lines[0], Is.EqualTo("FAKE-LETTERED channel A.3 = 0x13  [indirect peek]"));
        }

        [Test]
        public void A_chip_that_names_no_channels_shows_their_numbers()
        {
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(new FakeNumbered()));
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();
            module.Read("FAKE-NUMBERED", "Status", 1, false, ctx);
            module.Read("FAKE-NUMBERED", "3", 1, false, ctx);
            Assert.That(ctx.Sink.Lines, Has.Count.EqualTo(2));
            Assert.That(ctx.Sink.Lines[0], Is.EqualTo("FAKE-NUMBERED ch1.Status = 0x23  [indirect peek]"));
            Assert.That(ctx.Sink.Lines[1], Is.EqualTo("FAKE-NUMBERED ch1.3 = 0x23  [indirect peek]"));
        }

        [Test]
        public void A_part_that_states_no_year_shows_none()
        {
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(new FakeLettered(), new FakeCrtc()));
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();
            module.List(false, ctx);
            module.Info("FAKE-LETTERED", ctx);
            module.Info("FAKE-CRTC", ctx);

            ITableModel list = ctx.Sink.Tables[0];
            Assert.That(list.Columns[4], Is.EqualTo("Year"));
            Assert.That(list.Cell(0, 4), Is.Empty, "no year was stated for the part");
            Assert.That(list.Cell(1, 4), Is.EqualTo("1977"));

            Assert.That(ctx.Sink.Tables[1].Cell(3, 0), Is.EqualTo("Year"));
            Assert.That(ctx.Sink.Tables[1].Cell(3, 1), Is.EqualTo("(not stated)"));
            Assert.That(ctx.Sink.Tables[2].Cell(3, 1), Is.EqualTo("1977"));
        }

        [Test]
        public void The_dump_shows_the_name_of_a_channel_beside_its_number()
        {
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(new FakeLettered(), new FakeNumbered()));
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();
            module.Dump("FAKE-LETTERED", ctx);
            module.Dump("FAKE-NUMBERED", ctx);
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(2));
            Assert.That(ctx.Sink.Tables[0].Cell(0, 0), Is.EqualTo("0 channel A"));
            Assert.That(ctx.Sink.Tables[0].Cell(1, 0), Is.EqualTo("1 channel B"));
            Assert.That(ctx.Sink.Tables[1].Cell(0, 0), Is.EqualTo("0"), "a chip that names no channels");
            Assert.That(ctx.Sink.Tables[1].Cell(1, 0), Is.EqualTo("1"));
        }

        [Test]
        public void An_indirect_register_prints_all_8_digits()
        {
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(new FakeWide()));
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();
            module.Read("FAKE-WIDE", "FaultAddress", 0, false, ctx);
            module.Read("FAKE-WIDE", "4", 0, false, ctx);
            Assert.That(ContainsLine(ctx.Sink.Lines, "FaultAddress = 0x89ABCDEF"), Is.True);
            Assert.That(ContainsLine(ctx.Sink.Lines, ".4 = 0x89ABCDEF"), Is.True, "by number");
        }

        [Test]
        public void A_register_that_cannot_be_read_now_shows_its_reason_and_the_dump_goes_on()
        {
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(new FakeWide()));
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();

            module.Read("FAKE-WIDE", "WideInterrupt", 0, false, ctx);
            Assert.That(ContainsLine(ctx.Sink.Lines, "nothing is plugged in"), Is.True);

            module.Dump("FAKE-WIDE", ctx);
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(2), "the bus window, then the registers behind it");
            Assert.That(ctx.Sink.Tables[0].Cell(0, 2), Is.EqualTo("0x00000000"));
            Assert.That(ctx.Sink.Tables[0].Cell(1, 2), Is.EqualTo("not known"));
            Assert.That(ctx.Sink.Tables[0].Cell(1, 3), Is.EqualTo("nothing is plugged in"));
            Assert.That(ctx.Sink.Tables[1].Cell(0, 3), Is.EqualTo("0x89ABCDEF"));
        }

        [Test]
        public void chip_ports_shows_the_width()
        {
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(new FakeWide()));
            new ChipBrowserCommandModule().Ports("FAKE-WIDE", ctx);
            Assert.That(ctx.Sink.Tables[0].Columns[5], Is.EqualTo("Width"));
            Assert.That(ctx.Sink.Tables[0].Cell(0, 5), Is.EqualTo("4"));
        }

        [Test]
        public void chip_list_includes_decorated_chip()
        {
            (ChipBrowserCommandModule module, AttachContext ctx, FakeCrtc chip) = NewSetup();

            module.List(showAll: true, ctx);

            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            ITableModel table = ctx.Sink.Tables[0];
            Assert.That(table.RowCount, Is.EqualTo(1));
            Assert.That(table.Columns, Contains.Item("Name"));
            _ = chip;
        }

        [Test]
        public void chip_info_renders_attribute_table()
        {
            (ChipBrowserCommandModule module, AttachContext ctx, FakeCrtc _) = NewSetup();

            module.Info("FAKE-CRTC", ctx);

            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            ITableModel table = ctx.Sink.Tables[0];
            // Rows: Name, PartNumber, Manufacturer, Year, Frequency (nominal),
            // Frequency (scheduler), Description, Channels, Has noise,
            // Has envelope, Address window, CLR type — 12 rows.
            Assert.That(table.RowCount, Is.EqualTo(12));
        }

        [Test]
        public void chip_ports_lists_registers_with_descriptions()
        {
            (ChipBrowserCommandModule module, AttachContext ctx, FakeCrtc _) = NewSetup();

            module.Ports("FAKE-CRTC", ctx);

            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            ITableModel table = ctx.Sink.Tables[0];
            // 3 entries in FakeCrtcRegister
            Assert.That(table.RowCount, Is.EqualTo(3));
        }

        [Test]
        public void chip_read_round_trips_through_register_name()
        {
            (ChipBrowserCommandModule module, AttachContext ctx, FakeCrtc chip) = NewSetup();

            chip.WritePort(chip.StartPort + 8, 0x21);   // VideoControl = 0x21

            module.Read("FAKE-CRTC", "VideoControl", 0, false, ctx);

            // Output line includes "0x21" and "[peek]" — default is debug-safe peek.
            Assert.That(ContainsLine(ctx.Sink.Lines, "0x21"), Is.True);
            Assert.That(ContainsLine(ctx.Sink.Lines, "[peek]"), Is.True);
        }

        [Test]
        public void chip_write_routes_to_chip_register()
        {
            (ChipBrowserCommandModule module, AttachContext ctx, FakeCrtc chip) = NewSetup();

            module.Write("FAKE-CRTC", "VideoControl", "0x21", ctx);

            Assert.That(chip.ReadPort(chip.StartPort + 8), Is.EqualTo((byte)0x21));
        }

        [Test]
        public void chip_decode_renders_bit_table()
        {
            (ChipBrowserCommandModule module, AttachContext ctx, FakeCrtc chip) = NewSetup();

            chip.WritePort(chip.StartPort + 8, 0x21);

            module.Decode("FAKE-CRTC", "VideoControl", 0, false, ctx);

            // A "value =" line plus a bit-table
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            ITableModel table = ctx.Sink.Tables[0];
            // VideoControlBits has DEN and CB → 2 rows.
            Assert.That(table.RowCount, Is.EqualTo(2));
        }

        [Test]
        public void chip_bits_lists_without_reading_chip()
        {
            (ChipBrowserCommandModule module, AttachContext ctx, FakeCrtc chip) = NewSetup();

            // chip.bits is metadata-only — always safe regardless of register
            // access type (including ReadHasSideEffects / WriteOnly).
            module.Bits("FAKE-CRTC", "Status", ctx);

            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            ITableModel table = ctx.Sink.Tables[0];
            Assert.That(table.RowCount, Is.EqualTo(1));   // VBlank only

            _ = chip;
        }

        [Test]
        public void chip_read_peeks_side_effecting_register_without_error_by_default()
        {
            (ChipBrowserCommandModule module, AttachContext ctx, FakeCrtc chip) = NewSetup();
            chip.WritePort(chip.StartPort + 10, 0x80);

            // Default (live: false) — calls PeekPort, no side effect, succeeds.
            module.Read("FAKE-CRTC", "Status", 0, false, ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty,
                "chip.read on a ReadHasSideEffects register must succeed via Peek by default — no error");
            Assert.That(ContainsLine(ctx.Sink.Lines, "0x80"), Is.True);
            Assert.That(ContainsLine(ctx.Sink.Lines, "[peek]"), Is.True);
        }

        [Test]
        public void chip_read_live_uses_side_effecting_read()
        {
            (ChipBrowserCommandModule module, AttachContext ctx, FakeCrtc chip) = NewSetup();
            chip.WritePort(chip.StartPort + 10, 0x80);

            module.Read("FAKE-CRTC", "Status", 0, true, ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(ContainsLine(ctx.Sink.Lines, "0x80"), Is.True);
            Assert.That(ContainsLine(ctx.Sink.Lines, "[live read]"), Is.True);
        }

        [Test]
        public void chip_dump_peeks_every_register_including_side_effecting()
        {
            (ChipBrowserCommandModule module, AttachContext ctx, FakeCrtc _) = NewSetup();

            module.Dump("FAKE-CRTC", ctx);

            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            ITableModel table = ctx.Sink.Tables[0];
            Assert.That(table.RowCount, Is.EqualTo(3));   // HTotal, VideoControl, Status (placeholder)
        }

        [Test]
        public void chip_read_honours_stride_and_baseoffset()
        {
            FakeStrided chip = new FakeStrided();
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(chip));
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();

            // RegC = index 2 → effective offset 0x40 + 2*2 = 0x44 → byte addr 0x200+0x44.
            chip.WriteByte(0x200 + 0x44, 0x5A);

            module.Read("FAKE-STRIDED", "RegC", 0, false, ctx);

            Assert.That(ContainsLine(ctx.Sink.Lines, "0x5A"), Is.True,
                "Stride/BaseOffset must resolve RegC to byte offset 0x44");
        }

        [Test]
        public void chip_list_omits_space_column_when_no_chip_has_a_space()
        {
            FakeCrtc chip = new FakeCrtc();
            ChipFakeAttachmentInfo info = new ChipFakeAttachmentInfo(chip);
            AttachContext ctx = new AttachContext(info);
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();

            module.List(showAll: true, ctx);

            ITableModel table = ctx.Sink.Tables[0];
            // Flat machine: 7 columns (#, Name, Part #, Manufacturer, Year,
            // Address window, Map?) — no Space column injected.
            Assert.That(table.Columns.Count, Is.EqualTo(7), "Flat machines must not introduce the Space column.");
            Assert.That(table.Columns, Has.No.Member("Space"));
        }

        [Test]
        public void chip_list_inserts_space_column_when_any_chip_has_a_space()
        {
            FakeCrtc chip = new FakeCrtc();
            ChipFakeAttachmentInfo info = new ChipFakeAttachmentInfo(chip);
            info.SpaceNames[chip] = "OBIO"; // simulate Refresh having tagged the chip
            AttachContext ctx = new AttachContext(info);
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();

            module.List(showAll: true, ctx);

            ITableModel table = ctx.Sink.Tables[0];
            // MMU machine: 8 columns including Space.
            Assert.That(table.Columns.Count, Is.EqualTo(8), "MMU machines must inject a Space column when at least one chip has a space name.");
            Assert.That(table.Columns, Has.Member("Space"));
            // The chip lands in row 0, column 5 (Space).
            Assert.That(table.Cell(0, 5), Is.EqualTo("OBIO"));
        }

        [Test]
        public void chip_ports_renders_strided_offsets()
        {
            FakeStrided chip = new FakeStrided();
            AttachContext ctx = new AttachContext(new ChipFakeAttachmentInfo(chip));
            ChipBrowserCommandModule module = new ChipBrowserCommandModule();

            module.Ports("FAKE-STRIDED", ctx);

            ITableModel table = ctx.Sink.Tables[0];
            Assert.That(table.RowCount, Is.EqualTo(3));
            // RegA/RegB/RegC render in order; the chip_read test proves the
            // effective offset math (BaseOffset + index*Stride).
            Assert.That(table.Cell(0, 1), Is.EqualTo("RegA"));
            Assert.That(table.Cell(2, 1), Is.EqualTo("RegC"));
            _ = chip;
        }

        // ─── helpers ────────────────────────────────────────────────────────

        private static (ChipBrowserCommandModule, AttachContext, FakeCrtc) NewSetup()
        {
            FakeCrtc chip = new FakeCrtc();
            ChipFakeAttachmentInfo info = new ChipFakeAttachmentInfo(chip);
            AttachContext ctx = new AttachContext(info);
            return (new ChipBrowserCommandModule(), ctx, chip);
        }

        private static bool ContainsLine(List<string> lines, string needle)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i] != null && lines[i].Contains(needle, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private sealed class AttachContext : ICommandContext
        {
            private readonly ChipFakeAttachmentInfo _info;
            public RecordingSink Sink { get; } = new RecordingSink();

            public AttachContext(ChipFakeAttachmentInfo info) { _info = info; }

            public object? Host => _info;
            public ICommandOutputSink Output => Sink;
            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();
            public IServiceProvider Services => new ServiceBag(_info);
            public bool IsOnMachineThread => true;
            public event ContextChanged? HostChanged;
            public void InvokeOnMachineThread(MachineThreadAction action) { action(); _ = HostChanged; }
        }

        private sealed class ServiceBag : IServiceProvider
        {
            private readonly IMachineAttachmentInfo _info;
            public ServiceBag(IMachineAttachmentInfo info) { _info = info; }
            public object? GetService(Type serviceType)
                => serviceType == typeof(IMachineAttachmentInfo) ? _info : null;
        }

        private sealed class ChipFakeAttachmentInfo : IMachineAttachmentInfo
        {
            private readonly List<object> _chips;
            private readonly Dictionary<string, object> _byName = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            public ChipFakeAttachmentInfo(params object[] chips)
            {
                _chips = new List<object>(chips);
                for (int i = 0; i < chips.Length; i++)
                {
                    ChipAttribute? a = (ChipAttribute?)Attribute.GetCustomAttribute(chips[i].GetType(), typeof(ChipAttribute));
                    if (a != null && !string.IsNullOrEmpty(a.Name)) _byName[a.Name] = chips[i];
                }
            }

            // Non-null so chip.list / chip.info don't early-return with the
            // "no machine attached" message. Tests want to exercise the
            // chip-rendering code path.
            public Type? MachineType => typeof(ChipFakeAttachmentInfo);
            public Type? CpuType => null;
            public string? MachineFamily => null;
            public IReadOnlyCollection<Type> ChipTypes => Array.Empty<Type>();
            public IReadOnlyCollection<Type> ChipInterfaces => Array.Empty<Type>();
            public IReadOnlyCollection<string> ChipPartNumbers => Array.Empty<string>();
            public IReadOnlyList<object> AllChips => _chips;

            public IReadOnlyList<T> GetChips<T>() where T : class
            {
                List<T> r = new List<T>();
                for (int i = 0; i < _chips.Count; i++) if (_chips[i] is T t) r.Add(t);
                return r;
            }
            public T? GetChip<T>() where T : class
            {
                for (int i = 0; i < _chips.Count; i++) if (_chips[i] is T t) return t;
                return null;
            }
            public object? FindChipByName(string chipName)
            {
                return _byName.TryGetValue(chipName, out object? c) ? c : null;
            }

            public double? GetScheduledFrequency(object chip) => null;

            // Mutable space map so tests can opt-in per-chip names without
            // a second fake class. Empty by default = flat-machine view.
            public Dictionary<object, string> SpaceNames { get; } = new();
            public string? GetChipSpaceName(object chip)
                => SpaceNames.TryGetValue(chip, out string? n) ? n : null;
        }
    }
}
