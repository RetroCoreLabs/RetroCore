//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.PLA.C64;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Validation of the C64 PLA address decoder against the documented bank-switching
    /// truth table (https://www.c64-wiki.com/wiki/Bank_Switching). Covers the
    /// no-cartridge control-line combinations (the boot-critical path) plus the 8K,
    /// 16K and Ultimax cartridge personalities.
    /// </summary>
    [TestFixture]
    public class C64PlaTests
    {
        private readonly C64Pla _pla = new C64Pla();

        // Convenience: no cartridge => game = exrom = high (true).
        private C64BankSource NoCart(ushort addr, bool loram, bool hiram, bool charen)
            => _pla.Resolve(addr, loram, hiram, charen, game: true, exrom: true);

        /// <summary>
        /// Default boot configuration (CPU port $37 → LORAM=HIRAM=CHAREN=1):
        /// BASIC at $A000, I/O at $D000, KERNAL at $E000.
        /// </summary>
        [Test]
        public void DefaultConfig_BasicKernalIoVisible()
        {
            Assert.That(NoCart(0xA000, true, true, true), Is.EqualTo(C64BankSource.BasicRom));
            Assert.That(NoCart(0xD000, true, true, true), Is.EqualTo(C64BankSource.Io));
            Assert.That(NoCart(0xE000, true, true, true), Is.EqualTo(C64BankSource.KernalRom));
            Assert.That(NoCart(0x4000, true, true, true), Is.EqualTo(C64BankSource.Ram));
        }

        /// <summary>All control lines low → RAM everywhere (full 64 KB RAM).</summary>
        [Test]
        public void AllLinesLow_RamEverywhere()
        {
            Assert.That(NoCart(0xA000, false, false, false), Is.EqualTo(C64BankSource.Ram));
            Assert.That(NoCart(0xD000, false, false, false), Is.EqualTo(C64BankSource.Ram));
            Assert.That(NoCart(0xE000, false, false, false), Is.EqualTo(C64BankSource.Ram));
        }

        /// <summary>CHAREN low (with LORAM/HIRAM high) exposes character ROM at $D000.</summary>
        [Test]
        public void CharenLow_CharRomAtD000()
        {
            Assert.That(NoCart(0xD000, true, true, false), Is.EqualTo(C64BankSource.CharRom));
            // But BASIC and KERNAL are unaffected by CHAREN.
            Assert.That(NoCart(0xA000, true, true, false), Is.EqualTo(C64BankSource.BasicRom));
            Assert.That(NoCart(0xE000, true, true, false), Is.EqualTo(C64BankSource.KernalRom));
        }

        /// <summary>HIRAM high, LORAM low: KERNAL visible, BASIC is RAM.</summary>
        [Test]
        public void HiramOnly_KernalVisibleBasicIsRam()
        {
            Assert.That(NoCart(0xA000, false, true, true), Is.EqualTo(C64BankSource.Ram));
            Assert.That(NoCart(0xE000, false, true, true), Is.EqualTo(C64BankSource.KernalRom));
            // D000 with one of LORAM/HIRAM high and CHAREN high → I/O.
            Assert.That(NoCart(0xD000, false, true, true), Is.EqualTo(C64BankSource.Io));
        }

        /// <summary>$D000 is plain RAM when both LORAM and HIRAM are low, regardless of CHAREN.</summary>
        [Test]
        public void D000_IsRam_WhenLoramAndHiramLow()
        {
            Assert.That(NoCart(0xD000, false, false, true), Is.EqualTo(C64BankSource.Ram));
            Assert.That(NoCart(0xD000, false, false, false), Is.EqualTo(C64BankSource.Ram));
        }

        /// <summary>Low memory and the $C000 block are always RAM.</summary>
        [Test]
        public void LowMemoryAndC000_AlwaysRam()
        {
            Assert.That(NoCart(0x0200, true, true, true), Is.EqualTo(C64BankSource.Ram));
            Assert.That(NoCart(0xC000, true, true, true), Is.EqualTo(C64BankSource.Ram));
            Assert.That(NoCart(0x8000, true, true, true), Is.EqualTo(C64BankSource.Ram));
        }

        /// <summary>8K cartridge (exrom=0, game=1) maps ROML at $8000 with LORAM/HIRAM high.</summary>
        [Test]
        public void Cartridge8K_RomlAt8000()
        {
            Assert.That(_pla.Resolve(0x8000, true, true, true, game: true, exrom: false),
                Is.EqualTo(C64BankSource.CartridgeRomLo));
            // BASIC area is still BASIC for the 8K config when LORAM/HIRAM high.
            Assert.That(_pla.Resolve(0xA000, true, true, true, game: true, exrom: false),
                Is.EqualTo(C64BankSource.BasicRom));
        }

        /// <summary>16K cartridge (exrom=0, game=0) maps ROML at $8000 and ROMH at $A000.</summary>
        [Test]
        public void Cartridge16K_RomlAndRomh()
        {
            Assert.That(_pla.Resolve(0x8000, true, true, true, game: false, exrom: false),
                Is.EqualTo(C64BankSource.CartridgeRomLo));
            Assert.That(_pla.Resolve(0xA000, true, true, true, game: false, exrom: false),
                Is.EqualTo(C64BankSource.CartridgeRomHi));
        }

        /// <summary>
        /// Ultimax (exrom=1, game=0): RAM only at $0000-$0FFF, ROML at $8000, ROMH at
        /// $E000, I/O at $D000, and open bus elsewhere.
        /// </summary>
        /// <summary>
        /// $D000 with CHAREN low: a 16K cartridge shows the character ROM only while HIRAM is high; without
        /// a cartridge or with an 8K one LORAM alone is enough ("The C64 PLA Dissected", terms p3 to p5).
        /// </summary>
        /// <param name="loram">The LORAM line.</param>
        /// <param name="hiram">The HIRAM line.</param>
        /// <param name="game">The GAME line; low with a 16K cartridge.</param>
        /// <param name="expected">What the CPU reads.</param>
        [TestCase(true, false, false, C64BankSource.Ram)]
        [TestCase(false, true, false, C64BankSource.CharRom)]
        [TestCase(true, true, false, C64BankSource.CharRom)]
        [TestCase(true, false, true, C64BankSource.CharRom)]
        public void CharenLow_WithACartridge(bool loram, bool hiram, bool game, C64BankSource expected)
        {
            Assert.That(_pla.Resolve(0xD000, loram, hiram, false, game, exrom: false), Is.EqualTo(expected));
        }

        [Test]
        public void Ultimax_MapsCartridgeAndUnmapsRam()
        {
            Assert.That(_pla.Resolve(0x0200, true, true, true, game: false, exrom: true),
                Is.EqualTo(C64BankSource.Ram));
            Assert.That(_pla.Resolve(0x8000, true, true, true, game: false, exrom: true),
                Is.EqualTo(C64BankSource.CartridgeRomLo));
            Assert.That(_pla.Resolve(0xE000, true, true, true, game: false, exrom: true),
                Is.EqualTo(C64BankSource.CartridgeRomHi));
            Assert.That(_pla.Resolve(0xD000, true, true, true, game: false, exrom: true),
                Is.EqualTo(C64BankSource.Io));
            Assert.That(_pla.Resolve(0x4000, true, true, true, game: false, exrom: true),
                Is.EqualTo(C64BankSource.Unmapped));
        }
    }
}
