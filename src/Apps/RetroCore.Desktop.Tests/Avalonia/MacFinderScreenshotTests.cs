//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Paints each Macintosh through the real RetroCore display control and saves the picture.
    /// </summary>
    /// <remarks>
    /// <para><b>What this proves, and what it does not</b></para>
    /// It renders through <see cref="FrameSurfaceControl"/> — the actual Avalonia control that
    /// paints every machine in RetroCore — fed by the real EmulationEngine frame exchange, and
    /// saves the composited result to a PNG. The pixels come from the same code that produces
    /// what a person sees.
    ///
    /// <para>It does NOT drive the full MainWindow. That was tried first and produced black
    /// captures; a control run of the C64, which certainly works, came out just as black, and the
    /// visual tree then showed ZERO FrameSurfaceControls in it. Avalonia's headless platform does
    /// not realize the dock's document content, so the black rectangle was an empty dock rather
    /// than a machine failing to draw. Capturing the window would have been reporting on the dock
    /// and not on the machine.</para>
    ///
    /// <para>Headless renders through Skia here (UseHeadlessDrawing = false in
    /// AvaloniaTestAppBuilder), so the captured bitmap is really composited, not a stub.</para>
    ///
    /// <para><b>AND IT STILL DOES NOT WORK. Read this before trying again.</b> Even driving
    /// FrameSurfaceControl directly, every capture comes out black - the C64 control included,
    /// and the C64 draws in 2.3 seconds through the same engine in AvaloniaHostMachineBootTests.
    /// The surface pulls frames on a 60 Hz DispatcherTimer, and Avalonia's headless platform runs
    /// a controlled clock that Thread.Sleep does not advance, so that timer never fires and no
    /// frame is ever consumed. ForceRenderTimerTick drives compositing, not dispatcher timers.</para>
    ///
    /// <para>So this fixture CANNOT currently prove a machine draws. Anyone extending it must fix
    /// the clock first - and must keep a known-good control machine in the list, because a black
    /// capture from a working machine is the only thing that reveals the harness is lying.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class MacFinderScreenshotTests
    {
        /// <summary>Pumps the dispatcher and the headless render timer for a while.</summary>
        /// <param name="milliseconds">How long to pump.</param>
        private static void PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                // RunJobs alone is not enough: the headless platform runs no render timer of its
                // own, so without this the window never composites and the capture is blank.
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(16);
            }
        }

        /// <summary>
        /// Boots each machine and saves what the RetroCore display control paints for it.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Does NOT work: the headless clock never fires the surface's 60 Hz DispatcherTimer, so every capture is black - including the C64 control. Kept as the record of that.")]
        public void Screenshot_EachMac_ThroughTheRealDisplayControl()
        {
            // c64 and tdv2215 are CONTROLS. Both are known to draw, so if they come out blank the
            // harness is at fault and nothing here says anything about the Macs.
            string[] ids = { "c64", "tdv2215", "macclassic", "mac512", "mac128", "macse" };
            string outDir = TestContext.CurrentContext.WorkDirectory;

            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                RetroCoreHost.SuppressBackgroundServices = true;
                RetroCoreHost host = new RetroCoreHost();
                Window? window = null;

                try
                {
                    host.RunCommand("machine.start " + id);
                    MountConfiguredDisks(host, id);

                    FrameSurfaceControl surface = new FrameSurfaceControl();
                    surface.SetSource(host.Engine.Frames);

                    window = new Window
                    {
                        Width = 1024,
                        Height = 768,
                        Content = surface,
                    };
                    window.Show();
                    window.Measure(new global::Avalonia.Size(1024, 768));
                    window.Arrange(new global::Avalonia.Rect(0, 0, 1024, 768));
                    surface.StartRendering();

                    PumpFor(40000);

                    WriteableBitmap? frame = window.CaptureRenderedFrame();
                    if (frame == null)
                    {
                        TestContext.Out.WriteLine(id + ": CaptureRenderedFrame returned null.");
                        continue;
                    }

                    string path = System.IO.Path.Combine(outDir, "screen-" + id + ".png");
                    frame.Save(path);
                    TestContext.Out.WriteLine("SCREENSHOT " + id.PadRight(12) + " -> " + path);
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(id + " THREW " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    window?.Close();
                    host.Shutdown();
                    PumpFor(200);
                }
            }

            Assert.Pass("Screenshots written; look at them before believing anything.");
        }

        /// <summary>
        /// Mounts whatever the machine's own config.json declares, as the UI does on start.
        /// </summary>
        /// <param name="host">The running host.</param>
        /// <param name="machineId">Catalogue id.</param>
        private static void MountConfiguredDisks(RetroCoreHost host, string machineId)
        {
            string folder = machineId.StartsWith("mac", StringComparison.OrdinalIgnoreCase)
                ? "Macintosh"
                : machineId;

            string home = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(folder);
            string configPath = System.IO.Path.Combine(home, "config.json");
            if (!System.IO.File.Exists(configPath)) return;

            string json = System.IO.File.ReadAllText(configPath);
            using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("Storage", out System.Text.Json.JsonElement storage)) return;
            if (!storage.TryGetProperty("Disks", out System.Text.Json.JsonElement disks)) return;

            for (int d = 0; d < disks.GetArrayLength(); d++)
            {
                System.Text.Json.JsonElement entry = disks[d];
                string slot = entry.GetProperty("SlotId").GetString() ?? string.Empty;
                int unit = entry.GetProperty("Unit").GetInt32();
                string path = entry.GetProperty("Path").GetString() ?? string.Empty;
                bool readOnly = entry.GetProperty("ReadOnly").GetBoolean();
                if (!System.IO.File.Exists(path)) continue;

                bool ok = false;
                host.Engine.Invoke(() =>
                {
                    RetroCore.Abstractions.Storage.IStorageMountable? mountable =
                        host.Engine.CurrentMachine as RetroCore.Abstractions.Storage.IStorageMountable;
                    if (mountable != null) ok = mountable.MountFile(slot, unit, path, readOnly);
                });
                TestContext.Out.WriteLine("  mount " + slot + ":" + unit + " = " + ok + "  " + path);
            }
        }
    }
}
