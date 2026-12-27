//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The host audio device, not the wall clock, sets how fast the machine must make samples.
    /// </summary>
    /// <remarks>
    /// After a sound, Chuckie Egg leaves SOUND ENABLE on with the DAC at a fixed value, so the sound
    /// line sits at a steady level. On the real machine a steady level is silent. In the emulator,
    /// whenever the mixer ran out of samples it handed the host zeros in the middle of that level:
    /// a train of steps heard as white noise until the game set the line back to 0 V. The mixer ran
    /// out because the engine paced the machine to the wall clock and only ever held it back (above
    /// a high-water mark), never sped it up, so a device that pulls a little faster than the wall
    /// clock, or in bursts, drained the backlog. This test pulls 2% faster than real time.
    /// The time is simulated (<see cref="RetroCore.Testing.SimulatedClock"/>). With the computer's own
    /// clock the test went red when the computer was busy with something else.
    /// </remarks>
    [TestFixture]
    [Category("Dragon")]
    [Category("Sound")]
    public class DragonSoundHostPacingTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
        }

        [Test]
        public void SteadyLevel_DeviceFasterThanWallClock_ReachesHostWithoutGaps()
        {
            Dragon32Machine m = new Dragon32Machine();
            const int Frames = 512;
            const double PullRate = 44100 * 1.02;
            float[] buffer = new float[Frames * 2];
            bool levelSet = false;
            float steady = 0.0f;
            long underrunsAtSet = 0;
            long underruns = 0;
            int checkedSamples = 0;
            int offLevel = 0;
            bool reachedLevel = false;

            EmulationEngine? pulledEngine = null;
            RetroCore.Testing.SimulatedClock clock = new RetroCore.Testing.SimulatedClock(1000.0 * Frames / PullRate, 9000.0, nowMs =>
            {
                // On the engine's own thread, while it waits: the machine stands still here.
                if (!levelSet && nowMs >= 2000)
                {
                    // SOUND ENABLE on, DAC 0, mux on the DAC: the line sits at 0.20 V.
                    m.Bus.WriteMemory(0xFF23, 0x3C);
                    steady = m.Sound.OutputLevel * m.Sound.SoundState.Volume;
                    underrunsAtSet = m.Mixer.UnderrunCount;
                    levelSet = true;
                }

                pulledEngine!.Audio.Fill(buffer, Frames);
                if (!levelSet) return;

                for (int i = 0; i < buffer.Length; i += 2)
                {
                    bool atLevel = System.Math.Abs(buffer[i] - steady) < 1e-4f;
                    if (!reachedLevel)
                    {
                        // Samples queued before the write still carry 0; start at the first one after it.
                        reachedLevel = atLevel;
                        if (!reachedLevel) continue;
                    }

                    checkedSamples++;
                    if (!atLevel) offLevel++;
                }

                underruns = m.Mixer.UnderrunCount - underrunsAtSet;
            });

            using EmulationEngine engine = new EmulationEngine { Clock = clock };
            pulledEngine = engine;
            engine.AttachMachine(m);
            engine.Start();
            bool finished = clock.WaitForEnd(120_000);
            engine.Stop();

            Assert.That(finished, Is.True, "nine seconds of machine time did not run in two minutes");
            Assert.That(steady, Is.GreaterThan(0.01f), "The test needs a non-zero steady level.");
            Assert.That(checkedSamples, Is.GreaterThan(200_000));
            Assert.That(underruns, Is.EqualTo(0), "The mixer ran out of samples while the device was pulling.");
            Assert.That(offLevel, Is.EqualTo(0), "Samples off the steady level reached the host.");
        }
    }
}
