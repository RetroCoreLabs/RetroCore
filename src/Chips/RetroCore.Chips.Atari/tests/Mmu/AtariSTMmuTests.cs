//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Atari.Mmu;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.Mmu
{
    /// <summary>
    /// Tests for the Atari ST MMU — the $FF8001 memory-configuration register
    /// round-trip, the bank-size encoding (00=128KB / 01=512KB / 10=2MB), the
    /// configured-RAM total, and the IMemoryDevice window bounds.
    /// </summary>
    /// <remarks>
    /// The bank-size encoding is the one documented for the Atari ST hardware:
    /// two 2-bit fields in $FF8001, bits 3-2 = bank 0 and bits 1-0 = bank 1.
    /// </remarks>
    [TestFixture]
    public class AtariSTMmuTests
    {
        private const uint StartAddr = 0xFF8000;
        private const uint ConfigAddr = 0xFF8001;

        private AtariSTMmu _mmu = null!;

        [SetUp]
        public void SetUp()
        {
            _mmu = new AtariSTMmu(StartAddr, 2, "TestMMU");
            _mmu.Reset();
        }

        [Test]
        public void Window_CoversTwoBytes()
        {
            Assert.That(_mmu.StartAddress, Is.EqualTo(0xFF8000u));
            Assert.That(_mmu.EndAddress, Is.EqualTo(0xFF8001u));
            Assert.That(_mmu.Size, Is.EqualTo(2u));
            Assert.That(_mmu.IsMappedAddress(0xFF8001), Is.True);
            Assert.That(_mmu.IsMappedAddress(0xFF8002), Is.False);
        }

        [Test]
        public void ConfigRegister_WriteReadRoundTrips()
        {
            _mmu.WriteByte(ConfigAddr, 0x05);
            Assert.That(_mmu.ReadByte(ConfigAddr), Is.EqualTo((byte)0x05));
            Assert.That(_mmu.MemoryConfiguration, Is.EqualTo((byte)0x05));
        }

        [Test]
        public void EvenByte_ReadsZero_AndIgnoresWrites()
        {
            _mmu.WriteByte(StartAddr, 0xAB);       // $FF8000 — high half, ignored
            Assert.That(_mmu.ReadByte(StartAddr), Is.EqualTo((byte)0x00));
            Assert.That(_mmu.MemoryConfiguration, Is.EqualTo((byte)0x00));
        }

        [Test]
        public void Reset_ClearsConfig()
        {
            _mmu.WriteByte(ConfigAddr, 0x0A);
            _mmu.Reset();
            Assert.That(_mmu.MemoryConfiguration, Is.EqualTo((byte)0x00));
        }

        [Test]
        [TestCase(0, 128u * 1024u)]      // 00 → 128 KB
        [TestCase(1, 512u * 1024u)]      // 01 → 512 KB
        [TestCase(2, 2048u * 1024u)]     // 10 → 2 MB
        [TestCase(3, 0u)]                // 11 → reserved
        public void BankSizeBytes_DecodesPerField(int field, uint expected)
        {
            Assert.That(AtariSTMmu.BankSizeBytes(field), Is.EqualTo(expected));
        }

        [Test]
        [TestCase(0x00, 256u * 1024u)]    // 128 KB + 128 KB
        [TestCase(0x05, 1024u * 1024u)]   // 512 KB + 512 KB = 1 MB
        [TestCase(0x04, 640u * 1024u)]    // 512 KB + 128 KB
        [TestCase(0x08, (2048u + 128u) * 1024u)]   // 2 MB + 128 KB
        [TestCase(0x0A, 4096u * 1024u)]   // 2 MB + 2 MB = 4 MB
        public void ConfiguredRamBytes_SumsBothBanks(int config, uint expected)
        {
            _mmu.WriteByte(ConfigAddr, (byte)config);
            Assert.That(_mmu.ConfiguredRamBytes(), Is.EqualTo(expected));
        }
    }
}
