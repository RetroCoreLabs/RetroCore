//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Testing;
using RetroCore.Chips.Creative;
using RetroCore.Media.DiskFiles;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Run by name: OS/2 Warp 3 on the 486 CS4031 board with a Sound Blaster 2.0 (card sb20,
    /// 220h, IRQ 7, DMA 1) installs multimedia support with the card's driver through Selective
    /// Install from the Warp 3 CD, restarts, and plays a system sound through the card.
    /// </summary>
    /// <remarks>
    /// <para>Selective Install is the desktop object of that name in the System Setup folder; it
    /// runs C:\OS2\INSTALL\INSTALL.EXE (read from the disk's INI.RC). The test starts that program
    /// from a STARTUP.CMD added to a copy of the installed disk, and from then on drives the
    /// machine through its keyboard and serial mouse (<see cref="GuestDesktopDriver"/>), saving a
    /// frame after each step to <see cref="OutputFolder"/>.</para>
    /// <para>The disk the install left lists "CD-ROM Device Support: None": its CONFIG.SYS loads
    /// CDFS.IFS and OS2CDROM.DMD but not the ATAPI filter IBMIDECD.FLT that is on the disk, so the
    /// test adds that line, as a user would by hand. Why the install chose None is not known.</para>
    /// <para>Green since 2026-11-19 (Release, about 3.5 minutes). After the restart the driver
    /// plays the system startup sound of MMOS2\MMPM.INI, C:\MMOS2\SOUNDS\STARTUP.WAV (11 025 Hz,
    /// 49 572 bytes), at time constant A6h (11 111 Hz), and the card's output matches the file
    /// sample for sample (mean difference 0.0002 of full scale). About 3.8 s in, the desktop's
    /// first window opens and its "Opening window" sound (WOOEEP.WAV) takes the wave device, so
    /// the driver stops the start sound (D0h) and plays that one; how much of the start sound
    /// plays therefore depends on when the window opens, and the test does not ask for all of
    /// it. The recording is saved as Recordings/os2-sb20-start.wav in the PC/AT machine folder
    /// (os2-sb20-start-RED.wav when a check fails). The run's disk is kept as disk.img in the
    /// run's folder, to be looked at.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtOs2SoundBlasterTests
    {
        // ── Fields ──

        private PcAt486Cs4031Machine _machine = null!;

        // ── Constants ──

        // A sample louder than this (of full scale) counts as sound.
        private const float Loud = 0.02f;

        // ── Properties ──

        /// <summary>
        /// Gets the folder the frames of a run go to (in the temp folder).
        /// </summary>
        public static string OutputFolder => Path.Combine(Path.GetTempPath(), "retrocore-os2-sound");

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
        /// Installs multimedia with the Sound Blaster driver and hears a system sound.
        /// </summary>
        [Test]
        [Explicit("OS run of many minutes; needs unittest-os2-warp3.img in the PC/AT HardDisks folder, os2-warp3-blue-8200-en.iso in its CD folder, and sbv202.bin")]
        public void Os2Warp3_SelectiveInstallAddsTheSoundBlaster_AndPlaysASystemSound()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string disk = Path.Combine(media, "HardDisks", "unittest-os2-warp3.img");
            string cd = Path.Combine(media, "CD", "os2-warp3-blue-8200-en.iso");
            Assert.That(File.Exists(disk), Is.True, "missing " + disk);
            Assert.That(File.Exists(cd), Is.True, "missing " + cd);

            string folder = OutputFolder;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);

            _machine = AmiCs4031Setup.PreparedBoard("1.44", disk);
            // The install writes "DEVICE=C:\MMOS2\SBD2.SYS 1 1 5 220 4 /N:SBAUD1$" into CONFIG.SYS
            // without asking anything (measured 2026-11-18). The third number is taken to be the
            // interrupt (not checked against a document), so the card's IRQ jumper is set to 5.
            _machine.ConfigureFromArgs(new[] { "--isa2=empty", "--isa3=sb20,irq=5", "--cdrom=true" });
            Assert.That(_machine.Isa.CardIn(3), Is.Not.Null, string.Join(" ", _machine.CardSetupProblems()));
            SoundBlaster20 card = _machine.SoundBlasterCard(0)!;
            SoundCapture capture = new SoundCapture();
            card.Dac.RegisterWithSoundMixer(capture);
            card.Dac.SoundState.Enabled = true;
            card.Dac.SoundState.Muted = false;

            string copy = Path.Combine(Path.GetTempPath(), "retrocore-os2-sound-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(disk, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", disk);
            File.SetAttributes(copy, FileAttributes.Normal);
            // START /PM runs Selective Install as its own desktop program; EXIT closes the
            // script's window. Once the driver is in (C:\MMOS2\SBD2.SYS), the script does nothing.
            PcAtOs2ShutdownDiagnosticTests.AddRootFile(copy, "STARTUP CMD", Encoding.ASCII.GetBytes(
                "IF EXIST C:\\MMOS2\\SBD2.SYS EXIT\r\nSTART /PM C:\\OS2\\INSTALL\\INSTALL.EXE\r\nEXIT\r\n"));
            // The CD-ROM drive: the install left "CD-ROM Device Support: None" on this disk, so
            // CONFIG.SYS loads CDFS.IFS and OS2CDROM.DMD but not the ATAPI filter IBMIDECD.FLT
            // that is in C:\OS2\BOOT, and OS/2 does not see the drive. The line a user adds by hand:
            PcAtOs2ShutdownDiagnosticTests.ReplaceInRootFile(copy, "CONFIG  SYS", "BASEDEV=IBM1S506.ADD\r\n", "BASEDEV=IBM1S506.ADD\r\nBASEDEV=IBMIDECD.FLT\r\n");
            GuestDesktopDriver keys = new GuestDesktopDriver(_machine, folder, "os2-warp3/sound-blaster");
            List<byte> commands = new List<byte>();
            List<int> playStarts = new List<int>();
            List<int> playStops = new List<int>();
            // Every DSP command byte, every read of base + Eh (the interrupt acknowledge), and every
            // write to the timer (40h-43h) and to DMA channel 1's registers, each with the sound
            // sample count at that moment, for the run's notes (dsp-timeline.txt in the run's
            // folder).
            StringBuilder timeline = new StringBuilder();
            _machine.Bus.IOAccessed += (port, value, isWrite, name) =>
            {
                if (isWrite && port == 0x22C && commands.Count < 1_000_000)
                {
                    commands.Add(value);
                    // Where each auto-init DMA block starts (1Ch) and each stop (D0h) falls in
                    // the sound capture. A 1Ch is a command only right after the length's two
                    // bytes of a 48h, so the byte four back must be 48h.
                    int n = commands.Count;
                    if (value == 0x1C && n >= 4 && commands[n - 4] == 0x48)
                    {
                        playStarts.Add(capture.Count);
                    }
                    else if (value == 0xD0 && playStarts.Count > 0)
                    {
                        playStops.Add(capture.Count);
                    }
                    timeline.Append(capture.Count).Append(' ').Append(value.ToString("X2")).Append('\n');
                }
                else if (timeline.Length < 8_000_000 && ((port >= 0x40 && port <= 0x43) || port == 0x22E || (isWrite && port >= 0x1F2 && port <= 0x1F7) || port == 0x02 || port == 0x03 || port == 0x83 || port == 0x0A || port == 0x0B || port == 0x0C))
                {
                    timeline.Append(capture.Count).Append(isWrite ? " W" : " R").Append(port.ToString("X3")).Append('=').Append(value.ToString("X2")).Append('\n');
                }
            };
            // Each rising edge of the timer's channel 0 (IRQ 0) goes into the timeline too, so the
            // system timer's rate can be set against the card's sample clock.
            _machine.Pit.OnClockOut += (counter, state) =>
            {
                if (counter == 0 && state && timeline.Length < 8_000_000)
                {
                    timeline.Append(capture.Count).Append(" T0\n");
                }
            };
            try
            {
                Assert.That(_machine.MountHardDiskFile(0, copy), Is.True);
                Assert.That(_machine.MountFile("cdrom", 0, cd, true), Is.True, "the Warp 3 CD in the CD-ROM drive");

                _machine.Reset();
                keys.Settle(400, 1200, 20);
                keys.Shot("desktop");
                // The first-start tutorial "Using OS/2" is in front: F3 closes it.
                keys.Key(HostKey.F3);
                keys.Settle(10, 200, 4);
                keys.Shot("selective-install");
                // Selective Install's first window, System Configuration, is up, but the keyboard
                // is the LaunchPad's (its drive A: button has the focus; Enter there opens drive
                // A:). A click on the window's title bar gives it the keyboard. OS/2 moves the
                // pointer about 0.88 pixel a count across and 0.52 down (measured), so counts
                // 300,40 land near 264,21.
                keys.MouseHome();
                keys.MouseTo(300, 40);
                keys.Click();
                keys.Settle(4, 40);
                keys.Shot("focused");
                keys.Key(HostKey.Return);
                keys.Settle(20, 300, 4);
                keys.Shot("setup-and-installation");

                // OS/2 Setup and Installation: tick "Multimedia Software Support" (a click on its
                // text, at 200,274, ticks the box), then Install (323,426).
                keys.MouseTo(Os2CountsX(200), Os2CountsY(274));
                keys.Click();
                keys.Settle(4, 40);
                keys.Shot("multimedia-ticked");
                keys.MouseTo(Os2CountsX(323), Os2CountsY(426));
                keys.Click();
                keys.Settle(20, 300, 4);
                keys.Shot("source-directory");

                // Source Directory offers D:\OS2IMAGE, the CD: Enter is Install.
                keys.Key(HostKey.Return);
                // The files are copied, then "updating the system configuration. Please Wait..."
                // stands still on the screen while the multimedia install runs behind it; "OS/2
                // Setup and Installation is complete" came after about 1200 million instructions
                // (measured 2026-11-18).
                for (int chunk = 1; chunk <= 32; chunk++)
                {
                    _machine.Run(50_000_000);
                    if (chunk % 4 == 0)
                    {
                        keys.Shot("installing-" + (chunk * 50));
                    }
                }
                // OK (a click on the button at 222,305: the box is not always the active window,
                // and Enter then goes elsewhere and the box stays up, measured 2026-11-19), then
                // Shut down on the LaunchPad (190,439) and its confirmation (Enter).
                keys.MouseTo(Os2CountsX(222), Os2CountsY(305));
                keys.Click();
                keys.Settle(10, 200, 4);
                keys.Shot("install-complete-ok");
                keys.MouseTo(Os2CountsX(190), Os2CountsY(439));
                keys.Click();
                keys.Settle(10, 200, 4);
                keys.Shot("shutdown-question");
                keys.Key(HostKey.Return);
                // Selective Install is still open: "The installation process is not complete
                // ... otherwise select ok": OK.
                keys.Settle(10, 200, 4);
                keys.Shot("install-not-complete");
                // Its OK button (210,308), clicked for the same reason.
                keys.MouseTo(Os2CountsX(210), Os2CountsY(308));
                keys.Click();
                for (int chunk = 1; chunk <= 8; chunk++)
                {
                    _machine.Run(50_000_000);
                    keys.Shot("shutting-down-" + (chunk * 50));
                }

                // Restart (as Ctrl+Alt+Del would) and listen to the boot.
                int before = capture.Count;
                _machine.Reset();
                // The run goes on until three seconds of the card's time have been quiet after the
                // first loud sample (as the Windows 95 test does), so the whole sound is heard.
                int loudAt = -1;
                for (int chunk = 1; chunk <= 40; chunk++)
                {
                    _machine.Run(50_000_000);
                    keys.Shot("restarted-" + (chunk * 50));
                    capture.FindSound(before, Loud, out int heard, out int lastHeard, out float _);
                    if (heard >= 0 && loudAt < 0)
                    {
                        loudAt = chunk;
                    }
                    if (loudAt >= 0 && capture.Count - lastHeard > 3 * SoundCapture.Rate)
                    {
                        break;
                    }
                }
                capture.FindSound(before, Loud, out int first, out int last, out float peak);
                TestContext.Progress.WriteLine("sound from " + first + " to " + last + ", peak " + peak + ", samples " + capture.Count);
                Assert.That(first, Is.GreaterThanOrEqualTo(0), "no sound came out of the card after the restart (peak " + peak + ")");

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

                // What OS/2 plays at start, read from the disk the install leaves (2026-11-19):
                // MMOS2\MMPM.INI, application MMPM2_AlarmSounds, key 0, is
                // "C:\MMOS2\SOUNDS\STARTUP.WAV#System startup#70": 8-bit mono at 11 025 Hz, 49 572
                // bytes of samples. The nearest rate the card has is 11 111 Hz (time constant A6h).
                // OS/2 has one wave device: when the desktop opens its first window, the "Opening
                // window" sound (WOOEEP.WAV) takes the device, and the driver stops the start sound
                // (D0h) to play it (measured 2026-11-19: the second sound lines up with WOOEEP.WAV
                // from its first sample). So how much of the start sound plays depends on when that
                // window opens, and the test checks what the card played against the file sample
                // for sample, not the whole file's length.
                _machine.UnmountHardDisk(0);
                byte[] file;
                using (DiskImageFiles files = DiskImageFiles.Open(copy, false, null))
                {
                    file = files.ReadFile("\\MMOS2\\SOUNDS\\STARTUP.WAV");
                }
                Assert.That(file.Length, Is.EqualTo(44 + 49_572), "STARTUP.WAV on the disk");
                Assert.That(playStarts.Count, Is.GreaterThan(0), "the driver never started a DMA block (DSP command 1Ch)");
                int playStart = -1;
                for (int k = 0; k < playStarts.Count && playStart < 0; k++)
                {
                    if (playStarts[k] >= before)
                    {
                        playStart = playStarts[k];
                    }
                }
                Assert.That(playStart, Is.GreaterThanOrEqualTo(0), "no DMA block after the restart");
                int playEnd = capture.Count;
                for (int k = 0; k < playStops.Count; k++)
                {
                    if (playStops[k] > playStart)
                    {
                        playEnd = playStops[k];
                        break;
                    }
                }
                // The card's samples, one every 44 100 / rate sound samples of the capture, from the
                // block start; the DAC's output steps a little after the command, so the best of a
                // few hundred capture samples of lead is taken.
                double step = SoundCapture.Rate / rate;
                int cardSamples = (int)((playEnd - playStart) / step) - 8;
                int bestLead = 0;
                double bestError = double.MaxValue;
                for (int lead = 0; lead < 400; lead++)
                {
                    double error = CompareWithFile(capture, file, playStart + lead, step, 200, 2200);
                    if (error < bestError)
                    {
                        bestError = error;
                        bestLead = lead;
                    }
                }
                double wholeError = CompareWithFile(capture, file, playStart + bestLead, step, 0, cardSamples);
                double seconds = cardSamples / rate;
                TestContext.Progress.WriteLine("start sound: " + cardSamples + " card samples (" + seconds.ToString("0.000") + " s of "
                    + (49_572 / rate).ToString("0.000") + " s), mean difference from STARTUP.WAV " + wholeError.ToString("0.0000")
                    + ", time constant " + timeConstant.ToString("X2") + "h = " + rate.ToString("0") + " Hz, stopped "
                    + (playStops.Count > 0 ? "by D0h" : "never"));

                bool rateRight = rate >= 10_800.0 && rate <= 11_300.0;
                bool samplesRight = wholeError < 0.01 && seconds > 1.0;

                // The sound, with a tenth of a second either side, goes to the PC/AT machine
                // folder's Recordings (same place as the Windows tests); a recording that fails a
                // check is saved as os2-sb20-start-RED.wav, so a red run never leaves something
                // else under the good name.
                string wavFolder = Path.Combine(RetroCorePaths.GetMachineHome(typeof(PcAt386Machine)), "Recordings");
                Directory.CreateDirectory(wavFolder);
                string wav = Path.Combine(wavFolder, rateRight && samplesRight ? "os2-sb20-start.wav" : "os2-sb20-start-RED.wav");
                capture.WriteWav(wav, Math.Max(before, playStart - SoundCapture.Rate / 10), Math.Min(capture.Count, playEnd + SoundCapture.Rate / 10));
                TestContext.Progress.WriteLine("saved " + wav);
                OsTestReport? report = OsTestReport.Current;
                report?.Measure("sample rate the driver set (DSP 40h; the card plays 1 MHz / (256 - n))", "10 800 to 11 300 Hz (STARTUP.WAV is 11 025 Hz)", rate.ToString("0") + " Hz", rateRight);
                report?.Measure("length played", "more than 1.000 s", seconds.ToString("0.000") + " s", seconds > 1.0);
                report?.Measure("mean difference from STARTUP.WAV, sample by sample", "below 0.0100", wholeError.ToString("0.0000"), wholeError < 0.01);
                report?.Recording(wav, "STARTUP.WAV as the Sound Blaster played it, a tenth of a second either side", "mean difference from STARTUP.WAV " + wholeError.ToString("0.0000") + " (must be below 0.0100)");

                Assert.That(rate, Is.InRange(10_800.0, 11_300.0), "the driver's sample rate for an 11 025 Hz file");
                Assert.That(seconds, Is.GreaterThan(1.0), "more than a second of the start sound played");
                Assert.That(wholeError, Is.LessThan(0.01), "the card played STARTUP.WAV from its first sample");
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, "dsp-commands.txt"), Convert.ToHexString(commands.ToArray()));
                OsTestReport.Current?.Log(Path.Combine(folder, "dsp-commands.txt"), "dsp-commands.txt, written by the test");
                File.WriteAllText(Path.Combine(folder, "dsp-timeline.txt"), timeline.ToString());
                OsTestReport.Current?.Log(Path.Combine(folder, "dsp-timeline.txt"), "dsp-timeline.txt, written by the test");
                // Everything the card played after the restart, for the run's notes.
                if (capture.Count > 0)
                {
                    capture.WriteWav(Path.Combine(folder, "all-sound.wav"), Math.Max(0, capture.Count - 30 * SoundCapture.Rate), capture.Count);
                }
                _machine.UnmountHardDisk(0);
                // The disk is kept in the run's folder, to be looked at.
                try { File.Move(copy, Path.Combine(folder, "disk.img"), true); } catch (IOException) { }
            }
        }

        // ── Private methods ──

        // The mean difference between the card's samples k = from .. to - 1 (the capture sample
        // at start + k * step + step / 2, of full scale) and the WAV file's 8-bit samples
        // (byte - 128) / 128 after its 44-byte header. The card plays the file's first byte as
        // its sample 0.
        private static double CompareWithFile(SoundCapture capture, byte[] file, int start, double step, int from, int to)
        {
            double sum = 0;
            int count = 0;
            for (int k = from; k < to; k++)
            {
                int at = start + (int)(k * step + step / 2);
                if (44 + k >= file.Length || at >= capture.Count)
                {
                    break;
                }
                sum += Math.Abs(capture[at] - (file[44 + k] - 128) / 128.0);
                count++;
            }
            return count == 0 ? double.MaxValue : sum / count;
        }

        // The mouse counts, from the top left corner, that put OS/2's pointer on a pixel: OS/2
        // moves it about 0.89 pixel a count across and 0.50 down (measured 2026-11-18: counts
        // 112,527 put it at 101,264 and counts 367,819 at 326,409).
        private static int Os2CountsX(int x) => (int)Math.Round(x / 0.89);

        // The same, down.
        private static int Os2CountsY(int y) => (int)Math.Round(y / 0.50);
    }
}
