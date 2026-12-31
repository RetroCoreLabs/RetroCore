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
    /// The shared <c>audio.*</c> commands in the desktop app: they are there, they get the app's
    /// SDL3 recording devices (not the "cannot record" answer), and nothing is opened by
    /// default. No device is listed or opened here.
    /// </summary>
    [TestFixture]
    public sealed class HostAudioCommandTests
    {
        [Test]
        public void AudioCommands_AreThere_WithTheSdlInputs_AndNothingOpen()
        {
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                Assert.That(host.HostAudio.AudioInputs, Is.InstanceOf<RetroCore.UI.Sdl3.Sdl3AudioInputs>());
                Assert.That(host.HostAudio.OpenMidiDevice, Is.Null);
                Assert.That(host.HostAudio.OpenInputDevice, Is.Null);

                List<string> lines = new List<string>();
                void Capture(string line, bool isError) => lines.Add(line);
                host.Output.LineEmitted += Capture;
                try
                {
                    host.RunCommand("audio.input");
                    host.RunCommand("audio.midi.out");
                }
                finally
                {
                    host.Output.LineEmitted -= Capture;
                }
                string all = string.Join(" | ", lines);
                Assert.That(all, Does.Contain("Sound input: none."));
                Assert.That(all, Does.Contain("MIDI out: none."));
            }
            finally
            {
                host.Shutdown();
            }
        }
    }
}
