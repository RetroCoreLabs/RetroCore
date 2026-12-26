//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Chips.Base;
using RetroCore.Machines.Base;
using RetroCore.Machines.C64;

using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Verifies the SID audio chain end-to-end on the machine side: programming a
    /// voice through the $D400 register block makes the SID push non-silent samples
    /// into the machine's <see cref="SoundMixer"/>, which is what the host audio pump
    /// pulls from.
    /// </summary>
    [TestFixture]
    public class C64SoundTests
    {
        private static string? FindRomDir()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            for (int i = 0; i < 12 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "Emulated.Machines", "ROMS", "C64");
                if (File.Exists(Path.Combine(candidate, "c64-kernal.rom"))) return candidate;
                dir = Path.GetDirectoryName(dir)!;
            }
            return null;
        }

        private static C64Machine? BootedC64()
        {
            string? romDir = FindRomDir();
            if (romDir == null) return null;
            C64Machine c64 = new C64Machine(
                File.ReadAllBytes(Path.Combine(romDir, "c64-basic.rom")),
                File.ReadAllBytes(Path.Combine(romDir, "c64-kernal.rom")),
                File.ReadAllBytes(Path.Combine(romDir, "c64-chargen.rom")));
            for (int i = 0; i < 30; i++) c64.Run(100_000);
            return c64;
        }

        /// <summary>
        /// Gate a SID voice (triangle, full sustain, max volume) and confirm the mixer
        /// renders non-silent stereo samples — interleaving Run + Render the way the
        /// host audio callback drains the ring so the buffer never blocks.
        /// </summary>
        [Test]
        public void Sid_GatedVoice_MixerRendersNonSilentAudio()
        {
            C64Machine? c64 = BootedC64();
            if (c64 == null)
            {
                Assert.Ignore("C64 ROMs not found — SID audio test skipped.");
                return;
            }

            SoundMixer mixer = (SoundMixer)((IAudioMachine)c64).Mixer;
            float[] buf = new float[256 * 2];   // interleaved L,R

            // Drain any silence accumulated during boot so the ring starts empty.
            for (int i = 0; i < 8; i++) mixer.Render(buf, 0, 256);

            // Program SID voice 1: volume = 15; mid-range frequency; instant attack;
            // full sustain; triangle waveform with the GATE bit set (note on).
            c64.Poke(0xD418, 0x0F);   // filter mode / master volume = 15
            c64.Poke(0xD400, 0x00);   // voice-1 frequency low
            c64.Poke(0xD401, 0x20);   // voice-1 frequency high
            c64.Poke(0xD405, 0x00);   // attack = 0, decay = 0
            c64.Poke(0xD406, 0xF0);   // sustain = 15, release = 0
            c64.Poke(0xD404, 0x11);   // control: triangle + GATE on

            // Run + drain in small chunks (mirrors the host audio callback cadence)
            // and track the loudest rendered sample.
            float peak = 0.0f;
            for (int iter = 0; iter < 60; iter++)
            {
                c64.Run(2_000);
                mixer.Render(buf, 0, 256);
                for (int i = 0; i < buf.Length; i++)
                {
                    float a = Math.Abs(buf[i]);
                    if (a > peak) peak = a;
                }
            }

            Assert.That(peak, Is.GreaterThan(0.001f),
                "SID must produce audible samples after a voice is gated on");
        }
    }
}
