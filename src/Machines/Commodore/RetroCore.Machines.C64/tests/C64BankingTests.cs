//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.C64;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Validation of the C64 PLA + 6510-port memory banking against the documented
    /// configuration table: which of RAM / BASIC / KERNAL / CHARGEN / I/O is visible
    /// at each region for the boot-critical $01 port values, plus the I/O chip and
    /// colour-RAM addressing.
    /// </summary>
    [TestFixture]
    public class C64BankingTests
    {
        // ROM markers so we can tell which source is mapped.
        private const byte BasicMarker = 0xB1;
        private const byte KernalMarker = 0xE1;
        private const byte CharGenMarker = 0xC1;

        private static C64Machine BuildMachine()
        {
            byte[] basic = new byte[0x2000];
            basic[0] = BasicMarker;
            byte[] kernal = new byte[0x2000];
            kernal[0] = KernalMarker;
            kernal[0x1FFC] = 0x00; // reset vector low
            kernal[0x1FFD] = 0xE0; // reset vector high → $E000
            byte[] chargen = new byte[0x1000];
            chargen[0] = CharGenMarker;
            return new C64Machine(basic, kernal, chargen);
        }

        // Set the 6510 port data register ($01).
        private static void SetPort(C64Machine c64, byte value) => c64.Poke(0x0001, value);

        // ── Default banking ($37) ──

        /// <summary>After reset the default $37 port shows BASIC, I/O and KERNAL.</summary>
        [Test]
        public void DefaultPort_ShowsBasicIoKernal()
        {
            C64Machine c64 = BuildMachine();
            Assert.That(c64.Peek(0xA000), Is.EqualTo(BasicMarker), "BASIC ROM at $A000");
            Assert.That(c64.Peek(0xE000), Is.EqualTo(KernalMarker), "KERNAL ROM at $E000");
            Assert.That(c64.IoMode, Is.EqualTo(C64IoMode.Io), "I/O at $D000");
        }

        /// <summary>The reset vector ($FFFC/$FFFD) reads from the KERNAL.</summary>
        [Test]
        public void ResetVector_FromKernal()
        {
            C64Machine c64 = BuildMachine();
            Assert.That(c64.Peek(0xFFFC), Is.EqualTo(0x00));
            Assert.That(c64.Peek(0xFFFD), Is.EqualTo(0xE0));
        }

        // ── CHAREN: character ROM ($33) ──

        /// <summary>$33 (CHAREN low, LORAM+HIRAM high) maps the character ROM at $D000.</summary>
        [Test]
        public void Port33_ShowsCharGen()
        {
            C64Machine c64 = BuildMachine();
            SetPort(c64, 0x33);
            Assert.That(c64.IoMode, Is.EqualTo(C64IoMode.CharGen));
            Assert.That(c64.Peek(0xD000), Is.EqualTo(CharGenMarker), "character ROM at $D000");
            // BASIC + KERNAL still mapped at $33.
            Assert.That(c64.Peek(0xA000), Is.EqualTo(BasicMarker));
            Assert.That(c64.Peek(0xE000), Is.EqualTo(KernalMarker));
        }

        // ── All RAM ($30) ──

        /// <summary>$30 banks out every ROM and the I/O — all regions are RAM.</summary>
        [Test]
        public void Port30_AllRam()
        {
            C64Machine c64 = BuildMachine();

            // Writes fall through the ROM overlays to the underlying RAM.
            c64.Poke(0xA000, 0x5A);
            c64.Poke(0xE000, 0x6B);

            SetPort(c64, 0x30);
            Assert.That(c64.IoMode, Is.EqualTo(C64IoMode.Ram));
            Assert.That(c64.Peek(0xA000), Is.EqualTo(0x5A), "RAM at $A000");
            Assert.That(c64.Peek(0xE000), Is.EqualTo(0x6B), "RAM at $E000");

            // RAM under the I/O window is read/writable in this mode.
            c64.Poke(0xD000, 0x7C);
            Assert.That(c64.Peek(0xD000), Is.EqualTo(0x7C), "RAM under $D000");
        }

        // ── Plain RAM region ──

        /// <summary>The general RAM area round-trips reads and writes.</summary>
        [Test]
        public void Ram_RoundTrips()
        {
            C64Machine c64 = BuildMachine();
            c64.Poke(0x4000, 0x12);
            c64.Poke(0xC000, 0x34); // $C000-$CFFF is always RAM
            Assert.That(c64.Peek(0x4000), Is.EqualTo(0x12));
            Assert.That(c64.Peek(0xC000), Is.EqualTo(0x34));
        }

        // ── I/O chip + colour-RAM addressing ──

        /// <summary>A VIC-II register write/read round-trips through the I/O window.</summary>
        [Test]
        public void Io_VicRegister_RoundTrips()
        {
            C64Machine c64 = BuildMachine(); // default $37 ⇒ I/O mapped
            c64.Poke(0xD020, 0x06);          // border colour
            Assert.That(c64.Peek(0xD020) & 0x0F, Is.EqualTo(0x06));
        }

        /// <summary>Colour RAM at $D800 stores the low nibble; the high nibble reads open.</summary>
        [Test]
        public void Io_ColorRam_LowNibble()
        {
            C64Machine c64 = BuildMachine();
            c64.Poke(0xD800, 0x0A);
            Assert.That(c64.Peek(0xD800) & 0x0F, Is.EqualTo(0x0A), "colour stored");
            Assert.That(c64.Peek(0xD800) & 0xF0, Is.EqualTo(0xF0), "high nibble open");
        }

        /// <summary>A SID register write/read round-trips through the I/O window.</summary>
        [Test]
        public void Io_SidRegister_RoundTrips()
        {
            C64Machine c64 = BuildMachine();
            c64.Poke(0xD400, 0x7E); // voice 1 freq low
            Assert.That(c64.Peek(0xD400), Is.EqualTo(0x7E));
        }

        // ── Boot smoke: the machine constructs, resets and runs without throwing ──

        /// <summary>The machine runs (with placeholder ROMs) without throwing.</summary>
        [Test]
        public void Machine_RunsWithoutThrowing()
        {
            C64Machine c64 = BuildMachine();
            Assert.That(() => c64.Run(1000), Throws.Nothing);
        }
    }
}
