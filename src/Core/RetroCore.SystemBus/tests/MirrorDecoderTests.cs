//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Verifies <see cref="MirrorDecoder"/> reproduces MAME's
    /// <c>map(...).mirror(mask)</c> semantics: a device answers at every alias
    /// implied by the mirror mask, and each access is folded back into the
    /// inner device's canonical register window.
    /// </summary>
    [TestFixture]
    public class MirrorDecoderTests
    {
        // Canonical Mac IIci VIA1 window + MAME's I/O mirror mask.
        private const uint InnerStart = 0x50F00000u;
        private const uint InnerEnd = 0x50F01FFFu;
        private const uint Mirror = 0x00F00000u;

        [Test]
        public void IsMappedAddress_True_For_Canonical_And_All_Mirror_Aliases()
        {
            MirrorDecoder d = new MirrorDecoder(new AddressEchoDevice(InnerStart, InnerEnd), Mirror);

            // Canonical 0x50F window plus the bare 0x500, the mid 0x50A, and 0x501.
            Assert.That(d.IsMappedAddress(0x50F00204u), Is.True, "canonical 0x50F alias");
            Assert.That(d.IsMappedAddress(0x50000204u), Is.True, "bare 0x500 alias (the USP value's region)");
            Assert.That(d.IsMappedAddress(0x50A00204u), Is.True, "0x50A alias");
            Assert.That(d.IsMappedAddress(0x50100000u), Is.True, "0x501 alias, window start");
        }

        [Test]
        public void IsMappedAddress_False_Outside_The_Mirrored_Window()
        {
            MirrorDecoder d = new MirrorDecoder(new AddressEchoDevice(InnerStart, InnerEnd), Mirror);

            // +0x2000 is past the 0x2000-byte window in every alias.
            Assert.That(d.IsMappedAddress(0x50F02000u), Is.False, "past the window in the canonical alias");
            Assert.That(d.IsMappedAddress(0x50002000u), Is.False, "past the window in the bare alias");
            // Bit 24 is outside the mirror mask, so 0x51.. is NOT an alias.
            Assert.That(d.IsMappedAddress(0x51000204u), Is.False, "bit 24 is not part of the mirror mask");
        }

        [Test]
        public void Read_Folds_Every_Alias_Back_To_The_Canonical_Register()
        {
            AddressEchoDevice inner = new AddressEchoDevice(InnerStart, InnerEnd);
            MirrorDecoder d = new MirrorDecoder(inner, Mirror);

            d.ReadByte(0x50000204u);
            Assert.That(inner.LastReadAddress, Is.EqualTo(0x50F00204u), "bare 0x500 read reaches the 0x50F register");

            d.ReadByte(0x50A00204u);
            Assert.That(inner.LastReadAddress, Is.EqualTo(0x50F00204u), "0x50A read reaches the same 0x50F register");

            d.ReadByte(0x50F00204u);
            Assert.That(inner.LastReadAddress, Is.EqualTo(0x50F00204u), "canonical read is unchanged");
        }

        [Test]
        public void Write_Folds_Alias_Back_To_The_Canonical_Register()
        {
            AddressEchoDevice inner = new AddressEchoDevice(InnerStart, InnerEnd);
            MirrorDecoder d = new MirrorDecoder(inner, Mirror);

            d.WriteByte(0x50000200u, 0x42);
            Assert.That(inner.LastWriteAddress, Is.EqualTo(0x50F00200u));
            Assert.That(inner.LastWriteValue, Is.EqualTo((byte)0x42));
        }

        [Test]
        public void Span_Covers_Lowest_Through_Highest_Mirror_Copy()
        {
            MirrorDecoder d = new MirrorDecoder(new AddressEchoDevice(InnerStart, InnerEnd), Mirror);

            Assert.That(d.StartAddress, Is.EqualTo(0x50000000u), "lowest mirror copy start");
            Assert.That(d.EndAddress, Is.EqualTo(0x50F01FFFu), "highest mirror copy end");
        }

        // Inner device that records the exact (canonical) address it was handed,
        // so the de-mirror folding can be asserted.
        private sealed class AddressEchoDevice : IMemoryDevice
        {
            public uint StartAddress { get; }
            public uint EndAddress { get; }
            public uint Size => EndAddress - StartAddress + 1;
            public string Name => "Echo";
            public string ChipType => "Echo";
            public bool IsEnabled { get; set; } = true;
            public ushort MemoryType { get; set; }
            public uint LastReadAddress = 0xFFFFFFFFu;
            public uint LastWriteAddress = 0xFFFFFFFFu;
            public byte LastWriteValue;

            public AddressEchoDevice(uint start, uint end)
            {
                StartAddress = start;
                EndAddress = end;
            }

            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

            public byte ReadByte(uint address)
            {
                LastReadAddress = address;
                return (byte)(address & 0xFF);
            }

            public byte PeekByte(uint address) => (byte)(address & 0xFF);

            public void WriteByte(uint address, byte value)
            {
                LastWriteAddress = address;
                LastWriteValue = value;
            }

            public void Reset()
            {
                LastReadAddress = 0xFFFFFFFFu;
                LastWriteAddress = 0xFFFFFFFFu;
                LastWriteValue = 0;
            }
        }
    }
}
