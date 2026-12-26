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
    /// Run by name: Windows 95 on the 486 CS4031 board with a Sound Blaster 2.0 (card sb20,
    /// 220h, IRQ 7, DMA 1) and no network card finds the card with Add New Hardware, installs its
    /// driver from the Windows 95 CD, restarts, and plays its start sound through the card.
    /// </summary>
    /// <remarks>
    /// <para>The machine is driven only through its keyboard (<see cref="GuestDesktopDriver"/>),
    /// and a frame is saved after each step to <see cref="OutputFolder"/>.</para>
    /// <para>A copy of the installed disk is booted, so the kept image is never written.</para>
    /// <para>The NE2000 is taken out of the card list: with it in, Add New Hardware also finds the
    /// network card, and Finish then stops on Windows 95's own question for a computer and
    /// workgroup name (measured 2026-11-18).</para>
    /// <para>Green since 2026-11-19 (Release, about 5 minutes). Measured: detection about 905
    /// million instructions, the driver files copied from the CD in about 575 million, then the
    /// wizard closes by itself about 785 million later without asking to restart (the driver
    /// loads at once and sends the DSP its 16-byte test block), so the test restarts Windows from
    /// the Start menu. After the restart the start sound plays at time constant D3h (22 222 Hz)
    /// for about 5.5 seconds, and the test saves it as Recordings/win95-sb20-start.wav in the
    /// PC/AT machine folder.</para>
    /// <para>Every DSP command byte and every access to the card's ports is written to
    /// dsp-commands.txt and dsp-ports.txt in the run's folder.</para>
    /// <para>A failed run leaves its disk as disk.img in the run's folder, to be looked at.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtWin95SoundBlasterTests
    {
        // ── Fields ──

        private PcAt486Cs4031Machine _machine = null!;

        // ── Constants ──

        // A sample louder than this (of full scale) counts as sound.
        private const float Loud = 0.02f;

        // The blue of the wizard's detection progress bar (measured on the saved frame).
        private const uint ProgressBlue = 0x0000AAu;

        // ── Properties ──

        /// <summary>
        /// Gets the folder the frames of a run go to (in the temp folder).
        /// </summary>
        public static string OutputFolder => Path.Combine(Path.GetTempPath(), "retrocore-win95-sound");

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
        /// Installs the Sound Blaster driver from the CD and hears the start sound.
        /// </summary>
        [Test]
        [Explicit("OS run of many minutes; needs unittest-windows-95-ami486.img in the PC/AT HardDisks folder, windows-95-oem-a-000-27722.iso in its CD folder, and sbv202.bin")]
        public void Windows95_AddNewHardwareInstallsTheSoundBlaster_AndPlaysTheStartSound()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disk = Path.Combine(media, "HardDisks", "unittest-windows-95-ami486.img");
            string cd = Path.Combine(media, "CD", "windows-95-oem-a-000-27722.iso");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);
            Assert.That(File.Exists(cd), Is.True, "missing " + cd);

            string folder = OutputFolder;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);

            _machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
            _machine.ConfigureFromArgs(new[] { "--isa2=empty", "--isa3=sb20", "--cdrom=true" });
            Assert.That(_machine.Isa.CardIn(3), Is.Not.Null, string.Join(" ", _machine.CardSetupProblems()));
            Assert.That(_machine.Isa.CardIn(2), Is.Null, "the NE2000 is taken out");
            SoundBlaster20 card = _machine.SoundBlasterCard(0)!;
            SoundCapture capture = new SoundCapture();
            card.Dac.RegisterWithSoundMixer(capture);
            card.Dac.SoundState.Enabled = true;
            card.Dac.SoundState.Muted = false;

            string copy = Path.Combine(Path.GetTempPath(), "retrocore-win95-sound-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(disk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            File.SetAttributes(copy, FileAttributes.Normal);
            GuestDesktopDriver keys = new GuestDesktopDriver(_machine, folder, "windows-95/sound-blaster");
            // Every byte the PC writes to the DSP's command port, kept for the run's notes.
            List<byte> commands = new List<byte>();
            // Every access to the card's ports 220h-22Fh in order (R or W, port, value), for the
            // run's notes: dsp-ports.txt in the run's folder.
            System.Text.StringBuilder ports = new System.Text.StringBuilder();
            int cdAccesses = 0;
            _machine.Bus.IOAccessed += (port, value, isWrite, name) =>
            {
                if (port >= 0x170 && port <= 0x177)
                {
                    cdAccesses++;
                }
                if (port >= 0x220 && port <= 0x22F && ports.Length < 4_000_000)
                {
                    ports.Append(isWrite ? 'W' : 'R').Append(port.ToString("X3")).Append('=').Append(value.ToString("X2")).Append('\n');
                }
                if (isWrite && port == 0x22C && commands.Count < 1_000_000)
                {
                    commands.Add(value);
                }
            };
            bool passed = false;
            try
            {
                Assert.That(_machine.MountHardDiskFile(0, copy), Is.True);
                Assert.That(_machine.MountFile("cdrom", 0, cd, true), Is.True, "the Windows 95 CD in the CD-ROM drive");

                _machine.Reset();
                keys.Settle(150, 400, 10);
                keys.Shot("desktop");
                // The Welcome window of a first start is in front: Escape closes it.
                keys.Key(HostKey.Escape);
                keys.Settle(4, 40);
                keys.Shot("desktop-clear");
                // The desktop's colour where the wizard's title bar will be: the wizard has gone
                // when this point shows it again.
                uint desktop = keys.Pixel(300, 55);

                // Start, Run: the Add New Hardware wizard of the System control panel.
                keys.CtrlKey(HostKey.Escape);
                keys.Settle(4, 40);
                keys.Type("r");
                keys.Settle(6, 60);
                keys.Shot("run");
                keys.Type("control sysdm.cpl,Add New Hardware\r");
                keys.Settle(20, 200);
                keys.Shot("wizard");
                keys.Key(HostKey.Return);
                keys.Settle(6, 60);
                keys.Shot("search-question");
                keys.Key(HostKey.Return);
                keys.Settle(6, 60);
                keys.Shot("search-warning");
                keys.Key(HostKey.Return);
                // The detection: about 1200 million instructions, with a progress bar that stands
                // still for 50 million instructions and more at a time. While it runs, Cancel is
                // the default button, so nothing is pressed until the bar's page has gone: its
                // left end, at 200,296, is the bar's blue while the detection runs.
                int waited = 0;
                while (keys.Pixel(200, 296) != ProgressBlue && waited < 400)
                {
                    _machine.Run(5_000_000);
                    waited += 5;
                }
                Assert.That(keys.Pixel(200, 296), Is.EqualTo(ProgressBlue), "the detection's progress bar appeared");
                keys.Shot("detecting");
                while (keys.Pixel(200, 296) == ProgressBlue && waited < 4000)
                {
                    _machine.Run(25_000_000);
                    waited += 25;
                }
                TestContext.Progress.WriteLine("detection ended after about " + waited + " million instructions");
                Assert.That(keys.Pixel(200, 296), Is.Not.EqualTo(ProgressBlue), "the detection ended");
                keys.Settle(4, 100);
                keys.Shot("detected");
                // Finish: the driver files come from the CD. The "Copying Files..." box stands at
                // "Scanning ..." 0 % for a long time while the CD's cabinets are read; its title
                // bar, at 300,110, is the active blue while it is up.
                // The box comes up only after the screen has stood still for more than ten
                // million instructions, so the wait is for its title bar.
                keys.Key(HostKey.Return);
                waited = 0;
                while (keys.Pixel(300, 110) != ProgressBlue && waited < 1000)
                {
                    _machine.Run(5_000_000);
                    waited += 5;
                }
                TestContext.Progress.WriteLine("copy box up after about " + waited + " million instructions");
                Assert.That(keys.Pixel(300, 110), Is.EqualTo(ProgressBlue), "the Copying Files box came up");
                keys.Shot("copying");
                waited = 0;
                int nextShot = 250;
                while (keys.Pixel(300, 110) == ProgressBlue && waited < 6000)
                {
                    _machine.Run(25_000_000);
                    waited += 25;
                    if (waited >= nextShot)
                    {
                        TestContext.Progress.WriteLine("copying, " + waited + " million instructions, CD-ROM port accesses " + cdAccesses);
                        keys.Shot("copying-" + waited);
                        nextShot += 250;
                    }
                }
                TestContext.Progress.WriteLine("copy box gone after about " + waited + " million instructions");
                keys.Shot("after-copy");

                // After the copy the wizard stays up with its hourglass for a long time, and a
                // second "Copying Files" box comes and goes in that time, with its Cancel button
                // as the default (measured 2026-11-19, about 35 million instructions after the
                // first box closed). Then the wizard either asks to restart (the "System Settings
                // Change" box, whose title bar crosses 300,190 in the active blue while the
                // wizard's title bar at 300,55 has gone grey behind it) or closes by itself, which
                // shows the desktop at 300,55 again (measured 2026-11-19: it closed by itself, with
                // no question). Nothing is pressed before one of the two: a key pressed earlier
                // goes to the wizard or to the second copy box's Cancel.
                waited = 0;
                while (keys.Pixel(300, 55) != desktop && !RestartQuestionShows(keys) && waited < 4000)
                {
                    _machine.Run(5_000_000);
                    waited += 5;
                    if (waited % 250 == 0)
                    {
                        keys.Shot("wizard-" + waited);
                    }
                }
                keys.Settle(4, 100);
                TestContext.Progress.WriteLine("wizard done after about " + waited + " million instructions, restart question " + RestartQuestionShows(keys)
                    + ", sound samples so far " + capture.Count + ", DSP commands " + Convert.ToHexString(commands.ToArray()));
                keys.Shot("wizard-done");
                Assert.That(keys.Pixel(300, 55) == desktop || RestartQuestionShows(keys), Is.True, "the wizard ended");

                int before = capture.Count;
                if (RestartQuestionShows(keys))
                {
                    // Yes: Windows closes and the board restarts.
                    keys.Key(HostKey.Return);
                }
                else
                {
                    // No question: the start sound plays only when Windows starts, so the test
                    // restarts it from the Start menu: Shut Down, "Restart the computer?", Yes.
                    keys.CtrlKey(HostKey.Escape);
                    keys.Settle(4, 40);
                    keys.Type("u");
                    keys.Settle(10, 200);
                    keys.Alt('r');
                    keys.Settle(2, 20);
                    keys.Shot("shut-down-restart");
                    keys.Key(HostKey.Return);
                }
                // The first sound after the restart is the driver's own 16-byte test block (time
                // constant 2Dh, 4 739 Hz, about 3 ms) as it loads; the start sound follows about
                // 1.1 seconds of the card's time later (measured 2026-11-19). Until then the run
                // stopped one second after the last loud sample, so it ended inside that gap and
                // the screen-settle after it cut the start sound off at 0.56 s. The run now goes on
                // until three seconds have been quiet.
                int loudAt = -1;
                for (int step = 0; step < 3000; step++)
                {
                    _machine.Run(1_000_000);
                    if (step % 250 == 249)
                    {
                        keys.Shot("restart-" + step);
                    }
                    capture.FindSound(before, Loud, out int first, out int last, out float _);
                    if (first >= 0 && loudAt < 0)
                    {
                        loudAt = step;
                    }
                    if (loudAt >= 0 && capture.Count - last > 3 * SoundCapture.Rate)
                    {
                        break;
                    }
                }
                keys.Settle(2, 400);
                keys.Shot("restarted");
                capture.FindSound(before, Loud, out int anyStart, out int anyEnd, out float peak);
                TestContext.Progress.WriteLine("sound from " + anyStart + " to " + anyEnd + ", peak " + peak + ", samples " + capture.Count);
                File.WriteAllText(Path.Combine(folder, "dsp-commands.txt"), Convert.ToHexString(commands.ToArray()));
                OsTestReport.Current?.Log(Path.Combine(folder, "dsp-commands.txt"), "dsp-commands.txt, written by the test");
                Assert.That(anyStart, Is.GreaterThanOrEqualTo(0), "no sound came out of the card after the restart (peak " + peak + ")");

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

                // The start sound: the longest sound with no gap above 20 ms.
                capture.FindLongestSound(before, Loud, SoundCapture.Rate / 50, out int start, out int end);
                double seconds = (end - start + 1) / (double)SoundCapture.Rate;
                float soundPeak = 0;
                for (int k = start; k <= end; k++)
                {
                    float v = Math.Abs(capture[k]);
                    if (v > soundPeak)
                    {
                        soundPeak = v;
                    }
                }
                TestContext.Progress.WriteLine("sound: " + seconds.ToString("0.000") + " s, peak " + soundPeak.ToString("0.000")
                    + ", time constant " + timeConstant.ToString("X2") + "h = " + rate.ToString("0") + " Hz");

                // "The Microsoft Sound.wav" (C:\WINDOWS\MEDIA, the SystemStart sound in the
                // registry) is 134 493 bytes of 8-bit mono at 22 050 Hz. The nearest rate the card
                // has is 22 222 Hz (time constant D3h): 6.05 s. The loud part is a little shorter
                // than the file: the sound fades in and out.
                double fileSeconds = 134_493 / rate;
                bool rateRight = rate >= 21_500.0 && rate <= 22_600.0;
                bool lengthRight = seconds >= fileSeconds * 0.85 && seconds <= fileSeconds * 1.02;
                bool loudEnough = soundPeak > 0.2f;

                // The recording is saved under the start sound's name only when it is the start
                // sound; a recording that fails a check is saved as win95-sb20-start-RED.wav, so
                // a red run never leaves something else under the good name.
                int from = Math.Max(before, start - SoundCapture.Rate / 10);
                int to = Math.Min(capture.Count, end + SoundCapture.Rate / 10);
                string wavFolder = Path.Combine(RetroCorePaths.GetMachineHome(typeof(PcAt386Machine)), "Recordings");
                Directory.CreateDirectory(wavFolder);
                string wav = Path.Combine(wavFolder, rateRight && lengthRight && loudEnough ? "win95-sb20-start.wav" : "win95-sb20-start-RED.wav");
                capture.WriteWav(wav, from, to);
                TestContext.Progress.WriteLine("saved " + wav);
                OsTestReport? report = OsTestReport.Current;
                report?.Measure("sample rate the driver set (DSP 40h; the card plays 1 MHz / (256 - n))", "21 500 to 22 600 Hz (the file is 22 050 Hz)", rate.ToString("0") + " Hz", rateRight);
                report?.Measure("length of the start sound", (fileSeconds * 0.85).ToString("0.000") + " to " + (fileSeconds * 1.02).ToString("0.000") + " s", seconds.ToString("0.000") + " s", lengthRight);
                report?.Measure("peak of the start sound", "above 0.200 of full scale", soundPeak.ToString("0.000"), loudEnough);
                report?.Recording(wav, "The Microsoft Sound.wav as the Sound Blaster played it, a tenth of a second either side", "not compared sample by sample; rate, length and peak checked");

                Assert.That(rate, Is.InRange(21_500.0, 22_600.0), "the driver's sample rate for a 22 050 Hz file");
                Assert.That(seconds, Is.InRange(fileSeconds * 0.85, fileSeconds * 1.02), "the length of the start sound");
                Assert.That(soundPeak, Is.GreaterThan(0.2f), "the start sound is loud");
                passed = true;
            }
            finally
            {
                _machine.UnmountHardDisk(0);
                File.WriteAllText(Path.Combine(folder, "dsp-ports.txt"), ports.ToString());
                OsTestReport.Current?.Log(Path.Combine(folder, "dsp-ports.txt"), "dsp-ports.txt, written by the test");
                // A failed run leaves its disk in the run's folder, to be looked at.
                if (passed)
                {
                    try { File.Delete(copy); } catch (IOException) { }
                }
                else
                {
                    try { File.Move(copy, Path.Combine(folder, "disk.img"), true); } catch (IOException) { }
                }
            }
        }

        // ── Private methods ──

        // True when the "System Settings Change" box is up in front of the wizard: its title bar
        // is the active blue at 300,190 (measured on the frame of the network test, the same box)
        // and the wizard's title bar at 300,55 is no longer the active blue.
        private static bool RestartQuestionShows(GuestDesktopDriver keys)
        {
            return keys.Pixel(300, 190) == ProgressBlue && keys.Pixel(300, 55) != ProgressBlue;
        }
    }
}
