//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Hosting.Machines.Audio
{
    /// <summary>
    /// Connects the running machine's MIDI port and sound input to the host devices a person
    /// chose: the bytes the guest sends on MIDI OUT go to a host MIDI output device, and a host
    /// recording device feeds the guest's sound input.
    /// </summary>
    /// <remarks>
    /// <para>Shared by both hosts and every machine; the machine supplies only its ports
    /// (<see cref="IAudioPortsMachine"/>, or chips on its bus implementing <see cref="IMidiPort"/>
    /// or <see cref="IAudioInputPort"/>). The host supplies only its devices
    /// (<see cref="IHostMidiOutputs"/>, <see cref="IHostAudioInputs"/>).</para>
    /// <para>Off by default: nothing is opened until a device is chosen (the <c>audio.midi.out</c>
    /// and <c>audio.input</c> commands, from the machine's startup script or typed). A choice holds
    /// for the machine it was made for; when the machine stops, the devices are closed and the
    /// choices go back to none, so the next machine gets only what its own startup script
    /// says.</para>
    /// <para>The first MIDI port and the first sound input of the machine are the ones connected
    /// (a PC with two Sound Blasters gets the devices on the first card).</para>
    /// </remarks>
    public sealed class HostAudioPorts : IDisposable
    {
        // ── Fields ──

        private readonly IHostMidiOutputs _midiOutputs;
        private readonly IHostAudioInputs? _audioInputs;

        // The machine's ports while one is attached.
        private readonly List<IMidiPort> _midiPorts = new List<IMidiPort>();
        private readonly List<IAudioInputPort> _inputPorts = new List<IAudioInputPort>();
        private bool _attached;

        // The choices (empty: none), and what is open for them.
        private string _midiOutChoice = string.Empty;
        private string _inputChoice = string.Empty;
        private IMidiOutputDevice? _midiDevice;
        private MidiMessageAssembler? _assembler;
        private IMidiPort? _connectedMidiPort;
        private IAudioInputDevice? _inputDevice;
        private AudioInputRing? _ring;
        private IAudioInputPort? _connectedInputPort;

        // Kept in a field so the same delegate is removed that was added.
        private readonly MidiByteHandler _onMidiByte;

        // Whether the window prints the sound-buffer figures every two seconds (audio.stats).
        // Off at start: the lines are for finding sound problems, not for every run.
        private volatile bool _statsLog;

        // ── Constructors ──

        /// <summary>
        /// Builds the connector over the host's devices.
        /// </summary>
        /// <param name="midiOutputs">
        /// The host's MIDI output devices.
        /// </param>
        /// <param name="audioInputs">
        /// The host's recording devices, or null for a host that cannot record.
        /// </param>
        public HostAudioPorts(IHostMidiOutputs midiOutputs, IHostAudioInputs? audioInputs)
        {
            _midiOutputs = midiOutputs ?? throw new ArgumentNullException(nameof(midiOutputs));
            _audioInputs = audioInputs;
            _onMidiByte = OnMidiByte;
        }

        // ── Properties ──

        /// <summary>
        /// Gets the host's MIDI output devices.
        /// </summary>
        public IHostMidiOutputs MidiOutputs => _midiOutputs;

        /// <summary>
        /// Gets the host's recording devices, or null when the host cannot record.
        /// </summary>
        public IHostAudioInputs? AudioInputs => _audioInputs;

        /// <summary>
        /// Gets the chosen MIDI output device's name; empty for none.
        /// </summary>
        public string MidiOutChoice => _midiOutChoice;

        /// <summary>
        /// Gets the chosen recording device's name; empty for none.
        /// </summary>
        public string InputChoice => _inputChoice;

        /// <summary>
        /// Gets the attached machine's MIDI ports (empty when none, or nothing attached).
        /// </summary>
        public IReadOnlyList<IMidiPort> MidiPorts => _midiPorts;

        /// <summary>
        /// Gets the attached machine's sound inputs (empty when none, or nothing attached).
        /// </summary>
        public IReadOnlyList<IAudioInputPort> InputPorts => _inputPorts;

        /// <summary>
        /// Gets the open MIDI output device, or null.
        /// </summary>
        public IMidiOutputDevice? OpenMidiDevice => _midiDevice;

        /// <summary>
        /// Gets the open recording device, or null.
        /// </summary>
        public IAudioInputDevice? OpenInputDevice => _inputDevice;

        /// <summary>
        /// Gets the recorded sound waiting for the machine, or null when no device records.
        /// </summary>
        public AudioInputRing? InputRing => _ring;

        /// <summary>
        /// Gets or sets whether the host prints the sound-buffer figures (filled samples, drift,
        /// peak level, underruns and overruns) every two seconds while sound plays.
        /// </summary>
        /// <remarks>
        /// Off at start. Set by <c>audio.stats on</c> (a startup-script line) and read by the
        /// host's window loop on its own thread, so the field is volatile.
        /// </remarks>
        public bool StatsLog
        {
            get { return _statsLog; }
            set { _statsLog = value; }
        }

        // ── Public methods ──

        /// <summary>
        /// The machine's MIDI ports and sound inputs: those its <see cref="IAudioPortsMachine"/>
        /// lists, then any other chips on its bus that have one.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="chips">
        /// The chips found on its bus.
        /// </param>
        /// <param name="midiPorts">
        /// Gets the MIDI ports.
        /// </param>
        /// <param name="inputPorts">
        /// Gets the sound inputs.
        /// </param>
        public static void FindPorts(object machine, IReadOnlyList<object> chips, List<IMidiPort> midiPorts, List<IAudioInputPort> inputPorts)
        {
            if (machine is IAudioPortsMachine listed)
            {
                IReadOnlyList<IMidiPort> m = listed.MidiPorts;
                for (int i = 0; i < m.Count; i++) AddOnce(midiPorts, m[i]);
                IReadOnlyList<IAudioInputPort> a = listed.AudioInputPorts;
                for (int i = 0; i < a.Count; i++) AddOnce(inputPorts, a[i]);
            }
            for (int i = 0; i < chips.Count; i++)
            {
                if (chips[i] is IMidiPort mp) AddOnce(midiPorts, mp);
                if (chips[i] is IAudioInputPort ap) AddOnce(inputPorts, ap);
            }
        }

        /// <summary>
        /// A machine was attached: its ports are found, and the devices chosen are connected.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="chips">
        /// The chips found on its bus.
        /// </param>
        /// <param name="problem">
        /// Why a chosen device could not be connected, or null.
        /// </param>
        public void Attach(object machine, IReadOnlyList<object> chips, out string? problem)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            DisconnectAll();
            _midiPorts.Clear();
            _inputPorts.Clear();
            FindPorts(machine, chips ?? Array.Empty<object>(), _midiPorts, _inputPorts);
            _attached = true;
            problem = null;
            if (_midiOutChoice.Length > 0 && !ConnectMidi(out string? midiProblem)) problem = midiProblem;
            if (_inputChoice.Length > 0 && !ConnectInput(out string? inputProblem)) problem = inputProblem;
        }

        /// <summary>
        /// The machine stopped: the devices are closed and the choices go back to none.
        /// </summary>
        public void Detach()
        {
            DisconnectAll();
            _midiPorts.Clear();
            _inputPorts.Clear();
            _attached = false;
            _midiOutChoice = string.Empty;
            _inputChoice = string.Empty;
        }

        /// <summary>
        /// Chooses the MIDI output device (or none), and connects it at once when a machine with
        /// a MIDI port is running.
        /// </summary>
        /// <param name="name">
        /// The device's name as <see cref="IHostMidiOutputs.DeviceNames"/> gives it, or
        /// <c>none</c> (or empty) for none.
        /// </param>
        /// <param name="problem">
        /// Why it could not be chosen or opened, or null.
        /// </param>
        /// <returns>
        /// True when the choice holds.
        /// </returns>
        public bool SetMidiOut(string? name, out string? problem)
        {
            DisconnectMidi();
            if (IsNone(name))
            {
                _midiOutChoice = string.Empty;
                problem = null;
                return true;
            }
            string? why = _midiOutputs.Unavailable;
            if (why != null)
            {
                _midiOutChoice = string.Empty;
                problem = why;
                return false;
            }
            string? match = Match(_midiOutputs.DeviceNames(), name!.Trim());
            if (match == null)
            {
                _midiOutChoice = string.Empty;
                problem = "No MIDI output device named '" + name.Trim() + "'. audio.midi.list shows the ones this computer has.";
                return false;
            }
            _midiOutChoice = match;
            if (_attached && !ConnectMidi(out problem))
            {
                _midiOutChoice = string.Empty;
                return false;
            }
            problem = null;
            return true;
        }

        /// <summary>
        /// Chooses the recording device (or none), and starts it at once when a machine with a
        /// sound input is running.
        /// </summary>
        /// <param name="name">
        /// The device's name as <see cref="IHostAudioInputs.DeviceNames"/> gives it, or
        /// <c>none</c> (or empty) for none.
        /// </param>
        /// <param name="problem">
        /// Why it could not be chosen or opened, or null.
        /// </param>
        /// <returns>
        /// True when the choice holds.
        /// </returns>
        public bool SetInput(string? name, out string? problem)
        {
            DisconnectInput();
            if (IsNone(name))
            {
                _inputChoice = string.Empty;
                problem = null;
                return true;
            }
            IHostAudioInputs? inputs = _audioInputs;
            string? why = inputs == null ? "This program cannot record sound." : inputs.Unavailable;
            if (why != null)
            {
                _inputChoice = string.Empty;
                problem = why;
                return false;
            }
            string? match = Match(inputs!.DeviceNames(), name!.Trim());
            if (match == null)
            {
                _inputChoice = string.Empty;
                problem = "No recording device named '" + name.Trim() + "'. audio.input.list shows the ones this computer has.";
                return false;
            }
            _inputChoice = match;
            if (_attached && !ConnectInput(out problem))
            {
                _inputChoice = string.Empty;
                return false;
            }
            problem = null;
            return true;
        }

        /// <summary>
        /// Closes every device.
        /// </summary>
        public void Dispose()
        {
            Detach();
        }

        // ── Private methods ──

        private static bool IsNone(string? name)
        {
            return string.IsNullOrWhiteSpace(name) || string.Equals(name.Trim(), "none", StringComparison.OrdinalIgnoreCase);
        }

        // The device name that matches, without regard to case; null when none does.
        private static string? Match(IReadOnlyList<string> names, string name)
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return names[i];
            }
            return null;
        }

        private static void AddOnce<T>(List<T> list, T item) where T : class
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], item)) return;
            }
            list.Add(item);
        }

        // Opens the chosen MIDI device and listens to the machine's first MIDI port. A machine
        // with no MIDI port opens nothing.
        private bool ConnectMidi(out string? problem)
        {
            problem = null;
            if (_midiPorts.Count == 0) return true;
            if (!_midiOutputs.TryOpen(_midiOutChoice, out IMidiOutputDevice? device, out problem) || device == null)
            {
                problem ??= "The MIDI output device '" + _midiOutChoice + "' could not be opened.";
                return false;
            }
            _midiDevice = device;
            _assembler = new MidiMessageAssembler(device);
            _connectedMidiPort = _midiPorts[0];
            _connectedMidiPort.MidiByteSent += _onMidiByte;
            return true;
        }

        // Opens and starts the chosen recording device and plugs it into the machine's first
        // sound input. A machine with no sound input opens nothing.
        private bool ConnectInput(out string? problem)
        {
            problem = null;
            if (_inputPorts.Count == 0 || _audioInputs == null) return true;
            if (!_audioInputs.TryOpen(_inputChoice, out IAudioInputDevice? device, out problem) || device == null)
            {
                problem ??= "The recording device '" + _inputChoice + "' could not be opened.";
                return false;
            }
            AudioInputRing ring = new AudioInputRing(device.SampleRate);
            device.Start(ring.Write);
            if (!device.IsRunning)
            {
                problem = "The recording device '" + _inputChoice + "' did not start" + (device.LastError != null ? ": " + device.LastError : ".");
                device.Dispose();
                return false;
            }
            _inputDevice = device;
            _ring = ring;
            _connectedInputPort = _inputPorts[0];
            _connectedInputPort.AudioInput = ring;
            return true;
        }

        private void DisconnectAll()
        {
            DisconnectMidi();
            DisconnectInput();
        }

        private void DisconnectMidi()
        {
            if (_connectedMidiPort != null)
            {
                _connectedMidiPort.MidiByteSent -= _onMidiByte;
                _connectedMidiPort = null;
            }
            _assembler = null;
            IMidiOutputDevice? device = _midiDevice;
            _midiDevice = null;
            device?.Dispose();
        }

        private void DisconnectInput()
        {
            if (_connectedInputPort != null)
            {
                _connectedInputPort.AudioInput = null;
                _connectedInputPort = null;
            }
            IAudioInputDevice? device = _inputDevice;
            _inputDevice = null;
            _ring = null;
            if (device != null)
            {
                device.Stop();
                device.Dispose();
            }
        }

        // A byte from the machine's MIDI port (the machine's thread).
        private void OnMidiByte(byte value)
        {
            _assembler?.Write(value);
        }
    }
}
