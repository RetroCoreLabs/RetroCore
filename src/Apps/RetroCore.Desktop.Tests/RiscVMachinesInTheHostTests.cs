//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.VirtIO;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Machines.RiscV;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The RISC-V machines in the RetroCore Avalonia app: each is in the machine list, its options
    /// window offers its options, saved options reach the running machine, each starts through
    /// the host, and the host's mouse reaches the desktop machine's tablet.
    /// </summary>
    /// <remarks>
    /// Everything goes through <see cref="RetroCoreHost"/>, which is what the app builds: the
    /// catalogue the machine gallery shows, the option parser the options window and the saved
    /// settings use, the same <c>ConfigureCurrentMachine</c> the window calls after a start, and
    /// the engine's input queue the display control fills. A start runs for a few seconds only:
    /// the desktop machine writes to its own disk, and that early it is still in the firmware.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class RiscVMachinesInTheHostTests
    {
        private static readonly string[] s_ids =
        {
            "riscv32-bare", "riscv32-rtos", "riscv64-xv6", "riscv64-nuttx",
            "riscv64-linux", "riscv64-linux-screen", "riscv64-debian", "riscv64-debian-desktop",
        };

        [Test]
        public void TheMachineList_HoldsEveryRiscVMachine()
        {
            RetroCoreHost host = NewHost();
            try
            {
                for (int i = 0; i < s_ids.Length; i++)
                {
                    MachineCatalogueEntry? entry = host.Catalogue.FindById(s_ids[i]);
                    Assert.That(entry, Is.Not.Null, s_ids[i] + " is not in the machine list");
                    Assert.That(entry!.Family, Is.EqualTo("RISC-V"), s_ids[i]);
                    Assert.That(entry.FolderName, Is.EqualTo("RiscV"), s_ids[i]);
                }
                MachineCatalogueEntry desktop = host.Catalogue.FindById("riscv64-debian-desktop")!;
                Assert.That(desktop.ScreenWidth, Is.EqualTo(RiscVVirt.ScreenWidth));
                Assert.That(desktop.ScreenHeight, Is.EqualTo(RiscVVirt.ScreenHeight));
                MachineCatalogueEntry screen = host.Catalogue.FindById("riscv64-linux-screen")!;
                Assert.That(screen.DisplayName, Is.EqualTo("RISC-V 64 (Linux, screen)"));
                Assert.That(screen.ScreenWidth, Is.EqualTo(RiscVVirt.ScreenWidth));
                Assert.That(screen.ScreenHeight, Is.EqualTo(RiscVVirt.ScreenHeight));
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        public void TheOptionsWindow_OffersTheVirtOptions_AndTheDesktopsPointerOption()
        {
            Dictionary<string, MachineOptionDescriptor> desktop = Options(typeof(RiscV64DebianDesktopMachine));
            string[] names = { "net", "net-device", RiscVVirt.RtcBaseOption, AbsolutePointerOptions.HostCursor };
            for (int i = 0; i < names.Length; i++)
            {
                Assert.That(desktop.ContainsKey(names[i]), Is.True, "riscv64-debian-desktop offers no " + names[i]);
            }
            Assert.That(desktop[AbsolutePointerOptions.HostCursor].Kind, Is.EqualTo(MachineOptionKind.Bool));
            Assert.That(desktop[AbsolutePointerOptions.HostCursor].Default, Is.EqualTo("false"), "the guest draws its own pointer");
            Assert.That(desktop.ContainsKey(RiscV64DebianDesktopMachine.SnapshotOption), Is.True, "riscv64-debian-desktop offers no snapshot");
            Assert.That(desktop[RiscV64DebianDesktopMachine.SnapshotOption].Kind, Is.EqualTo(MachineOptionKind.Bool));
            Assert.That(desktop[RiscV64DebianDesktopMachine.SnapshotOption].Default, Is.EqualTo("false"), "the desktop disk is the machine's own");

            // A machine with no screen has the virt options and no pointer option.
            Dictionary<string, MachineOptionDescriptor> linux = Options(typeof(RiscV64LinuxMachine));
            Assert.That(linux.ContainsKey(RiscVVirt.RtcBaseOption), Is.True);
            Assert.That(linux.ContainsKey("net"), Is.True);
            Assert.That(linux.ContainsKey(AbsolutePointerOptions.HostCursor), Is.False);
        }

        [Test]
        public void EveryRiscVMachine_StartsThroughTheHost_AndRuns()
        {
            string disk = RiscV64DebianDesktopMachine.DiskPath();
            DateTime diskBefore = File.Exists(disk) ? File.GetLastWriteTimeUtc(disk) : DateTime.MinValue;
            for (int i = 0; i < s_ids.Length; i++)
            {
                RetroCoreHost host = NewHost();
                try
                {
                    host.RunCommand("machine.start " + s_ids[i]);
                    long instructions = WaitForInstructions(host, 10000);
                    Assert.That(host.Session.CurrentEntry?.Id, Is.EqualTo(s_ids[i]), s_ids[i] + " did not attach");
                    Assert.That(host.Engine.HasNotice, Is.False, s_ids[i] + ": " + host.Engine.NoticeText);
                    Assert.That(instructions, Is.GreaterThan(0), s_ids[i] + " ran no instructions");
                }
                finally
                {
                    host.Shutdown();
                }
            }
            DateTime diskAfter = File.Exists(disk) ? File.GetLastWriteTimeUtc(disk) : DateTime.MinValue;
            Assert.That(diskAfter, Is.EqualTo(diskBefore), "the desktop machine's disk was written in a short start");
        }

        [Test]
        public void SavedOptions_ReachTheRunningMachine()
        {
            RetroCoreHost host = NewHost();
            try
            {
                host.RunCommand("machine.start riscv64-debian-desktop");
                WaitForInstructions(host, 10000);

                // What the options window saves, turned into arguments as the app does after a start.
                Dictionary<string, string> saved = new Dictionary<string, string>
                {
                    { AbsolutePointerOptions.HostCursor, "true" },
                    { RiscVVirt.RtcBaseOption, "2000-01-01T00:00:00Z" },
                };
                string[] args = MachineOptionParser.BuildArgs(typeof(RiscV64DebianDesktopMachine), saved, out IReadOnlyList<string> errors);
                Assert.That(errors, Is.Empty);
                Assert.That(host.ConfigureCurrentMachine(args), Is.True);

                bool showHostCursor = false;
                ulong rtcNow = 0;
                host.Engine.Invoke(() =>
                {
                    RiscV64DebianDesktopMachine machine = (RiscV64DebianDesktopMachine)host.Engine.CurrentMachine!;
                    showHostCursor = machine.ShowHostCursor;
                    rtcNow = machine.Rtc.Now;
                });
                Assert.That(showHostCursor, Is.True);
                // 2000-01-01T00:00:00Z in nanoseconds, plus the moments the machine has run since.
                const ulong Y2K = 946_684_800UL * 1_000_000_000UL;
                Assert.That(rtcNow, Is.InRange(Y2K, Y2K + 60UL * 1_000_000_000UL));
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        public void SavedSnapshotOption_MountsTheDesktopDiskAsASnapshot_AndStartsOver()
        {
            string disk = RiscV64DebianDesktopMachine.DiskPath();
            Assert.That(File.Exists(disk), Is.True, "image missing: " + disk + " - run src/eng/scripts/riscv/build-guests.ps1 -Only debian-desktop");
            DateTime diskBefore = File.GetLastWriteTimeUtc(disk);
            RetroCoreHost host = NewHost();
            try
            {
                host.RunCommand("machine.start riscv64-debian-desktop");
                WaitForInstructions(host, 10000);

                Dictionary<string, string> saved = new Dictionary<string, string>
                {
                    { RiscV64DebianDesktopMachine.SnapshotOption, "true" },
                };
                string[] args = MachineOptionParser.BuildArgs(typeof(RiscV64DebianDesktopMachine), saved, out IReadOnlyList<string> errors);
                Assert.That(errors, Is.Empty);

                bool snapshotBefore = true;
                long instructionsBefore = 0;
                host.Engine.Invoke(() =>
                {
                    RiscV64DebianDesktopMachine machine = (RiscV64DebianDesktopMachine)host.Engine.CurrentMachine!;
                    snapshotBefore = machine.Snapshot;
                    instructionsBefore = (long)machine.Cpu!.TotalInstructionsExecuted;
                });
                Assert.That(snapshotBefore, Is.False, "the machine starts on its own disk");
                Assert.That(host.ConfigureCurrentMachine(args), Is.True);

                bool snapshotAfter = false;
                ulong pc = 0;
                host.Engine.Invoke(() =>
                {
                    RiscV64DebianDesktopMachine machine = (RiscV64DebianDesktopMachine)host.Engine.CurrentMachine!;
                    snapshotAfter = machine.Snapshot;
                    pc = machine.RiscVCpu.State.PC;
                });
                Assert.That(snapshotAfter, Is.True);
                Assert.That(host.Engine.HasNotice, Is.False, host.Engine.NoticeText);
                Assert.That(instructionsBefore, Is.GreaterThan(0));

                // It runs on from the firmware; a few seconds is still before Linux mounts its root.
                Thread.Sleep(3000);
                long instructionsAfter = 0;
                host.Engine.Invoke(() => instructionsAfter = (long)host.Engine.CurrentMachine!.Cpu!.TotalInstructionsExecuted);
                Assert.That(instructionsAfter, Is.GreaterThan(0), "pc after the restart was " + pc.ToString("X"));
            }
            finally
            {
                host.Shutdown();
            }
            Assert.That(File.GetLastWriteTimeUtc(disk), Is.EqualTo(diskBefore), "the desktop disk was written");
        }

        [Test]
        public void TheSnapshotOption_RefusesAValueThatIsNotABool()
        {
            RiscV64DebianDesktopMachine machine = new RiscV64DebianDesktopMachine();
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--snapshot=maybe" }));
        }

        /// <summary>
        /// The XFCE desktop through the app: the host starts the desktop machine, the saved
        /// snapshot option keeps its disk unchanged, and the frames the host publishes, which are
        /// what the display control draws, come to hold the desktop.
        /// </summary>
        /// <remarks>
        /// The same test of the picture as <c>RiscVDebianDesktopTests</c>: at least 64 colours on
        /// the screen once the guest has set a scanout. LightDM logs the user debian in on its
        /// own, so nothing is typed. The last frame is written to <c>riscv64-debian-desktop.png</c>
        /// in the test's work folder for a person to look at. Once the picture passes, the test
        /// lets the desktop draw for five more minutes and writes the newest frame to the machine
        /// package's <c>screenshots</c> folder, which the package README shows.
        /// </remarks>
        [Test]
        [Explicit("Boots Debian 13 to the XFCE desktop through the Avalonia host: about two hours. Run by name: dotnet test --filter Name=TheDesktopMachine_DrawsXfce_ThroughTheHost")]
        public void TheDesktopMachine_DrawsXfce_ThroughTheHost()
        {
            string disk = RiscV64DebianDesktopMachine.DiskPath();
            Assert.That(File.Exists(disk), Is.True, "image missing: " + disk + " - run src/eng/scripts/riscv/build-guests.ps1 -Only debian-desktop");
            DateTime diskBefore = File.GetLastWriteTimeUtc(disk);
            string picture = Path.Combine(TestContext.CurrentContext.WorkDirectory, "riscv64-debian-desktop.png");
            RetroCoreHost host = NewHost();
            try
            {
                host.RunCommand("machine.start riscv64-debian-desktop");
                WaitForInstructions(host, 10000);
                Dictionary<string, string> saved = new Dictionary<string, string>
                {
                    { RiscV64DebianDesktopMachine.SnapshotOption, "true" },
                };
                string[] args = MachineOptionParser.BuildArgs(typeof(RiscV64DebianDesktopMachine), saved, out IReadOnlyList<string> errors);
                Assert.That(errors, Is.Empty);
                Assert.That(host.ConfigureCurrentMachine(args), Is.True);

                // Four hours of wall time; the machine itself is the clock that matters, and the
                // gate on the machine alone takes about two.
                Stopwatch clock = Stopwatch.StartNew();
                uint[]? last = null;
                int width = 0;
                int height = 0;
                int colours = 0;
                long nextSave = 0;
                while (clock.Elapsed < TimeSpan.FromHours(4))
                {
                    Assert.That(host.Engine.HasNotice, Is.False, host.Engine.NoticeText);
                    if (!host.Engine.Frames.TryConsume(out uint[]? frame, out int w, out int h) || frame == null)
                    {
                        Thread.Sleep(50);
                        continue;
                    }
                    last = frame;
                    width = w;
                    height = h;
                    colours = CountColours(frame, w * h, 64);
                    // The picture so far, once a minute, so a long run can be watched.
                    if (clock.ElapsedMilliseconds >= nextSave)
                    {
                        ScreenPng.Write(picture, frame, w, h);
                        nextSave = clock.ElapsedMilliseconds + 60000;
                    }
                    if (colours < 64) continue;
                    uint scanout = 0;
                    host.Engine.Invoke(() => scanout = ((RiscVVirt)host.Engine.CurrentMachine!).Gpu!.ScanoutResource);
                    if (scanout != 0) break;
                }
                Assert.That(last, Is.Not.Null, "the host published no frame");
                ScreenPng.Write(picture, last!, width, height);
                TestContext.Out.WriteLine("picture saved to " + picture + " (" + width + "x" + height + ", " + clock.Elapsed + ")");
                Assert.That(colours, Is.GreaterThanOrEqualTo(64), "the host's picture holds " + colours + " colours; a drawn desktop holds many");

                // XFCE goes on drawing panels and icons after the first full frame: give it time,
                // then keep the newest frame, still checked, for the README.
                Stopwatch settle = Stopwatch.StartNew();
                while (settle.Elapsed < TimeSpan.FromMinutes(5))
                {
                    Assert.That(host.Engine.HasNotice, Is.False, host.Engine.NoticeText);
                    if (host.Engine.Frames.TryConsume(out uint[]? frame, out int w, out int h) && frame != null)
                    {
                        last = (uint[])frame.Clone();
                        width = w;
                        height = h;
                    }
                    else
                    {
                        Thread.Sleep(50);
                    }
                }
                colours = CountColours(last!, width * height, 64);
                ScreenPng.Write(picture, last!, width, height);
                Assert.That(colours, Is.GreaterThanOrEqualTo(64), "the settled picture holds " + colours + " colours");
                string shown = ScreenPng.WriteToMachineScreenshots("RetroCore.Machines.RiscV", "riscv64-debian-desktop.png", last!, width, height);
                TestContext.Out.WriteLine("README picture written to " + shown);
            }
            finally
            {
                host.Shutdown();
            }
            Assert.That(File.GetLastWriteTimeUtc(disk), Is.EqualTo(diskBefore), "the desktop disk was written");
        }

        [Test]
        public void TheHostMouse_ReachesTheDesktopTablet_AsTheDisplayControlSendsIt()
        {
            RetroCoreHost host = NewHost();
            try
            {
                host.RunCommand("machine.start riscv64-debian-desktop");
                WaitForInstructions(host, 10000);

                VirtioInput? tablet = null;
                bool absolute = false;
                bool hides = false;
                host.Engine.Invoke(() =>
                {
                    MachineBase machine = host.Engine.CurrentMachine!;
                    tablet = ((RiscVVirt)machine).Tablet;
                    IAbsolutePointerMachine pointer = (IAbsolutePointerMachine)machine;
                    absolute = pointer.AbsolutePointerSupported && pointer.AbsolutePointerEnabled;
                    hides = HostCursorPolicy.HidesHostCursor(machine);
                });
                Assert.That(tablet, Is.Not.Null);
                Assert.That(absolute, Is.True, "the display control sends absolute positions only when this holds");
                Assert.That(hides, Is.True, "the guest draws its own pointer, so the host cursor is hidden over the display");

                long before = Seen(host, tablet!);
                long droppedBefore = 0;
                host.Engine.Invoke(() => droppedBefore = tablet!.UpdatesDropped);

                // The event the display control makes for a left press in the middle of the picture.
                Assert.That(host.Engine.Input.TryEnqueue(HostInputEvent.PointerAbsolute(640, 400, 0, 0, true, false)), Is.True);
                Stopwatch clock = Stopwatch.StartNew();
                while (Seen(host, tablet!) == before && clock.ElapsedMilliseconds < 5000) Thread.Sleep(10);

                long droppedAfter = 0;
                host.Engine.Invoke(() => droppedAfter = tablet!.UpdatesDropped);
                Assert.That(Seen(host, tablet!) - before, Is.EqualTo(4), "ABS_X, ABS_Y, BTN_LEFT, EV_SYN");
                Assert.That(droppedAfter, Is.EqualTo(droppedBefore));
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>
        /// <c>machine.speed full</c>, typed into the app's own console, takes the 10 MHz Linux
        /// machine past 10 MHz; at normal speed it stays at 10 MHz.
        /// </summary>
        /// <remarks>
        /// Ronny, 2026-10-29: "can we have cpus that are more than 10mhz, i want full speed". The
        /// Linux machine is measured while it boots, so the CPU is busy and the clock is real work,
        /// not idle time skipped in WFI. The speed is measured here from the CPU's own cycle counter
        /// over the wall clock and written to the test output.
        /// </remarks>
        [Test]
        [Explicit("Measures how fast this host runs the CPU, so it only means something in a Release build on a machine with time to spare (a Debug build runs the 10 MHz machine at under 3 MHz). The engine's own FullSpeedTests prove the mechanism on every run. Run by name: dotnet test -c Release --filter Name=MachineSpeedFull_TakesTheTenMegahertzLinuxMachinePastTenMegahertz")]
        public void MachineSpeedFull_TakesTheTenMegahertzLinuxMachinePastTenMegahertz()
        {
            RetroCoreHost host = NewHost();
            try
            {
                host.RunCommand("machine.start riscv64-linux");
                Assert.That(WaitForInstructions(host, 10000), Is.GreaterThan(0), "the machine ran nothing");

                double normalHz = MeasureClockHz(host, 3000);
                Assert.That(host.RunCommand("machine.speed full"), Is.True, "machine.speed full failed");
                Assert.That(host.Engine.FullSpeed, Is.True, "machine.speed did not reach the engine");
                double fullHz = MeasureClockHz(host, 3000);
                TestContext.Out.WriteLine("riscv64-linux, rated " + (RiscVVirt.ClockHz / 1e6).ToString("0.0")
                    + " MHz: normal " + (normalHz / 1e6).ToString("0.0") + " MHz, full speed "
                    + (fullHz / 1e6).ToString("0.0") + " MHz");

                Assert.That(host.Engine.HasNotice, Is.False, host.Engine.NoticeText);
                Assert.That(normalHz, Is.LessThan(RiscVVirt.ClockHz * 1.1), "normal speed ran past the rated clock");
                Assert.That(fullHz, Is.GreaterThan(RiscVVirt.ClockHz * 1.2), "full speed stayed near the rated clock");
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>
        /// A closed host lets go of its machine. The desktop machine has 1 GiB of memory, so one that
        /// stayed would soon fill the computer.
        /// </summary>
        [Test]
        public void ClosedHost_LetsGoOfItsMachine()
        {
            global::RetroCore.TestHelpers.ReleaseCheck check = new global::RetroCore.TestHelpers.ReleaseCheck();
            StartAndClose(check);
            check.AssertReleased();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void StartAndClose(global::RetroCore.TestHelpers.ReleaseCheck check)
        {
            RetroCoreHost host = NewHost();
            try
            {
                host.RunCommand("machine.start riscv64-debian-desktop");
                WaitForInstructions(host, 10000);
                Assert.That(host.Engine.CurrentMachine, Is.InstanceOf<RiscV64DebianDesktopMachine>());
                check.AddMachine("riscv64-debian-desktop", host.Engine.CurrentMachine!);
                check.Add("host", host);
            }
            finally
            {
                host.Shutdown();
            }
        }

        private static RetroCoreHost NewHost()
        {
            // No MCP listener, no background services: a test must not bind a port.
            RetroCoreHost.SuppressBackgroundServices = true;
            return new RetroCoreHost();
        }

        private static Dictionary<string, MachineOptionDescriptor> Options(Type machineType)
        {
            IReadOnlyList<MachineOptionDescriptor> list = MachineOptionParser.GetOptions(machineType);
            Dictionary<string, MachineOptionDescriptor> byName = new Dictionary<string, MachineOptionDescriptor>();
            for (int i = 0; i < list.Count; i++) byName[list[i].Name] = list[i];
            return byName;
        }

        // Waits until the attached machine's CPU has run something, and returns how much.
        private static long WaitForInstructions(RetroCoreHost host, int milliseconds)
        {
            long count = 0;
            Stopwatch clock = Stopwatch.StartNew();
            while (count == 0 && clock.ElapsedMilliseconds < milliseconds)
            {
                host.Engine.TryInvoke(() =>
                {
                    MachineBase? m = host.Engine.CurrentMachine;
                    if (m != null && m.Cpu != null) count = (long)m.Cpu.TotalInstructionsExecuted;
                }, 500);
                if (count == 0) Thread.Sleep(50);
            }
            return count;
        }

        // The attached machine's clock over the next stretch of wall time: CPU cycles run divided
        // by seconds passed.
        private static double MeasureClockHz(RetroCoreHost host, int milliseconds)
        {
            long before = 0;
            long after = 0;
            host.Engine.Invoke(() => before = host.Engine.CurrentMachine!.Cpu!.TotalCycles);
            Stopwatch clock = Stopwatch.StartNew();
            Thread.Sleep(milliseconds);
            host.Engine.Invoke(() => after = host.Engine.CurrentMachine!.Cpu!.TotalCycles);
            return (after - before) / clock.Elapsed.TotalSeconds;
        }

        // How many different pixel values the frame holds, counted up to the limit.
        private static int CountColours(uint[] frame, int pixels, int limit)
        {
            HashSet<uint> seen = new HashSet<uint>();
            int n = Math.Min(pixels, frame.Length);
            for (int i = 0; i < n && seen.Count < limit; i++) seen.Add(frame[i]);
            return seen.Count;
        }

        // Events the tablet holds for the guest plus those it has handed over.
        private static long Seen(RetroCoreHost host, VirtioInput tablet)
        {
            long seen = 0;
            host.Engine.Invoke(() => seen = tablet.EventsWaiting + tablet.EventsDelivered);
            return seen;
        }
    }
}
