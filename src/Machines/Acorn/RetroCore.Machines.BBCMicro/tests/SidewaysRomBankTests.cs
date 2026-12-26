//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Tests for the sideways-ROM window ($8000-$BFFF): bank switching via ROMSEL,
    /// empty-socket open-bus reads, dropped writes, and image-size validation.
    /// </summary>
    [TestFixture]
    public class SidewaysRomBankTests
    {
        private SidewaysRomBank _rom = null!;

        [SetUp]
        public void SetUp()
        {
            _rom = new SidewaysRomBank();
        }

        /// <summary>Build a 16 KB image whose every byte is <paramref name="fill"/>.</summary>
        private static byte[] FilledBank(byte fill)
        {
            byte[] b = new byte[SidewaysRomBank.BankSize];
            for (int i = 0; i < b.Length; i++) b[i] = fill;
            return b;
        }

        [Test]
        public void Geometry_Covers8000To_BFFF()
        {
            Assert.That(_rom.StartAddress, Is.EqualTo(0x8000u));
            Assert.That(_rom.EndAddress, Is.EqualTo(0xBFFFu));
            Assert.That(_rom.Size, Is.EqualTo(0x4000u));
            Assert.That(_rom.IsMappedAddress(0x8000), Is.True);
            Assert.That(_rom.IsMappedAddress(0xBFFF), Is.True);
            Assert.That(_rom.IsMappedAddress(0xC000), Is.False);
        }

        [Test]
        public void EmptySocket_ReadsOpenBus0xFF()
        {
            Assert.That(_rom.IsSlotOccupied(0), Is.False);
            Assert.That(_rom.ReadByte(0x8000), Is.EqualTo(0xFF));
            Assert.That(_rom.ReadByte(0xBFFF), Is.EqualTo(0xFF));
        }

        [Test]
        public void RomSel_SwitchesActiveBank()
        {
            _rom.LoadBank(0, FilledBank(0xAA));
            _rom.LoadBank(1, FilledBank(0x55));

            _rom.SetActiveBank(0);
            Assert.That(_rom.ReadByte(0x8000), Is.EqualTo(0xAA));

            _rom.SetActiveBank(1);
            Assert.That(_rom.ReadByte(0x8000), Is.EqualTo(0x55));
            Assert.That(_rom.ActiveBank, Is.EqualTo(1));
        }

        [Test]
        public void SetActiveBank_MasksToLow4Bits()
        {
            _rom.LoadBank(3, FilledBank(0x33));
            _rom.SetActiveBank(0xF3);                 // high nibble ignored
            Assert.That(_rom.ActiveBank, Is.EqualTo(3));
            Assert.That(_rom.ReadByte(0x9000), Is.EqualTo(0x33));
        }

        [Test]
        public void Read_IndexesWithinTheSelectedBank()
        {
            byte[] image = new byte[SidewaysRomBank.BankSize];
            image[0x0000] = 0x10;
            image[0x2000] = 0x20;
            image[0x3FFF] = 0x30;
            _rom.LoadBank(5, image);
            _rom.SetActiveBank(5);

            Assert.That(_rom.ReadByte(0x8000), Is.EqualTo(0x10));
            Assert.That(_rom.ReadByte(0xA000), Is.EqualTo(0x20));
            Assert.That(_rom.ReadByte(0xBFFF), Is.EqualTo(0x30));
        }

        [Test]
        public void Writes_AreDropped_RomIsReadOnly()
        {
            _rom.LoadBank(0, FilledBank(0xAA));
            _rom.SetActiveBank(0);
            _rom.WriteByte(0x8000, 0x00);
            Assert.That(_rom.ReadByte(0x8000), Is.EqualTo(0xAA));
        }

        [Test]
        public void LoadBank_RejectsBadSlotAndSize()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _rom.LoadBank(-1, FilledBank(0)));
            Assert.Throws<ArgumentOutOfRangeException>(() => _rom.LoadBank(16, FilledBank(0)));
            Assert.Throws<ArgumentException>(() => _rom.LoadBank(0, new byte[100]));   // not 16 KB
        }

        [Test]
        public void LoadBank_NullClearsSocket()
        {
            _rom.LoadBank(2, FilledBank(0xCC));
            Assert.That(_rom.IsSlotOccupied(2), Is.True);
            _rom.LoadBank(2, null);
            Assert.That(_rom.IsSlotOccupied(2), Is.False);
            _rom.SetActiveBank(2);
            Assert.That(_rom.ReadByte(0x8000), Is.EqualTo(0xFF));
        }

        [Test]
        public void Reset_SelectsBankZero()
        {
            _rom.SetActiveBank(7);
            _rom.Reset();
            Assert.That(_rom.ActiveBank, Is.EqualTo(0));
        }

        // ── Sideways RAM (B+ 128K / Master) ──────────────────────────────────────

        [Test]
        public void MarkBankAsRam_MakesTheBankWritable_AndRoundTrips()
        {
            _rom.MarkBankAsRam(0);
            Assert.That(_rom.IsSlotRam(0), Is.True);
            Assert.That(_rom.IsSlotOccupied(0), Is.True);

            _rom.SetActiveBank(0);
            _rom.WriteByte(0x8000, 0x42);
            _rom.WriteByte(0xBFFF, 0x99);
            Assert.That(_rom.ReadByte(0x8000), Is.EqualTo(0x42));
            Assert.That(_rom.ReadByte(0xBFFF), Is.EqualTo(0x99));
        }

        [Test]
        public void RamWrite_OnlyAffectsTheSelectedRamBank()
        {
            _rom.MarkBankAsRam(0);
            _rom.MarkBankAsRam(1);

            _rom.SetActiveBank(0);
            _rom.WriteByte(0x8000, 0x11);
            _rom.SetActiveBank(1);
            _rom.WriteByte(0x8000, 0x22);

            // Each bank kept its own value (writes did not bleed across banks).
            _rom.SetActiveBank(0);
            Assert.That(_rom.ReadByte(0x8000), Is.EqualTo(0x11));
            _rom.SetActiveBank(1);
            Assert.That(_rom.ReadByte(0x8000), Is.EqualTo(0x22));
        }

        [Test]
        public void LoadBank_OverArmBank_RevertsItToReadOnlyRom()
        {
            _rom.MarkBankAsRam(2);
            Assert.That(_rom.IsSlotRam(2), Is.True);

            // Loading a ROM image clears the RAM flag — the bank is now read-only.
            _rom.LoadBank(2, FilledBank(0x7E));
            Assert.That(_rom.IsSlotRam(2), Is.False);
            _rom.SetActiveBank(2);
            _rom.WriteByte(0x8000, 0x00);
            Assert.That(_rom.ReadByte(0x8000), Is.EqualTo(0x7E), "a ROM bank must ignore writes");
        }

        [Test]
        public void MarkBankAsRam_RejectsBadSlot()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _rom.MarkBankAsRam(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => _rom.MarkBankAsRam(16));
        }
    }
}
