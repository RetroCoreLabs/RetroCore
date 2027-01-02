//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Testing;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The <c>tape.*</c> commands, the keys of a cassette deck for every machine: that the shared start-up of the
    /// programs has them, that each runs on the machine's thread, and what each does to a deck and says.
    /// </summary>
    /// <remarks>
    /// The deck here is a fake that only counts, so these tests are about the commands. The real decks are tested
    /// with the same commands in the tests of the Dragon and the ZX Spectrum.
    /// </remarks>
    [TestFixture]
    public sealed class TapeCommandModuleTests
    {
        private static readonly string[] s_commands =
        {
            "tape.play", "tape.stop", "tape.record", "tape.rewind", "tape.end", "tape.seek", "tape.status",
        };

        [Test]
        public void TheSharedStartUp_HasEveryTapeCommand_AndEachAsksForTheMachinesThread()
        {
            Sink sink = new Sink();
            CliBootstrapResult r = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = sink, Prompter = new Prompter() });

            for (int i = 0; i < s_commands.Length; i++)
            {
                ICommandDescriptor? command = r.Registry.FindCommand(s_commands[i])?.Descriptor;
                Assert.That(command, Is.Not.Null, s_commands[i] + " is registered");
                Assert.That(command!.RequiresMachineThread, Is.True, s_commands[i] + " changes or reads the tape the machine plays");
                Assert.That(command.Description, Is.Not.Empty);
            }

            Assert.That(r.Dispatcher.InvokeText("tape.status", r.Context).Success, Is.True);
            Assert.That(sink.Errors[sink.Errors.Count - 1], Does.Contain("no machine attached"));
        }

        [Test]
        public void EveryCommand_IsCarriedToTheMachinesThread()
        {
            TapeCommandBench bench = new TapeCommandBench(new DeckMachine());
            bench.OnMachineThread = false;

            for (int i = 0; i < s_commands.Length; i++)
            {
                bench.Run(s_commands[i] + (s_commands[i] == "tape.seek" ? " 5" : string.Empty) + " --slot deck");
                Assert.That(bench.CarriedToMachineThread, Is.EqualTo(i + 1), s_commands[i]);
            }
            Assert.That(bench.Errors, Is.Empty);
        }

        [Test]
        public void TheKeys_CallTheDeck_AndSayHowItStands()
        {
            DeckMachine machine = new DeckMachine();
            FakeDeck deck = machine.Decks[0];
            TapeCommandBench bench = new TapeCommandBench(machine);

            bench.Run("tape.play --slot deck");
            Assert.That(deck.Calls, Is.EqualTo(new[] { "play" }));
            Assert.That(bench.LastLine, Is.EqualTo("tape (slot deck): Playing, 0:00 / 2:00."));

            bench.Run("tape.seek 1:05 --slot deck");
            Assert.That(deck.Calls[1], Is.EqualTo("seek 65"));
            Assert.That(bench.LastLine, Is.EqualTo("tape (slot deck): Playing, 1:05 / 2:00, at \"Second\"."));

            bench.Run("tape.seek 20 --slot deck");
            Assert.That(deck.Calls[2], Is.EqualTo("seek 20"));

            bench.Run("tape.seek sec --slot deck");
            Assert.That(deck.Calls[3], Is.EqualTo("block 1"), "the start of a name is enough");
            bench.Run("tape.seek \"first part\" --slot deck");
            Assert.That(deck.Calls[4], Is.EqualTo("block 0"), "a name with a blank, in quotes");
            bench.Run("tape.seek --place 2 --slot deck");
            Assert.That(deck.Calls[5], Is.EqualTo("block 1"));

            bench.Run("tape.stop --slot deck");
            bench.Run("tape.rewind --slot deck");
            bench.Run("tape.end --slot deck");
            bench.Run("tape.record --slot deck");
            Assert.That(deck.Calls.GetRange(6, 4), Is.EqualTo(new[] { "stop", "rewind", "end", "record" }));
            Assert.That(bench.LastLine, Does.Contain("Recording"));
            Assert.That(bench.Errors, Is.Empty);

            bench.Lines.Clear();
            bench.Run("tape.status --slot deck");
            Assert.That(bench.Lines, Is.EqualTo(new[]
            {
                "tape (slot deck): Recording, 2:00 / 2:00, at \"Second\".",
                "  Motor: the computer switches it. The tape runs while a key is down and the computer has the motor on.",
                "  Record: with the record key (tape.record).",
                "  A note from the deck.",
                "  place 1  0:00  First part",
                "  place 2  1:00  Second",
            }));
        }

        [Test]
        public void SlotAndUnit_PickTheDeck_AndAWrongOneIsAnError()
        {
            DeckMachine machine = new DeckMachine();
            TapeCommandBench bench = new TapeCommandBench(machine);

            bench.Run("tape.stop --slot deck --unit 1");
            Assert.That(machine.Decks[1].Calls, Is.EqualTo(new[] { "stop" }));
            Assert.That(machine.Decks[0].Calls, Is.Empty);
            Assert.That(bench.LastLine, Does.StartWith("tape (slot deck unit 1): "));

            bench.Run("tape.stop --slot deck --unit 2");
            Assert.That(bench.LastError, Is.EqualTo("tape.stop: There is no cassette deck in slot 'deck', unit 2."));
            bench.Run("tape.stop --slot deck --unit -1");
            Assert.That(bench.LastError, Does.Contain("--unit must be a number"));

            // Without a slot the commands look through the machine's storage slots; this fake has none.
            bench.Run("tape.stop");
            Assert.That(bench.LastError, Is.EqualTo("tape.stop: This machine has no cassette deck."));

            TapeCommandBench noDeck = new TapeCommandBench(new object());
            noDeck.Run("tape.play");
            Assert.That(noDeck.LastError, Is.EqualTo("tape.play: This machine has no cassette deck."));

            TapeCommandBench noMachine = new TapeCommandBench(null);
            noMachine.Run("tape.rewind");
            Assert.That(noMachine.LastError, Does.Contain("no machine attached"));
        }

        [Test]
        public void ADeckThatCannotDoSomething_SaysSo_AndIsNotCalled()
        {
            DeckMachine machine = new DeckMachine();
            FakeDeck deck = machine.Decks[0];
            TapeCommandBench bench = new TapeCommandBench(machine);

            deck.Mode = TapeRecordMode.None;
            bench.Run("tape.record --slot deck");
            Assert.That(bench.LastError, Is.EqualTo("tape.record: this deck cannot record now. A note from the deck."));
            deck.Mode = TapeRecordMode.ByItself;
            bench.Run("tape.record --slot deck");
            Assert.That(bench.LastLine, Is.EqualTo("tape.record: this deck has no record key, it records by itself. A note from the deck."));

            deck.Names = Array.Empty<string>();
            bench.Run("tape.seek somewhere --slot deck");
            Assert.That(bench.LastError, Does.Contain("not a time, and this tape has no named places"));
            bench.Run("tape.seek --place 1 --slot deck");
            Assert.That(bench.LastError, Is.EqualTo("tape.seek: this tape has no named places."));

            deck.Length = 0;
            bench.Run("tape.play --slot deck");
            Assert.That(bench.LastError, Does.Contain("no tape in the deck"));
            Assert.That(deck.Calls, Is.Empty, "none of the refused commands reached the deck");

            bench.Lines.Clear();
            bench.Run("tape.status --slot deck");
            Assert.That(bench.Lines[0], Is.EqualTo("tape (slot deck): No tape."));
        }

        // A machine with two decks in the slot "deck" and no storage slots.
        private sealed class DeckMachine : ITapeDeckMachine
        {
            public readonly FakeDeck[] Decks = { new FakeDeck(), new FakeDeck() };

            public ITapeDeck? GetTapeDeck(string slotId, int unit) => null;

            public ITapeTransport? GetTapeTransport(string slotId, int unit)
            {
                return slotId == "deck" && unit >= 0 && unit < Decks.Length ? Decks[unit] : null;
            }
        }

        // A deck of two minutes with two named places, a minute apart, that writes down every key.
        private sealed class FakeDeck : ITapeTransport
        {
            public readonly List<string> Calls = new List<string>();
            public string[] Names = { "First part", "Second" };
            public TapeRecordMode Mode = TapeRecordMode.Key;
            public double Length = 120;
            private TapeDeckState _state = TapeDeckState.Stopped;
            private double _position;

            public TapeDeckState State => Length <= 0 ? TapeDeckState.NoTape : _state;

            public bool MotorControlled => true;

            public double PositionSeconds => _position;

            public double LengthSeconds => Length;

            public string CurrentBlockName => Names.Length == 0 || _position < 60 ? string.Empty : Names[Names.Length - 1];

            public TapeRecordMode RecordMode => Mode;

            public string Note => "A note from the deck.";

            public int BlockCount => Names.Length;

            public void Play()
            {
                Calls.Add("play");
                _state = TapeDeckState.Playing;
            }

            public void Stop()
            {
                Calls.Add("stop");
                _state = TapeDeckState.Stopped;
            }

            public void Record()
            {
                Calls.Add("record");
                _state = TapeDeckState.Recording;
            }

            public void Rewind()
            {
                Calls.Add("rewind");
                _position = 0;
            }

            public void WindToEnd()
            {
                Calls.Add("end");
                _position = Length;
            }

            public void SeekSeconds(double seconds)
            {
                Calls.Add("seek " + seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
                _position = seconds;
            }

            public TapeBlockInfo GetBlock(int index) => new TapeBlockInfo(Names[index], index * 60.0);

            public void SeekBlock(int index)
            {
                Calls.Add("block " + index);
                _position = index * 60.0;
            }
        }

        private sealed class Sink : ICommandOutputSink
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

        private sealed class Prompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;

            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;

            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }
    }
}
