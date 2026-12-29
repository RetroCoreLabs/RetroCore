//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;

using Avalonia.Headless.NUnit;
using Avalonia.Threading;


using RetroCore.Hosting.Abstractions;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The picture command keeps the picture's memory until the file is written, also while the garbage
    /// collector runs. When it did not, the program ended with a segmentation fault.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class HostScreenshotTests
    {
        /// <summary>
        /// Writes two pictures while another thread collects garbage without pause.
        /// </summary>
        [AvaloniaTest]
        public void Pictures_AreWritten_WhileGarbageIsCollected()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreHostScreenshot");
            MainWindow main = new MainWindow((string?)null);
            bool stop = false;
            Thread collector = new Thread(() =>
            {
                while (!Volatile.Read(ref stop))
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
            });
            string path = Path.Combine(Path.GetTempPath(), "retrocore-shot-" + Environment.ProcessId + ".png");
            try
            {
                main.Show();
                main.HostForTests.TryRunCommand("machine.create sun3", out _);
                Dispatcher.UIThread.RunJobs();
                IHostScreenshot shots = (IHostScreenshot)main.HostForTests.HostControl;
                collector.Start();
                for (int i = 0; i < 2; i++)
                {
                    shots.RequestCapture(path);
                    Dispatcher.UIThread.RunJobs();
                    Assert.That(shots.LastResult, Does.Contain(": saved "));
                }
            }
            finally
            {
                Volatile.Write(ref stop, true);
                if (collector.IsAlive) collector.Join();
                main.Close();
                Dispatcher.UIThread.RunJobs();
                File.Delete(path);
            }
        }
    }
}
