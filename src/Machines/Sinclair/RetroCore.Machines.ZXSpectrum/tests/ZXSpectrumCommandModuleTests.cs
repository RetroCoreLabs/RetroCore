//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.ZXSpectrum.Snapshot;
using RetroCore.Machines.ZXSpectrum.Tape;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The commands <c>zxspectrum.save</c> and <c>zxspectrum.tape</c>, typed as a user types them.
    /// </summary>
    [TestFixture]
    public sealed class ZXSpectrumCommandModuleTests
    {
        /// <summary>
        /// The commands are there while a ZX Spectrum runs and not otherwise.
        /// </summary>
        [Test]
        public void Commands_AreThereOnlyWithASpectrum()
        {
            Harness with = new Harness(attached: true);
            Harness without = new Harness(attached: false);

            Assert.That(with.Has("zxspectrum.save"), Is.True);
            Assert.That(with.Has("zxspectrum.tape"), Is.True);
            Assert.That(without.Has("zxspectrum.save"), Is.False);
        }

        /// <summary>
        /// <c>zxspectrum.save</c> writes the game in the kind the ending asks for, says where, and does not write
        /// over a file.
        /// </summary>
        [Test]
        public void Save_WritesTheFile_AndSaysWhere([Values(".szx", ".z80", ".sna")] string extension)
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreZxCommand-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Harness h = new Harness(attached: true);
                h.Machine.Bus.WriteMemory(0x8000, 0x42);
                h.Machine.Z80.Registers.SP = 0xFF00;
                string path = Path.Combine(folder, "game" + extension);

                h.Dispatcher.InvokeText("zxspectrum.save \"" + path + "\"", h.Context);

                Assert.That(h.Context.Sink.Errors, Is.Empty);
                Assert.That(string.Join("\n", h.Context.Sink.Lines), Does.Contain("saved to " + path));
                Assert.That(SnapshotFiles.Read(path, File.ReadAllBytes(path)).ReadMemory(0x8000), Is.EqualTo(0x42));

                h.Dispatcher.InvokeText("zxspectrum.save \"" + path + "\"", h.Context);
                Assert.That(h.Context.Sink.Errors[0], Does.Contain("not written over"));

                h.Dispatcher.InvokeText("zxspectrum.save \"" + Path.Combine(folder, "game.txt") + "\"", h.Context);
                Assert.That(h.Context.Sink.Errors[1], Does.Contain(".sna, .z80 or .szx"));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        /// <summary>
        /// <c>zxspectrum.tape</c>: without a tape it says so; with one it stops, plays and rewinds the deck and says
        /// how it stands.
        /// </summary>
        [Test]
        public void Tape_WorksTheDeck_AndSaysHowItStands()
        {
            Harness h = new Harness(attached: true);

            h.Dispatcher.InvokeText("zxspectrum.tape", h.Context);
            Assert.That(h.Context.Sink.Lines[0], Does.Contain("no tape in the deck"));
            h.Dispatcher.InvokeText("zxspectrum.tape play", h.Context);
            Assert.That(h.Context.Sink.Errors[0], Does.Contain("no tape in the deck"));

            byte[] tap = TapFile.Write(new[] { TapFile.MakeBlock(0x00, new byte[17]), TapFile.MakeBlock(0xFF, new byte[4]) });
            Assert.That(h.Machine.PutTapeIn("game.tap", tap, play: true, out _), Is.True);

            h.Dispatcher.InvokeText("zxspectrum.tape status", h.Context);
            Assert.That(h.Context.Sink.Lines[1], Does.Contain("game.tap, block 1 of 2, playing"));

            h.Dispatcher.InvokeText("zxspectrum.tape stop", h.Context);
            Assert.That(h.Machine.TapeDeck.IsPlaying, Is.False);
            Assert.That(h.Context.Sink.Lines[2], Does.Contain("stopped"));

            h.Dispatcher.InvokeText("zxspectrum.tape play", h.Context);
            Assert.That(h.Machine.TapeDeck.IsPlaying, Is.True);

            h.Dispatcher.InvokeText("zxspectrum.tape rewind", h.Context);
            Assert.That(h.Machine.TapeDeck.IsPlaying, Is.True);
            Assert.That(h.Machine.TapeDeck.Position, Is.EqualTo(0));

            h.Dispatcher.InvokeText("zxspectrum.tape sideways", h.Context);
            Assert.That(h.Context.Sink.Errors[1], Does.Contain("play, stop, rewind or status"));
        }

        /// <summary>
        /// The two commands on the 16K and on the +2: the tape deck is worked, and the game is saved with the model
        /// of the machine in the file.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="saved">
        /// The model the saved file names.
        /// </param>
        [TestCase("16k", SpectrumSnapshotModel.Spectrum16K)]
        [TestCase("+2", SpectrumSnapshotModel.SpectrumPlus2)]
        public void TapeAndSave_WorkOnThe16KAndThePlus2(string model, SpectrumSnapshotModel saved)
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreZxCommand-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Harness h = new Harness(attached: true, model);
                byte[] tap = TapFile.Write(new[] { TapFile.MakeBlock(0x00, new byte[17]), TapFile.MakeBlock(0xFF, new byte[4]) });
                Assert.That(h.Machine.PutTapeIn("game.tap", tap, play: true, out _), Is.True);

                h.Dispatcher.InvokeText("zxspectrum.tape status", h.Context);
                Assert.That(h.Context.Sink.Lines[0], Does.Contain("game.tap, block 1 of 2, playing"));
                h.Dispatcher.InvokeText("zxspectrum.tape stop", h.Context);
                Assert.That(h.Machine.TapeDeck.IsPlaying, Is.False);

                h.Machine.Bus.WriteMemory(0x6000, 0x42);
                h.Machine.Z80.Registers.SP = 0x7F00;
                string path = Path.Combine(folder, "game.szx");
                h.Dispatcher.InvokeText("zxspectrum.save \"" + path + "\"", h.Context);

                Assert.That(h.Context.Sink.Errors, Is.Empty);
                SpectrumSnapshot state = SnapshotFiles.Read(path, File.ReadAllBytes(path));
                Assert.That(state.Model, Is.EqualTo(saved));
                Assert.That(state.ReadMemory(0x6000), Is.EqualTo(0x42));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        // A dispatcher with the module, a session with or without a machine (a 48K when no model is named), and a
        // context that keeps what is written.
        private sealed class Harness
        {
            public readonly ZXSpectrumMachine Machine;
            public readonly CommandDispatcher Dispatcher;
            public readonly RecordingContext Context;

            public Harness(bool attached, string model = "48k")
            {
                Machine = new ZXSpectrumMachine(model);
                FakeSession session = new FakeSession();
                if (attached) session.AttachForTest(Machine);
                CommandRegistry registry = new CommandRegistry();
                registry.AddModule(new ZXSpectrumCommandModule(session));
                Dispatcher = new CommandDispatcher(registry);
                Context = new RecordingContext(session);
                registry.BindContext(Context);
            }

            public bool Has(string path)
            {
                IReadOnlyList<ICommandDescriptor> active = Dispatcher.GetActiveCommands(Context);
                for (int i = 0; i < active.Count; i++)
                {
                    if (string.Equals(active[i].Path, path, StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            }
        }

        internal sealed class FakeSession : IMachineSession
        {
            private object? _current;

            public event MachineAttached? OnAttached;

            public event MachineDetached? OnDetached;

            public object? Current => _current;

            public MachineCatalogueEntry? CurrentEntry => null;

            public bool IsAttached => _current != null;

            public void AttachForTest(object machine)
            {
                _current = machine;
                OnAttached?.Invoke(machine, null);
            }

            public void Attach(MachineCatalogueEntry entry)
            {
                _ = entry;
            }

            public void Detach()
            {
                if (_current == null) return;
                OnDetached?.Invoke(_current, null);
                _current = null;
            }

            public void Switch(MachineCatalogueEntry entry)
            {
                _ = entry;
            }
        }

        internal sealed class RecordingContext : ICommandContext
        {
            private readonly FakeSession _session;

            public RecordingContext(FakeSession session)
            {
                _session = session;
            }

            public event ContextChanged? HostChanged;

            public object? Host => _session.Current;

            public RecordingSink Sink { get; } = new RecordingSink();

            public ICommandOutputSink Output => Sink;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NoServices();

            public bool IsOnMachineThread => true;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                action();
                _ = HostChanged;
            }

            private sealed class NoServices : IServiceProvider
            {
                public object? GetService(Type serviceType) => null;
            }
        }

        internal sealed class RecordingSink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void WriteText(string text) => Lines.Add(text);

            public void WriteLine(string line) => Lines.Add(line);

            public void WriteError(string message) => Errors.Add(message);

            public void WriteTable(ITableModel table)
            {
            }

            public void WriteTree(ITreeModel tree)
            {
            }

            public void WriteProgress(IProgressModel progress)
            {
            }
        }
    }
}
