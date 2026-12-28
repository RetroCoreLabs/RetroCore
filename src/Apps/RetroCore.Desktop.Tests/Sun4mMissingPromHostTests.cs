//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Threading;
using NUnit.Framework;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.Tests.Avalonia;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// A Sun-4m started in the program without its boot PROM: the screen says which file is missing.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class Sun4mMissingPromHostTests
    {
        private const int BudgetMilliseconds = 20000;

        [TestCase("sun4m-classic", "classic.bin")]
        [TestCase("sun4m-lx", "lx.bin")]
        [TestCase("sun4m-ss4", "ss4.bin")]
        [TestCase("sun4m", "openbios-sparc32")]
        public void MachineStart_WithoutItsProm_ShowsWhichFileIsMissing(string machineId, string file)
        {
            // An empty data folder, so a PROM on this computer changes nothing.
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("sun4m-missing-prom");
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                host.RunCommand("machine.start " + machineId);
                Stopwatch clock = Stopwatch.StartNew();
                while (!host.Engine.HasNotice && clock.ElapsedMilliseconds < BudgetMilliseconds)
                {
                    Thread.Sleep(20);
                }

                Assert.That(host.Engine.HasNotice, Is.True, machineId + " shows no notice");
                Assert.That(host.Engine.NoticeText, Does.Contain(file));
            }
            finally
            {
                host.Shutdown();
            }
        }
    }
}
