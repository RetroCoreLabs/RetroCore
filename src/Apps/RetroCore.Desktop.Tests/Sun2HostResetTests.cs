//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using RetroCore.Machines.Sun2;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The app's Power cycle and Reset buttons on the Sun-2/120, driven through the same host
    /// calls the buttons make (<see cref="RetroCoreHost.HardReset"/> and
    /// <see cref="RetroCoreHost.SoftReset"/>) while the engine runs the machine on its own thread.
    /// </summary>
    /// <remarks>
    /// Judged on what the PROM does, not on a pixel count: it has left boot state (it only does
    /// that once POST passes, or once its warm-reset path has re-entered) and has painted the
    /// frame buffer. A power cycle clears the frame buffer, so new content is the banner. A reset
    /// keeps RAM and the frame buffer, and the PROM's own warm-reset path prints
    /// "Watchdog reset!" and its prompt below what is already there.
    /// </remarks>
    [TestFixture]
    public class Sun2HostResetTests
    {
        /// <summary>Wall-clock budget for POST plus the banner; POST is about 21 million instructions.</summary>
        private const int BannerBudgetMilliseconds = 120_000;

        /// <summary>Frame-buffer bytes that must be non-zero for a painted banner (the logo alone is more).</summary>
        private const int MinPaintedBytes = 2000;

        /// <summary>New frame-buffer bytes the warm-reset message and prompt add.</summary>
        private const int MinNewBytesAfterReset = 100;

        [Test]
        public void Sun2_PowerCycleFromTheHost_ReachesTheBannerAgain()
        {
            using HostRun run = HostRun.StartToBanner();

            run.Host.HardReset();
            Assert.That(run.ReadBootState(), Is.True, "Power cycle must put the machine back in boot state.");

            Assert.That(run.WaitFor(MinPaintedBytes), Is.True,
                "Power cycle from the host must restart the PROM and paint its banner again.");
        }

        [Test]
        public void Sun2_ResetFromTheHost_PromReentersItsMonitor()
        {
            using HostRun run = HostRun.StartToBanner();
            int bannerBytes = run.ReadPaintedBytes();

            run.Host.SoftReset();
            Assert.That(run.ReadBootState(), Is.True, "Reset must put the machine back in boot state.");

            Assert.That(run.WaitFor(bannerBytes + MinNewBytesAfterReset), Is.True,
                "Reset from the host must bring the PROM back to its monitor, which prints its "
                + "watchdog-reset message and prompt below the banner.");
        }

        /// <summary>The host with a Sun-2/120 started and booted to its banner.</summary>
        private sealed class HostRun : IDisposable
        {
            /// <summary>The host the buttons talk to.</summary>
            public readonly RetroCoreHost Host;

            private readonly Sun2Machine _machine;

            private HostRun(RetroCoreHost host, Sun2Machine machine)
            {
                Host = host;
                _machine = machine;
            }

            /// <summary>Start the machine through the host and wait for the first banner.</summary>
            /// <returns>The running host.</returns>
            public static HostRun StartToBanner()
            {
                string prom = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "RetroCore", "Machines", "Sun2", "ROMs", Sun2Machine.MultibusPromFilename);
                if (!File.Exists(prom))
                {
                    Assert.Ignore("The Sun-2/120 boot PROM is not installed for the app on this computer ("
                        + Sun2Machine.MultibusPromFilename + " under Documents/RetroCore/Machines/Sun2/ROMs).");
                }

                RetroCoreHost.SuppressBackgroundServices = true;
                RetroCoreHost host = new RetroCoreHost();
                host.RunCommand("machine.start sun2");
                Sun2Machine? machine = host.Engine.CurrentMachine as Sun2Machine;
                if (machine == null)
                {
                    host.Shutdown();
                    Assert.Fail("machine.start sun2 must attach a Sun2Machine");
                }

                HostRun run = new HostRun(host, machine!);
                if (!run.WaitFor(MinPaintedBytes))
                {
                    run.Dispose();
                    Assert.Fail("The PROM must reach its banner after machine.start, or the test proves nothing.");
                }

                return run;
            }

            /// <summary>Read the boot-state bit under the engine lock.</summary>
            /// <returns>True while the machine is in boot state.</returns>
            public bool ReadBootState()
            {
                bool bootState = false;
                Host.Engine.TryInvoke(() => bootState = _machine.SystemEnable.BootState, 1000);
                return bootState;
            }

            /// <summary>Count non-zero frame-buffer bytes under the engine lock.</summary>
            /// <returns>The count.</returns>
            public int ReadPaintedBytes()
            {
                int painted = -1;
                Host.Engine.TryInvoke(() => painted = _machine.BwTwo.CountNonZeroVramBytes(), 1000);
                return painted;
            }

            /// <summary>Wait until the PROM is out of boot state with at least <paramref name="minPainted"/> painted bytes.</summary>
            /// <param name="minPainted">Frame-buffer bytes required.</param>
            /// <returns>True when seen within the budget.</returns>
            public bool WaitFor(int minPainted)
            {
                Stopwatch clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < BannerBudgetMilliseconds)
                {
                    bool booted = false;
                    int painted = 0;
                    Host.Engine.TryInvoke(() =>
                    {
                        booted = !_machine.SystemEnable.BootState;
                        painted = _machine.BwTwo.CountNonZeroVramBytes();
                    }, 1000);

                    if (booted && painted >= minPainted) return true;
                    Thread.Sleep(100);
                }

                return false;
            }

            /// <inheritdoc/>
            public void Dispose()
            {
                Host.Shutdown();
            }
        }
    }
}
