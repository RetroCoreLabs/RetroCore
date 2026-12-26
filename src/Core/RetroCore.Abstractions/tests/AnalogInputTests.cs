//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Controllers;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The shared analog conversion every analog controller port uses: a stick position to a
    /// resistance or a voltage, a resistance to a timer's time, a voltage to a converter's count.
    /// </summary>
    [TestFixture]
    public class AnalogInputTests
    {
        /// <summary>
        /// The ends of the travel give the two ends, the middle gives the middle (rounded down).
        /// </summary>
        /// <param name="axis">
        /// The stick position.
        /// </param>
        /// <param name="expected">
        /// The resistance on a 0 to 100 K potentiometer.
        /// </param>
        [TestCase(short.MinValue, 0L)]
        [TestCase((short)0, 50_000L)]
        [TestCase(short.MaxValue, 100_000L)]
        public void Ohms_RunInAStraightLineFromEndToEnd(short axis, long expected)
        {
            Assert.That(AnalogInput.Ohms(axis, 0, 100_000), Is.EqualTo(expected));
        }

        /// <summary>
        /// A potentiometer wired the other way round gives the high value at -32768.
        /// </summary>
        [Test]
        public void Microvolts_CanRunDownwards()
        {
            Assert.That(AnalogInput.Microvolts(short.MinValue, 1_800_000, 0), Is.EqualTo(1_800_000));
            Assert.That(AnalogInput.Microvolts(short.MaxValue, 1_800_000, 0), Is.EqualTo(0));
        }

        /// <summary>
        /// A part of the way along gives the stick position of that part; the ends are the ends.
        /// </summary>
        [Test]
        public void Position_TurnsAPartOfTheWayIntoAStickPosition()
        {
            Assert.That(AnalogInput.Position(0, 639), Is.EqualTo(short.MinValue));
            Assert.That(AnalogInput.Position(639, 639), Is.EqualTo(short.MaxValue));
            Assert.That(AnalogInput.Position(-5, 639), Is.EqualTo(short.MinValue), "below the start is the start");
            Assert.That(AnalogInput.Ohms(AnalogInput.Position(1, 2), 0, 100_000), Is.EqualTo(49_999), "half way");
        }

        /// <summary>
        /// IBM's game port equation, Time = 24.2 us + 0.011 us per ohm, is 1.1 x (r + 2.2 K) x
        /// 0.01 uF.
        /// </summary>
        /// <param name="ohms">
        /// The resistance.
        /// </param>
        /// <param name="nanoseconds">
        /// IBM's time.
        /// </param>
        [TestCase(0L, 24_200L)]
        [TestCase(100_000L, 1_124_200L)]
        public void TimerNanoseconds_IsFactorTimesRTimesC(long ohms, long nanoseconds)
        {
            Assert.That(AnalogInput.TimerNanoseconds(ohms, 2_200, 10_000, 1_100), Is.EqualTo(nanoseconds));
        }

        /// <summary>
        /// A converter's count is the voltage's part of the reference, rounded down, and never
        /// leaves 0 to steps - 1.
        /// </summary>
        [Test]
        public void Digitise_GivesThePartOfTheReference()
        {
            Assert.That(AnalogInput.Digitise(0, 1_800_000, 4096), Is.EqualTo(0));
            Assert.That(AnalogInput.Digitise(900_000, 1_800_000, 4096), Is.EqualTo(2048));
            Assert.That(AnalogInput.Digitise(1_800_000, 1_800_000, 4096), Is.EqualTo(4095), "the reference itself is the top count");
            Assert.That(AnalogInput.Digitise(-1, 1_800_000, 4096), Is.EqualTo(0));
        }

        /// <summary>
        /// A port's own range goes through the same conversion.
        /// </summary>
        [Test]
        public void ControllerPortInfo_ScaleAxis_UsesTheSharedConversion()
        {
            ControllerPortInfo info = new ControllerPortInfo("p", "P", ControllerPortKind.AnalogStick, 1, axisMinimum: 0, axisMaximum: 63);
            Assert.That(info.ScaleAxis(short.MinValue), Is.EqualTo(0));
            Assert.That(info.ScaleAxis(0), Is.EqualTo((int)AnalogInput.Scale(0, 0, 63)));
            Assert.That(info.ScaleAxis(short.MaxValue), Is.EqualTo(63));
        }
    }
}
