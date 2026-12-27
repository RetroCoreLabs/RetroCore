//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The Apple II's picture and sound follow the CPU's clock cycles.
    /// </summary>
    /// <remarks>
    /// Both counted instructions, as if each took one cycle. In a second of the machine's time it then
    /// made about a quarter of the samples and pictures it should. A host that follows the sound device
    /// ran the machine 3.7 times too fast to get enough of them (measured 2026-12-27).
    /// </remarks>
    [TestFixture]
    public sealed class AppleIITimeTests
    {
        /// <summary>The CPU's clock in hertz.</summary>
        private const int ClockHz = 1_022_727;

        /// <summary>One second of the CPU's cycles gives 60 pictures and 44,100 samples.</summary>
        [Test]
        public void OneSecondOfCycles_Gives60PicturesAnd44100Samples()
        {
            TestRoms.Require(typeof(AppleIIMachine));
            AppleIIMachine machine = new AppleIIMachine();
            machine.Cpu.TurboMode = true;
            IAudioStatistics sound = (IAudioStatistics)((IAudioMachine)machine).Mixer;
            long picturesBefore = (long)machine.Video.GetDisplayStatistics().FrameCount;
            long samplesBefore = sound.SamplesGenerated + sound.OverrunCount;

            long start = machine.Cpu.TotalCycles;
            while (machine.Cpu.TotalCycles - start < ClockHz) machine.Run(1000);

            // A thousand instructions more than the second is at most 7000 cycles: 0.7 %.
            Assert.That((long)machine.Video.GetDisplayStatistics().FrameCount - picturesBefore, Is.InRange(59, 61), "pictures");
            Assert.That(sound.SamplesGenerated + sound.OverrunCount - samplesBefore, Is.InRange(44_050, 44_450), "samples");
        }
    }
}
