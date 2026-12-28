//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Machines.Base.Cassette;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Tests for the Apple II cassette interface: the TAPEOUT ($C020) toggle, the
    /// cycle-timed TAPEIN ($C060) half-cycle player, payload synthesis, WAV import,
    /// and the soft-switch + machine wiring.
    /// </summary>
    [TestFixture]
    public class AppleIICassetteTests
    {
        private const int HeaderHalf = 665;   // ~770 Hz leader half-cycle, in CPU cycles

        [Test]
        public void Output_Toggles_OnEachAccess()
        {
            AppleCassette c = new AppleCassette(1_022_727);
            long cyc = 0;
            c.SetCpuCycleSource(() => cyc);

            Assert.That(c.OutputLevel, Is.False);
            c.ToggleOutput(); cyc = 100;
            Assert.That(c.OutputLevel, Is.True);
            c.ToggleOutput(); cyc = 200;
            Assert.That(c.OutputLevel, Is.False);
        }

        [Test]
        public void Input_FollowsSynthesisedLeader_TogglingEachHalfCycle()
        {
            AppleCassette c = new AppleCassette(1_022_727);
            long cyc = 0;
            c.SetCpuCycleSource(() => cyc);
            c.MountPayload(new byte[] { 0x00 });
            Assert.That(c.IsMounted, Is.True);

            // Level starts low and holds through the first leader half-cycle…
            cyc = 0; Assert.That(c.ReadInput() & 0x80, Is.EqualTo(0x00));
            cyc = HeaderHalf - 1; Assert.That(c.ReadInput() & 0x80, Is.EqualTo(0x00));
            // …flips at the first boundary…
            cyc = HeaderHalf; Assert.That(c.ReadInput() & 0x80, Is.EqualTo(0x80));
            // …and flips again at the second.
            cyc = HeaderHalf * 2; Assert.That(c.ReadInput() & 0x80, Is.EqualTo(0x00));
        }

        [Test]
        public void Wav_MonoPcm_Imports()
        {
            // 16-bit mono PCM, 8 kHz, square wave: ++ -- ++ -- (transition every 2 samples).
            short[] samples = { 8000, 8000, -8000, -8000, 8000, 8000, -8000, -8000 };
            byte[] wav = BuildWav16(8000, samples);

            AppleCassette c = new AppleCassette(1_022_727);
            long cyc = 0;
            c.SetCpuCycleSource(() => cyc);

            Assert.That(c.MountWav(wav), Is.True);
            Assert.That(c.IsMounted, Is.True);
        }

        [Test]
        public void Wav_Garbage_Rejected()
        {
            AppleCassette c = new AppleCassette(1_022_727);
            Assert.That(c.MountWav(new byte[] { 1, 2, 3, 4 }), Is.False);
            Assert.That(c.IsMounted, Is.False);
        }

        [Test]
        public void SoftSwitches_RouteC020AndC060()
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches();
            AppleCassette c = new AppleCassette(1_022_727);
            long cyc = 0;
            c.SetCpuCycleSource(() => cyc);
            sw.Cassette = c;
            c.MountPayload(new byte[] { 0x00 });

            // $C060 follows the player.
            cyc = 0; Assert.That(sw.Read(0xC060) & 0x80, Is.EqualTo(0x00));
            cyc = HeaderHalf; Assert.That(sw.Read(0xC060) & 0x80, Is.EqualTo(0x80));

            // $C020 access flips TAPEOUT.
            bool before = c.OutputLevel;
            sw.Read(0xC020);
            Assert.That(c.OutputLevel, Is.EqualTo(!before));
        }

        [Test]
        public void Machine_LoadCassettePayload_Mounts()
        {
            AppleIIPlusMachine m = new AppleIIPlusMachine();
            Assert.That(m.LoadCassette(new byte[] { 1, 2, 3 }, isWav: false), Is.True);
            Assert.That(m.Cassette.IsMounted, Is.True);
        }

        // Build a minimal RIFF/WAVE: 16-bit mono PCM.
        private static byte[] BuildWav16(int sampleRate, short[] samples)
        {
            int dataLen = samples.Length * 2;
            List<byte> b = new List<byte>(44 + dataLen);
            void U32(int v) { b.Add((byte)v); b.Add((byte)(v >> 8)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 24)); }
            void U16(int v) { b.Add((byte)v); b.Add((byte)(v >> 8)); }
            void Tag(string s) { foreach (char ch in s) b.Add((byte)ch); }

            Tag("RIFF"); U32(36 + dataLen); Tag("WAVE");
            Tag("fmt "); U32(16); U16(1); U16(1); U32(sampleRate); U32(sampleRate * 2); U16(2); U16(16);
            Tag("data"); U32(dataLen);
            for (int i = 0; i < samples.Length; i++) U16((ushort)samples[i]);
            return b.ToArray();
        }
    }
}
