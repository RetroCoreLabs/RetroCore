//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Registers of two and four bytes: their value in both byte orders, that a peek makes no real read, that a write is
    /// one access of the register's width, and the maps only some objects of a class have.
    /// </summary>
    [TestFixture]
    public class ChipRegisterWidthTests
    {
        private abstract class FakeBytes : IMemoryDevice
        {
            /// <summary>Every call that reached the chip, in order.</summary>
            public readonly List<string> Calls = new List<string>();

            public readonly byte[] Bytes = new byte[] { 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88 };

            public string Name => "FAKE-WIDE";
            public string ChipType => "WIDE";
            public bool IsEnabled { get; set; } = true;
            public uint StartAddress => 0x1000;
            public uint EndAddress => 0x1007;
            public uint Size => 8;
            public ushort MemoryType { get; set; }
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public void Reset() { }

            public byte ReadByte(uint address)
            {
                Calls.Add("ReadByte");
                return Bytes[address - StartAddress];
            }

            public virtual byte PeekByte(uint address) => Bytes[address - StartAddress];

            public void WriteByte(uint address, byte value) => Calls.Add("WriteByte " + (address - StartAddress).ToString("X") + "=" + value.ToString("X2"));
            public void Write16(uint address, ushort value, bool bigEndian) => Calls.Add("Write16 " + (address - StartAddress).ToString("X") + "=" + value.ToString("X4") + (bigEndian ? " big" : " little"));
            public void Write32(uint address, uint value, bool bigEndian) => Calls.Add("Write32 " + (address - StartAddress).ToString("X") + "=" + value.ToString("X8") + (bigEndian ? " big" : " little"));
        }

        private enum WideRegister
        {
            [System.ComponentModel.Description("Four bytes")]
            Whole = 0,

            [System.ComponentModel.Description("Two bytes")]
            [ChipRegisterWidth(2)]
            Half = 4,

            [System.ComponentModel.Description("One byte")]
            [ChipRegisterWidth(1)]
            Quarter = 6,

            [System.ComponentModel.Description("Read only")]
            [ChipRegisterWidth(1)]
            [ChipRegisterBits(null, Access = RegisterAccess.ReadOnly)]
            Fixed = 7,
        }

        [ChipRegisterMap(typeof(WideRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
        private sealed class BigChip : FakeBytes
        {
        }

        [ChipRegisterMap(typeof(WideRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.LittleEndian)]
        private sealed class LittleChip : FakeBytes
        {
        }

        [ChipRegisterMap(typeof(WideRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
        private sealed class WordBusBig : FakeBytes, IWordBusDevice
        {
        }

        [ChipRegisterMap(typeof(WideRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.LittleEndian)]
        private sealed class WordBusLittle : FakeBytes, IWordBusDevice
        {
        }

        [ChipRegisterMap(typeof(WideRegister), RegisterWidthBytes = 4)]
        private sealed class NoByteOrder : FakeBytes
        {
        }

        [ChipRegisterMap(typeof(WideRegister), RegisterWidthBytes = 3, ByteOrder = RegisterByteOrder.BigEndian)]
        private sealed class ThreeBytes : FakeBytes
        {
        }

        [ChipRegisterMap(typeof(WideRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
        private sealed class OwnPeek32 : FakeBytes, IMemoryDevice
        {
            public override byte PeekByte(uint address) => throw new InvalidOperationException("the chip has a 32-bit peek of its own");

            uint IMemoryDevice.Peek32(uint address, bool bigEndian)
            {
                Calls.Add("Peek32 " + (address - StartAddress).ToString("X"));
                return 0xCAFEBABE;
            }
        }

        [ChipRegisterMap(typeof(WideRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.LittleEndian)]
        private sealed class PortChip : IIODevice
        {
            public readonly List<string> Writes = new List<string>();

            public string Name => "FAKE-PORTS";
            public string ChipType => "PORTS";
            public bool IsEnabled { get; set; } = true;
            public uint StartPort => 0x40;
            public uint EndPort => 0x47;
            public byte ReadPort(uint port) => (byte)(0x11 * (port - StartPort + 1));

            public byte PeekPort(uint port) => ReadPort(port);
            public void WritePort(uint port, byte value) => Writes.Add((port - StartPort).ToString("X") + "=" + value.ToString("X2"));
            public bool IsMappedPort(uint port) => port >= StartPort && port <= EndPort;
            public void Reset() { }
        }

        private enum InnerRegister
        {
            [System.ComponentModel.Description("Four bytes")]
            Control = 1,

            [System.ComponentModel.Description("Two bytes")]
            [ChipRegisterWidth(2)]
            Context = 2,
        }

        [ChipIndirectRegisterMap(typeof(InnerRegister), RegisterWidthBytes = 4)]
        private sealed class InnerChip : IIndirectRegisterFile
        {
            public byte PeekIndirectRegister(int channel, int registerIndex) => 0x01;
            public ushort PeekIndirectRegister16(int channel, int registerIndex) => 0x4567;
            public uint PeekIndirectRegister32(int channel, int registerIndex) => 0x89ABCDEF;
        }

        private enum RegionA
        {
            [System.ComponentModel.Description("Only on the first board")]
            OnlyA = 0,
        }

        private enum RegionB
        {
            [System.ComponentModel.Description("Only on the second board")]
            OnlyB = 1,
        }

        private enum RegionC
        {
            [System.ComponentModel.Description("Behind the third board")]
            OnlyC = 1,
        }

        [ChipRegisterMap(typeof(RegionA), RegionName = "A")]
        [ChipRegisterMap(typeof(RegionB), RegionName = "B")]
        [ChipIndirectRegisterMap(typeof(RegionC), RegionName = "C")]
        private sealed class TwoBoards : FakeBytes, IRegisterRegionFilter, IIndirectRegisterFile
        {
            private readonly string? _present;

            public TwoBoards(string? present)
            {
                _present = present;
            }

            public bool HasRegisterRegion(string? regionName) => regionName == _present;
            public byte PeekIndirectRegister(int channel, int registerIndex) => 0;
        }

        private enum ThrowingRegister
        {
            [System.ComponentModel.Description("Known")]
            First = 0,

            [System.ComponentModel.Description("Not known before the first write")]
            Middle = 1,

            [System.ComponentModel.Description("Known")]
            Last = 2,
        }

        [ChipRegisterMap(typeof(ThrowingRegister))]
        private sealed class PartlyKnown : FakeBytes
        {
            public override byte PeekByte(uint address)
            {
                if (address == StartAddress + 1) throw new NotSupportedException("no document gives its value after a reset");
                return base.PeekByte(address);
            }
        }

        private static ChipRegisterDescriptor Register(object chip, string name)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, name, out ChipRegisterDescriptor? found), Is.True, name);
            return found!;
        }

        private static ulong Peek(object chip, string name)
        {
            return ChipRegisterInspection.ReadRegister(chip, Register(chip, name), 0, live: false);
        }

        [Test]
        public void A_wide_register_is_put_together_in_the_byte_order_of_its_map()
        {
            Assert.That(Peek(new BigChip(), "Whole"), Is.EqualTo(0x11223344UL));
            Assert.That(Peek(new LittleChip(), "Whole"), Is.EqualTo(0x44332211UL));
            Assert.That(Peek(new PortChip(), "Whole"), Is.EqualTo(0x44332211UL), "a port chip, byte by byte");
        }

        [Test]
        public void A_register_with_its_own_width_gets_it()
        {
            BigChip big = new BigChip();
            Assert.That(Register(big, "Whole").WidthBytes, Is.EqualTo(4));
            Assert.That(Register(big, "Half").WidthBytes, Is.EqualTo(2));
            Assert.That(Register(big, "Quarter").WidthBytes, Is.EqualTo(1));
            Assert.That(Peek(big, "Half"), Is.EqualTo(0x5566UL));
            Assert.That(Peek(big, "Quarter"), Is.EqualTo(0x77UL));
            Assert.That(Peek(new LittleChip(), "Half"), Is.EqualTo(0x6655UL));
        }

        [Test]
        public void A_peek_makes_no_real_read()
        {
            BigChip chip = new BigChip();
            Peek(chip, "Whole");
            Peek(chip, "Half");
            Peek(chip, "Quarter");
            Assert.That(chip.Calls, Is.Empty);

            Assert.That(ChipRegisterInspection.ReadRegister(chip, Register(chip, "Whole"), 0, live: true), Is.EqualTo(0x11223344UL));
            Assert.That(chip.Calls, Is.Not.Empty, "a live read does reach the chip");
        }

        [Test]
        public void A_chip_with_its_own_32_bit_peek_gets_one_call()
        {
            OwnPeek32 chip = new OwnPeek32();
            Assert.That(Peek(chip, "Whole"), Is.EqualTo(0xCAFEBABEUL));
            Assert.That(chip.Calls, Is.EqualTo(new[] { "Peek32 0" }));
        }

        [Test]
        public void A_write_of_a_wide_register_is_one_write()
        {
            BigChip big = new BigChip();
            ChipRegisterInspection.WriteRegister(big, Register(big, "Whole"), 0xDEADBEEF);
            ChipRegisterInspection.WriteRegister(big, Register(big, "Half"), 0x1234);
            ChipRegisterInspection.WriteRegister(big, Register(big, "Quarter"), 0x56);
            Assert.That(big.Calls, Is.EqualTo(new[] { "Write32 0=DEADBEEF big", "Write16 4=1234 big", "WriteByte 6=56" }));
        }

        [Test]
        public void A_long_on_a_word_bus_is_two_words_lower_address_first()
        {
            WordBusBig big = new WordBusBig();
            ChipRegisterInspection.WriteRegister(big, Register(big, "Whole"), 0xDEADBEEF);
            Assert.That(big.Calls, Is.EqualTo(new[] { "Write16 0=DEAD big", "Write16 2=BEEF big" }));

            WordBusLittle little = new WordBusLittle();
            ChipRegisterInspection.WriteRegister(little, Register(little, "Whole"), 0xDEADBEEF);
            Assert.That(little.Calls, Is.EqualTo(new[] { "Write16 0=BEEF little", "Write16 2=DEAD little" }));

            Assert.That(ChipRegisterInspection.ReadRegister(big, Register(big, "Whole"), 0, live: true), Is.EqualTo(0x11223344UL));
            Assert.That(ChipRegisterInspection.ReadRegister(little, Register(little, "Whole"), 0, live: true), Is.EqualTo(0x44332211UL));
        }

        [Test]
        public void A_port_chip_gets_the_bytes_in_rising_order()
        {
            PortChip chip = new PortChip();
            ChipRegisterInspection.WriteRegister(chip, Register(chip, "Whole"), 0xDEADBEEF);
            Assert.That(chip.Writes, Is.EqualTo(new[] { "0=EF", "1=BE", "2=AD", "3=DE" }));
        }

        [Test]
        public void A_write_that_cannot_be_done_is_refused()
        {
            BigChip chip = new BigChip();
            Assert.Throws<InvalidOperationException>(() => ChipRegisterInspection.WriteRegister(chip, Register(chip, "Fixed"), 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => ChipRegisterInspection.WriteRegister(chip, Register(chip, "Half"), 0x10000));
            Assert.That(chip.Calls, Is.Empty);
        }

        [Test]
        public void A_wide_map_without_a_byte_order_or_with_a_wrong_width_is_an_error()
        {
            Assert.That(() => ChipRegisterInspection.DescribeRegisters(new NoByteOrder()),
                Throws.InvalidOperationException.With.Message.Contains("Whole").And.Message.Contains("ByteOrder"));
            Assert.That(() => ChipRegisterInspection.DescribeRegisters(new ThreeBytes()), Throws.InvalidOperationException);
            Assert.Throws<ArgumentOutOfRangeException>(() => new ChipRegisterWidthAttribute(3));
        }

        [Test]
        public void An_indirect_register_of_32_bits_is_read_whole()
        {
            InnerChip chip = new InnerChip();
            Assert.That(Peek(chip, "Control"), Is.EqualTo(0x89ABCDEFUL));
            Assert.That(Peek(chip, "Context"), Is.EqualTo(0x4567UL), "its own width beats that of the map");
        }

        [Test]
        public void Only_the_regions_an_object_has_are_shown()
        {
            TwoBoards b = new TwoBoards("B");
            ChipRegisterDescriptor[] regs = ChipRegisterInspection.DescribeRegisters(b);
            Assert.That(regs.Length, Is.EqualTo(1));
            Assert.That(regs[0].Name, Is.EqualTo("OnlyB"));
            Assert.That(ChipRegisterInspection.TryResolveRegister(b, "OnlyA", out _), Is.False);
            Assert.That(ChipRegisterInspection.TryResolveOffset(b, "OnlyA", out _, out _, out _), Is.False);

            Assert.That(ChipRegisterInspection.DescribeRegisters(new TwoBoards("C"))[0].Name, Is.EqualTo("OnlyC"));
            Assert.That(ChipRegisterInspection.HasRegisterMap(new TwoBoards("none")), Is.False);
            Assert.That(ChipRegisterInspection.DescribeRegistersOfType(typeof(TwoBoards)).Length, Is.EqualTo(3), "a list made from the class shows all");
        }

        [Test]
        public void A_register_that_cannot_be_read_now_gives_its_reason_and_the_others_go_on()
        {
            PartlyKnown chip = new PartlyKnown();
            ChipRegisterDescriptor[] regs = ChipRegisterInspection.DescribeRegisters(chip);

            Assert.That(ChipRegisterInspection.TryReadRegister(chip, regs[0], 0, false, out ulong first, out string? none), Is.True);
            Assert.That(first, Is.EqualTo(0x11UL));
            Assert.That(none, Is.Null);

            Assert.That(ChipRegisterInspection.TryReadRegister(chip, regs[1], 0, false, out _, out string? reason), Is.False);
            Assert.That(reason, Is.EqualTo("no document gives its value after a reset"));

            Assert.That(ChipRegisterInspection.TryReadRegister(chip, regs[2], 0, false, out ulong last, out _), Is.True);
            Assert.That(last, Is.EqualTo(0x33UL));
        }

        [Test]
        public void Another_exception_is_a_fault_and_passes_through()
        {
            OwnPeek32 chip = new OwnPeek32();
            Assert.Throws<InvalidOperationException>(() => ChipRegisterInspection.TryReadRegister(chip, Register(chip, "Quarter"), 0, false, out _, out _));
        }
    }
}
