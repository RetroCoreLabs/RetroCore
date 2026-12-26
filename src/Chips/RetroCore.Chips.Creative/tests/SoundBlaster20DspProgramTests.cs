//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Chips.Creative.Tests
{
    /// <summary>
    /// Creative's real DSP 2.02 program running on the card: the guide's reset (AAh), the version
    /// command (2.02), the identification and forced-interrupt commands, and a DMA block played
    /// out of the DAC into a mixer.
    /// </summary>
    /// <remarks>
    /// The program is not in the repository. These tests need sbv202.bin, made by
    /// src/eng/scripts/build-sb-dsp-rom.ps1, in the shared PC card ROM folder
    /// (machines folder, IsaCards\ROMs, any folder under it) or a PC/AT's ROMs folder. They are
    /// [Explicit] because of that file, and they FAIL, saying where to put it, when it is missing.
    /// The PC side follows Creative's "Sound Blaster Series Hardware Programming Guide",
    /// chapter 2: wait for bit 7 of base + Ch to clear before each write, and for bit 7 of
    /// base + Eh to be set before each read.
    /// </remarks>
    [TestFixture]
    [Explicit("Needs Creative's DSP program sbv202.bin, built by src/eng/scripts/build-sb-dsp-rom.ps1.")]
    public class SoundBlaster20DspProgramTests
    {
        private const uint Base = 0x220;

        // How long to wait for the DSP before failing: a generous 100 ms of card time.
        private const int TimeoutMicroseconds = 100_000;

        // ── Tests ──

        /// <summary>
        /// Guide, "Resetting DSP": write 1 to base + 6h, wait 3 microseconds, write 0; the DSP
        /// answers AAh within 100 microseconds.
        /// </summary>
        [Test]
        public void Reset_TheDspAnswersAAh()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit();
            ResetDsp(card, slot);
        }

        /// <summary>
        /// Command E1h, "Get DSP version number": 2, then 2.
        /// </summary>
        [Test]
        public void VersionCommand_Answers2_02()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit();
            ResetDsp(card, slot);
            WriteDsp(card, slot, 0xE1);
            Assert.That(ReadDsp(card, slot), Is.EqualTo(2), "major version");
            Assert.That(ReadDsp(card, slot), Is.EqualTo(2), "minor version");
        }

        /// <summary>
        /// Command E0h with a byte gives the byte's complement (Sb202Spec.md, "DSP identification").
        /// </summary>
        [Test]
        public void IdentificationCommand_ComplementsTheByte()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit();
            ResetDsp(card, slot);
            WriteDsp(card, slot, 0xE0);
            WriteDsp(card, slot, 0x5A);
            Assert.That(ReadDsp(card, slot), Is.EqualTo(0xA5));
        }

        /// <summary>
        /// Command F2h pulses IREQUEST#: the IRQ line rises; a read of base + Eh acknowledges it.
        /// </summary>
        [Test]
        public void ForcedInterruptCommand_RaisesTheIrq_AndTheAcknowledgeLowersIt()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit();
            ResetDsp(card, slot);
            WriteDsp(card, slot, 0xF2);
            int waited = 0;
            while (!slot.Irq(7) && waited < TimeoutMicroseconds)
            {
                SoundBlaster20BoardTests.Run(card, 1);
                waited++;
            }
            Assert.That(slot.Irq(7), Is.True, "IRQ 7 after F2h");
            slot.In(Base + 0xE);
            Assert.That(slot.Irq(7), Is.False);
        }

        /// <summary>
        /// Command 20h, "direct mode ADC": the program converts the microphone level by successive
        /// approximation against the DAC and answers the largest code whose DAC level is not above
        /// the input: 0.5 of full scale gives C0h, -0.25 gives 60h.
        /// </summary>
        [Test]
        public void DirectAdcCommand_ConvertsTheMicrophoneLevel()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit();
            ResetDsp(card, slot);
            card.MicrophoneLevel = 0.5f;
            WriteDsp(card, slot, 0x20);
            Assert.That(ReadDsp(card, slot), Is.EqualTo(0xC0));
            card.MicrophoneLevel = -0.25f;
            WriteDsp(card, slot, 0x20);
            Assert.That(ReadDsp(card, slot), Is.EqualTo(0x60));
        }

        /// <summary>
        /// Command 38h, "MIDI write poll", with a byte: the byte goes out on MIDI OUT.
        /// </summary>
        [Test]
        public void MidiWriteCommand_SendsTheByteOnMidiOut()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit();
            System.Collections.Generic.List<byte> sent = new System.Collections.Generic.List<byte>();
            card.MidiByteSent += sent.Add;
            ResetDsp(card, slot);
            WriteDsp(card, slot, 0x38);
            WriteDsp(card, slot, 0x90);
            SoundBlaster20BoardTests.Run(card, 1_000);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x90 }));
        }

        /// <summary>
        /// Command 30h, "MIDI read poll": a byte arriving on MIDI IN is handed to the PC.
        /// </summary>
        [Test]
        public void MidiReadCommand_HandsTheByteFromMidiInToThePc()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit();
            ResetDsp(card, slot);
            WriteDsp(card, slot, 0x30);
            SoundBlaster20BoardTests.Run(card, 100);
            card.MidiIn(0x3C);
            Assert.That(ReadDsp(card, slot), Is.EqualTo(0x3C));
        }

        /// <summary>
        /// Speaker on (D1h), time constant (40h, 9Ch: 10 kHz), then an 8-bit DMA block of 16
        /// bytes (14h, length - 1). The program asks for each byte with DRQ1, puts each on the DAC
        /// in order, the mixer gets sound, and the end of the block raises the interrupt.
        /// </summary>
        [Test]
        public void DmaBlock_PlaysEachByteOnTheDac_IntoTheMixer_AndInterruptsAtTheEnd()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit();
            CountingMixer mixer = new CountingMixer();
            card.Dac.RegisterWithSoundMixer(mixer);
            ResetDsp(card, slot);
            WriteDsp(card, slot, 0xD1);
            WriteDsp(card, slot, 0x40);
            WriteDsp(card, slot, 0x9C);

            byte[] block = new byte[16];
            for (int i = 0; i < block.Length; i++)
            {
                block[i] = (byte)(0x11 * (i + 1) - 0x08);
            }
            WriteDsp(card, slot, 0x14);
            WriteDsp(card, slot, (byte)(block.Length - 1));
            WriteDsp(card, slot, 0x00);

            List<byte> played = new List<byte>();
            byte last = card.Dac.LastCode;
            int sent = 0;
            int t = 0;
            while (!slot.Irq(7) && t < TimeoutMicroseconds)
            {
                SoundBlaster20BoardTests.Run(card, 1);
                t++;
                if (card.DmaRequested)
                {
                    Assert.That(sent, Is.LessThan(block.Length), "the program asked for more bytes than the block holds");
                    card.DmaWrite(block[sent++]);
                }
                if (card.Dac.LastCode != last)
                {
                    last = card.Dac.LastCode;
                    played.Add(last);
                }
            }

            Assert.That(slot.Irq(7), Is.True, "the end of the block interrupts");
            Assert.That(sent, Is.EqualTo(block.Length));
            Assert.That(played, Is.EqualTo(block), "each byte on the DAC, in order");
            Assert.That(card.Dac.Muted, Is.False, "D1h turned the speaker on");
            Assert.That(mixer.Pushed, Is.GreaterThan(0));
            Assert.That(card.Dac.PeakPushed, Is.GreaterThan(0.5f), "the block's loud samples reached the mixer");
            // 16 samples at 100 microseconds each, plus the start: well under 3 ms.
            Assert.That(t, Is.LessThan(3_000));
        }

        // ── Helpers ──

        // The DSP program from the media folders; FAILS (not skips) when it is not there.
        internal static IsaCardRoms RealDspProgram()
        {
            string root = RetroCorePaths.GetMachinesRoot();
            string[] folders =
            {
                Path.Combine(root, IsaCardRoms.SharedFolderName, RetroCorePaths.RomsSubfolder),
                Path.Combine(root, "PCAT", RetroCorePaths.RomsSubfolder),
            };
            for (int f = 0; f < folders.Length; f++)
            {
                if (!Directory.Exists(folders[f]))
                {
                    continue;
                }
                string[] files = Directory.GetFiles(folders[f], SoundBlaster20.DspRomFile, SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    byte[] image = File.ReadAllBytes(files[i]);
                    if (Convert.ToHexString(MD5.HashData(image)).ToLowerInvariant() == SoundBlaster20.DspRomMd5)
                    {
                        IsaCardRoms roms = new IsaCardRoms();
                        roms.Add(SoundBlaster20.DspRomSlot, image);
                        return roms;
                    }
                }
            }
            Assert.Fail("Creative's DSP program " + SoundBlaster20.DspRomFile + " (MD5 " + SoundBlaster20.DspRomMd5 + ") was not found in "
                + folders[0] + " or " + folders[1] + " (or a folder under them). Build it with: pwsh Nuget\\scripts\\build-sb-dsp-rom.ps1");
            return null!;
        }

        private static (SoundBlaster20 Card, TestSlot Slot) Fit()
        {
            SoundBlaster20 card = new SoundBlaster20();
            TestSlot slot = new TestSlot();
            card.Install(slot, IsaJumperSettings.Defaults(typeof(SoundBlaster20)), RealDspProgram());
            return (card, slot);
        }

        // Guide chapter 2, "Resetting DSP".
        private static void ResetDsp(SoundBlaster20 card, TestSlot slot)
        {
            slot.Out(Base + 0x6, 1);
            SoundBlaster20BoardTests.Run(card, 3);
            slot.Out(Base + 0x6, 0);
            Assert.That(ReadDsp(card, slot), Is.EqualTo(0xAA), "the DSP's answer to a reset");
        }

        // Guide chapter 2, "Writing to DSP": wait for bit 7 of base + Ch to clear, then write.
        private static void WriteDsp(SoundBlaster20 card, TestSlot slot, byte value)
        {
            int waited = 0;
            while ((slot.In(Base + 0xC) & 0x80) != 0)
            {
                Assert.That(waited++, Is.LessThan(TimeoutMicroseconds), "the DSP stayed busy");
                SoundBlaster20BoardTests.Run(card, 1);
            }
            slot.Out(Base + 0xC, value);
        }

        // Guide chapter 2, "Reading from DSP": wait for bit 7 of base + Eh, then read base + Ah.
        private static byte ReadDsp(SoundBlaster20 card, TestSlot slot)
        {
            int waited = 0;
            while ((slot.In(Base + 0xE) & 0x80) == 0)
            {
                Assert.That(waited++, Is.LessThan(TimeoutMicroseconds), "no byte from the DSP");
                SoundBlaster20BoardTests.Run(card, 1);
            }
            return slot.In(Base + 0xA);
        }

        // A mixer that only counts what it is handed.
        private sealed class CountingMixer : ISoundMixer
        {
            public int SampleRate => 44_100;

            public int Pushed { get; private set; }

            public void PushSample(ISoundChip chip, float sample) => Pushed++;

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
