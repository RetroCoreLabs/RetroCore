//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Pins the shared chip-register decode that the Cli <c>chip.*</c> commands and the Avalonia
    /// chip inspector both rely on: the register list, stride and base offset arithmetic, bit
    /// decode, peek-versus-live reads, and the indirect (register-pointer) path.
    /// </summary>
    [TestFixture]
    public class ChipRegisterInspectionTests
    {
        [Chip(1_000_000, Name = "FAKE-CRTC", PartNumber = "MC6845-FAKE", Manufacturer = "TestCorp", Year = 1977, Description = "A fake CRTC")]
        [ChipRegisterMap(typeof(FakeCrtcRegister))]
        private sealed class FakeCrtc : IIODevice
        {
            private readonly byte[] _regs = new byte[16];

            /// <summary>How many times the side-effecting read ran.</summary>
            public int LiveReads;

            public string Name => "FAKE-CRTC";
            public string ChipType => "CRTC";
            public bool IsEnabled { get; set; } = true;
            public uint StartPort => 0x100;
            public uint EndPort => 0x10F;

            public byte ReadPort(uint port)
            {
                LiveReads++;
                return _regs[port - StartPort];
            }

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

            [System.ComponentModel.Description("Strobe — write only")]
            [ChipRegisterBits(null, Access = RegisterAccess.WriteOnly)]
            Strobe = 12,
        }

        [Flags]
        private enum VideoControlBits : byte
        {
            [System.ComponentModel.Description("Display enable")]
            DEN = 1 << 0,

            [System.ComponentModel.Description("Cursor mode (two bits)")]
            CursorMode = 0x60,

            [System.ComponentModel.Description("Interlace")]
            IL = 1 << 7,
        }

        [Flags]
        private enum StatusBits : byte
        {
            [System.ComponentModel.Description("Vertical blanking interrupt pending")]
            VBlank = 1 << 7,
        }

        [ChipRegisterMap(typeof(HiddenMembersRegister))]
        private sealed class FakeWithHiddenMembers
        {
        }

        private enum HiddenMembersRegister
        {
            [System.ComponentModel.Description("The only register")]
            [ChipRegisterBits(typeof(HiddenMembersBits), Access = RegisterAccess.ReadWrite)]
            Only = 0,

            [System.ComponentModel.Browsable(false)]
            NumberOfRegisters = 1,
        }

        [Flags]
        private enum HiddenMembersBits : byte
        {
            [System.ComponentModel.Browsable(false)]
            Volume0 = 1 << 0,

            [System.ComponentModel.Description("Volume")]
            Volume = 0x0F,
        }

        [Chip(0, Name = "FAKE-STRIDED")]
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
            RegA = 0,
            RegB = 1,
            RegC = 2,
        }

        [Chip(0, Name = "FAKE-SCC")]
        [ChipIndirectRegisterMap(typeof(FakeSccRegister), ChannelCount = 2)]
        private sealed class FakeScc : IIndirectRegisterFile
        {
            public byte PeekIndirectRegister(int channel, int registerIndex)
            {
                return (byte)(0x10 * (channel + 1) + registerIndex);
            }
        }

        private enum FakeSccRegister
        {
            [System.ComponentModel.Description("Read register 0")]
            RR0 = 0,
            [System.ComponentModel.Description("Read register 3")]
            RR3 = 3,
        }

        [Chip(0, Name = "FAKE-LETTERED")]
        [ChipIndirectRegisterMap(typeof(FakeSccRegister), ChannelCount = 2, ChannelNames = new[] { "channel A", "channel B" })]
        private sealed class FakeLettered : IIndirectRegisterFile
        {
            public byte PeekIndirectRegister(int channel, int registerIndex)
            {
                return 0;
            }
        }

        private sealed class Undecorated
        {
        }

        [Test]
        public void AMember_MarkedNotBrowsable_IsNotListed()
        {
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegistersOfType(typeof(FakeWithHiddenMembers));

            Assert.That(registers, Has.Length.EqualTo(1));
            Assert.That(registers[0].Name, Is.EqualTo(nameof(HiddenMembersRegister.Only)));

            ChipBitDecode[] bits = ChipRegisterInspection.DecodeBits(0x05, typeof(HiddenMembersBits));
            Assert.That(bits, Has.Length.EqualTo(1));
            Assert.That(bits[0].Name, Is.EqualTo(nameof(HiddenMembersBits.Volume)));
            Assert.That(bits[0].FieldValue, Is.EqualTo(5));
        }

        [Test]
        public void DescribeRegisters_ListsEveryEnumMemberInDeclarationOrder()
        {
            ChipRegisterDescriptor[] regs = ChipRegisterInspection.DescribeRegisters(new FakeCrtc());

            Assert.That(regs.Length, Is.EqualTo(4));
            Assert.That(regs[0].Name, Is.EqualTo("HTotal"));
            Assert.That(regs[0].Offset, Is.EqualTo(0UL));
            Assert.That(regs[0].Description, Is.EqualTo("Horizontal Total"));
            Assert.That(regs[0].Access, Is.EqualTo(RegisterAccess.Unspecified));
            Assert.That(regs[0].BitsEnum, Is.Null);
            Assert.That(regs[0].Bank, Is.Null, "a single-bank chip carries no bank label");

            Assert.That(regs[1].Name, Is.EqualTo("VideoControl"));
            Assert.That(regs[1].Offset, Is.EqualTo(8UL));
            Assert.That(regs[1].BitsEnum, Is.EqualTo(typeof(VideoControlBits)));
            Assert.That(regs[1].IsWritable, Is.True);

            Assert.That(regs[2].ReadHasSideEffects, Is.True);
            Assert.That(regs[3].IsReadable, Is.False, "Strobe is write-only");
            Assert.That(regs[3].IsWritable, Is.True);
        }

        [Test]
        public void DescribeRegisters_HonoursStrideAndBaseOffset()
        {
            ChipRegisterDescriptor[] regs = ChipRegisterInspection.DescribeRegisters(new FakeStrided());

            Assert.That(regs.Length, Is.EqualTo(3));
            Assert.That(regs[0].Offset, Is.EqualTo(0x40UL));
            Assert.That(regs[1].Offset, Is.EqualTo(0x42UL));
            Assert.That(regs[2].Offset, Is.EqualTo(0x44UL));
        }

        [Test]
        public void DescribeRegisters_IsEmptyForAnUndecoratedChip()
        {
            Assert.That(ChipRegisterInspection.DescribeRegisters(new Undecorated()), Is.Empty);
            Assert.That(ChipRegisterInspection.HasRegisterMap(new Undecorated()), Is.False);
            Assert.That(ChipRegisterInspection.DisplayName(new Undecorated()), Is.EqualTo("Undecorated"));
        }

        [Test]
        public void ReadRegister_PeeksByDefaultAndReadsLiveOnRequest()
        {
            FakeCrtc chip = new FakeCrtc();
            chip.WritePort(0x108, 0xA5);
            ChipRegisterDescriptor videoControl = ChipRegisterInspection.DescribeRegisters(chip)[1];

            ulong peeked = ChipRegisterInspection.ReadRegister(chip, videoControl, 0, live: false);
            Assert.That(peeked, Is.EqualTo(0xA5UL));
            // The PeekPort of the fake calls its ReadPort, so the fake counts one read here. What
            // matters is that the live read counts one MORE than the peek did.
            int afterPeek = chip.LiveReads;

            ulong live = ChipRegisterInspection.ReadRegister(chip, videoControl, 0, live: true);
            Assert.That(live, Is.EqualTo(0xA5UL));
            Assert.That(chip.LiveReads, Is.EqualTo(afterPeek + 1));
        }

        [Test]
        public void ReadRegister_WriteOnlyRegisterReadsAsZeroWithoutTouchingTheChip()
        {
            FakeCrtc chip = new FakeCrtc();
            chip.WritePort(0x10C, 0xFF);
            ChipRegisterDescriptor strobe = ChipRegisterInspection.DescribeRegisters(chip)[3];

            Assert.That(ChipRegisterInspection.ReadRegister(chip, strobe, 0, live: true), Is.EqualTo(0UL));
            Assert.That(chip.LiveReads, Is.EqualTo(0));
        }

        [Test]
        public void ReadRegister_StridedChipReadsTheRightByte()
        {
            FakeStrided chip = new FakeStrided();
            chip.WriteByte(0x242, 0x3C);
            ChipRegisterDescriptor regB = ChipRegisterInspection.DescribeRegisters(chip)[1];

            Assert.That(ChipRegisterInspection.ReadRegister(chip, regB, 0, live: false), Is.EqualTo(0x3CUL));
        }

        [Test]
        public void WriteByte_LandsAtTheRegisterOffset()
        {
            FakeCrtc chip = new FakeCrtc();
            Assert.That(ChipRegisterInspection.TryResolveOffset(chip, "videocontrol", out ulong offset, out ChipRegisterBitsAttribute? bits, out string label), Is.True);
            Assert.That(offset, Is.EqualTo(8UL));
            Assert.That(label, Is.EqualTo("VideoControl"), "the canonical name comes back, not the typed one");
            Assert.That(bits, Is.Not.Null);

            ChipRegisterInspection.WriteByte(chip, offset, 0x81);
            Assert.That(chip.ReadPort(0x108), Is.EqualTo(0x81));
        }

        [Test]
        public void TryResolveOffset_AcceptsRawNumbersInEveryRadix()
        {
            FakeCrtc chip = new FakeCrtc();
            Assert.That(ChipRegisterInspection.TryResolveOffset(chip, "0x0A", out ulong hex, out _, out _), Is.True);
            Assert.That(hex, Is.EqualTo(10UL));
            Assert.That(ChipRegisterInspection.TryResolveOffset(chip, "$0A", out ulong dollar, out _, out _), Is.True);
            Assert.That(dollar, Is.EqualTo(10UL));
            Assert.That(ChipRegisterInspection.TryResolveOffset(chip, "0b1010", out ulong bin, out _, out _), Is.True);
            Assert.That(bin, Is.EqualTo(10UL));
            Assert.That(ChipRegisterInspection.TryResolveOffset(chip, "0o12", out ulong oct, out _, out _), Is.True);
            Assert.That(oct, Is.EqualTo(10UL));
            Assert.That(ChipRegisterInspection.TryResolveOffset(chip, "10", out ulong dec, out _, out _), Is.True);
            Assert.That(dec, Is.EqualTo(10UL));
            Assert.That(ChipRegisterInspection.TryResolveOffset(chip, "nonsense", out _, out _, out _), Is.False);
        }

        [Test]
        public void DecodeBits_ReportsSingleBitsAndMultiBitFields()
        {
            // DEN set, CursorMode = 0b10 (bits 6:5 → 0x40), IL clear.
            ChipBitDecode[] bits = ChipRegisterInspection.DecodeBits(0x41, typeof(VideoControlBits));

            Assert.That(bits.Length, Is.EqualTo(3));

            Assert.That(bits[0].Name, Is.EqualTo("DEN"));
            Assert.That(bits[0].BitIndex, Is.EqualTo(0));
            Assert.That(bits[0].IsSet, Is.True);
            Assert.That(bits[0].FieldValue, Is.EqualTo(1UL));
            Assert.That(bits[0].Description, Is.EqualTo("Display enable"));

            Assert.That(bits[1].Name, Is.EqualTo("CursorMode"));
            Assert.That(bits[1].BitIndex, Is.EqualTo(-1), "a two-bit field has no single bit index");
            Assert.That(bits[1].Mask, Is.EqualTo(0x60UL));
            Assert.That(bits[1].FieldValue, Is.EqualTo(2UL), "0x40 under mask 0x60 shifted down by 5 is 2");

            Assert.That(bits[2].Name, Is.EqualTo("IL"));
            Assert.That(bits[2].BitIndex, Is.EqualTo(7));
            Assert.That(bits[2].IsSet, Is.False);
        }

        [Test]
        public void IndirectChip_DescribesLogicalRegistersAndReadsPerChannel()
        {
            FakeScc chip = new FakeScc();
            ChipRegisterDescriptor[] regs = ChipRegisterInspection.DescribeRegisters(chip);

            Assert.That(regs.Length, Is.EqualTo(2));
            Assert.That(regs[0].IsIndirect, Is.True);
            Assert.That(regs[0].ChannelCount, Is.EqualTo(2));
            Assert.That(regs[0].IsWritable, Is.False, "tooling never writes a register-pointer chip by index");
            Assert.That(regs[1].Index, Is.EqualTo(3));

            Assert.That(ChipRegisterInspection.ReadRegister(chip, regs[1], 0, live: true), Is.EqualTo(0x13UL));
            Assert.That(ChipRegisterInspection.ReadRegister(chip, regs[1], 1, live: false), Is.EqualTo(0x23UL));
            Assert.That(ChipRegisterInspection.ReadRegister(chip, regs[1], 2, live: false), Is.EqualTo(0UL), "a channel the chip does not have reads as 0");
        }

        [Test]
        public void IndirectChip_WithChannelNames_LabelsEachChannelByItsName()
        {
            ChipRegisterDescriptor[] regs = ChipRegisterInspection.DescribeRegisters(new FakeLettered());

            Assert.That(regs[0].ChannelNames, Is.EqualTo(new[] { "channel A", "channel B" }));
            Assert.That(regs[0].ChannelLabel(0), Is.EqualTo("channel A"));
            Assert.That(regs[0].ChannelLabel(1), Is.EqualTo("channel B"));
            Assert.That(regs[0].ChannelLabel(2), Is.EqualTo("ch2"), "a channel past the names keeps its number");
            Assert.That(ChipRegisterInspection.GetIndirectMap(new FakeLettered())!.ChannelLabel(1), Is.EqualTo("channel B"));
        }

        [Test]
        public void IndirectChip_WithoutChannelNames_LabelsEachChannelByItsNumber()
        {
            ChipRegisterDescriptor[] regs = ChipRegisterInspection.DescribeRegisters(new FakeScc());

            Assert.That(regs[0].ChannelNames, Is.Null);
            Assert.That(regs[0].ChannelLabel(0), Is.EqualTo("ch0"));
            Assert.That(regs[0].ChannelLabel(1), Is.EqualTo("ch1"));
            Assert.That(ChipRegisterInspection.GetIndirectMap(new FakeScc())!.ChannelLabel(1), Is.EqualTo("ch1"));
        }

        [Test]
        public void TryGetAddressWindow_ReportsPortsAndAddresses()
        {
            Assert.That(ChipRegisterInspection.TryGetAddressWindow(new FakeCrtc(), out uint s1, out uint e1), Is.True);
            Assert.That(s1, Is.EqualTo(0x100U));
            Assert.That(e1, Is.EqualTo(0x10FU));

            Assert.That(ChipRegisterInspection.TryGetAddressWindow(new FakeStrided(), out uint s2, out uint e2), Is.True);
            Assert.That(s2, Is.EqualTo(0x200U));
            Assert.That(e2, Is.EqualTo(0x27FU));

            Assert.That(ChipRegisterInspection.TryGetAddressWindow(new FakeScc(), out _, out _), Is.False);
        }

        [Test]
        public void BitIndexOf_SingleBitOnly()
        {
            Assert.That(ChipRegisterInspection.BitIndexOf(0x80), Is.EqualTo(7));
            Assert.That(ChipRegisterInspection.BitIndexOf(0x01), Is.EqualTo(0));
            Assert.That(ChipRegisterInspection.BitIndexOf(0x60), Is.EqualTo(-1));
            Assert.That(ChipRegisterInspection.BitIndexOf(0), Is.EqualTo(-1));
        }
    }
}
