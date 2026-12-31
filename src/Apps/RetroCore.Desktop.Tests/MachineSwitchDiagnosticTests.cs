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
    /// Regression tests for switching to a lazy-decode display machine (Atari ST). These lock in the
    /// fix for the bug where switching from Apple II to the Atari ST left the previous machine on
    /// screen: <c>DisplayChipBase.GetDisplayBufferSpan()</c> read the base buffer field directly and
    /// returned an empty span for a chip that lazily decodes pixels in an overridden
    /// <c>GetDisplayBuffer()</c>, so the threaded engine published nothing.
    /// </summary>
    [TestFixture]
    public sealed class MachineSwitchDiagnosticTests
    {
        // Every host a test makes. A host runs its machine on its own thread until Shutdown, so a
        // host left running keeps a machine going for the rest of the test run: on 2026-11-23 the
        // ten machines this kind of test left behind starved the Sun-4c start-up tests that ran
        // after them (no instructions in 10 s, the SS1+ PROM stuck at its keyboard reset).
        private readonly System.Collections.Generic.List<RetroCoreHost> _hosts = new System.Collections.Generic.List<RetroCoreHost>();

        /// <summary>Shuts down every host the test made.</summary>
        [TearDown]
        public void ShutDownTheHosts()
        {
            for (int i = 0; i < _hosts.Count; i++)
            {
                _hosts[i].Shutdown();
            }
            _hosts.Clear();
        }

        // Makes a host and remembers it, so the teardown shuts it down.
        private RetroCoreHost NewTrackedHost()
        {
            RetroCoreHost host = new RetroCoreHost();
            _hosts.Add(host);
            return host;
        }

        /// <summary>
        /// The Atari ST Shifter decodes pixels lazily; its span must match its array, never be empty.
        /// </summary>
        [Test]
        public void AtariST_DisplayBufferSpan_MatchesArray()
        {
            RetroCore.Machines.AtariST.AtariSTMachine machine =
                new RetroCore.Machines.AtariST.AtariSTMachine();
            machine.Reset();
            machine.Run(120000);

            RetroCore.Machines.Base.IGraphicsMachine g = machine;
            uint[]? array = g.Display.GetDisplayBuffer();
            int spanLength = g.Display.GetDisplayBufferSpan().Length;

            Assert.That(array, Is.Not.Null, "lazy decode produced no buffer");
            Assert.That(spanLength, Is.GreaterThan(0), "span path returned an empty buffer");
            Assert.That(spanLength, Is.EqualTo(array!.Length), "span and array buffers disagree");
        }

        /// <summary>
        /// Switching from Apple II to the Atari ST attaches the new machine and it publishes frames.
        /// </summary>
        [Test]
        public void Switch_AppleII_To_AtariST_PublishesFrames()
        {
            RetroCoreHost host = NewTrackedHost();
            List<string> errors = new List<string>();
            host.Output.LineEmitted += (line, isError) =>
            {
                if (isError)
                {
                    errors.Add(line);
                }
            };

            Assert.That(host.BootMachine("appleiiplus"), Is.True, "Apple II failed to start");
            Assert.That(host.BootMachine("atarist"), Is.True, "switch to Atari ST failed");
            Assert.That(host.Engine.CurrentMachine, Is.InstanceOf<RetroCore.Machines.AtariST.AtariSTMachine>());

            // Drain any leftover Apple II frame, then let the engine thread run the Atari ST.
            host.Engine.Frames.TryConsume(out _, out _, out _);

            bool published = false;
            int width = 0;
            int height = 0;
            for (int attempt = 0; attempt < 20 && !published; attempt++)
            {
                System.Threading.Thread.Sleep(100);
                published = host.Engine.Frames.TryConsume(out uint[]? buffer, out width, out height) && buffer != null;
            }

            Assert.That(published, Is.True, "Atari ST published no frame after switch");
            Assert.That(width, Is.GreaterThan(0));
            Assert.That(height, Is.GreaterThan(0));
            Assert.That(errors, Is.Empty, "switch reported errors: " + string.Join(" | ", errors));
        }
    }
}
