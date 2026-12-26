//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The <c>host.*</c> commands must run the REAL Avalonia implementation, not the degraded stub.
    ///
    /// <para>The shared <c>HostDebugCommandModule</c> has a parameterless constructor for hosts that
    /// provide none of the three services, and <c>ActivateModuleInstance</c> prefers a parameterless
    /// constructor unconditionally. So "the commands are registered" proves nothing on its own — the
    /// degraded form registers just as happily and answers "not supported here" to everything. These
    /// tests check the ANSWERS.</para>
    /// </summary>
    [TestFixture]
    public sealed class HostControlCommandTests
    {
        /// <summary>Run a command and return the lines it emitted.</summary>
        /// <param name="host">Host to run against.</param>
        /// <param name="commandLine">Command to run.</param>
        /// <returns>Emitted output lines.</returns>
        private static List<string> Run(RetroCoreHost host, string commandLine)
        {
            List<string> lines = new List<string>();
            void Capture(string line, bool isError) => lines.Add(line);
            host.Output.LineEmitted += Capture;
            try
            {
                host.RunCommand(commandLine);
            }
            finally
            {
                host.Output.LineEmitted -= Capture;
            }
            return lines;
        }

        [Test]
        public void KeyInjection_IsSupported_NotTheDegradedStub()
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                string all = string.Join(" ", Run(host, "host.key A"));

                Assert.That(all, Does.Not.Contain("does not support host-level key injection"),
                    "host.key fell through to the degraded module, so IHostKeyInjector never resolved.");
                Assert.That(all, Does.Contain("pressed"),
                    "host.key should report the key it injected. Got: " + all);
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        public void UnknownKeyName_IsRejectedClearly()
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                string all = string.Join(" ", Run(host, "host.key NotARealKey"));

                Assert.That(all, Does.Contain("Unknown host key name"),
                    "An unresolvable key name must say so rather than silently doing nothing.");
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        public void OverlayStatus_ReportsRealState_NotUnavailable()
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                string all = string.Join(" ", Run(host, "host.overlay.status"));

                Assert.That(all, Does.Not.Contain("has no command overlay"),
                    "host.overlay.status fell through to the degraded module.");
                Assert.That(all, Does.Contain("host.overlay:"),
                    "The status line should describe the overlay state. Got: " + all);
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        public void Screenshot_IsSupported_NotTheDegradedStub()
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                string all = string.Join(" ", Run(host, "host.screenshot.status"));

                Assert.That(all, Does.Not.Contain("does not support window capture"),
                    "host.screenshot fell through to the degraded module, so IHostScreenshot never resolved.");
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        public void TypeText_ReportsHowManyKeystrokesItInjected()
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                string all = string.Join(" ", Run(host, "host.type HELLO"));

                Assert.That(all, Does.Not.Contain("does not support host-level key injection"));
                Assert.That(all, Does.Contain("5"),
                    "host.type HELLO should report five injected keystrokes. Got: " + all);
            }
            finally
            {
                host.Shutdown();
            }
        }
    }
}
