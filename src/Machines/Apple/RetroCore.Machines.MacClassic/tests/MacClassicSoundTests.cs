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
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using RetroCore.Machines.MacClassic.Sound;

using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Sound on the compact Macintosh: one sample per scan line out of the sound buffer, the
    /// VIA's volume bits and sound-enable pin, into the mixer the host pulls from. The last test
    /// listens to the real 512K ROM's start-up beep.
    /// </summary>
    [TestFixture]
    public class MacClassicSoundTests
    {
        /// <summary>
        /// The 128K/512K/Plus/SE ROM sits at this bus address; RAM is at $600000 while the overlay is on.
        /// </summary>
        private const uint RomBase = 0x40_0000u;

        /// <summary>
        /// Where RAM answers while the ROM overlay is on (Inside Macintosh III, p. III-17).
        /// </summary>
        private const uint RamWhileOverlayOn = 0x60_0000u;

        /// <summary>
        /// The sample rate the board produces: 15,667,200 / 704 (Guide to the Macintosh Family Hardware, ch. 13).
        /// </summary>
        private const double BoardSampleRate = 15_667_200.0 / 704.0;

        /// <summary>
        /// Every compact Mac offers a mixer with its sound output registered.
        /// </summary>
        [Test]
        public void EveryCompactMac_HasAMixer_WithTheSoundOutputRegistered()
        {
            string[] models = { "128", "512", "Plus", "SE" };
            for (int i = 0; i < models.Length; i++)
            {
                MacClassicMachine machine = new MacClassicMachine(models[i], MacFloppyMode.EmulatedChip);
                IAudioMachine audio = machine;
                Assert.That(audio.Mixer, Is.Not.Null, models[i] + " has a mixer");
                IReadOnlyList<ISoundChip> chips = ((Chips.Base.SoundMixer)audio.Mixer).GetChips();
                Assert.That(chips.Count, Is.EqualTo(1), models[i] + " registers one sound source");
                Assert.That(chips[0], Is.SameAs(machine.Sound));
                Assert.That(machine.Sound.SoundOff, Is.True, models[i] + " starts with the sound off: PB7 is a pulled-up input until the ROM sets it");
            }
        }

        /// <summary>
        /// The eight volume gains rise with the value, 7 is full and 0 is quiet but not silent:
        /// the summing network always has its fixed resistor in.
        /// </summary>
        [Test]
        public void VolumeGains_RiseWithTheValue_AndZeroIsNotSilent()
        {
            Assert.That(MacCompactSound.VolumeGain(7), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(MacCompactSound.VolumeGain(0), Is.GreaterThan(0.05f).And.LessThan(0.15f), "470K alone against all four resistors");
            for (int v = 1; v < 8; v++)
            {
                Assert.That(MacCompactSound.VolumeGain(v), Is.GreaterThan(MacCompactSound.VolumeGain(v - 1)), "volume " + v + " is louder than " + (v - 1));
            }
        }

        /// <summary>
        /// A square wave written into the main sound buffer comes out of the mixer at the pitch
        /// the board's line rate gives it; PB7 high mutes it; volume 0 is much quieter than 7.
        /// </summary>
        [Test]
        public void ASquareWaveInTheSoundBuffer_ComesOutAtTheBoardsPitch_Pb7Mutes_AndVolumeAttenuates()
        {
            MacClassicMachine machine = new MacClassicMachine("512", MacFloppyMode.EmulatedChip);
            Assert.That(machine.LoadRom(LoopingRom(64 * 1024)), Is.True);
            machine.Reset();
            Chips.Base.SoundMixer mixer = (Chips.Base.SoundMixer)((IAudioMachine)machine).Mixer;

            // The main buffer: 370 words at RAM top - $300. Eight samples low, eight high, so the
            // period is 16 lines: 22,254.5 / 16 = 1,390.9 Hz.
            uint ramBytes = 512u * 1024u;
            uint buffer = RamWhileOverlayOn + ramBytes - 0x300u;
            for (int i = 0; i < MacCompactSound.SamplesPerFrame; i++)
            {
                byte sample = ((i / 8) & 1) == 0 ? (byte)0x00 : (byte)0xFF;
                machine.Bus.WriteMemory(buffer + (uint)(i * 2), sample);
                machine.Bus.WriteMemory(buffer + (uint)(i * 2) + 1u, 0x00);
            }

            // VIA: port A all outputs, overlay on, main buffer, volume 7; port B PB7 an output, low = sound on.
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x03, 0xFF);
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x01, (byte)(MacClassicMachine.PA_OVERLAY | MacClassicMachine.PA_SOUND_PAGE | 0x07));
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x02, 0x87);
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x00, 0x07);

            machine.Run(200_000);
            Assert.That(machine.Sound.ScanLines, Is.GreaterThan(1_000), "lines were fetched while the CPU ran");
            Assert.That(machine.Sound.SoundOff, Is.False);
            Assert.That(machine.Sound.Volume, Is.EqualTo(7));

            float[] loud = Render(mixer, 2048);
            float peak7 = Peak(loud);
            Assert.That(peak7, Is.GreaterThan(0.4f), "a full-scale square wave at volume 7 is loud");
            double hz = FundamentalHz(loud, 44_100);
            Assert.That(hz, Is.EqualTo(BoardSampleRate / 16.0).Within(BoardSampleRate / 16.0 * 0.05), "the pitch comes from the board's line rate");

            // Volume 0: the fixed 470K alone.
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x01, (byte)(MacClassicMachine.PA_OVERLAY | MacClassicMachine.PA_SOUND_PAGE));
            Drain(mixer);
            machine.Run(200_000);
            // The first host sample after the write is the one the resampler was building when the
            // volume changed: part old level, part new, as the time-weighted mean says. Measure after it.
            float[] quiet = Render(mixer, 2048);
            Assert.That(machine.Sound.Volume, Is.EqualTo(0));
            float peak0 = Peak(quiet, 8);
            Assert.That(peak0, Is.EqualTo(peak7 * MacCompactSound.VolumeGain(0)).Within(peak7 * 0.03f), "volume 0 is the network's quietest step, not silence");

            // PB7 high: sound off.
            machine.VIA.WriteByte(MacClassicMachine.VIA_START + 0x00, 0x87);
            Drain(mixer);
            machine.Run(200_000);
            Assert.That(machine.Sound.SoundOff, Is.True);
            Assert.That(Peak(Render(mixer, 2048), 8), Is.LessThan(1e-4f), "PB7 high is silence");
        }

        /// <summary>
        /// The real 512K ROM's start-up beep: the ROM writes samples into the main buffer, turns
        /// PB7 on for about forty frames and reshapes the wave each frame, so the speaker plays a
        /// tone whose period is 37 lines (601.5 Hz) for about 0.7 s.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Mac512_BootBeep_IsA601HzTone()
        {
            BootBeep(out double hz, out _, out float peak);
            Assert.That(peak, Is.GreaterThan(0.15f), "the beep is heard: the ROM sets volume 3, a $FA to $06 swing gives about 0.25");
            Assert.That(hz, Is.EqualTo(BoardSampleRate / 37.0).Within(BoardSampleRate / 37.0 * 0.05), "601.5 Hz: a 37-line period at the board's line rate");
        }

        /// <summary>
        /// The beep's length: the ROM plays it for forty frames, about 0.66 s on the machine, waiting
        /// for each vertical blank by polling the VIA with a timeout. The 68000 core counts cycles, so
        /// that wait takes as long as on the machine (0.70 s measured 2026-11-02). The fast core build
        /// (-p:FastMode=true) counts one unit per instruction and cuts it to 0.36 s.
        /// </summary>
        [Test]
        [Timeout(600_000)]
        public void RealRom_Mac512_BootBeep_LastsFortyFrames()
        {
            BootBeep(out _, out double seconds, out _);
            Assert.That(seconds, Is.GreaterThan(0.5).And.LessThan(1.0), "forty frames of beep, about 0.66 s");
        }

        // Boots the real 512K ROM for two seconds of guest time and measures its start-up beep.
        private static void BootBeep(out double hz, out double seconds, out float peak)
        {
            byte[]? rom = FindRomByChecksum(MacRomLoader.CHECKSUM_MAC_512K, 64 * 1024);
            if (rom == null) Assert.Ignore("64 KB Macintosh 512K ROM (28BA4E50) not found: cannot listen to the boot beep.");

            MacClassicMachine machine = new MacClassicMachine("512", MacFloppyMode.EmulatedChip);
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            Chips.Base.SoundMixer mixer = (Chips.Base.SoundMixer)((IAudioMachine)machine).Mixer;

            // Two seconds of guest time, draining the mixer as it fills so nothing is dropped.
            List<float> heard = new List<float>(100_000);
            for (int chunk = 0; chunk < 160; chunk++)
            {
                machine.Run(25_000);
                int buffered = mixer.BufferedSamples;
                if (buffered > 0)
                {
                    float[] got = Render(mixer, buffered);
                    for (int i = 0; i < got.Length; i++) heard.Add(got[i]);
                }
            }
            float[] all = heard.ToArray();
            Assert.That(all.Length, Is.GreaterThan(44_100), "at least a second of sound was produced");

            // Where the beep is: the stretch of 20 ms windows that are loud.
            int window = 44_100 / 50;
            int firstLoud = -1;
            int lastLoud = -1;
            peak = 0f;
            for (int start = 0; start + window <= all.Length; start += window)
            {
                float p = 0f;
                for (int i = start; i < start + window; i++) if (Math.Abs(all[i]) > p) p = Math.Abs(all[i]);
                if (p > peak) peak = p;
                if (p > 0.05f)
                {
                    if (firstLoud < 0) firstLoud = start;
                    lastLoud = start + window;
                }
            }
            Assert.That(firstLoud, Is.GreaterThanOrEqualTo(0), "the ROM beeped");
            seconds = (lastLoud - firstLoud) / 44_100.0;

            // Its pitch: the ROM copies word i-37 into word i, so the wave repeats every 37 lines.
            int middle = firstLoud + (lastLoud - firstLoud) / 2;
            float[] slice = new float[8_192];
            Array.Copy(all, Math.Min(middle, all.Length - slice.Length), slice, 0, slice.Length);
            hz = FundamentalHz(slice, 44_100);
            TestContext.Out.WriteLine($"beep: peak {peak:F3}, from {firstLoud / 44_100.0:F3} s to {lastLoud / 44_100.0:F3} s ({seconds:F2} s), pitch {hz:F1} Hz (601.5 expected); CPU core counts cycles={RetroCore.CPU.MC68K.MC68KCpu.CountsCycles}");
        }

        // A ROM of the given size whose reset vector points at a branch-to-self in the ROM.
        private static byte[] LoopingRom(int size)
        {
            byte[] rom = new byte[size];
            // Initial SSP = $00040000, initial PC = ROM base + $10.
            rom[0] = 0x00; rom[1] = 0x04; rom[2] = 0x00; rom[3] = 0x00;
            uint pc = RomBase + 0x10u;
            rom[4] = (byte)(pc >> 24); rom[5] = (byte)(pc >> 16); rom[6] = (byte)(pc >> 8); rom[7] = (byte)pc;
            rom[0x10] = 0x60; rom[0x11] = 0xFE; // bra.s *
            return rom;
        }

        // Renders the given number of frames from the mixer and returns the left channel.
        private static float[] Render(Chips.Base.SoundMixer mixer, int frames)
        {
            float[] stereo = new float[frames * 2];
            mixer.Render(stereo, 0, frames);
            float[] mono = new float[frames];
            for (int i = 0; i < frames; i++) mono[i] = stereo[i * 2];
            return mono;
        }

        // Throws away everything the mixer holds.
        private static void Drain(Chips.Base.SoundMixer mixer)
        {
            int buffered = mixer.BufferedSamples;
            if (buffered > 0) Render(mixer, buffered);
        }

        private static float Peak(float[] samples, int from = 0)
        {
            float peak = 0f;
            for (int i = from; i < samples.Length; i++) if (Math.Abs(samples[i]) > peak) peak = Math.Abs(samples[i]);
            return peak;
        }

        // The fundamental of a repeating wave: the shortest lag whose autocorrelation is close
        // to the best one found between 2 and 600 samples (74 Hz to 22 kHz at 44.1 kHz).
        private static double FundamentalHz(float[] samples, int sampleRate)
        {
            const int MinLag = 16; // 2.8 kHz at 44.1 kHz: above every tone these tests play
            int maxLag = Math.Min(600, samples.Length / 2);
            double[] corr = new double[maxLag + 1];
            double energy = 0.0;
            for (int i = 0; i < samples.Length; i++) energy += (double)samples[i] * samples[i];
            if (energy <= 0.0) return 0.0;
            for (int lag = 1; lag <= maxLag; lag++)
            {
                double sum = 0.0;
                for (int i = 0; i + lag < samples.Length; i++) sum += (double)samples[i] * samples[i + lag];
                corr[lag] = sum / energy;
            }
            double best = 0.0;
            for (int lag = MinLag; lag <= maxLag; lag++) if (corr[lag] > best) best = corr[lag];
            for (int lag = MinLag; lag < maxLag; lag++)
            {
                if (corr[lag] >= best * 0.9 && corr[lag] > corr[lag - 1] && corr[lag] >= corr[lag + 1])
                {
                    return (double)sampleRate / lag;
                }
            }
            return 0.0;
        }

        private static byte[]? FindRomByChecksum(uint checksum, int size)
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string[] dirs = { RetroCorePaths.GetMachineRomsRoot("Macintosh"), Path.Combine(home, "unsorted"), home };
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!Directory.Exists(dirs[i])) continue;
                string[] files = Directory.GetFiles(dirs[i]);
                for (int f = 0; f < files.Length; f++)
                {
                    string ext = Path.GetExtension(files[f]).ToLowerInvariant();
                    if (ext != ".rom" && ext != ".bin") continue;
                    long len;
                    try { len = new FileInfo(files[f]).Length; }
                    catch (IOException) { continue; }
                    if (len != size) continue;
                    byte[] data;
                    try
                    {
                        using FileStream fs = new FileStream(files[f], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        data = new byte[fs.Length];
                        int read = 0;
                        while (read < data.Length)
                        {
                            int n = fs.Read(data, read, data.Length - read);
                            if (n <= 0) break;
                            read += n;
                        }
                    }
                    catch (IOException) { continue; }
                    if (MacRomLoader.ComputeChecksum(data) == checksum) return data;
                }
            }
            return null;
        }
    }
}
