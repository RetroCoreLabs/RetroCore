//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Validates the EEPROM seed applied by <see cref="Sun3Machine"/> at
    /// construction time. The PROM v3.0.1 POST reads
    /// <c>eed_memsize</c> / <c>eed_memtest</c> / <c>eed_bootdev</c> /
    /// <c>eed_console</c> / <c>EE_PATTERN</c> and validates the per-section
    /// XOR checksums before printing the banner; if any value drifts the
    /// PROM stalls on EEPROM validation. These tests pin every byte the
    /// legacy <c>MachineSun3Memory.InitializeEeprom</c> writes.
    /// </summary>
    [TestFixture]
    public class Sun3MachineEepromSeedTests
    {
        // Sun-3 EEPROM lives at OBIO physical 0x040000. Test reads go
        // through the SpaceObio mapper exactly the way the PROM reads it
        // after the MMU resolves a VA into OBIO space.
        private const uint EepromBase = 0x0004_0000;

        // ── ee_diag field offsets (mirror constants in Sun3Machine) ──
        private const uint EE_MEMSIZE = 0x014;
        private const uint EE_MEMTEST = 0x015;
        private const uint EE_SCRSIZE = 0x016;
        private const uint EE_DOGACTION = 0x017;
        private const uint EE_DEFBOOT = 0x018;
        private const uint EE_BOOTDEV = 0x019;
        private const uint EE_KBDTYPE = 0x01E;
        private const uint EE_CONSOLE = 0x01F;
        private const uint EE_SHOWLOGO = 0x020;
        private const uint EE_KEYCLICK = 0x021;
        private const uint EE_COLSIZE = 0x050;
        private const uint EE_ROWSIZE = 0x051;
        private const uint EE_PATTERN = 0x0B8;
        private const uint EE_CHK_DIAG = 0x00C;
        private const uint EE_CHK_RESV = 0x508;
        private const uint EE_CHK_ROM = 0x608;
        private const uint EE_CHK_SOFT = 0x708;

        private static byte ReadEeprom(Sun3Machine m, uint offset)
        {
            return m.M68K.State.PhysicalBus!.ReadPhysical(EepromBase + offset, Sun3Machine.SpaceObio);
        }

        [Test]
        public void EepromSeed_Sun3_60_MemorySizeBytesPresent()
        {
            // Sun-3/60 declares 24 MB of RAM.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(ReadEeprom(m, EE_MEMSIZE), Is.EqualTo((byte)24));
            Assert.That(ReadEeprom(m, EE_MEMTEST), Is.EqualTo((byte)24));
        }

        [Test]
        public void EepromSeed_ValidationPattern_Is_AA55_BigEndian()
        {
            // EE_PATTERN holds 0xAA55 high-byte first (PROM compares as
            // a 16-bit big-endian word on the 68020 fetch).
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(ReadEeprom(m, EE_PATTERN), Is.EqualTo((byte)0xAA));
            Assert.That(ReadEeprom(m, EE_PATTERN + 1), Is.EqualTo((byte)0x55));
        }

        [Test]
        public void EepromSeed_DefaultBootDevice_IsSd()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(ReadEeprom(m, EE_BOOTDEV), Is.EqualTo((byte)'s'));
            Assert.That(ReadEeprom(m, EE_BOOTDEV + 1), Is.EqualTo((byte)'d'));
        }

        [Test]
        public void EepromSeed_DiagBytes_MatchLegacyDefaults()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");

            // EED_SCR_1152X900 = 0x00 (default Sun monitor)
            Assert.That(ReadEeprom(m, EE_SCRSIZE), Is.EqualTo((byte)0x00));
            // EED_DOG_MONITOR = 0x00 (return to monitor on watchdog reset)
            Assert.That(ReadEeprom(m, EE_DOGACTION), Is.EqualTo((byte)0x00));
            // EED_DEFBOOT = 0x00 (perform default boot)
            Assert.That(ReadEeprom(m, EE_DEFBOOT), Is.EqualTo((byte)0x00));
            // EED_KBD_SUN = 0x00
            Assert.That(ReadEeprom(m, EE_KBDTYPE), Is.EqualTo((byte)0x00));
            // EED_LOGO = 0x00
            Assert.That(ReadEeprom(m, EE_SHOWLOGO), Is.EqualTo((byte)0x00));
            // EED_NOKEYCLICK = 0x00
            Assert.That(ReadEeprom(m, EE_KEYCLICK), Is.EqualTo((byte)0x00));
            // Terminal dimensions
            Assert.That(ReadEeprom(m, EE_COLSIZE), Is.EqualTo((byte)80));
            Assert.That(ReadEeprom(m, EE_ROWSIZE), Is.EqualTo((byte)34));
        }

        [Test]
        public void EepromSeed_ConsoleDevice_BwForMonoEquippedSun3_60()
        {
            // Sun-3/60 in this package always wires the bwtwo framebuffer,
            // so the console selection lands on EED_CONS_BW (0x00).
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            Assert.That(ReadEeprom(m, EE_CONSOLE), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void EepromSeed_DiagChecksum_IsXorOfDiagPrefix()
        {
            // EE_CHK_DIAG (offset 0x00C) holds three identical copies of
            // the XOR of bytes 0x000..0x00B. Reproduces the legacy
            // EepromUpdateChecksum formula at MachineSun3Memory.cs:1108.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            byte expected = 0;
            for (uint i = 0; i < EE_CHK_DIAG; i++)
                expected ^= ReadEeprom(m, i);
            Assert.That(ReadEeprom(m, EE_CHK_DIAG), Is.EqualTo(expected));
            Assert.That(ReadEeprom(m, EE_CHK_DIAG + 1), Is.EqualTo(expected));
            Assert.That(ReadEeprom(m, EE_CHK_DIAG + 2), Is.EqualTo(expected));
        }

        [Test]
        public void EepromSeed_ReservedSectionChecksum_IsXorOfPrefix()
        {
            // ee_resv section is all-zero by default, so the XOR over
            // 0x500..0x507 is 0; three copies at 0x508/9/A also 0.
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            byte expected = 0;
            for (uint i = 0x500; i < EE_CHK_RESV; i++)
                expected ^= ReadEeprom(m, i);
            Assert.That(ReadEeprom(m, EE_CHK_RESV), Is.EqualTo(expected));
            Assert.That(ReadEeprom(m, EE_CHK_RESV + 1), Is.EqualTo(expected));
            Assert.That(ReadEeprom(m, EE_CHK_RESV + 2), Is.EqualTo(expected));
        }

        [Test]
        public void EepromSeed_RomSectionChecksum_IsXorOfPrefix()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            byte expected = 0;
            for (uint i = 0x600; i < EE_CHK_ROM; i++)
                expected ^= ReadEeprom(m, i);
            Assert.That(ReadEeprom(m, EE_CHK_ROM), Is.EqualTo(expected));
        }

        [Test]
        public void EepromSeed_SoftSectionChecksum_IsXorOfPrefix()
        {
            Sun3Machine m = Sun3TestFixtureFactory.Create("60");
            byte expected = 0;
            for (uint i = 0x700; i < EE_CHK_SOFT; i++)
                expected ^= ReadEeprom(m, i);
            Assert.That(ReadEeprom(m, EE_CHK_SOFT), Is.EqualTo(expected));
        }
    }
}
