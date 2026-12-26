//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Machines.S370;
using RetroCore.TestHelpers;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The middle layer of the release tests: the host's command stack and session live on while
    /// machines are attached and detached. Every detached machine is released.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class SessionReleaseTests
    {
        /// <summary>
        /// Five attach and detach rounds on one session: every machine is released and the static
        /// logger has as many handlers as before.
        /// </summary>
        [Test]
        public void Machines_detached_from_a_session_are_released()
        {
            MachineSession session = new MachineSession(factory: _ => new System370Machine());
            CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = new HostCommandRunnerTests.TestSink(),
                Prompter = new HostCommandRunnerTests.TestPrompter(),
                Session = session,
            });
            int handlers = ReleaseCheck.LoggerHandlers();
            ReleaseCheck check = new ReleaseCheck();
            for (int i = 0; i < 5; i++) Round(check, session, i);
            check.AssertReleased();
            Assert.That(ReleaseCheck.LoggerHandlers(), Is.EqualTo(handlers), "logger handlers");
            System.GC.KeepAlive(boot);
        }

        /// <summary>Attach a machine, run it, detach it.</summary>
        /// <param name="check">Remembers the machine.</param>
        /// <param name="session">The session.</param>
        /// <param name="round">The round.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Round(ReleaseCheck check, MachineSession session, int round)
        {
            session.Attach(new MachineCatalogueEntry
            {
                Id = "s370-test",
                DisplayName = "S/370 for the release test",
                AssemblyPath = "test.dll",
                MachineTypeFullName = typeof(System370Machine).FullName!,
            });
            S370MachineBase m = (S370MachineBase)session.Current!;
            m.PressStartKey();
            m.Run(10_000);
            check.AddMachine("round " + round, m);
            check.Add("round " + round + " storage", m.MainStorage);
            session.Detach();
        }
    }
}
