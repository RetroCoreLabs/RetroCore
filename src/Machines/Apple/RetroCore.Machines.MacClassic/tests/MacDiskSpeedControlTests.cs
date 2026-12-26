//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The disk-speed pulse generator decodes what the 128K ROM writes: the shift-register codes
    /// for a speed value S come back as S, dither included.
    /// </summary>
    [TestFixture]
    public class MacDiskSpeedControlTests
    {
        /// <summary>
        /// Fill a frame's worth of low bytes the way the ROM's routine at $1C12 does for a speed
        /// value: n = (399 - S) / 10 steps, with the remainder's tenths taking the next code.
        /// </summary>
        private static byte[] RomCodesForSpeed(int speed)
        {
            int n = (399 - speed) / 10;
            int r = (399 - speed) % 10;
            byte current = MacDiskSpeedControl.CodeForSteps(n);
            byte next = MacDiskSpeedControl.CodeForSteps(n + 1);
            byte[] codes = new byte[MacDiskSpeedControl.WordsPerFrame];
            for (int i = 0; i < codes.Length; i++) codes[i] = (i % 10) < r ? next : current;
            return codes;
        }

        [Test]
        public void TheSequenceStartsAtTheSeed_AndNeverRepeatsWithin63Steps()
        {
            Assert.That(MacDiskSpeedControl.CodeForSteps(0), Is.EqualTo(MacDiskSpeedControl.SeedCode));
            bool[] seen = new bool[64];
            for (int steps = 0; steps < 63; steps++)
            {
                byte code = MacDiskSpeedControl.CodeForSteps(steps);
                Assert.That(code, Is.Not.EqualTo(0), "the register never reaches 0");
                Assert.That(seen[code], Is.False, "code " + code + " repeated at step " + steps);
                seen[code] = true;
                Assert.That(MacDiskSpeedControl.StepsFor(code), Is.EqualTo(steps));
            }
            Assert.That(MacDiskSpeedControl.StepsFor(0), Is.EqualTo(MacDiskSpeedControl.StepsForUnknownCode), "0 is not a code");
        }

        [TestCase(399)]
        [TestCase(256)]
        [TestCase(128)]
        [TestCase(37)]
        [TestCase(0)]
        public void AFrameOfRomCodes_DecodesToTheSpeedValueTheRomWrote(int speed)
        {
            byte[] codes = RomCodesForSpeed(speed);
            MacDiskSpeedControl pwm = new MacDiskSpeedControl();
            bool completed = false;
            for (int i = 0; i < codes.Length; i++) completed = pwm.AddScanLineCode(codes[i]);
            Assert.That(completed, Is.True, "370 words complete a frame");
            double decodedSpeed = 399.0 - 10.0 * pwm.LastFrameAverageSteps;
            Assert.That(decodedSpeed, Is.EqualTo(speed).Within(0.5), "the frame average gives back S to within half a unit");
        }

        [Test]
        public void TheFrameOnlyCompletesAt370Words_AndResetForgetsAPartialFrame()
        {
            MacDiskSpeedControl pwm = new MacDiskSpeedControl();
            for (int i = 0; i < MacDiskSpeedControl.WordsPerFrame - 1; i++)
                Assert.That(pwm.AddScanLineCode(MacDiskSpeedControl.SeedCode), Is.False);
            pwm.Reset();
            Assert.That(pwm.LastFrameAverageSteps, Is.EqualTo(MacDiskSpeedControl.StepsForUnknownCode));
            for (int i = 0; i < MacDiskSpeedControl.WordsPerFrame - 1; i++) pwm.AddScanLineCode(MacDiskSpeedControl.SeedCode);
            Assert.That(pwm.AddScanLineCode(MacDiskSpeedControl.SeedCode), Is.True);
            Assert.That(pwm.LastFrameAverageSteps, Is.EqualTo(0.0));
        }
    }
}
