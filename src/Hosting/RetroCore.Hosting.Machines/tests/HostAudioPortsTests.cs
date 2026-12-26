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
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Audio;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroCore.Chips.Creative;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The shared connector between a machine's MIDI port / sound input and the host's devices,
    /// with fake host devices: no test opens a real MIDI or sound device.
    /// </summary>
    [TestFixture]
    public sealed class HostAudioPortsTests
    {
        // ── Sound-buffer figures ──

        /// <summary>
        /// The sound-buffer figures are off at start, and audio.stats on / off turns them on and off.
        /// </summary>
        [Test]
        public void StatsLog_OffAtStart_AndTurnedOnAndOffByTheCommand()
        {
            HostAudioPorts ports = new HostAudioPorts(new FakeMidiOutputs(), null);
            Assert.That(ports.StatsLog, Is.False);

            AudioCommandModule module = new AudioCommandModule(ports);
            RecordingOutputContext ctx = new RecordingOutputContext();
            module.Stats("on", ctx);
            Assert.That(ports.StatsLog, Is.True);
            module.Stats("OFF", ctx);
            Assert.That(ports.StatsLog, Is.False);
            module.Stats("maybe", ctx);
            Assert.That(ports.StatsLog, Is.False);
            Assert.That(ctx.Errors, Is.EqualTo(1));
        }

        // ── MIDI ──

        /// <summary>
        /// Bytes the machine's MIDI port sends reach the chosen host device as whole messages.
        /// </summary>
        [Test]
        public void MidiBytesFromThePort_ReachTheHostDevice()
        {
            FakeMidiOutputs midi = new FakeMidiOutputs("Synth A", "Synth B");
            HostAudioPorts ports = new HostAudioPorts(midi, null);
            FakeMachine machine = new FakeMachine();
            ports.Attach(machine, Array.Empty<object>(), out string? problem);
            Assert.That(problem, Is.Null);

            Assert.That(ports.SetMidiOut("synth b", out problem), Is.True, problem);
            Assert.That(ports.MidiOutChoice, Is.EqualTo("Synth B"));
            machine.Midi.Send(0x90, 0x3C, 0x64);   // note on, middle C
            machine.Midi.Send(0x3E, 0x64);         // running status: another note on

            FakeMidiDevice device = midi.Opened[0];
            Assert.That(device.Name, Is.EqualTo("Synth B"));
            Assert.That(device.Messages, Is.EqualTo(new[] { "90 3C 64", "90 3E 64" }));
        }

        /// <summary>
        /// Nothing is opened by default, and a choice made before a machine runs opens the device
        /// only when a machine with a MIDI port is attached.
        /// </summary>
        [Test]
        public void NothingIsOpened_UntilChosen_AndUntilAMachineWithAPortRuns()
        {
            FakeMidiOutputs midi = new FakeMidiOutputs("Synth A");
            FakeAudioInputs inputs = new FakeAudioInputs("Mic");
            HostAudioPorts ports = new HostAudioPorts(midi, inputs);
            ports.Attach(new FakeMachine(), Array.Empty<object>(), out _);
            Assert.That(midi.Opened, Is.Empty);
            Assert.That(inputs.Opened, Is.Empty);
            ports.Detach();

            Assert.That(ports.SetMidiOut("Synth A", out _), Is.True);
            Assert.That(ports.SetInput("Mic", out _), Is.True);
            Assert.That(midi.Opened, Is.Empty, "no machine yet");
            Assert.That(inputs.Opened, Is.Empty, "no machine yet");

            ports.Attach(new object(), Array.Empty<object>(), out _);
            Assert.That(midi.Opened, Is.Empty, "a machine with no MIDI port opens nothing");
            Assert.That(inputs.Opened, Is.Empty, "a machine with no sound input opens nothing");
        }

        /// <summary>
        /// When the machine stops the devices are closed, the port is let go and the choices go
        /// back to none.
        /// </summary>
        [Test]
        public void Detach_ClosesTheDevices_AndForgetsTheChoices()
        {
            FakeMidiOutputs midi = new FakeMidiOutputs("Synth A");
            FakeAudioInputs inputs = new FakeAudioInputs("Mic");
            HostAudioPorts ports = new HostAudioPorts(midi, inputs);
            FakeMachine machine = new FakeMachine();
            ports.Attach(machine, Array.Empty<object>(), out _);
            ports.SetMidiOut("Synth A", out _);
            ports.SetInput("Mic", out _);

            ports.Detach();
            Assert.That(midi.Opened[0].Disposed, Is.True);
            Assert.That(inputs.Opened[0].Disposed, Is.True);
            Assert.That(inputs.Opened[0].IsRunning, Is.False);
            Assert.That(machine.Input.AudioInput, Is.Null);
            Assert.That(ports.MidiOutChoice, Is.Empty);
            Assert.That(ports.InputChoice, Is.Empty);
            machine.Midi.Send(0xF8);
            Assert.That(midi.Opened[0].Messages, Is.Empty, "the port is no longer listened to");
        }

        /// <summary>
        /// A device name the host does not have is refused with the list command named.
        /// </summary>
        [Test]
        public void UnknownDevice_IsRefused()
        {
            HostAudioPorts ports = new HostAudioPorts(new FakeMidiOutputs("Synth A"), new FakeAudioInputs("Mic"));
            Assert.That(ports.SetMidiOut("Nope", out string? problem), Is.False);
            Assert.That(problem, Does.Contain("audio.midi.list"));
            Assert.That(ports.SetInput("Nope", out problem), Is.False);
            Assert.That(problem, Does.Contain("audio.input.list"));
            Assert.That(ports.MidiOutChoice, Is.Empty);
        }

        // ── Recording ──

        /// <summary>
        /// Samples the host device captures reach the machine's sound input, through the ring.
        /// </summary>
        [Test]
        public void CapturedSamples_ReachTheMachinesSoundInput()
        {
            FakeAudioInputs inputs = new FakeAudioInputs("Mic");
            HostAudioPorts ports = new HostAudioPorts(new FakeMidiOutputs(), inputs);
            FakeMachine machine = new FakeMachine();
            ports.Attach(machine, Array.Empty<object>(), out _);
            Assert.That(ports.SetInput("Mic", out string? problem), Is.True, problem);

            FakeInputDevice device = inputs.Opened[0];
            Assert.That(device.IsRunning, Is.True);
            device.Capture(0.25f, -0.5f);

            IAudioInputSource? source = machine.Input.AudioInput;
            Assert.That(source, Is.Not.Null);
            Assert.That(source!.SampleRate, Is.EqualTo(48000));
            Assert.That(source.TryRead(out float a), Is.True);
            Assert.That(source.TryRead(out float b), Is.True);
            Assert.That(source.TryRead(out _), Is.False);
            Assert.That(new[] { a, b }, Is.EqualTo(new[] { 0.25f, -0.5f }));
        }

        /// <summary>
        /// End to end with the real Sound Blaster 2.0: a captured sample of full scale reaches the
        /// DSP's microphone comparator (P2.5 goes low: the input is above the DAC's FFh, +127/128)
        /// one sample period after it was captured.
        /// </summary>
        [Test]
        public void CapturedSample_ReachesTheSoundBlastersMicrophoneComparator()
        {
            FakeAudioInputs inputs = new FakeAudioInputs("Mic");
            HostAudioPorts ports = new HostAudioPorts(new FakeMidiOutputs(), inputs);
            SoundBlaster20 card = new SoundBlaster20();
            ports.Attach(new object(), new object[] { card }, out _);
            Assert.That(ports.SetInput("Mic", out string? problem), Is.True, problem);
            Assert.That(card.AudioInput, Is.SameAs(ports.InputRing));

            // After power on P1 is FFh: the DAC is at +127/128, above silence.
            Assert.That(card.Dsp.GetPortPins(2) & 0x20, Is.EqualTo(0x20));
            inputs.Opened[0].Capture(1.0f);
            SchedulerTick tick = default;
            for (int i = 0; i < 25; i++)
            {
                card.Clock(in tick);
            }
            Assert.That(card.MicrophoneLevel, Is.EqualTo(1.0f));
            Assert.That(card.Dsp.GetPortPins(2) & 0x20, Is.EqualTo(0x00), "the recorded full scale is above the DAC");
        }

        /// <summary>
        /// The ring hands out samples in order, drops what does not fit and says how many.
        /// </summary>
        [Test]
        public void Ring_KeepsOrder_AndCountsWhatDidNotFit()
        {
            AudioInputRing ring = new AudioInputRing(64);   // holds 16
            float[] block = new float[20];
            for (int i = 0; i < block.Length; i++) block[i] = i;
            ring.Write(block, block.Length);
            Assert.That(ring.Waiting, Is.EqualTo(16));
            Assert.That(ring.Dropped, Is.EqualTo(4));
            for (int i = 0; i < 16; i++)
            {
                Assert.That(ring.TryRead(out float s), Is.True);
                Assert.That(s, Is.EqualTo((float)i));
            }
            Assert.That(ring.TryRead(out _), Is.False);
        }

        // ── Commands ──

        /// <summary>
        /// The audio.* commands are in the shared command set, use the host's devices, and say
        /// what is chosen.
        /// </summary>
        [Test]
        public void Commands_ListAndChoose_TheHostsDevices()
        {
            FakeMidiOutputs midi = new FakeMidiOutputs("Synth A");
            FakeAudioInputs inputs = new FakeAudioInputs("Mic");
            Sink sink = new Sink();
            CliBootstrapResult r = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = new Prompter(),
                ExtraServices = new object[] { midi, inputs },
            });

            r.Dispatcher.InvokeText("audio.midi.list", r.Context);
            Assert.That(sink.Tables, Has.Count.EqualTo(1));
            r.Dispatcher.InvokeText("audio.midi.out Synth A", r.Context);
            r.Dispatcher.InvokeText("audio.input Mic", r.Context);
            Assert.That(sink.Errors, Is.Empty, string.Join(" | ", sink.Errors));
            HostAudioPorts ports = r.Services.Get<HostAudioPorts>()!;
            Assert.That(ports.MidiOutChoice, Is.EqualTo("Synth A"));
            Assert.That(ports.InputChoice, Is.EqualTo("Mic"));
            Assert.That(midi.Opened, Is.Empty, "no machine runs, so nothing is opened");

            r.Dispatcher.InvokeText("audio.input none", r.Context);
            Assert.That(ports.InputChoice, Is.Empty);
            r.Dispatcher.InvokeText("audio.midi.out Nope", r.Context);
            Assert.That(sink.Errors, Has.Count.EqualTo(1));
        }

        // ── Startup script lines ──

        /// <summary>
        /// The settings are read from and written into the startup script's own lines; other
        /// lines stay, and none writes no line.
        /// </summary>
        [Test]
        public void Script_ReadsAndWritesItsOwnLines()
        {
            string script = "# mine\nmachine.speed 100\naudio.midi.out Old Synth\nconsole.list\n";
            HostAudioScript read = HostAudioScript.Read(script);
            Assert.That(read.MidiOut, Is.EqualTo("Old Synth"));
            Assert.That(read.Input, Is.Empty);

            HostAudioScript next = new HostAudioScript { MidiOut = "Synth A", Input = "Mic" };
            string written = next.WriteInto(script);
            Assert.That(written, Is.EqualTo("# mine\nmachine.speed 100\naudio.midi.out Synth A\naudio.input Mic\nconsole.list\n"));

            string none = new HostAudioScript().WriteInto(written);
            Assert.That(none, Is.EqualTo("# mine\nmachine.speed 100\nconsole.list\n"));
        }

        // ── Fakes ──

        private sealed class FakeMachine : IAudioPortsMachine
        {
            public FakeMidiPort Midi { get; } = new FakeMidiPort();

            public FakeInputPort Input { get; } = new FakeInputPort();

            public IReadOnlyList<IMidiPort> MidiPorts => new IMidiPort[] { Midi };

            public IReadOnlyList<IAudioInputPort> AudioInputPorts => new IAudioInputPort[] { Input };
        }

        private sealed class FakeMidiPort : IMidiPort
        {
            public event MidiByteHandler? MidiByteSent;

            public string MidiPortName => "Fake MIDI";

            public void MidiIn(byte value)
            {
            }

            public void Send(params byte[] bytes)
            {
                for (int i = 0; i < bytes.Length; i++) MidiByteSent?.Invoke(bytes[i]);
            }
        }

        private sealed class FakeInputPort : IAudioInputPort
        {
            public string AudioInputName => "Fake microphone";

            public IAudioInputSource? AudioInput { get; set; }
        }

        private sealed class FakeMidiOutputs : IHostMidiOutputs
        {
            private readonly string[] _names;

            public FakeMidiOutputs(params string[] names)
            {
                _names = names;
            }

            public List<FakeMidiDevice> Opened { get; } = new List<FakeMidiDevice>();

            public string? Unavailable => null;

            public IReadOnlyList<string> DeviceNames() => _names;

            public bool TryOpen(string name, out IMidiOutputDevice? device, out string? problem)
            {
                FakeMidiDevice d = new FakeMidiDevice(name);
                Opened.Add(d);
                device = d;
                problem = null;
                return true;
            }
        }

        private sealed class FakeMidiDevice : IMidiOutputDevice
        {
            public FakeMidiDevice(string name)
            {
                Name = name;
            }

            public string Name { get; }

            public List<string> Messages { get; } = new List<string>();

            public bool Disposed { get; private set; }

            public void SendShort(byte status, byte data1, byte data2, int length)
            {
                byte[] all = { status, data1, data2 };
                Messages.Add(BitConverter.ToString(all, 0, length).Replace('-', ' '));
            }

            public void SendSystemExclusive(byte[] data, int count)
            {
                Messages.Add(BitConverter.ToString(data, 0, count).Replace('-', ' '));
            }

            public void Dispose()
            {
                Disposed = true;
            }
        }

        private sealed class FakeAudioInputs : IHostAudioInputs
        {
            private readonly string[] _names;

            public FakeAudioInputs(params string[] names)
            {
                _names = names;
            }

            public List<FakeInputDevice> Opened { get; } = new List<FakeInputDevice>();

            public string? Unavailable => null;

            public IReadOnlyList<string> DeviceNames() => _names;

            public bool TryOpen(string name, out IAudioInputDevice? device, out string? problem)
            {
                FakeInputDevice d = new FakeInputDevice();
                Opened.Add(d);
                device = d;
                problem = null;
                return true;
            }
        }

        private sealed class FakeInputDevice : IAudioInputDevice
        {
            private AudioCaptureCallback? _callback;

            public int SampleRate => 48000;

            public bool IsRunning => _callback != null;

            public string? LastError => null;

            public bool Disposed { get; private set; }

            public void Start(AudioCaptureCallback callback)
            {
                _callback = callback;
            }

            public void Stop()
            {
                _callback = null;
            }

            public void Dispose()
            {
                Disposed = true;
                _callback = null;
            }

            public void Capture(params float[] samples)
            {
                _callback?.Invoke(samples, samples.Length);
            }
        }

        private sealed class Sink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public readonly List<ITableModel> Tables = new List<ITableModel>();

            public void WriteText(string text) { Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { Tables.Add(table); }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        private sealed class Prompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }
        /// <summary>A command context that counts the errors written.</summary>
        private sealed class RecordingOutputContext : ICommandContext, ICommandOutputSink
        {
            public event ContextChanged? HostChanged;

            public int Errors { get; private set; }

            public object? Host => null;

            public ICommandOutputSink Output => this;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NullServices();

            public bool IsOnMachineThread => true;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                action();
                _ = HostChanged;
            }

            public void WriteText(string text) { }

            public void WriteLine(string line) { }

            public void WriteError(string message) { Errors++; }

            public void WriteTable(ITableModel table) { }

            public void WriteTree(ITreeModel tree) { }

            public void WriteProgress(IProgressModel progress) { }

            private sealed class NullServices : IServiceProvider
            {
                public object? GetService(Type serviceType) => null;
            }
        }
    }
}
