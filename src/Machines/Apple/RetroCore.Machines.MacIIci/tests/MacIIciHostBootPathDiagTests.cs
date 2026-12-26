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

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Boots the Mac IIci the way the RetroCore application does, and draws what it gets.
    /// </summary>
    /// <remarks>
    /// <para><b>Why the passing boot tests do not cover this</b></para>
    /// Reported 2026-09-08: in the RetroCore application the IIci runs at about 10 fps, shows
    /// no CPU speed at all, and ends at a Sad Mac. The IIci boot tests pass, and so does the
    /// Avalonia host draw gate — but that gate only asks whether ANY pixel was drawn, and a Sad
    /// Mac is very definitely a drawn pixel. So nothing in the suite can currently tell a boot
    /// from a POST failure.
    ///
    /// <para>Two things differ between the passing tests and the application, and this fixture
    /// separates them:</para>
    ///  - CONSTRUCTION. The tests build the machine with an explicit config, while the host does
    ///    the equivalent of new MacIIciMachine() followed by TryLoadRomFromDirectory on the machine
    ///    home, which is also what pulls in the ADB PIC firmware.
    ///  - STEPPING. The tests call Run(1) in a tight loop; the engine calls Run once per frame
    ///    with a budget of roughly clock/fps instructions. A machine that behaves differently
    ///    under one big Run than under many small ones would look fine in every test we have.
    ///
    /// <para>The screen is printed as text rather than only counted, because a count cannot tell a
    /// Sad Mac from a desktop and the whole point here is to see WHICH one is on the glass.</para>
    /// </remarks>
    [TestFixture]
    public class MacIIciHostBootPathDiagTests
    {
        /// <summary>Rated clock of the IIci, used to size an engine-like frame budget.</summary>
        private const int RatedClockHz = 25_000_000;

        /// <summary>Frames per second the host engine paces to.</summary>
        private const int TargetFps = 60;

        /// <summary>Instructions the engine hands the machine in one frame.</summary>
        private const int FrameBudget = RatedClockHz / TargetFps;

        /// <summary>Columns in the ASCII rendering of the screen.</summary>
        private const int ArtColumns = 100;

        /// <summary>Rows in the ASCII rendering of the screen.</summary>
        private const int ArtRows = 34;

        /// <summary>
        /// Builds the machine exactly as the host session does.
        /// </summary>
        /// <returns>
        /// The reset machine, or null when no ROM is installed on this box.
        /// </returns>
        /// <remarks>
        /// Mirrors MachineSession.LoadDeferredRom: construct with no config at all, then load the
        /// ROM from the machine HOME (not the ROMs sub-folder), then reset so the reset vector
        /// re-latches into the ROM mirror. TryLoadRomFromDirectory is also what loads the ADB PIC
        /// firmware, so this covers that too.
        /// </remarks>
        private static MacIIciMachine? BuiltLikeTheHost()
        {
            string home = RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));
            MacIIciMachine machine = new MacIIciMachine();
            if (!machine.TryLoadRomFromDirectory(home)) return null;
            machine.Reset();
            return machine;
        }

        /// <summary>
        /// Renders the framebuffer as text so the screen can be read in the test output.
        /// </summary>
        /// <param name="machine">The machine whose display to render.</param>
        /// <returns>The screen as lines of text.</returns>
        private static string RenderScreen(MacIIciMachine machine)
        {
            uint[]? fb = machine.Display.GetDisplayBuffer();
            int width = machine.Rbv.HorizontalResolution;
            int height = machine.Rbv.VerticalResolution;
            if (fb == null || width <= 0 || height <= 0) return "  (no framebuffer)";

            StringBuilder art = new StringBuilder();
            for (int row = 0; row < ArtRows; row++)
            {
                art.Append("  |");
                for (int col = 0; col < ArtColumns; col++)
                {
                    // Average one source block per output cell, so a small icon still shows up
                    // instead of being missed between sample points.
                    int x0 = col * width / ArtColumns;
                    int x1 = (col + 1) * width / ArtColumns;
                    int y0 = row * height / ArtRows;
                    int y1 = (row + 1) * height / ArtRows;

                    long total = 0;
                    int count = 0;
                    for (int y = y0; y < y1; y++)
                    {
                        int rowBase = y * width;
                        for (int x = x0; x < x1; x++)
                        {
                            int index = rowBase + x;
                            if (index >= fb.Length) continue;
                            uint p = fb[index];
                            total += ((p >> 16) & 0xFF) + ((p >> 8) & 0xFF) + (p & 0xFF);
                            count++;
                        }
                    }

                    int level = count == 0 ? 0 : (int)(total / (count * 3));
                    art.Append(level > 200 ? ' ' : level > 140 ? '.' : level > 80 ? '+' : level > 30 ? '#' : '@');
                }
                art.Append('|');
                art.Append(Environment.NewLine);
            }
            return art.ToString();
        }

        /// <summary>Counts pixels that are not pure black.</summary>
        /// <param name="machine">The machine whose display to measure.</param>
        /// <returns>The number of lit pixels.</returns>
        private static int LitPixels(MacIIciMachine machine)
        {
            uint[]? fb = machine.Display.GetDisplayBuffer();
            if (fb == null) return 0;
            int lit = 0;
            for (int i = 0; i < fb.Length; i++)
            {
                if ((fb[i] & 0x00FFFFFFu) != 0) lit++;
            }
            return lit;
        }

        /// <summary>
        /// Boots the host way, stepping in engine-sized frames, and shows the screen.
        /// </summary>
        /// <param name="frames">How many engine frames to run.</param>
        [TestCase(600)]
        [Category("Diagnostic")]
        [Explicit("Boots the real IIci ROM and prints the screen; run by name.")]
        public void Report_HostStyleBoot_FrameSizedRuns(int frames)
        {
            MacIIciMachine? machine = BuiltLikeTheHost();
            if (machine == null)
            {
                Assert.Pass("No Mac IIci ROM installed — nothing to measure.");
                return;
            }

            TestContext.Out.WriteLine("Frame budget = " + FrameBudget + " instructions ("
                + RatedClockHz + " Hz / " + TargetFps + " fps)");

            long retired = 0;
            for (int frame = 0; frame < frames; frame++)
            {
                retired += machine.Run(FrameBudget);
                if (frame == 60 || frame == 200 || frame == frames - 1)
                {
                    TestContext.Out.WriteLine("--- after frame " + frame + ", lit = " + LitPixels(machine)
                        + ", PC = 0x" + machine.Cpu68030.State.PC.ToString("X8")
                        + ", halted = " + machine.Cpu68030.State.HaltedFlag
                        + ", cycles = " + machine.Cpu68030.TotalCycles);
                    TestContext.Out.Write(RenderScreen(machine));
                }
            }

            TestContext.Out.WriteLine("instructions retired over " + frames + " frames = " + retired);
            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Boots the same machine with single-instruction stepping, for comparison.
        /// </summary>
        /// <param name="instructions">Total instructions to retire.</param>
        /// <remarks>
        /// This is how the passing boot tests drive it. If this reaches the desktop and the
        /// frame-sized run above does not, the fault is in how the engine STEPS the machine, not
        /// in how the host builds it.
        /// </remarks>
        [TestCase(250_000_000)]
        [Category("Diagnostic")]
        [Explicit("Boots the real IIci ROM one instruction at a time; run by name.")]
        public void Report_HostStyleBoot_SingleStepped(long instructions)
        {
            MacIIciMachine? machine = BuiltLikeTheHost();
            if (machine == null)
            {
                Assert.Pass("No Mac IIci ROM installed — nothing to measure.");
                return;
            }

            long step = 0;
            while (step < instructions)
            {
                if (machine.Run(1) == 0 || machine.Cpu68030.State.HaltedFlag != 0) break;
                step++;
            }

            TestContext.Out.WriteLine("--- after " + step + " single steps, lit = " + LitPixels(machine)
                + ", PC = 0x" + machine.Cpu68030.State.PC.ToString("X8")
                + ", halted = " + machine.Cpu68030.State.HaltedFlag
                + ", cycles = " + machine.Cpu68030.TotalCycles);
            TestContext.Out.Write(RenderScreen(machine));
            Assert.Pass("Reported.");
        }



        /// <summary>
        /// Boots the host way WITH a SCSI disk mounted, which is the one thing the passing
        /// boot tests do that the host-style build above does not.
        /// </summary>
        /// <param name="frames">How many engine frames to run.</param>
        [TestCase(900)]
        [Category("Diagnostic")]
        [Explicit("Boots the real IIci ROM with hd1.img mounted; run by name.")]
        public void Report_HostStyleBoot_WithScsiDisk(int frames)
        {
            MacIIciMachine? machine = BuiltLikeTheHost();
            if (machine == null)
            {
                Assert.Pass("No Mac IIci ROM installed — nothing to measure.");
                return;
            }

            string home = RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));
            string img = Path.Combine(home, "Media", "HardDisks", "hd1.img");
            TestContext.Out.WriteLine("SCSI image : " + img + "  exists=" + File.Exists(img));
            if (!File.Exists(img))
            {
                Assert.Pass("No SCSI image — nothing to measure.");
                return;
            }

            bool mounted = machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, img, readOnly: true);
            TestContext.Out.WriteLine("mounted    : " + mounted);

            // The application ALSO mounts a floppy, because every Macintosh model shares one
            // machine folder ("Macintosh") and therefore one config.json. The image parked on
            // floppy:0 there is an 800K compact-Mac System disk, which the IIci has no business
            // booting. Mount it here so this is the user's real configuration and not a tidier one.
            string floppy = Path.Combine(home, "Media", "Disks", "SystemTools.img");
            if (File.Exists(floppy))
            {
                bool fMounted = machine.Storage.MountFile(MacIIciMachine.FloppySlotId, 0, floppy, readOnly: false);
                TestContext.Out.WriteLine("floppy     : " + floppy + "  mounted=" + fMounted);
            }

            for (int frame = 0; frame < frames; frame++)
            {
                machine.Run(FrameBudget);
                if (frame == 200 || frame == 500 || frame == frames - 1)
                {
                    TestContext.Out.WriteLine("--- frame " + frame + " (" + ((long)(frame + 1) * FrameBudget)
                        + " instr), lit = " + LitPixels(machine)
                        + ", PC = 0x" + machine.Cpu68030.State.PC.ToString("X8"));
                    TestContext.Out.Write(RenderScreen(machine));
                }
            }
            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Reports whether the host build path ends up running the real ADB PIC firmware.
        /// </summary>
        /// <remarks>
        /// The boot parks at ROM+0xA8E6, which the machine's own source names as where InitADB
        /// stops when the 342S0440-B firmware is absent and the HLE modem is used instead. The
        /// firmware file IS present on this box, so the question is whether the host's load path
        /// actually reaches it and swaps the modem in.
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Probe only.")]
        public void Report_IsThePicFirmwareActiveAfterAHostStyleLoad()
        {
            string home = RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));
            TestContext.Out.WriteLine("machine home        : " + home);
            TestContext.Out.WriteLine("firmware next to it : "
                + Path.Combine(home, "ROMs", "342s0440-b.bin") + " exists="
                + File.Exists(Path.Combine(home, "ROMs", "342s0440-b.bin")));

            MacIIciMachine machine = new MacIIciMachine();
            TestContext.Out.WriteLine("modem at construction: " + ModemName(machine));

            bool romLoaded = machine.TryLoadRomFromDirectory(home);
            TestContext.Out.WriteLine("TryLoadRomFromDirectory = " + romLoaded);
            TestContext.Out.WriteLine("modem after ROM load : " + ModemName(machine));

            bool fw = machine.TryLoadAdbFirmwareFromDirectory(home);
            TestContext.Out.WriteLine("explicit TryLoadAdbFirmwareFromDirectory = " + fw);
            TestContext.Out.WriteLine("modem after explicit : " + ModemName(machine));

            machine.Reset();
            TestContext.Out.WriteLine("modem after Reset    : " + ModemName(machine));
            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Names the ADB modem the machine is currently running.
        /// </summary>
        /// <param name="machine">The machine to inspect.</param>
        /// <returns>The runtime type name of the active modem.</returns>
        private static string ModemName(MacIIciMachine machine)
        {
            System.Reflection.FieldInfo? f = typeof(MacIIciMachine).GetField("_adbModem",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            object? m = f?.GetValue(machine);
            return m == null ? "(none)" : m.GetType().Name;
        }


        /// <summary>
        /// Measures how many instructions per second the IIci actually retires, and what frame
        /// rate that allows.
        /// </summary>
        /// <remarks>
        /// The application shows about 10 fps. The engine hands the machine one frame's worth of
        /// instructions at a time — the rated 25 MHz divided by the target 60 fps, so 416,666 —
        /// and if the host cannot retire that inside 16.6 ms the frame rate falls in proportion.
        /// This measures the rate directly instead of inferring it, and reports it as the fps the
        /// machine can sustain, which is the number the user is looking at.
        ///
        /// <para>Measured on a booted machine, not a cold one: the ROM's early POST is not
        /// representative of the System actually running, and a figure taken from the wrong phase
        /// would send any optimisation work at the wrong code.</para>
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Times the IIci; run by name, and prefer a quiet machine.")]
        public void Report_HowFastDoesTheIIciActuallyRun()
        {
            MacIIciMachine? machine = BuiltLikeTheHost();
            if (machine == null)
            {
                Assert.Pass("No Mac IIci ROM installed — nothing to measure.");
                return;
            }

            string home = RetroCorePaths.GetMachineHome(typeof(MacIIciMachine));
            string img = Path.Combine(home, "Media", "HardDisks", "hd1.img");
            if (File.Exists(img))
            {
                machine.Storage.MountFile(MacIIciMachine.ScsiSlotId, 0, img, readOnly: true);
            }

            // Boot far enough that the System is running, so the sample is of real work.
            for (int frame = 0; frame < 900; frame++) machine.Run(FrameBudget);
            TestContext.Out.WriteLine("after boot: PC = 0x" + machine.Cpu68030.State.PC.ToString("X8")
                + ", lit = " + LitPixels(machine));

            // Three back-to-back samples. A single one on a loaded box says very little, and
            // taking them minutes apart says less than that.
            for (int sample = 0; sample < 3; sample++)
            {
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                long retired = 0;
                for (int frame = 0; frame < 120; frame++) retired += machine.Run(FrameBudget);
                sw.Stop();

                double seconds = sw.Elapsed.TotalSeconds;
                double perSecond = seconds > 0.0 ? retired / seconds : 0.0;
                double sustainableFps = perSecond / FrameBudget;
                TestContext.Out.WriteLine("sample " + sample + ": " + retired + " instructions in "
                    + sw.ElapsedMilliseconds + " ms = " + (perSecond / 1_000_000.0).ToString("0.00")
                    + "M instr/sec  ->  " + sustainableFps.ToString("0.0") + " fps sustainable"
                    + "  (needs " + FrameBudget + " per frame at " + TargetFps + " fps)");
            }
            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Reports whether the CPU's cumulative cycle counter advances at all.
        /// </summary>
        /// <remarks>
        /// The application shows "— MHz", which the status bar prints when the engine's measured
        /// clock is zero. That measurement is the delta of Cpu.TotalCycles over a wall-clock
        /// window, so a counter that never moves reads as no clock at all no matter how hard the
        /// machine is working.
        /// </remarks>
        [Test]
        [Category("Diagnostic")]
        [Explicit("Checks the cycle counter the host's MHz readout is derived from.")]
        public void Report_DoesTheCycleCounterAdvance()
        {
            MacIIciMachine? machine = BuiltLikeTheHost();
            if (machine == null)
            {
                Assert.Pass("No Mac IIci ROM installed — nothing to measure.");
                return;
            }

            long before = machine.Cpu68030.TotalCycles;
            machine.Run(FrameBudget);
            long afterOne = machine.Cpu68030.TotalCycles;
            machine.Run(FrameBudget);
            long afterTwo = machine.Cpu68030.TotalCycles;

            TestContext.Out.WriteLine("TotalCycles: start=" + before
                + "  after 1 frame=" + afterOne + "  after 2 frames=" + afterTwo);
            TestContext.Out.WriteLine("delta per frame = " + (afterOne - before)
                + " then " + (afterTwo - afterOne)
                + "   (a frame budget is " + FrameBudget + " instructions)");
            Assert.Pass("Reported.");
        }
    }
}
