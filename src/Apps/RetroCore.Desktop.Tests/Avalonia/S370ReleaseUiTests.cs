//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using RetroCore.CPU.S370;
using RetroCore.Machines.S370;
using RetroCore.TestHelpers;
using RetroIO.Storage.Ckd;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The top layer of the release tests (machine alone: S370ReleaseTests; session:
    /// SessionReleaseTests): windows opened and closed, machines stopped and started in an open
    /// window, and the disk images of a machine whose window is closed. Also that every S/370 log
    /// part and every machine problem is visible in the log window.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class S370ReleaseUiTests
    {
        /// <summary>The machine.</summary>
        private const string MachineId = "s370-generic";

        /// <summary>Open the log window, the panel window and the machine, close the main window, three times: all released.</summary>
        [AvaloniaTest]
        public void A_closed_main_window_releases_its_machine_and_windows()
        {
            int handlers = ReleaseCheck.LoggerHandlers();
            ReleaseCheck check = new ReleaseCheck();
            for (int i = 0; i < 3; i++) WindowRound(check, i);

            // RetroServer's tests measured that Avalonia's headless platform keeps the LAST window
            // closed alive, whatever is in it, and closed an empty window last for that. Not needed
            // here: measured 2026-12-03 with RetroFrame 0.1.0-local.20261203064449, all three main
            // windows, the last one too, are released without it. If this goes red on the last
            // round only, that is the place to look first.
            S370UiSession.PumpUntil(check.AllReleased, 5000);
            Assert.That(ReleaseCheck.LoggerHandlers(), Is.EqualTo(handlers), "logger handlers");
            check.AssertReleased();
        }

        /// <summary>Stop and start the machine three times in one open window: the old machines are released.</summary>
        [AvaloniaTest]
        public void Machines_stopped_in_an_open_window_are_released()
        {
            S370UiSession.Run(MachineId, nameof(Machines_stopped_in_an_open_window_are_released), ui =>
            {
                ui.WaitForMachine();
                ReleaseCheck check = new ReleaseCheck();
                for (int i = 0; i < 3; i++) RestartRound(check, ui, i);
                S370UiSession.PumpUntil(check.AllReleased, 5000);
                check.AssertReleased();
            });
        }

        /// <summary>The log window opened and closed three times in one open window is released.</summary>
        [AvaloniaTest]
        public void A_closed_log_window_is_released()
        {
            S370UiSession.Run(MachineId, nameof(A_closed_log_window_is_released), ui =>
            {
                ui.WaitForMachine();
                ReleaseCheck check = new ReleaseCheck();
                for (int i = 0; i < 3; i++) LogRound(check, ui, i);
                S370UiSession.PumpUntil(check.AllReleased, 5000);
                check.AssertReleased();
            });
        }

        /// <summary>
        /// Closing the window disposes the machine: its compressed disk image is closed, whole and
        /// free for the next start. Before, page00.248 and spool0.249 of a running MVS kept stale
        /// headers (2026-12-02).
        /// </summary>
        [AvaloniaTest]
        public void Closing_the_window_closes_the_disk_images()
        {
            string folder = Path.Combine(Path.GetTempPath(), "s370-close-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "work.ckd");
            try
            {
                using (CkdImage made = CkdImage.Create(path, CkdDeviceTable.FindByName("3350"), CkdImageFormat.Compressed, 2, CkdCompression.Zlib, "TEST"))
                {
                }

                S370MachineBase? machine = null;
                S370UiSession.Run(MachineId, nameof(Closing_the_window_closes_the_disk_images), ui =>
                {
                    ui.WaitForMachine();
                    machine = ui.Machine;
                    ui.Window.HostForTests.Engine.Invoke(() =>
                    {
                        ui.Machine.ConfigureFromArgs(new[] { "--device1=3350:190:" + path });
                        LoadWriteProgram(ui.Machine);
                        ui.Machine.PressStartKey();
                    });
                    Assert.That(S370UiSession.PumpUntil(() => ui.Machine.S370.Registers.WaitState, 10000), Is.True, "the write program reached its wait PSW");
                    Assert.That(() => new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(), Throws.InstanceOf<IOException>(), "precondition: the running machine holds the image");
                });

                using (FileStream whole = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.That(whole.Length, Is.GreaterThan(0), "the closed window holds the image no more");
                }

                using CkdImage again = CkdImage.Open(path);
                CkdTrackReaderProbe(again);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// A line of every S/370 log part, and every kind of machine problem, is in the log window:
        /// the common log is the only log.
        /// </summary>
        [AvaloniaTest]
        public void Every_log_part_and_every_problem_is_in_the_log_window()
        {
            S370UiSession.Run(MachineId, nameof(Every_log_part_and_every_problem_is_in_the_log_window), ui =>
            {
                ui.WaitForMachine();
                ui.ViewModel.OpenLogCommand.Execute(null);
                LogWindow? log = null;
                Assert.That(S370UiSession.PumpUntil(() => (log = ui.Owned<LogWindow>()) != null && log.IsVisible, 5000), Is.True, "the log window opens");
                Hosting.RetroCoreHost host = ui.Window.HostForTests;
                List<string> expected = new List<string>();
                try
                {
                    for (int bit = 0; 1u << bit <= (uint)S370LogCategory.Ctc; bit++)
                    {
                        S370LogCategory part = (S370LogCategory)(1u << bit);
                        host.Engine.Invoke(() =>
                        {
                            S370Log.Set(part, true);
                            Assert.That(S370Log.IsOn(part), Is.True, part + " writes now");
                            S370Log.Write(part, "line of part " + part);
                            S370Log.Set(part, false);
                        });
                        expected.Add("line of part " + part);
                    }

                    ui.Machine.PostProblem("posted problem of the test");
                    expected.Add("posted problem of the test");
                    host.Engine.Invoke(() =>
                    {
                        ui.Machine.ApplyPostedProblems();
                        ui.Machine.ConfigureFromArgs(new[] { "--ipl-device=777" });
                        ui.Machine.PressLoadKey();
                        host.RunCommand("machine.switch " + MachineId + " --args \"--device9=nosuchtype:190\"");
                    });
                    expected.Add("load did not complete: The IPL device");
                    expected.Add("ConfigureFromArgs failed: ");
                    string text = string.Empty;
                    string missing = string.Empty;
                    S370UiSession.PumpUntil(() =>
                    {
                        // The rows' data: the list draws only the rows in view.
                        text = RowText(log!);
                        missing = string.Empty;
                        for (int i = 0; i < expected.Count; i++)
                        {
                            if (!text.Contains(expected[i], StringComparison.Ordinal)) missing += expected[i] + "; ";
                        }

                        return missing.Length == 0;
                    }, 10000);
                    Assert.That(missing, Is.Empty, "not in the log window, which shows:\n" + text);
                }
                finally
                {
                    S370Log.Set(S370LogCategory.All, false);
                }
            });
        }

        /// <summary>One open and close of the main window with its machine, log window and panel.</summary>
        /// <param name="check">Remembers the objects.</param>
        /// <param name="round">The round.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WindowRound(ReleaseCheck check, int round)
        {
            string name = "round " + round + " ";
            S370UiSession.Run(MachineId, nameof(A_closed_main_window_releases_its_machine_and_windows), ui =>
            {
                ui.WaitForMachine();
                ui.ViewModel.OpenLogCommand.Execute(null);
                S370UiSession.PumpUntil(() => ui.Owned<LogWindow>() != null && ui.ConsoleTab() != null, 5000);
                check.Add(name + "log window", ui.Owned<LogWindow>());
                check.Add(name + "console tab", ui.ConsoleTab());
                check.AddMachine(name + "s370", ui.Machine);
                check.Add(name + "storage", ui.Machine.MainStorage);
                check.Add(name + "engine", ui.Window.HostForTests.Engine);
                check.Add(name + "host", ui.Window.HostForTests);
                check.Add(name + "view model", ui.ViewModel);
                check.Add(name + "display panel", ui.ViewModel.DisplayPanel);
                check.Add(name + "drawn panel", ui.ViewModel.DisplayPanel.Panel);
                check.Add(name + "main window", ui.Window);
            });
        }

        /// <summary>Stop the machine and start a new one in the open window.</summary>
        /// <param name="check">Remembers the old machine.</param>
        /// <param name="ui">The window.</param>
        /// <param name="round">The round.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RestartRound(ReleaseCheck check, S370UiSession ui, int round)
        {
            check.AddMachine("round " + round, ui.Machine);
            check.Add("round " + round + " storage", ui.Machine.MainStorage);
            WeakReference old = new WeakReference(ui.Machine);
            ui.Window.HostForTests.RunCommand("machine.stop");
            ui.Window.HostForTests.RunCommand("machine.start " + MachineId);
            Assert.That(S370UiSession.PumpUntil(() => IsNewMachine(ui, old), 10000), Is.True, "a new machine runs");
        }

        /// <summary>Whether the window's machine is another one than an old one.</summary>
        /// <param name="ui">The window.</param>
        /// <param name="old">The old machine.</param>
        /// <returns>True when it is.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsNewMachine(S370UiSession ui, WeakReference old)
        {
            object? now = ui.Window.HostForTests.Engine.CurrentMachine;
            return now is S370MachineBase && !ReferenceEquals(now, old.Target);
        }

        /// <summary>Open and close the log window.</summary>
        /// <param name="check">Remembers it.</param>
        /// <param name="ui">The window.</param>
        /// <param name="round">The round.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LogRound(ReleaseCheck check, S370UiSession ui, int round)
        {
            ui.ViewModel.OpenLogCommand.Execute(null);
            LogWindow? log = null;
            Assert.That(S370UiSession.PumpUntil(() => (log = ui.Owned<LogWindow>()) != null && log.IsVisible, 5000), Is.True, "the log window opens");
            check.Add("round " + round + " log window", log);
            log!.Close();
        }

        /// <summary>Every row of the log window's list as text.</summary>
        /// <param name="log">The window.</param>
        /// <returns>The lines.</returns>
        private static string RowText(LogWindow log)
        {
            System.Collections.IList rows = (System.Collections.IList)LogWindowTests.FindList(log)!.ItemsSource!;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < rows.Count; i++) sb.AppendLine((string)rows[i]!.GetType().GetProperty("FullText")!.GetValue(rows[i])!);
            return sb.ToString();
        }

        /// <summary>
        /// Put a program at 0x200 that formats record 1 of cylinder 0 head 1 of device 190 (SEEK,
        /// SEARCH ID EQUAL R0, TIC, WRITE COUNT KEY AND DATA; GA26-1638 3350 commands) and waits.
        /// </summary>
        /// <param name="m">The machine.</param>
        private static void LoadWriteProgram(S370MachineBase m)
        {
            byte[] s = m.MainStorage;
            byte[] code =
            {
                0x9C, 0x00, 0x01, 0x90,     // SIO  X'190'
                0x47, 0x70, 0x02, 0x00,     // BC   7,X'200'   until it is started
                0x9D, 0x00, 0x01, 0x90,     // TIO  X'190'
                0x47, 0x20, 0x02, 0x08,     // BC   2,X'208'   while busy
                0x82, 0x00, 0x02, 0x20,     // LPSW X'220'
            };
            code.CopyTo(s, 0x200);
            byte[] wait = { 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x0A, 0xBC };
            wait.CopyTo(s, 0x220);
            byte[] ccws =
            {
                0x07, 0x00, 0x03, 0x00, 0x40, 0x00, 0x00, 0x06,     // SEEK
                0x31, 0x00, 0x03, 0x02, 0x40, 0x00, 0x00, 0x05,     // SEARCH ID EQUAL
                0x08, 0x00, 0x04, 0x08, 0x00, 0x00, 0x00, 0x00,     // TIC
                0x1D, 0x00, 0x03, 0x10, 0x20, 0x00, 0x00, 0x58,     // WRITE CKD, 8 + 80 bytes
            };
            ccws.CopyTo(s, 0x400);
            s[0x4A] = 0x04;                                         // CAW: CCW at 0x400
            byte[] seek = { 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00 };
            seek.CopyTo(s, 0x300);
            byte[] count = { 0x00, 0x00, 0x00, 0x01, 0x01, 0x00, 0x00, 0x50 };
            count.CopyTo(s, 0x310);
            for (int i = 0; i < 80; i++) s[0x318 + i] = 0xC5;
            m.S370.Registers.PC = 0x200;
        }

        /// <summary>The written record is on the reopened image.</summary>
        /// <param name="image">The image.</param>
        private static void CkdTrackReaderProbe(CkdImage image)
        {
            byte[] track = image.ReadTrack(0, 1);
            int found = 0;
            for (int i = 0; i < track.Length; i++)
            {
                if (track[i] == 0xC5) found++;
            }

            Assert.That(found, Is.EqualTo(80), "the 80 bytes the program wrote");
        }
    }
}
