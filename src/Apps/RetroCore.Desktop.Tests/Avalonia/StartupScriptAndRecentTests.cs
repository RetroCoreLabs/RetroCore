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
using RetroCore.Desktop.Hosting.Config;
using NUnit.Framework;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// What the window app does at launch with <c>--machine</c> and <c>--script</c> (Ronny,
    /// 2026-12-04): the script runs, with or without a machine; the settings commands work in its
    /// console; and a machine started with <c>--machine</c> goes on the Recent list. Each test
    /// works in its own temporary RetroCore home.
    /// </summary>
    [TestFixture]
    public class StartupScriptAndRecentTests
    {
        // Keep the machine assembly loaded so the catalogue scan finds s370-generic.
        private static readonly Type _pin = typeof(System370Machine);

        [AvaloniaTest]
        public void AMachineFromTheCommandLine_RunsTheScript_AndGoesOnTheRecentList()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("startup-script-machine");
            string script = Path.Combine(temp.Path, "start.cli");
            File.WriteAllText(script, "settings.favourite zx48" + Environment.NewLine);
            MainWindow window = new MainWindow("s370-generic", script);
            try
            {
                window.Show();
                Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine != null, 10000), Is.True, "--machine attaches the machine");

                RetroCoreConfigService saved = new RetroCoreConfigService();
                Assert.That(saved.GetRecentMachines(), Does.Contain("s370-generic"), "a --machine start is on the Recent list");
                Assert.That(saved.Global.LastMachineId, Is.EqualTo("s370-generic"));
                Assert.That(saved.IsFavouriteMachine("zx48"), Is.True, "the script ran, and settings.favourite works in the window app");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void AScriptWithoutAMachine_RunsOnceStartUpIsDone()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("startup-script-nomachine");
            string script = Path.Combine(temp.Path, "start.cli");
            File.WriteAllText(script, "settings.favourite c64" + Environment.NewLine);
            MainWindow window = new MainWindow(null, script);
            try
            {
                window.Show();
                PumpUntil(() => false, 200);

                Assert.That(new RetroCoreConfigService().IsFavouriteMachine("c64"), Is.True, "the script ran");
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.Null, "nothing started by itself");
            }
            finally
            {
                window.Close();
            }
        }

        private static bool PumpUntil(Func<bool> condition, int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                if (condition()) return true;
                Thread.Sleep(20);
            }

            Dispatcher.UIThread.RunJobs();
            return condition();
        }
    }
}
