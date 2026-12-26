//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Verifies the SAM vector mirror ($FFF0-$FFFF → last 16 bytes of the
    /// active ROM).  Without this the CPU's reset vector at $FFFE reads
    /// unmapped memory and PC lands at $0000, breaking boot-to-BASIC.
    /// </summary>
    [TestFixture]
    [Category("Dragon")]
    [Category("VectorMirror")]
    public class DragonVectorMirrorTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        // ── Dragon 32 ───────────────────────────────────────────────────────

        [Test]
        public void Dragon32_FFFE_MatchesRomTail()
        {
            Dragon32Machine machine = new Dragon32Machine();
            // The ROM file the machine itself maps, through the ROM lookup.
            byte[] rom = RetroCore.Testing.TestRoms.Bytes(typeof(Dragon32Machine), "system");
            byte expectedHigh = rom[rom.Length - 2];
            byte expectedLow = rom[rom.Length - 1];

            byte vecHigh = machine.Bus.ReadMemory(0xFFFE);
            byte vecLow = machine.Bus.ReadMemory(0xFFFF);

            Assert.That(vecHigh, Is.EqualTo(expectedHigh), "$FFFE must mirror the Dragon 32 ROM tail (reset vector high byte).");
            Assert.That(vecLow, Is.EqualTo(expectedLow), "$FFFF must mirror the Dragon 32 ROM tail (reset vector low byte).");
        }

        [Test]
        public void Dragon32_AfterReset_PcIsInRomRegion()
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Reset();
            // BASIC ROM covers $8000-$BFFF; reset entry points into this range.
            uint pc = machine.Cpu6809.Registers.PC;
            Assert.That(pc, Is.GreaterThanOrEqualTo(0x8000u).And.LessThanOrEqualTo(0xBFFFu),
                $"Dragon 32 reset PC should land in ROM ($8000-$BFFF) — actual $%{pc:X4}");
        }

        // ── Dragon 64 ───────────────────────────────────────────────────────

        [Test]
        public void Dragon64_FFFE_MatchesIC17AltTail_In32KMode()
        {
            Dragon64Machine machine = new Dragon64Machine();
            // In 32K mode the vector mirror pulls from the genuine IC17 (the ic17 ROM slot),
            // not from IC18.
            byte[] ic17 = RetroCore.Testing.TestRoms.Bytes(typeof(Dragon64Machine), "ic17");
            byte expectedHigh = ic17[ic17.Length - 2];
            byte expectedLow = ic17[ic17.Length - 1];

            byte vecHigh = machine.Bus.ReadMemory(0xFFFE);
            byte vecLow = machine.Bus.ReadMemory(0xFFFF);

            Assert.That(vecHigh, Is.EqualTo(expectedHigh));
            Assert.That(vecLow, Is.EqualTo(expectedLow));
        }

        [Test]
        public void Dragon64_AfterReset_PcLandsInExecutableRegion()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();
            uint pc = machine.Cpu6809.Registers.PC;
            // Dragon 64 IC17's reset vector intentionally points to $C000 —
            // the entry point for the 64K-mode bootstrap which lives in IC18.
            // Valid post-reset PC is therefore either IC17 ($8000-$BFFF) or
            // the IC18 window ($C000-$FEFF). Anything below $8000 or above
            // $FEFF means the vector mirror failed.
            Assert.That(pc, Is.GreaterThanOrEqualTo(0x8000u).And.LessThanOrEqualTo(0xFEFFu),
                $"Dragon 64 reset PC must land in IC17 ($8000-$BFFF) or IC18 ($C000-$FEFF) — actual ${pc:X4}");
        }
    }
}
