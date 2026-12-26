//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Session;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The memory limit in the window app's host: at the limit the running machine is paused by
    /// the engine with a notice on the screen, and Continue carries on.
    /// </summary>
    /// <remarks>
    /// The limit is set to 1 MB, below what any process uses, so nothing has to be filled.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class MemoryLimitHostTests
    {
        [Test]
        public void AtTheLimit_TheMachineIsPausedWithANotice_AndContinueCarriesOn()
        {
            bool old = RetroCoreHost.SuppressBackgroundServices;
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                // The Dragon 32 holds no ROM bytes of its own, and the host does not run a machine
                // with a required ROM missing: say plainly which file is missing.
                RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Dragon.Dragon32Machine));
                host.BootMachine("dragon32");
                Assert.That(host.Engine.CurrentMachine, Is.Not.Null, "a machine to pause");
                Assert.That(host.Engine.AutoRun, Is.True);
                string? error = null;
                host.Output.LineEmitted += (line, isError) => { if (isError) error = line; };

                MemoryLimitGuard guard = host.MemoryGuard!;
                guard.Monitor.LimitMegabytes = 1;
                guard.Monitor.Check();

                Assert.That(host.Engine.AutoRun, Is.False, "paused");
                Assert.That(host.Engine.CurrentMachine, Is.Not.Null, "nothing lost");
                Assert.That(host.Engine.NoticeText, Does.Contain(MemoryLimitGuard.PauseTitle).And.Contain("Limit: 1 MB"));
                Assert.That(error, Does.Contain("memory limit"), "in the status bar and console");

                guard.Monitor.LimitMegabytes = 1024 * 1024;
                host.Continue();
                guard.Monitor.Check();
                Assert.That(host.Engine.AutoRun, Is.True);
                Assert.That(host.Engine.HasNotice && host.Engine.NoticeText.Contains(MemoryLimitGuard.PauseTitle), Is.False);
            }
            finally
            {
                host.Shutdown();
                RetroCoreHost.SuppressBackgroundServices = old;
            }
        }
    }
}
