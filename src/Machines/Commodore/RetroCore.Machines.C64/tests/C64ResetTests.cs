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
    /// Locks in the soft-vs-cold reset contract for the C64 (the bug where the UI
    /// "Hard Reset (power cycle)" dropped back into a RAM-resident game instead of
    /// cold-booting to the BASIC "READY." prompt).
    /// </summary>
    /// <remarks>
    /// <c>C64Machine.ColdReset()</c> clears the writable memory, fills the RAM with its power-on
    /// pattern and then resets.
    ///
    /// We probe RAM through the bus (<see cref="C64Machine.Peek"/> /
    /// <see cref="C64Machine.Poke"/>). The chosen addresses are plain DRAM in the
    /// default power-on banking:
    ///  - $0400 — start of the default screen-RAM page (low RAM, never overlaid).
    ///  - $C000 — RAM region with no ROM overlay over it.
    /// </remarks>
    [TestFixture]
    public class C64ResetTests
    {
        // Sentinel addresses that are RAM in the default banking (no ROM overlay).
        private const uint LowRamSentinel = 0x0400;
        private const uint HighRamSentinel = 0xC000;

        // Distinct non-zero markers so a stale read is obviously not a fresh zero.
        private const byte LowMarker = 0xA5;
        private const byte HighMarker = 0x5A;

        /// <summary>
        /// A cold reset (power cycle) gives the RAM the same contents as switching the machine on, so
        /// a program in memory cannot survive it. That is a pattern of $00 and $FF, not all zeros.
        /// </summary>
        [Test]
        public void ColdReset_GivesRamItsPowerOnContents()
        {
            C64Machine c64 = new C64Machine();

            // Simulate a RAM-resident game sitting in memory.
            c64.Poke(LowRamSentinel, LowMarker);
            c64.Poke(HighRamSentinel, HighMarker);
            Assert.That(c64.Peek(LowRamSentinel), Is.EqualTo(LowMarker), "precondition: marker written to low RAM");
            Assert.That(c64.Peek(HighRamSentinel), Is.EqualTo(HighMarker), "precondition: marker written to high RAM");

            // Power-cycle.
            c64.ColdReset();

            C64Machine fresh = new C64Machine();
            int filled = 0;
            for (uint address = 0x0400; address < 0xD000; address++)
            {
                byte value = c64.Peek(address);
                Assert.That(value, Is.EqualTo(fresh.Peek(address)), $"${address:X4}");
                if (value == 0xFF)
                {
                    filled++;
                }
            }
            Assert.That(filled, Is.GreaterThan(1000), "the power-on pattern is there");
        }

        /// <summary>
        /// A soft reset (RESET button) MUST leave RAM intact — only the CPU is pulsed
        /// and peripherals reseated. This keeps soft and cold reset distinct.
        /// </summary>
        [Test]
        public void SoftReset_Preserves_Ram()
        {
            C64Machine c64 = new C64Machine();

            c64.Poke(LowRamSentinel, LowMarker);
            c64.Poke(HighRamSentinel, HighMarker);

            // Warm reset.
            c64.Reset();

            // RAM survives — firmware can take its warm-start path.
            Assert.That(c64.Peek(LowRamSentinel), Is.EqualTo(LowMarker), "soft reset must preserve low RAM");
            Assert.That(c64.Peek(HighRamSentinel), Is.EqualTo(HighMarker), "soft reset must preserve high RAM");
        }
    }
}
