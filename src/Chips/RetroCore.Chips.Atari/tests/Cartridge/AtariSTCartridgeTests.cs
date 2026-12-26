//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Atari.Cartridge;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.Cartridge
{
    /// <summary>
    /// Tests for the Atari ST cartridge window ($FA0000-$FBFFFF): the empty
    /// window reads 0xFF, an inserted image is served from the base with a
    /// 0xFF tail, writes are ignored (ROM), and reset does not eject.
    /// </summary>
    [TestFixture]
    public class AtariSTCartridgeTests
    {
        private const uint Start = 0xFA0000;
        private const uint Length = 0x20000;   // 128 KB

        private AtariSTCartridge _cart = null!;

        [SetUp]
        public void SetUp()
        {
            _cart = new AtariSTCartridge(Start, Length, "TestCart");
            _cart.Reset();
        }

        [Test]
        public void Window_Covers128KB()
        {
            Assert.That(_cart.StartAddress, Is.EqualTo(0xFA0000u));
            Assert.That(_cart.EndAddress, Is.EqualTo(0xFBFFFFu));
            Assert.That(_cart.Size, Is.EqualTo(0x20000u));
        }

        [Test]
        public void Empty_ReadsOpenBus()
        {
            Assert.That(_cart.IsInserted, Is.False);
            Assert.That(_cart.ReadByte(0xFA0000), Is.EqualTo((byte)0xFF));
            Assert.That(_cart.ReadByte(0xFB0000), Is.EqualTo((byte)0xFF));
            Assert.That(_cart.ReadByte(0xFBFFFF), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Inserted_ServesImageThenOpenBusTail()
        {
            byte[] image = { 0x12, 0x34, 0x56, 0x78 };
            _cart.InsertCartridge(image);
            Assert.That(_cart.IsInserted, Is.True);
            Assert.That(_cart.ReadByte(0xFA0000), Is.EqualTo((byte)0x12));
            Assert.That(_cart.ReadByte(0xFA0003), Is.EqualTo((byte)0x78));
            // Past the 4-byte image → open bus.
            Assert.That(_cart.ReadByte(0xFA0004), Is.EqualTo((byte)0xFF));
            Assert.That(_cart.ReadByte(0xFBFFFF), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Writes_AreIgnored()
        {
            byte[] image = { 0xAA };
            _cart.InsertCartridge(image);
            _cart.WriteByte(0xFA0000, 0x55);
            Assert.That(_cart.ReadByte(0xFA0000), Is.EqualTo((byte)0xAA), "cartridge ROM is read-only");
        }

        [Test]
        public void Reset_DoesNotEject()
        {
            _cart.InsertCartridge(new byte[] { 0x01 });
            _cart.Reset();
            Assert.That(_cart.IsInserted, Is.True, "a warm reset must not eject the cartridge");
        }

        [Test]
        public void Remove_RevertsToOpenBus()
        {
            _cart.InsertCartridge(new byte[] { 0x01 });
            _cart.RemoveCartridge();
            Assert.That(_cart.IsInserted, Is.False);
            Assert.That(_cart.ReadByte(0xFA0000), Is.EqualTo((byte)0xFF));
        }
    }
}
