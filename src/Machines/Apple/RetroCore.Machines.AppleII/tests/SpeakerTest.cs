//
// SPDX-License-Identifier: MIT
// Diagnostic — verifies the $C030 speaker-click path end-to-end.
//

using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    [TestFixture]
    public class SpeakerTest
    {
        [Test]
        public void ReadC030_TogglesSpeakerCone()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();
            bool initial = machine.Speaker.ConeUp;
            machine.Bus.ReadMemory(0xC030);
            Assert.That(machine.Speaker.ConeUp, Is.Not.EqualTo(initial), "First $C030 read should toggle cone.");
            machine.Bus.ReadMemory(0xC030);
            Assert.That(machine.Speaker.ConeUp, Is.EqualTo(initial), "Second read should toggle back.");
        }

        [Test]
        public void WriteC030_TogglesSpeakerCone()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();
            bool initial = machine.Speaker.ConeUp;
            machine.Bus.WriteMemory(0xC030, 0);
            Assert.That(machine.Speaker.ConeUp, Is.Not.EqualTo(initial), "$C030 write should toggle cone same as read.");
        }

        /// <summary>
        /// A program that clicks twice between two sound samples makes a short pulse. The longer the pulse,
        /// the louder the sample: that is how programs play recorded sound on this speaker.
        /// </summary>
        [Test]
        public void TwoClicksInOneSample_MakeAPulseOfTheirLength()
        {
            float quarter = PulseOf(5);
            float half = PulseOf(10);
            Assert.That(quarter, Is.GreaterThan(0.05f));
            Assert.That(half, Is.EqualTo(2 * quarter).Within(0.001f));
        }

        // The sample a speaker gives when its cone is out for some of the 20 cycles of the sample.
        private static float PulseOf(int cycles)
        {
            long now = 0;
            AppleIISpeaker speaker = new AppleIISpeaker();
            LastSample mixer = new LastSample();
            speaker.SetCpuCycleSource(() => now);
            speaker.RegisterWithSoundMixer(mixer);
            speaker.EmitSample();
            Assert.That(mixer.Value, Is.Zero, "a speaker at rest is silent");
            now = 3;
            speaker.Click();
            now = 3 + cycles;
            speaker.Click();
            now = 20;
            speaker.EmitSample();
            return mixer.Value;
        }

        private sealed class LastSample : ISoundMixer
        {
            public float Value { get; private set; }

            public int SampleRate => 44_100;

            public void PushSample(ISoundChip chip, float sample) => Value = sample;

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }

        [Test]
        public void MixerRender_ReturnsNonZeroAfterBellRun()
        {
            string romPath = AppleIIFiles.Rom("apple.rom");
            if (!System.IO.File.Exists(romPath))
            {
                Assert.Ignore(AppleIIFiles.Missing(romPath));
            }

            AppleIIMachine machine = new AppleIIPlusMachine();
            machine.LoadRomAutoDetect(System.IO.File.ReadAllBytes(romPath));
            machine.Reset();

            // Boot to prompt.
            machine.Run(500_000);

            // Grab the mixer via the IAudioMachine interface (explicit impl).
            IAudioMachine audio = (IAudioMachine)machine;
            ISoundMixer mixer = audio.Mixer;

            // Drain any pre-existing samples so we start clean.
            float[] drain = new float[2048];
            mixer.Render(drain, 0, 1024);

            // Queue CTRL-G, then run the BELL routine. Record how many
            // samples the speaker pushes to the mixer by rendering after.
            machine.Keyboard.SetKeyboardInput(0x07);
            machine.Run(500_000);

            // Render the buffer. We expect non-zero amplitudes somewhere
            // in the output if the speaker actually fed samples into the
            // mixer's ring buffer.
            float[] outBuf = new float[44100];       // 0.5 sec worth.
            mixer.Render(outBuf, 0, 22050);          // render 0.5 sec of stereo = 22050 frames.
            float peak = 0;
            int nonZeroCount = 0;
            for (int i = 0; i < outBuf.Length; i++)
            {
                float a = System.Math.Abs(outBuf[i]);
                if (a > 0) nonZeroCount++;
                if (a > peak) peak = a;
            }

            TestContext.Out.WriteLine($"Non-zero samples: {nonZeroCount} / {outBuf.Length}; peak={peak:F3}");

            Assert.That(peak, Is.GreaterThan(0.01f), "Mixer should emit audible amplitude after BELL.");
        }

        [Test]
        public void BellCharacter_ViaKeyboardLatch_TriggersC030Clicks()
        {
            string romPath = AppleIIFiles.Rom("apple.rom");
            if (!System.IO.File.Exists(romPath))
            {
                Assert.Ignore(AppleIIFiles.Missing(romPath));
            }

            AppleIIMachine machine = new AppleIIPlusMachine();
            machine.LoadRomAutoDetect(System.IO.File.ReadAllBytes(romPath));
            machine.Reset();

            // Spin up to the Applesoft ']' prompt.
            machine.Run(500_000);
            long clicksAtPrompt = machine.Speaker.ClickCount;

            // Push BEL ($07).
            machine.Keyboard.SetKeyboardInput(0x07);
            machine.Run(500_000);
            long clicksAfterBel = machine.Speaker.ClickCount;
            long belClicks = clicksAfterBel - clicksAtPrompt;

            TestContext.Out.WriteLine($"Clicks at prompt: {clicksAtPrompt}");
            TestContext.Out.WriteLine($"Clicks after CTRL-G: {clicksAfterBel} (delta {belClicks})");

            // Applesoft BELL routine does exactly 200 $C030 accesses. If we
            // see ~200 delta clicks, CTRL-G is hitting the bell path.
            // If 0, the CTRL-G input was consumed silently (no BELL call).
            Assert.That(belClicks, Is.GreaterThan(50), $"Expected Applesoft to call BELL and click $C030 ~200 times; got {belClicks}.");
        }
    }
}
