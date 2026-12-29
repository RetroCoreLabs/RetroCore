//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;

namespace RetroCore.Hosting.Machines.Audio
{
    /// <summary>
    /// <c>audio.*</c>: the host sound devices behind the running machine's MIDI port and sound
    /// input. The same commands in both hosts; each host supplies only its devices.
    /// </summary>
    /// <remarks>
    /// Put <c>audio.midi.out &lt;device&gt;</c> and <c>audio.input &lt;device&gt;</c> in the
    /// machine's startup script to have them at every start; the desktop app's settings window
    /// writes those lines (Ports page, Sound section). With no line nothing is opened.
    /// </remarks>
    [CommandModule(Name = "audio", Category = CommandCategories.ScreenAndSound, Description = "Host sound devices for the machine's MIDI port and sound input (microphone). Nothing is opened unless chosen.")]
    public sealed class AudioCommandModule
    {
        // ── Fields ──

        private readonly HostAudioPorts _ports;

        // ── Constructors ──

        /// <summary>
        /// Builds the module over the host's connector.
        /// </summary>
        /// <param name="ports">The connector between the machine's ports and the host's devices.</param>
        public AudioCommandModule(HostAudioPorts ports)
        {
            _ports = ports ?? throw new ArgumentNullException(nameof(ports));
        }

        // ── Public methods ──

        /// <summary>Lists the host's MIDI output devices.</summary>
        /// <param name="ctx">Context.</param>
        [Command("audio.midi.list", Description = "List this computer's MIDI output devices, the one chosen, and the machine's MIDI ports.")]
        public void MidiList(ICommandContext ctx)
        {
            string? why = _ports.MidiOutputs.Unavailable;
            if (why != null)
            {
                ctx.Output.WriteLine(why);
                return;
            }
            IReadOnlyList<string> names = _ports.MidiOutputs.DeviceNames();
            WriteDevices(ctx, names, _ports.MidiOutChoice, "No MIDI output devices on this computer.");
            ctx.Output.WriteLine(DescribeMidi());
        }

        /// <summary>Shows or chooses the MIDI output device.</summary>
        /// <param name="device">The device's name, or none.</param>
        /// <param name="ctx">Context.</param>
        [Command("audio.midi.out", Description = "Send the machine's MIDI OUT to a host MIDI device. Usage: audio.midi.out <device name from audio.midi.list> | none. No argument shows the choice. Windows only.")]
        public void MidiOut(
            [Arg(Name = "device", Description = "The device's name as audio.midi.list shows it, or none.", Required = false, Rest = true)] string device,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(device))
            {
                ctx.Output.WriteLine(DescribeMidi());
                return;
            }
            if (!_ports.SetMidiOut(device, out string? problem))
            {
                ctx.Output.WriteError(problem ?? "The MIDI output device could not be chosen.");
                return;
            }
            ctx.Output.WriteLine(DescribeMidi());
        }

        /// <summary>Lists the host's recording devices.</summary>
        /// <param name="ctx">Context.</param>
        [Command("audio.input.list", Description = "List this computer's recording devices (microphones, line inputs), the one chosen, and the machine's sound inputs.")]
        public void InputList(ICommandContext ctx)
        {
            if (_ports.AudioInputs == null)
            {
                ctx.Output.WriteLine("This program cannot record sound.");
                return;
            }
            string? why = _ports.AudioInputs.Unavailable;
            if (why != null)
            {
                ctx.Output.WriteLine(why);
                return;
            }
            IReadOnlyList<string> names = _ports.AudioInputs.DeviceNames();
            WriteDevices(ctx, names, _ports.InputChoice, "No recording devices on this computer.");
            ctx.Output.WriteLine(DescribeInput());
        }

        /// <summary>Shows or chooses the recording device.</summary>
        /// <param name="device">The device's name, or none.</param>
        /// <param name="ctx">Context.</param>
        [Command("audio.input", Description = "Feed the machine's sound input (microphone) from a host recording device. Usage: audio.input <device name from audio.input.list> | none. No argument shows the choice. Default none: nothing is recorded.")]
        public void Input(
            [Arg(Name = "device", Description = "The device's name as audio.input.list shows it, or none.", Required = false, Rest = true)] string device,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(device))
            {
                ctx.Output.WriteLine(DescribeInput());
                return;
            }
            if (!_ports.SetInput(device, out string? problem))
            {
                ctx.Output.WriteError(problem ?? "The recording device could not be chosen.");
                return;
            }
            ctx.Output.WriteLine(DescribeInput());
        }

        /// <summary>
        /// Shows, or turns on or off, the sound-buffer figures the window prints every two seconds.
        /// </summary>
        /// <param name="state">
        /// on, off, or empty to show the setting.
        /// </param>
        /// <param name="ctx">
        /// Context.
        /// </param>
        [Command("audio.stats", Description = "Print the sound-buffer figures (filled, drift, peak, underruns, overruns) every two seconds. Usage: audio.stats on | off. No argument shows the setting. Default off.")]
        public void Stats(
            [Arg(Name = "state", Description = "on or off.", Required = false)] string state,
            ICommandContext ctx)
        {
            if (!string.IsNullOrWhiteSpace(state))
            {
                if (string.Equals(state, "on", StringComparison.OrdinalIgnoreCase))
                {
                    _ports.StatsLog = true;
                }
                else if (string.Equals(state, "off", StringComparison.OrdinalIgnoreCase))
                {
                    _ports.StatsLog = false;
                }
                else
                {
                    ctx.Output.WriteError("audio.stats takes on or off, not '" + state + "'.");
                    return;
                }
            }
            ctx.Output.WriteLine("Sound-buffer figures: " + (_ports.StatsLog ? "on (printed every two seconds while sound plays)." : "off."));
        }

        // ── Private methods ──

        private static void WriteDevices(ICommandContext ctx, IReadOnlyList<string> names, string chosen, string none)
        {
            if (names.Count == 0)
            {
                ctx.Output.WriteLine(none);
                return;
            }
            TableModel table = new TableModel("Device", "Chosen");
            for (int i = 0; i < names.Count; i++)
            {
                table.AddRow(names[i], string.Equals(names[i], chosen, StringComparison.OrdinalIgnoreCase) ? "yes" : string.Empty);
            }
            ctx.Output.WriteTable(table);
        }

        private string DescribeMidi()
        {
            string port = _ports.MidiPorts.Count > 0 ? _ports.MidiPorts[0].MidiPortName : "none (the machine has no MIDI port)";
            if (_ports.MidiOutChoice.Length == 0)
            {
                return "MIDI out: none. Machine's MIDI port: " + port + ".";
            }
            return "MIDI out: " + _ports.MidiOutChoice + (_ports.OpenMidiDevice != null ? " (open)" : " (opens when a machine with a MIDI port runs)")
                + ". Machine's MIDI port: " + port + ".";
        }

        private string DescribeInput()
        {
            string port = _ports.InputPorts.Count > 0 ? _ports.InputPorts[0].AudioInputName : "none (the machine has no sound input)";
            if (_ports.InputChoice.Length == 0)
            {
                return "Sound input: none. Machine's sound input: " + port + ".";
            }
            string state = _ports.OpenInputDevice != null
                ? " (recording at " + _ports.OpenInputDevice.SampleRate + " Hz)"
                : " (starts when a machine with a sound input runs)";
            return "Sound input: " + _ports.InputChoice + state + ". Machine's sound input: " + port + ".";
        }
    }
}
