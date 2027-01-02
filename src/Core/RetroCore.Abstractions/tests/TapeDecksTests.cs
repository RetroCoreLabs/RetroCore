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
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The shared words, numbers and deck search of the cassette player.
    /// </summary>
    [TestFixture]
    public class TapeDecksTests
    {
        [TestCase(0.0, "0:00")]
        [TestCase(8.9, "0:08")]
        [TestCase(65.0, "1:05")]
        [TestCase(3600.0, "60:00")]
        [TestCase(-3.0, "0:00")]
        [TestCase(double.NaN, "0:00")]
        public void TimeText_IsMinutesAndSeconds(double seconds, string expected)
        {
            Assert.That(TapeDecks.TimeText(seconds), Is.EqualTo(expected));
        }

        [TestCase("90", 90.0)]
        [TestCase("90.5", 90.5)]
        [TestCase("1:30", 90.0)]
        [TestCase(" 0:07 ", 7.0)]
        [TestCase("2:05.5", 125.5)]
        public void TryReadTime_TakesSecondsAndMinutes(string text, double expected)
        {
            Assert.That(TapeDecks.TryReadTime(text, out double seconds), Is.True);
            Assert.That(seconds, Is.EqualTo(expected));
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("abc")]
        [TestCase("-5")]
        [TestCase("1:75")]
        [TestCase("1:")]
        [TestCase(":30")]
        public void TryReadTime_RefusesWhatIsNoTime(string? text)
        {
            Assert.That(TapeDecks.TryReadTime(text, out double seconds), Is.False);
            Assert.That(seconds, Is.EqualTo(0.0));
        }

        [Test]
        public void StateText_HasWordsForEveryState()
        {
            Assert.That(TapeDecks.StateText(TapeDeckState.NoTape), Is.EqualTo("No tape"));
            Assert.That(TapeDecks.StateText(TapeDeckState.Stopped), Is.EqualTo("Stopped"));
            Assert.That(TapeDecks.StateText(TapeDeckState.Waiting), Is.EqualTo("Ready, the computer starts the tape"));
            Assert.That(TapeDecks.StateText(TapeDeckState.Playing), Is.EqualTo("Playing"));
            Assert.That(TapeDecks.StateText(TapeDeckState.Recording), Is.EqualTo("Recording"));
            Assert.That(TapeDecks.StateText(TapeDeckState.AtEnd), Is.EqualTo("At the end"));
        }

        [Test]
        public void CounterText_IsPlaceAndLength()
        {
            FakeDeck deck = new FakeDeck { Position = 8.2, Length = 37.9 };
            Assert.That(TapeDecks.CounterText(deck), Is.EqualTo("0:08 / 0:37"));
        }

        [Test]
        public void TryFindBlock_ByNumberWholeNameAndStartOfName()
        {
            FakeDeck deck = new FakeDeck();
            deck.Blocks.Add(new TapeBlockInfo("Loader", 0));
            deck.Blocks.Add(new TapeBlockInfo("Level 1", 20));
            deck.Blocks.Add(new TapeBlockInfo("Level 2", 40));

            Assert.That(TapeDecks.TryFindBlock(deck, "2", out int index), Is.True);
            Assert.That(index, Is.EqualTo(1), "numbers count from 1");
            Assert.That(TapeDecks.TryFindBlock(deck, "level 2", out index), Is.True);
            Assert.That(index, Is.EqualTo(2));
            Assert.That(TapeDecks.TryFindBlock(deck, "lev", out index), Is.True);
            Assert.That(index, Is.EqualTo(1), "the first name that starts so");
            Assert.That(TapeDecks.TryFindBlock(deck, "0", out index), Is.False);
            Assert.That(TapeDecks.TryFindBlock(deck, "4", out index), Is.False);
            Assert.That(TapeDecks.TryFindBlock(deck, "boss", out index), Is.False);
            Assert.That(index, Is.EqualTo(-1));
        }

        [Test]
        public void TryFind_GivesTheFirstDeck_OrTheOneAskedFor()
        {
            FakeMachine machine = new FakeMachine();

            Assert.That(TapeDecks.TryFind(machine, null, 0, out ITapeTransport? deck, out string slot, out int unit, out string problem), Is.True, problem);
            Assert.That(deck, Is.SameAs(machine.Deck));
            Assert.That(slot, Is.EqualTo("tape"));
            Assert.That(unit, Is.EqualTo(1), "unit 0 of the tape slot has no deck in this machine");

            Assert.That(TapeDecks.TryFind(machine, "tape", 1, out deck, out slot, out unit, out problem), Is.True, problem);
            Assert.That(deck, Is.SameAs(machine.Deck));

            Assert.That(TapeDecks.TryFind(machine, "tape", 0, out deck, out _, out _, out problem), Is.False);
            Assert.That(deck, Is.Null);
            Assert.That(problem, Does.Contain("slot 'tape', unit 0"));

            Assert.That(TapeDecks.TryFind(new object(), null, 0, out deck, out _, out _, out problem), Is.False);
            Assert.That(problem, Is.EqualTo("This machine has no cassette deck."));
            Assert.That(TapeDecks.TryFind(null, null, 0, out deck, out _, out _, out problem), Is.False);
        }

        [Test]
        public void GetTapeTransport_WithoutAnAnswerOfItsOwn_IsTheByteDeckWhenThatHasTheKeys()
        {
            ITapeDeckMachine withKeys = new ByteDeckMachine(new ByteDeckWithKeys());
            ITapeDeckMachine withoutKeys = new ByteDeckMachine(new ByteDeckOnly());

            Assert.That(withKeys.GetTapeTransport("tape", 0), Is.Not.Null);
            Assert.That(withoutKeys.GetTapeTransport("tape", 0), Is.Null, "a deck that never wrote the keys has none");
        }

        [Test]
        public void TapeEnums_Values_AreStable()
        {
            Assert.That((int)TapeDeckState.NoTape, Is.EqualTo(0));
            Assert.That((int)TapeDeckState.Stopped, Is.EqualTo(1));
            Assert.That((int)TapeDeckState.Waiting, Is.EqualTo(2));
            Assert.That((int)TapeDeckState.Playing, Is.EqualTo(3));
            Assert.That((int)TapeDeckState.Recording, Is.EqualTo(4));
            Assert.That((int)TapeDeckState.AtEnd, Is.EqualTo(5));
            Assert.That((int)TapeRecordMode.None, Is.EqualTo(0));
            Assert.That((int)TapeRecordMode.Key, Is.EqualTo(1));
            Assert.That((int)TapeRecordMode.ByItself, Is.EqualTo(2));
        }

        private class FakeDeck : ITapeTransport
        {
            public readonly List<TapeBlockInfo> Blocks = new List<TapeBlockInfo>();

            public double Position;

            public double Length;

            public TapeDeckState State => TapeDeckState.Stopped;

            public bool MotorControlled => false;

            public double PositionSeconds => Position;

            public double LengthSeconds => Length;

            public string CurrentBlockName => string.Empty;

            public TapeRecordMode RecordMode => TapeRecordMode.None;

            public string Note => string.Empty;

            public int BlockCount => Blocks.Count;

            public void Play()
            {
            }

            public void Stop()
            {
            }

            public void Record()
            {
            }

            public void Rewind() => Position = 0;

            public void WindToEnd() => Position = Length;

            public void SeekSeconds(double seconds) => Position = seconds;

            public TapeBlockInfo GetBlock(int index) => Blocks[index];

            public void SeekBlock(int index) => Position = Blocks[index].StartSeconds;
        }

        private sealed class ByteDeckOnly : ITapeDeck
        {
            public long Position { get; set; }

            public long Length => 100;

            public int BitsPerSecond => 1200;

            public void Rewind() => Position = 0;
        }

        private sealed class ByteDeckWithKeys : FakeDeck, ITapeDeck
        {
            long ITapeDeck.Position { get; set; }

            long ITapeDeck.Length => 100;

            public int BitsPerSecond => 1200;
        }

        private sealed class ByteDeckMachine : ITapeDeckMachine
        {
            private readonly ITapeDeck _deck;

            public ByteDeckMachine(ITapeDeck deck)
            {
                _deck = deck;
            }

            public ITapeDeck? GetTapeDeck(string slotId, int unit) => _deck;
        }

        // A machine with a disk slot and a tape slot of two units, with a deck of sound in unit 1 only.
        private sealed class FakeMachine : IStorageMountable, ITapeDeckMachine
        {
            public readonly FakeDeck Deck = new FakeDeck();

            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots()
            {
                return new[]
                {
                    new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 2, "Floppy", new[] { ".dsk" }),
                    new StorageSlotDescriptor("tape", MachineMediaType.Tapes, 2, "Cassette", new[] { ".wav" }),
                };
            }

            public ITapeDeck? GetTapeDeck(string slotId, int unit) => null;

            public ITapeTransport? GetTapeTransport(string slotId, int unit)
            {
                return slotId == "tape" && unit == 1 ? Deck : null;
            }

            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly) => false;

            public bool MountFile(string slotId, int unit, string path, bool readOnly) => false;

            public bool Unmount(string slotId, int unit) => false;

            public bool IsMounted(string slotId, int unit) => false;

            public MountedMediaInfo? GetMountInfo(string slotId, int unit) => null;

            public int AutoMount(string mediaDirectory) => 0;

            public string? MediaProblem(string slotId, int unit, string path) => null;
        }
    }
}
