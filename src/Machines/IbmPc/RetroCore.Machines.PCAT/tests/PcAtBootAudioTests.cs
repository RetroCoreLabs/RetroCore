//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Captures the PC-speaker sample stream the machine produces across a real Award 286
    /// boot and writes it to a WAV so the actual audio can be inspected. Reports the noise
    /// floor during SILENT windows (no tone) — if that is near zero the chip audio path is
    /// clean and any live "white noise" is the host real-time / ring-buffer path; if it is
    /// high, the chip path itself is generating noise. [Explicit] — needs the staged ROM.
    /// </summary>
    [TestFixture]
    public class PcAtBootAudioTests
    {
        private const string Rom =
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
        private const string ScratchDir =
            @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\0a31fdab-f6d4-4ab7-816a-9e99e32fd23c\scratchpad";

        private sealed class CapturingMixer : ISoundMixer
        {
            public readonly List<float> Samples = new List<float>();
            public int SampleRate => 44100;
            public void PushSample(ISoundChip chip, float sample) => Samples.Add(sample);
            public void Render(float[] outputBuffer, int offset, int frameCount) { }
        }

        [Test]
        [Explicit("needs the staged Award 286 ROM")]
        public void Capture_boot_audio_and_measure_noise_floor()
        {
            if (!File.Exists(Rom)) Assert.Ignore("Award 286 ROM not staged.");

            PcAt286Machine m = PcAtTestBios.New286(Rom);
            CapturingMixer cap = new CapturingMixer();
            m.Speaker.RegisterWithSoundMixer(cap);
            m.Speaker.SoundState.Enabled = true;
            m.Speaker.SoundState.Muted = false;

            m.Reset();
            // ~2.5 s of emulated audio through POST (6 MHz → plenty for the POST beep).
            for (int c = 0; c < 8; c++)
            {
                m.Run(2_000_000);
                if (m.RunState == MachineRunState.Halted) break;
            }

            List<float> s = cap.Samples;
            Assert.That(s.Count, Is.GreaterThan(1000), "no audio captured");

            // Global stats + a per-100ms-window RMS profile to separate tone from silence.
            int win = 4410;   // 100 ms at 44.1 kHz
            double gMax = 0, gRms = 0;
            double quietWorst = 0;          // worst (highest) RMS among the QUIET windows
            int windows = 0, quietWindows = 0;
            var profile = new System.Text.StringBuilder();
            for (int i = 0; i < s.Count; i += win)
            {
                int n = Math.Min(win, s.Count - i);
                double sum = 0, peak = 0;
                for (int j = 0; j < n; j++) { float v = s[i + j]; sum += v * v; if (Math.Abs(v) > peak) peak = Math.Abs(v); }
                double rms = Math.Sqrt(sum / n);
                gRms += sum; if (peak > gMax) gMax = peak;
                windows++;
                // A "quiet" window is one whose peak is well below a driven tone (~0.25).
                if (peak < 0.03) { quietWindows++; if (rms > quietWorst) quietWorst = rms; }
                profile.Append($"{rms:F4} ");
            }
            gRms = Math.Sqrt(gRms / s.Count);

            // Write a 16-bit mono WAV for listening.
            try
            {
                Directory.CreateDirectory(ScratchDir);
                WriteWav(Path.Combine(ScratchDir, "pcat-boot-audio.wav"), s, 44100);
                File.WriteAllText(Path.Combine(ScratchDir, "pcat-boot-audio.txt"),
                    $"samples={s.Count} dur={s.Count / 44100.0:F3}s peak={gMax:F4} rms={gRms:F4}\n" +
                    $"windows={windows} quietWindows={quietWindows} worstQuietRms={quietWorst:F5}\n\n" +
                    $"per-100ms RMS profile:\n{profile}\n");
            }
            catch (IOException) { }

            TestContext.Out.WriteLine($"[BootAudio] samples={s.Count} dur={s.Count / 44100.0:F2}s peak={gMax:F4} " +
                                      $"rms={gRms:F4} quietWindows={quietWindows}/{windows} worstQuietRms={quietWorst:F5}");

            // The chip audio path should be CLEAN: silent windows must be near-zero RMS
            // (a driven tone is ~0.1-0.18 RMS). A high noise floor in quiet windows means
            // the chip itself is generating noise.
            Assert.That(quietWorst, Is.LessThan(0.02),
                $"noise floor in quiet windows is {quietWorst:F5} — the chip audio path is generating noise. See pcat-boot-audio.wav");
        }

        private static void WriteWav(string path, List<float> samples, int rate)
        {
            using FileStream fs = new FileStream(path, FileMode.Create);
            using BinaryWriter w = new BinaryWriter(fs);
            int dataBytes = samples.Count * 2;
            w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + dataBytes);
            w.Write(new[] { 'W', 'A', 'V', 'E' });
            w.Write(new[] { 'f', 'm', 't', ' ' }); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(new[] { 'd', 'a', 't', 'a' }); w.Write(dataBytes);
            for (int i = 0; i < samples.Count; i++)
            {
                float v = samples[i]; if (v > 1f) v = 1f; if (v < -1f) v = -1f;
                w.Write((short)(v * 32767));
            }
        }
    }
}
