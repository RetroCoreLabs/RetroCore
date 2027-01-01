//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Dragon.Sound;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The voltages of the Dragon's sound line against its circuit diagram (Dragon Data drawing SA 2120, sheet 2), worked
    /// out by hand, and against the description of the same circuit in the TRS-80 Color Computer Technical Reference Manual.
    /// </summary>
    [TestFixture]
    [Category("Dragon")]
    [Category("Sound")]
    public class DragonSoundLevelTests
    {
        private const float Supply = 5.0f;

        private DragonSoundChip _sound = null!;

        /// <summary>
        /// A sound chip with the multiplexer on and PB1 an input.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _sound = new DragonSoundChip(894_886);
            _sound.SetSoundEnable(true, 0);
            _sound.WriteSingleBit(false, false, 0);
        }

        private float Volts => _sound.OutputLevel * Supply;

        private void Select(int source)
        {
            _sound.SetMuxSelectLow((source & 1) != 0, 0);
            _sound.SetMuxSelectHigh((source & 2) != 0, 0);
        }

        /// <summary>
        /// "The approximate output voltage may be calculated by the following formula: voltage = (N x 0.0715) + 0.25"
        /// (Technical Reference Manual, page 30).
        /// </summary>
        [Test]
        public void Dac_FollowsTheFormulaOfTheManual()
        {
            float before = -1.0f;
            for (byte value = 0; value < 64; value++)
            {
                _sound.WriteDac(value, 0);
                Assert.That(Volts, Is.EqualTo((value * 0.0715f) + 0.25f).Within(0.035f), "value " + value);
                Assert.That(Volts, Is.GreaterThan(before), "each step is higher, value " + value);
                before = Volts;
            }
        }

        /// <summary>
        /// The ends of the DAC from the network: 202.25 over 212.15 and 10 over 215.64 parts of 5 V.
        /// </summary>
        [Test]
        public void Dac_EndsAreThoseOfTheNetwork()
        {
            _sound.WriteDac(63, 0);
            Assert.That(Volts, Is.EqualTo(4.767f).Within(0.001f));
            _sound.WriteDac(0, 0);
            Assert.That(Volts, Is.EqualTo(0.232f).Within(0.001f));
        }

        /// <summary>
        /// PB1 through 10 kOhm pulls on the DAC, which has 4.7 kOhm of its own and 470 ohm of the multiplexer: 5.18 kOhm
        /// against 11 kOhm high, 10.125 kOhm low.
        /// </summary>
        [Test]
        public void SingleBitAsAnOutput_IsMixedWithTheDac()
        {
            _sound.WriteDac(63, 0);
            _sound.WriteSingleBit(true, false, 0);
            Assert.That(Volts, Is.EqualTo(4.767f * 10.125f / (10.125f + 5.184f)).Within(0.002f));
            _sound.WriteSingleBit(true, true, 0);
            Assert.That(Volts, Is.EqualTo(((4.767f * 11.0f) + (4.0f * 5.184f)) / (11.0f + 5.184f)).Within(0.002f));
        }

        /// <summary>
        /// Input 3 of the multiplexer is tied to 0 V and shorts PB1 through 470 ohm.
        /// </summary>
        [Test]
        public void GroundedInput_HoldsTheLineLow()
        {
            Select(DragonSoundChip.SourceNone);
            Assert.That(Volts, Is.EqualTo(0.0f));
            _sound.WriteSingleBit(true, true, 0);
            Assert.That(Volts, Is.EqualTo(4.0f * 0.47f / 11.47f).Within(0.001f));
        }

        /// <summary>
        /// With the multiplexer off, or on a cartridge input nothing drives, only PB1 is left on the line.
        /// </summary>
        /// <param name="enabled">
        /// Whether the multiplexer is on.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void OpenLine_HasOnlyTheSingleBit(bool enabled)
        {
            _sound.WriteDac(63, 0);
            Select(DragonSoundChip.SourceCartridge);
            _sound.SetSoundEnable(enabled, 0);
            Assert.That(Volts, Is.EqualTo(0.0f));
            _sound.WriteSingleBit(true, true, 0);
            Assert.That(Volts, Is.EqualTo(4.0f).Within(0.001f));
            _sound.WriteSingleBit(true, false, 0);
            Assert.That(Volts, Is.EqualTo(0.0f));
        }

        /// <summary>
        /// The tape signal lies inside the swing around the 2.5 V of the two 4.7 kOhm resistors: 5 V at the plug, 370 ohm
        /// into 201 ohm, is 1.76 V from peak to peak.
        /// </summary>
        [Test]
        public void Cassette_LiesAroundHalfTheSupply()
        {
            Select(DragonSoundChip.SourceCassette);
            Assert.That(Volts, Is.InRange(2.5f - 0.881f, 2.5f + 0.881f));
        }
    }
}
