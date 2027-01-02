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
    /// The gate array of the +2A and the +3, against the comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section
    /// "ZX Spectrum +2A / +3".
    /// </summary>
    [TestFixture]
    public class GateArray40077Tests
    {
        /// <summary>
        /// The twelve T-states the page lists by number.
        /// </summary>
        /// <param name="tState">
        /// T-state of the frame.
        /// </param>
        /// <param name="delay">
        /// The wait the page gives.
        /// </param>
        [TestCase(14364, 0)]
        [TestCase(14365, 1)]
        [TestCase(14366, 0)]
        [TestCase(14367, 7)]
        [TestCase(14368, 6)]
        [TestCase(14369, 5)]
        [TestCase(14370, 4)]
        [TestCase(14371, 3)]
        [TestCase(14372, 2)]
        [TestCase(14373, 1)]
        [TestCase(14374, 0)]
        [TestCase(14375, 7)]
        [TestCase(14376, 6)]
        public void TheWaits_AreThoseOfThePage(int tState, int delay)
        {
            UlaContention contention = new UlaContention(UlaVariant.GateArray40077);
            Assert.That(contention.MemoryDelay(tState), Is.EqualTo(delay));
        }

        /// <summary>
        /// Every T-state of a frame: 1, 0, 7, 6, 5, 4, 3, 2 from 14365 to 14494 in each of the 192 picture lines, 228
        /// T-states apart, and no wait anywhere else.
        /// </summary>
        [Test]
        public void TheWholeFrame_HasThePattern()
        {
            int[] pattern = { 1, 0, 7, 6, 5, 4, 3, 2 };
            const int Frame = 70908;
            int[] expected = new int[Frame];
            for (int line = 0; line < 192; line++)
            {
                for (int t = 14365; t <= 14494; t++) expected[t + (line * 228)] = pattern[(t - 14365) % 8];
            }

            UlaContention contention = new UlaContention(UlaVariant.GateArray40077);
            Assert.That(contention.Start, Is.EqualTo(14365));
            for (int t = 0; t < Frame; t++)
            {
                if (contention.MemoryDelay(t) != expected[t]) Assert.Fail($"T-state {t}: {contention.MemoryDelay(t)}");
            }
            Assert.That(contention.MemoryDelay(14593), Is.EqualTo(1), "the second line starts at 14365 + 228");
        }

        /// <summary>
        /// "RAM banks 4, 5, 6 and 7 are contended", not the odd ones as with the ULA of the 128K.
        /// </summary>
        [Test]
        public void TheHeldBanks_Are4To7()
        {
            UlaContention gateArray = new UlaContention(UlaVariant.GateArray40077);
            UlaContention ula128 = new UlaContention(UlaVariant.Ula128K);
            UlaContention ula48 = new UlaContention(UlaVariant.Ula48K);
            for (int bank = 0; bank < 8; bank++)
            {
                Assert.That(gateArray.IsContendedBank(bank), Is.EqualTo(bank >= 4), $"gate array, bank {bank}");
                Assert.That(gateArray.IsContended(0xC000, bank), Is.EqualTo(bank >= 4), $"gate array at $C000, bank {bank}");
                Assert.That(ula128.IsContendedBank(bank), Is.EqualTo(bank % 2 == 1), $"128K, bank {bank}");
                Assert.That(ula48.IsContendedBank(bank), Is.EqualTo(bank == 5), $"48K, bank {bank}");
            }
            Assert.That(gateArray.IsContended(0x4000, 0), Is.True);
            Assert.That(gateArray.IsContended(0x8000, 7), Is.False);
            Assert.That(gateArray.HoldsMemoryCyclesOnly, Is.True);
            Assert.That(ula128.HoldsMemoryCyclesOnly, Is.False);
            Assert.That(ula48.HoldsMemoryCyclesOnly, Is.False);
        }

        /// <summary>
        /// "Port 0xfe is not" contended, and for the other ports the page does not know: no port waits.
        /// </summary>
        /// <param name="port">
        /// Port address.
        /// </param>
        /// <param name="contended">
        /// Whether its high byte is in contended memory.
        /// </param>
        [TestCase(0x00FEu, false)]
        [TestCase(0x40FEu, true)]
        [TestCase(0x7FFDu, true)]
        [TestCase(0x1FFDu, false)]
        public void NoPortWaits(uint port, bool contended)
        {
            UlaContention contention = new UlaContention(UlaVariant.GateArray40077);
            for (int place = 0; place < 8; place++)
            {
                Assert.That(contention.PortDelay(14365 + place, port, contended), Is.Zero, $"place {place}");
            }
        }

        /// <summary>
        /// Lines and frames are those of the ULA of the 128K.
        /// </summary>
        [Test]
        public void TheTimes_AreThoseOfThe128K()
        {
            Assert.That(UlaTiming.For(UlaVariant.GateArray40077), Is.SameAs(UlaTiming.For(UlaVariant.Ula128K)));
            Assert.That(new Ula(UlaVariant.GateArray40077).TStatesPerFrame, Is.EqualTo(70908));
        }

        /// <summary>
        /// A port that no device answers reads 255 in every T-state of a frame, also while the picture is fetched; the
        /// ULA of the 128K with the same memory gives the bytes of the picture there.
        /// </summary>
        [Test]
        public void TheDataBus_NeverShowsThePictureMemory()
        {
            Ula gateArray = new Ula(UlaVariant.GateArray40077);
            Ula ula128 = new Ula(UlaVariant.Ula128K);
            for (uint i = 0; i < UlaConstants.DisplayBytes; i++)
            {
                gateArray.Write(0x4000 + i, 0x55);
                ula128.Write(0x4000 + i, 0x55);
            }

            int pictureBytes = 0;
            for (int t = 0; t < gateArray.TStatesPerFrame; t++)
            {
                gateArray.Tick();
                ula128.Tick();
                if (gateArray.FloatingBus != 0xFF) Assert.Fail($"T-state {t}: {gateArray.FloatingBus}");
                if (ula128.FloatingBus == 0x55) pictureBytes++;
            }
            Assert.That(pictureBytes, Is.GreaterThan(0), "the 128K shows its picture bytes on the bus");
        }

        /// <summary>
        /// Bit 6 of port $FE is 0 with no signal from the tape, whatever was written to bit 4; the ULA of the 128K gives
        /// 1 after a write with bit 4 set.
        /// </summary>
        [Test]
        public void Bit6OfPortFE_ComesFromTheTapeAlone()
        {
            Ula gateArray = new Ula(UlaVariant.GateArray40077);
            Ula ula128 = new Ula(UlaVariant.Ula128K);

            gateArray.WritePort(0x00FE, 0x10);
            ula128.WritePort(0x00FE, 0x10);
            Assert.That(gateArray.ReadPort(0x00FE) & 0x40, Is.Zero, "gate array, bit 4 written, no tape");
            Assert.That(ula128.ReadPort(0x00FE) & 0x40, Is.EqualTo(0x40), "128K, bit 4 written, no tape");

            gateArray.SetEarInput(true);
            Assert.That(gateArray.ReadPort(0x00FE) & 0x40, Is.EqualTo(0x40), "gate array, tape high");
            gateArray.SetEarInput(false);
            Assert.That(gateArray.ReadPort(0x00FE) & 0x40, Is.Zero, "gate array, tape low");
        }
    }
}
