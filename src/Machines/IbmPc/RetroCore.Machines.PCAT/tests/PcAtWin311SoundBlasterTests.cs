//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Testing;
using RetroCore.Chips.Creative;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Run by name: Windows 3.11 on the 486 CS4031 board with a Sound Blaster 2.0 (card sb20,
    /// 220h, IRQ 7, DMA 1) installs its own "Creative Labs Sound Blaster 1.5" driver from disks 4
    /// and 5, restarts, and plays its start sound (CHIMES.WAV) through the card.
    /// </summary>
    /// <remarks>
    /// <para>The machine is driven only through its keyboard (<see cref="GuestDesktopDriver"/>),
    /// and a frame is saved after each step to <see cref="OutputFolder"/>.</para>
    /// <para>A copy of the installed disk is booted, so the kept image is never written.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtWin311SoundBlasterTests
    {
        // ── Fields ──

        private PcAt486Cs4031Machine _machine = null!;

        // ── Constants ──

        // A sample louder than this (of full scale) counts as sound.
        private const float Loud = 0.02f;

        // ── Properties ──

        /// <summary>
        /// Gets the folder the frames of a run go to: under <c>Screenshots</c> in the PC/AT machine
        /// folder, where they survive the run.
        /// </summary>
        public static string OutputFolder => Path.Combine(RetroCorePaths.GetMachineHome(typeof(PcAt386Machine)), "Screenshots", "win311-sound");

        // ── Public methods ──

        /// <summary>
        /// Lets go of the machine of the run.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _machine?.Dispose();
        }

        /// <summary>
        /// Installs the Sound Blaster 1.5 driver and hears the start sound.
        /// </summary>
        [Test]
        [Explicit("OS run of several minutes; needs unittest-msdos-6.22-windows-3.11-ami486.img in the PC/AT HardDisks folder, windows-3.11-disk4.img and disk5.img in its Disks folder, and sbv202.bin")]
        public void Windows311_InstallsTheSoundBlasterDriver_AndPlaysTheStartSound()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disk = Path.Combine(media, "HardDisks", "unittest-msdos-6.22-windows-3.11-ami486.img");
            string disk4 = Path.Combine(media, "Disks", "windows-3.11-disk4.img");
            string disk5 = Path.Combine(media, "Disks", "windows-3.11-disk5.img");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);
            Assert.That(File.Exists(disk4), Is.True, "missing " + disk4);
            Assert.That(File.Exists(disk5), Is.True, "missing " + disk5);

            string folder = OutputFolder;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);

            _machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
            _machine.ConfigureFromArgs(new[] { "--isa3=sb20" });
            Assert.That(_machine.Isa.CardIn(3), Is.Not.Null, string.Join(" ", _machine.CardSetupProblems()));
            SoundBlaster20 card = _machine.SoundBlasterCard(0)!;
            SoundCapture capture = new SoundCapture();
            card.Dac.RegisterWithSoundMixer(capture);
            card.Dac.SoundState.Enabled = true;
            card.Dac.SoundState.Muted = false;

            string copy = Path.Combine(Path.GetTempPath(), "retrocore-win311-sound-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(disk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            File.SetAttributes(copy, FileAttributes.Normal);
            GuestDesktopDriver keys = new GuestDesktopDriver(_machine, folder, "windows-3.11/sound-blaster");
            // Every byte the PC writes to the DSP's command port, kept for the run's notes.
            List<byte> commands = new List<byte>();
            _machine.Bus.IOAccessed += (port, value, isWrite, name) =>
            {
                if (isWrite && port == 0x22C && commands.Count < 100_000)
                {
                    commands.Add(value);
                }
            };
            try
            {
                Assert.That(_machine.MountHardDiskFile(0, copy), Is.True);
                Assert.That(_machine.MountFloppy(0, File.ReadAllBytes(disk4), "windows-3.11-disk4.img", true), Is.True);

                _machine.Reset();
                string screen = AmiCs4031Setup.RunUntil(_machine, "C:\\>", 400);
                Assert.That(screen.Contains("C:\\>"), Is.True, "DOS prompt. Screen:\n" + screen);
                keys.Type("win\r");
                keys.Settle(40, 200);
                keys.Shot("progman");

                // File > Run, "control": Control Panel.
                keys.Alt('f');
                keys.Settle(2, 20);
                keys.Type("r");
                keys.Settle(4, 30);
                keys.Type("control\r");
                keys.Settle(10, 100);
                keys.Shot("control");
                keys.Alt('s');
                keys.Settle(2, 20);
                keys.Shot("settings-menu");
                // Drivers... is the eleventh row of the Settings menu.
                keys.Repeat(HostKey.Down, 10);
                keys.Key(HostKey.Return);
                keys.Settle(6, 60);
                keys.Shot("drivers");
                keys.Alt('a');
                keys.Settle(6, 60);
                keys.Shot("add");
                keys.Type("c");
                keys.Settle(2, 20);
                keys.Shot("add-c");
                keys.Repeat(HostKey.Down, 1);
                keys.Key(HostKey.Return);
                keys.Settle(6, 60);
                keys.Shot("install-driver");
                keys.Key(HostKey.Return);
                keys.Settle(20, 300);
                keys.Shot("after-disk4");
                Assert.That(_machine.MountFloppy(0, File.ReadAllBytes(disk5), "windows-3.11-disk5.img", true), Is.True);
                keys.Key(HostKey.Return);
                keys.Settle(20, 300);
                keys.Shot("after-disk5");
                // The driver's setup dialog checks a port and an interrupt only when SYSTEM.INI
                // already names them, and its buttons are not reached by Tab: click 220 and 7.
                keys.MouseHome();
                keys.MouseTo(196, 217);
                keys.Click();
                keys.Settle(2, 20);
                keys.Shot("port-220");
                keys.MouseTo(316, 256);
                keys.Click();
                keys.Settle(2, 20);
                keys.Shot("irq-7");

                // OK, then Windows asks to restart for the new driver: Restart Now. The start
                // sound, CHIMES.WAV (WIN.INI [sounds] SystemStart), plays as Windows comes up.
                keys.Key(HostKey.Return);
                keys.Settle(10, 200);
                keys.Shot("restart-question");
                int before = capture.Count;
                keys.Key(HostKey.Return);
                int loudAt = -1;
                for (int step = 0; step < 1500; step++)
                {
                    _machine.Run(1_000_000);
                    capture.FindSound(before, Loud, out int first, out int last, out float _);
                    if (first >= 0 && loudAt < 0)
                    {
                        loudAt = step;
                    }
                    // Half a second after the last loud sample, the sound is over.
                    if (loudAt >= 0 && capture.Count - last > SoundCapture.Rate / 2)
                    {
                        break;
                    }
                }
                keys.Settle(2, 400);
                keys.Shot("restarted");
                File.WriteAllText(Path.Combine(folder, "dsp-commands.txt"), Convert.ToHexString(commands.ToArray()));
                OsTestReport.Current?.Log(Path.Combine(folder, "dsp-commands.txt"), "dsp-commands.txt, written by the test");

                // The time constant the driver gave: the byte after the last command 40h.
                int timeConstant = -1;
                for (int k = 0; k + 1 < commands.Count; k++)
                {
                    if (commands[k] == 0x40)
                    {
                        timeConstant = commands[k + 1];
                    }
                }
                Assert.That(timeConstant, Is.GreaterThanOrEqualTo(0), "the driver never set a sample rate (DSP command 40h)");
                double rate = 1_000_000.0 / (256 - timeConstant);

                // The chimes: the longest sound with no gap above 20 ms. A lone click comes
                // before it: when the driver turns the speaker on (D1h) the DAC still holds FFh,
                // the 8051's port value after reset, until the first sample (the coupling
                // capacitors that would round it off are not modeled, Nuget/BUGS.md "Sound
                // Blaster 2.0, the analog side").
                capture.FindSound(before, Loud, out int anyStart, out int _, out float peak);
                Assert.That(anyStart, Is.GreaterThanOrEqualTo(0), "no sound came out of the card after the restart (peak " + peak + ")");
                capture.FindLongestSound(before, Loud, SoundCapture.Rate / 50, out int start, out int end);
                double seconds = (end - start + 1) / (double)SoundCapture.Rate;
                float chimePeak = 0;
                for (int k = start; k <= end; k++)
                {
                    float v = Math.Abs(capture[k]);
                    if (v > chimePeak)
                    {
                        chimePeak = v;
                    }
                }
                TestContext.Progress.WriteLine("sound: " + seconds.ToString("0.000") + " s, peak " + chimePeak.ToString("0.000")
                    + ", time constant " + timeConstant.ToString("X2") + "h = " + rate.ToString("0") + " Hz");

                // Save from a tenth of a second before the first sound to a tenth after the chimes.
                int from = Math.Max(before, anyStart - SoundCapture.Rate / 10);
                int to = Math.Min(capture.Count, end + SoundCapture.Rate / 10);
                // CHIMES.WAV is 15 876 bytes of 8-bit mono at 22 050 Hz. The card can only play
                // 1 MHz / (256 - n); the nearest is 22 222 Hz (n = D3h), so 0.714 s. The loud part
                // starts at the first sample above the threshold and ends at the last one, so it is
                // a little shorter than the file: the chimes fade.
                double fileSeconds = 15_876 / rate;
                bool rateRight = rate >= 21_500.0 && rate <= 22_600.0;
                bool lengthRight = seconds >= fileSeconds * 0.85 && seconds <= fileSeconds * 1.02;
                bool loudEnough = chimePeak > 0.2f;

                // The recording is saved under the chimes' name only when every check below
                // passes; otherwise as win311-sb20-chimes-RED.wav, so a red run never leaves
                // something else under the good name.
                string wavFolder = Path.Combine(RetroCorePaths.GetMachineHome(typeof(PcAt386Machine)), "Recordings");
                Directory.CreateDirectory(wavFolder);
                string wav = Path.Combine(wavFolder, rateRight && lengthRight && loudEnough ? "win311-sb20-chimes.wav" : "win311-sb20-chimes-RED.wav");
                capture.WriteWav(wav, from, to);
                TestContext.Progress.WriteLine("saved " + wav);
                OsTestReport? report = OsTestReport.Current;
                report?.Measure("sample rate the driver set (DSP 40h; the card plays 1 MHz / (256 - n))", "21 500 to 22 600 Hz (CHIMES.WAV is 22 050 Hz)", rate.ToString("0") + " Hz", rateRight);
                report?.Measure("length of the chimes", (fileSeconds * 0.85).ToString("0.000") + " to " + (fileSeconds * 1.02).ToString("0.000") + " s", seconds.ToString("0.000") + " s", lengthRight);
                report?.Measure("peak of the chimes", "above 0.200 of full scale", chimePeak.ToString("0.000"), loudEnough);
                report?.Recording(wav, "CHIMES.WAV as the Sound Blaster played it, a tenth of a second either side", "not compared sample by sample; rate, length and peak checked");

                Assert.That(rate, Is.InRange(21_500.0, 22_600.0), "the driver's sample rate for a 22 050 Hz file");
                Assert.That(seconds, Is.InRange(fileSeconds * 0.85, fileSeconds * 1.02), "the length of the chimes");
                Assert.That(chimePeak, Is.GreaterThan(0.2f), "the chimes are loud");
            }
            finally
            {
                _machine.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
            }
        }
    }
}
