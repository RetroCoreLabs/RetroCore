//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sinclair.Tests
{
    /// <summary>
    /// The calculation of the waits in contended memory and at ports, against the numbers of the Sinclair Wiki, "Contended
    /// memory" and "Contended I/O".
    /// </summary>
    [TestFixture]
    public class UlaContentionTests
    {
        private static readonly int[] s_pattern = { 6, 5, 4, 3, 2, 1, 0, 0 };

        /// <summary>
        /// Every T-state of a frame: 6, 5, 4, 3, 2, 1, 0, 0 sixteen times in each of the 192 picture lines, and no wait
        /// anywhere else.
        /// </summary>
        /// <param name="variant">
        /// Which ULA.
        /// </param>
        /// <param name="start">
        /// First T-state with a wait.
        /// </param>
        /// <param name="lineLength">
        /// T-states in a line.
        /// </param>
        /// <param name="frame">
        /// T-states in a frame.
        /// </param>
        [TestCase(UlaVariant.Ula48K, 14335, 224, 69888)]
        [TestCase(UlaVariant.Ula128K, 14361, 228, 70908)]
        public void TheWholeFrame_HasThePublishedPattern(UlaVariant variant, int start, int lineLength, int frame)
        {
            int[] expected = new int[frame];
            for (int line = 0; line < 192; line++)
            {
                for (int t = 0; t < 128; t++) expected[start + (line * lineLength) + t] = s_pattern[t % 8];
            }

            UlaContention contention = new UlaContention(variant);
            Assert.That(contention.Start, Is.EqualTo(start));
            for (int t = 0; t < frame; t++)
            {
                if (contention.MemoryDelay(t) != expected[t]) Assert.Fail($"T-state {t}: {contention.MemoryDelay(t)}");
            }
        }

        /// <summary>
        /// The first worked example of the page: LD (HL),A at 25000 with HL = 26000, started at 14335. Both cycles wait.
        /// </summary>
        [Test]
        public void TheFirstExample_OpcodeAndWriteWait()
        {
            UlaContention contention = new UlaContention(UlaVariant.Ula48K);
            int t = 14335;
            t += Delay(contention, t, 25000);
            Assert.That(t, Is.EqualTo(14341));
            t += 4;
            t += Delay(contention, t, 26000);
            Assert.That(t, Is.EqualTo(14349));
            Assert.That(t + 3, Is.EqualTo(14352));
        }

        /// <summary>
        /// The second one: the same instruction at 40000. Only the write waits.
        /// </summary>
        [Test]
        public void TheSecondExample_OnlyTheWriteWaits()
        {
            UlaContention contention = new UlaContention(UlaVariant.Ula48K);
            int t = 14335;
            t += Delay(contention, t, 40000);
            t += 4;
            Assert.That(t, Is.EqualTo(14339));
            t += Delay(contention, t, 26000);
            Assert.That(t, Is.EqualTo(14341));
            Assert.That(t + 3, Is.EqualTo(14344));
        }

        private static int Delay(UlaContention contention, int t, uint address)
            => contention.IsContended(address, 0) ? contention.MemoryDelay(t) : 0;

        /// <summary>
        /// $4000 to $7FFF on both, and on the 128K also $C000 to $FFFF with an odd bank.
        /// </summary>
        [Test]
        public void TheContendedAddresses()
        {
            UlaContention ula48 = new UlaContention(UlaVariant.Ula48K);
            UlaContention ula128 = new UlaContention(UlaVariant.Ula128K);
            for (int bank = 0; bank < 8; bank++)
            {
                Assert.That(ula48.IsContended(0x3FFF, bank), Is.False);
                Assert.That(ula48.IsContended(0x4000, bank), Is.True);
                Assert.That(ula48.IsContended(0x7FFF, bank), Is.True);
                Assert.That(ula48.IsContended(0x8000, bank), Is.False);
                Assert.That(ula48.IsContended(0xC000, bank), Is.False);
                Assert.That(ula128.IsContended(0x3FFF, bank), Is.False);
                Assert.That(ula128.IsContended(0x4000, bank), Is.True);
                Assert.That(ula128.IsContended(0xBFFF, bank), Is.False);
                Assert.That(ula128.IsContended(0xC000, bank), Is.EqualTo(bank % 2 == 1), $"bank {bank}");
                Assert.That(ula128.IsContended(0xFFFF, bank), Is.EqualTo(bank % 2 == 1), $"bank {bank}");
            }
        }

        /// <summary>
        /// The four kinds of port cycle, each started at the 8 places of the pattern. The expected values are worked out by
        /// hand from the table of the page: N:1, C:3; N:4; C:1, C:3; C:1, C:1, C:1, C:1.
        /// </summary>
        /// <param name="port">
        /// Port address.
        /// </param>
        /// <param name="contended">
        /// Whether its high byte is in contended memory.
        /// </param>
        /// <param name="expected">
        /// The waits for a start at place 0 to 7 of the pattern.
        /// </param>
        [TestCase(0x00FEu, false, new[] { 5, 4, 3, 2, 1, 0, 0, 6 })]
        [TestCase(0x00FFu, false, new[] { 0, 0, 0, 0, 0, 0, 0, 0 })]
        [TestCase(0x40FEu, true, new[] { 6, 5, 4, 3, 2, 1, 0, 6 })]
        [TestCase(0x40FFu, true, new[] { 12, 11, 10, 9, 8, 7, 6, 12 })]
        public void TheWaitOfAPort(uint port, bool contended, int[] expected)
        {
            UlaContention contention = new UlaContention(UlaVariant.Ula48K);
            for (int place = 0; place < 8; place++)
            {
                Assert.That(contention.PortDelay(14335 + 8 + place, port, contended), Is.EqualTo(expected[place]), $"place {place}");
            }
            Assert.That(contention.PortDelay(1000, port, contended), Is.Zero, "no wait outside the picture");
        }
    }
}
