//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Boots the hard disks that OS/2 Warp 3 and Windows 95 left after their installs on the AMI
    /// CS4031 486 board, and checks the desktop on the saved screen.
    /// </summary>
    /// <remarks>
    /// <para>Both installs were done in the visible RetroCore window from the operating systems'
    /// own CD media (plan items 7 and 7b). Each test boots a copy of the disk, so the kept image
    /// is never written, and the copy starts the same way every time.</para>
    /// <para>The colour numbers below were measured on 2026-11-11 from the frames these tests
    /// save. Each test also asks that the screen has stopped changing, so a desktop still being
    /// drawn does not pass.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PcAtInstalledDesktopBootTests
    {
        // How many pixels may differ between the last two frames: the Windows 95 clock turns
        // over a minute while the test runs (measured: 9 pixels).
        private const int StillTolerance = 200;

        /// <summary>
        /// The installed OS/2 Warp 3 disk boots to the Workplace Shell desktop.
        /// </summary>
        /// <remarks>
        /// <para>Measured: the screen is still from about 290 million instructions, with the
        /// first-boot "Introducing OS/2" tutorial open over the desktop. That frame has the
        /// desktop teal 00A2A2 on 54055 pixels (17.6 %), the tutorial's grey 828282 on 78458 and
        /// white on 41929. An empty desktop with nothing drawn on it yet is 00A2A2 on 306821 pixels
        /// (99.9 %), which the upper limit turns away. The frame is kept as the documentation
        /// picture docs/images/os2-warp3/01-desktop-ami486.png.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot of 400 million instructions; needs unittest-os2-warp3.img, the disk the OS/2 Warp 3 install left, in the PC/AT HardDisks folder")]
        public void Os2Warp3_InstalledDisk_OnAmi486Board_BootsToTheDesktop()
        {
            PcAt486Cs4031Machine machine = Boot("unittest-os2-warp3.img", "os2warp3-desktop", 40, out uint[] frame);

            int pixels = 640 * 480;
            int teal = Count(frame, 640, 0x00A2A2u, 0, 0, 640, 480);
            int grey = Count(frame, 640, 0x828282u, 0, 0, 640, 480);
            int white = Count(frame, 640, 0xFFFFFFu, 0, 0, 640, 480);
            TestContext.Out.WriteLine("[os2] teal " + teal + ", grey " + grey + ", white " + white + " of " + pixels);
            Assert.That(teal, Is.InRange(pixels / 20, pixels / 2), "the desktop teal covers between 5 % and 50 % of the screen (a desktop with windows on it)");
            Assert.That(grey, Is.GreaterThanOrEqualTo(pixels / 20), "the tutorial window's grey covers at least 5 %");
            Assert.That(white, Is.GreaterThanOrEqualTo(pixels / 20), "white covers at least 5 %");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "os2-warp3-desktop-ami486", 0.25);
            GuestDesktopDriver.DocsPicture(machine, "os2-warp3", "01-desktop-ami486");
        }

        /// <summary>
        /// The installed Windows 95 disk boots to the Windows 95 desktop.
        /// </summary>
        /// <remarks>
        /// <para>Measured: the screen is still from about 140 million instructions, the desktop
        /// with its icons, the Welcome window and the taskbar. That frame has the desktop teal
        /// 55AAAA on 147297 pixels (47.9 %); the taskbar is the grey C3C7CB band along the bottom
        /// rows. Before that the start-up logo is a 640x400 picture. The frame is kept as the
        /// documentation picture docs/images/windows-95/01-desktop-ami486.png.</para>
        /// </remarks>
        [Test]
        [Explicit("OS boot of 250 million instructions; needs unittest-windows-95-ami486.img, the disk the Windows 95 install left, in the PC/AT HardDisks folder")]
        public void Windows95_InstalledDisk_OnAmi486Board_BootsToTheDesktop()
        {
            PcAt486Cs4031Machine machine = Boot("unittest-windows-95-ami486.img", "windows95-desktop", 25, out uint[] frame);

            int pixels = 640 * 480;
            int teal = Count(frame, 640, 0x55AAAAu, 0, 0, 640, 480);
            // The taskbar band: rows 456 to 479, between the Start button and the clock.
            int band = (400 - 240) * (479 - 456);
            int taskbar = Count(frame, 640, 0xC3C7CBu, 240, 457, 400, 480);
            TestContext.Out.WriteLine("[w95] teal " + teal + " of " + pixels + ", taskbar grey " + taskbar + " of " + band);
            Assert.That(teal, Is.GreaterThanOrEqualTo(pixels / 4), "the desktop teal covers at least a quarter of the screen");
            Assert.That(taskbar, Is.GreaterThanOrEqualTo(band * 3 / 4), "the taskbar's grey fills the bottom rows");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "windows95-desktop-ami486", 0.25);
            GuestDesktopDriver.DocsPicture(machine, "windows-95", "01-desktop-ami486");
        }

        /// <summary>
        /// The Windows 3.11 disk boots DOS, and "win" at the prompt starts Windows in 386
        /// enhanced mode to Program Manager.
        /// </summary>
        /// <remarks>
        /// <para>Measured: Program Manager with its Main group open is on the screen 50 million
        /// instructions after "win" is typed, and the screen is still from then on. That frame
        /// has the window grey C3C7CB on 143297 pixels (46.6 %), white on 134522 (43.8 %), and
        /// the active title bar's blue 0000AA filling the Program Manager title row left of its
        /// text. The frame is kept as the documentation picture
        /// docs/images/windows-3.11/02-program-manager-ami486.png, and the DOS prompt before "win"
        /// as 01-dos-prompt.png.</para>
        /// </remarks>
        [Test]
        [Explicit("DOS boot then Windows, about 150 million instructions after the prompt; needs unittest-msdos-6.22-windows-3.11-ami486.img in the PC/AT HardDisks folder")]
        public void Windows311_InstalledDisk_OnAmi486Board_EnhancedModeReachesProgramManager()
        {
            PcAt486Cs4031Machine machine = Boot("unittest-msdos-6.22-windows-3.11-ami486.img", "windows311-progman", 15, out uint[] frame, "win\r");

            int pixels = 640 * 480;
            int grey = Count(frame, 640, 0xC3C7CBu, 0, 0, 640, 480);
            int white = Count(frame, 640, 0xFFFFFFu, 0, 0, 640, 480);
            // Program Manager's title row, between its control-menu box and the title text.
            int strip = (240 - 100) * (66 - 56);
            int title = Count(frame, 640, 0x0000AAu, 100, 56, 240, 66);
            TestContext.Out.WriteLine("[w311] grey " + grey + ", white " + white + " of " + pixels + ", title blue " + title + " of " + strip);
            Assert.That(grey, Is.GreaterThanOrEqualTo(pixels * 3 / 10), "the window grey covers at least 30 %");
            Assert.That(white, Is.GreaterThanOrEqualTo(pixels * 3 / 10), "white covers at least 30 %");
            Assert.That(title, Is.GreaterThanOrEqualTo(strip * 9 / 10), "the active title bar's blue fills Program Manager's title row");
            RetroCore.Machines.Sun4m.Tests.FrameProof.AssertShowsSomething(machine.Video, "windows311-progman-ami486", 0.25);
            GuestDesktopDriver.DocsPicture(machine, "windows-3.11", "02-program-manager-ami486");
        }

        // Boots a copy of the named disk for the given number of 10-million-instruction chunks,
        // saving a frame every 50 million to the temp folder as name-NNN.png, and asks that the
        // card ends in 640x480 graphics with the last two saved frames the same. Returns the last
        // frame.
        private static PcAt486Cs4031Machine Boot(string diskName, string name, int chunks, out uint[] frame)
            => Boot(diskName, name, chunks, out frame, null);

        // The same, where a DOS command is typed at the first C:\> prompt before the chunks run.
        private static PcAt486Cs4031Machine Boot(string diskName, string name, int chunks, out uint[] frame, string? dosCommand)
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", diskName);
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", image);
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-os-" + name + "-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            OsTestReport.Current?.Media("disk image (the run used a temp copy)", image);
            File.SetAttributes(copy, FileAttributes.Normal);
            uint[] previous = Array.Empty<uint>();
            frame = Array.Empty<uint>();
            // The boot's speed, printed only (no assertion): emulated CPU clocks over wall time,
            // the same formula as the app's speed figure (EmulationEngine.SampleEffectiveClock:
            // CPU TotalCycles gained / wall seconds). Measured over the chunks below (from the
            // reset, or from the typed DOS command), so it includes the BIOS start-up; a Debug build is several times slower than Release. A CPU reset
            // sets the CPU's count back to 0, so the cycles are added up chunk by chunk.
            long cycles = 0;
            long lastCycles = 0;
            System.Diagnostics.Stopwatch wall = new System.Diagnostics.Stopwatch();
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True, "mount a copy of " + image + " as C:");
                machine.Reset();
                if (dosCommand != null)
                {
                    string screen = AmiCs4031Setup.RunUntil(machine, "C:\\>", 400);
                    Assert.That(screen.Contains("C:\\>"), Is.True, "DOS prompt. Screen:\n" + screen);
                    GuestDesktopDriver.DocsPicture(machine, "windows-3.11", "01-dos-prompt");
                    RetroCore.Machines.Base.IInputMachine input = machine;
                    for (int i = 0; i < dosCommand.Length; i++)
                    {
                        input.TextInput(dosCommand[i]);
                        machine.Run(200_000);
                    }
                }
                lastCycles = machine.Cpu80x86.TotalCycles;
                wall.Start();
                for (int chunk = 0; chunk < chunks; chunk++)
                {
                    machine.Run(10_000_000);
                    long now = machine.Cpu80x86.TotalCycles;
                    cycles += now >= lastCycles ? now - lastCycles : now;
                    lastCycles = now;
                    if (chunk % 5 == 4)
                    {
                        previous = frame;
                        frame = Report(machine, name + "-" + chunk.ToString("D3"));
                    }
                }
                wall.Stop();
                double seconds = wall.Elapsed.TotalSeconds;
                TestContext.Out.WriteLine("[" + name + "] speed: " + cycles + " emulated CPU cycles in "
                    + seconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s wall = "
                    + (seconds > 0 ? cycles / seconds / 1e6 : 0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)
                    + " MHz effective");
            }
            finally
            {
                machine.UnmountHardDisk(0);
                try { File.Delete(copy); } catch (IOException) { }
            }

            Assert.That(machine.Video.IsGraphicsMode, Is.True, "the card is in a graphics mode");
            Assert.That(machine.Video.Capabilities.Width, Is.EqualTo(640), "640 pixels wide");
            Assert.That(machine.Video.Capabilities.Height, Is.EqualTo(480), "480 lines high");
            Assert.That(previous.Length, Is.EqualTo(frame.Length), "the last two frames have the same size");
            int changed = 0;
            for (int i = 0; i < frame.Length; i++)
            {
                if ((frame[i] & 0x00FF_FFFFu) != (previous[i] & 0x00FF_FFFFu))
                {
                    changed++;
                }
            }
            TestContext.Out.WriteLine("[" + name + "] pixels changed over the last 50 million instructions: " + changed);
            Assert.That(changed, Is.LessThanOrEqualTo(StillTolerance), "the screen has stopped changing");
            return machine;
        }

        // Counts the pixels of one colour inside x0 to x1 (not included), y0 to y1 (not included).
        private static int Count(uint[] frame, int width, uint rgb, int x0, int y0, int x1, int y1)
        {
            int count = 0;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    if ((frame[y * width + x] & 0x00FF_FFFFu) == rgb)
                    {
                        count++;
                    }
                }
            }
            return count;
        }

        // Saves the frame to the temp folder, prints its size, mode and five commonest colours,
        // and returns a copy of it.
        private static uint[] Report(PcAtMachineBase machine, string name)
        {
            uint[]? frame = machine.Video.GetDisplayBuffer();
            if (frame == null)
            {
                TestContext.Out.WriteLine(name + ": no frame");
                return Array.Empty<uint>();
            }
            int width = machine.Video.Capabilities.Width;
            int height = machine.Video.Capabilities.Height;
            int pixels = width * height;
            uint[] copy = new uint[pixels];
            Array.Copy(frame, copy, pixels);
            RetroCore.Machines.Sun4m.Tests.FrameProof.WritePng(Path.Combine(Path.GetTempPath(), name + ".png"), copy, width, height);

            uint[] colours = new uint[64];
            int[] counts = new int[64];
            int used = 0;
            for (int i = 0; i < pixels; i++)
            {
                uint c = copy[i] & 0x00FF_FFFFu;
                int at = 0;
                while (at < used && colours[at] != c)
                {
                    at++;
                }
                if (at == used)
                {
                    if (used == colours.Length)
                    {
                        continue;
                    }
                    colours[used] = c;
                    used++;
                }
                counts[at]++;
            }
            StringBuilder line = new StringBuilder();
            line.Append(name).Append(": ").Append(width).Append('x').Append(height)
                .Append(machine.Video.IsGraphicsMode ? " graphics" : " text");
            for (int rank = 0; rank < 5 && rank < used; rank++)
            {
                int best = rank;
                for (int k = rank + 1; k < used; k++)
                {
                    if (counts[k] > counts[best])
                    {
                        best = k;
                    }
                }
                (colours[rank], colours[best]) = (colours[best], colours[rank]);
                (counts[rank], counts[best]) = (counts[best], counts[rank]);
                line.Append(' ').Append(colours[rank].ToString("X6")).Append('=').Append(counts[rank]);
            }
            TestContext.Out.WriteLine(line.ToString());
            return copy;
        }
    }
}
