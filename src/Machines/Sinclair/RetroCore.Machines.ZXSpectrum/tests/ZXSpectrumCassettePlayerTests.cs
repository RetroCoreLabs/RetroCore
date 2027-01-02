//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.ZXSpectrum.Tape;
using RetroCore.Testing;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The Spectrum's cassette deck through the shared cassette contract (<see cref="ITapeTransport"/>): the keys, the
    /// state, the real time, the named places, and the <c>tape.*</c> commands typed as a user types them.
    /// </summary>
    [TestFixture]
    public sealed class ZXSpectrumCassettePlayerTests
    {
        private const double TStatesPerSecond = 3_500_000.0;

        /// <summary>
        /// The machine gives the same deck for the keys as for the byte counter, and only for the tape slot.
        /// </summary>
        [Test]
        public void Machine_GivesItsDeckForTheKeys()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            ITapeDeckMachine decks = m;

            Assert.That(decks.GetTapeTransport(ZXSpectrumMachine.TapeSlotId, 0), Is.SameAs(m.TapeDeck));
            Assert.That(decks.GetTapeTransport(ZXSpectrumMachine.TapeSlotId, 1), Is.Null);
            Assert.That(decks.GetTapeTransport("floppy", 0), Is.Null);
        }

        /// <summary>
        /// Without a tape the deck says so, the play key does nothing, and the deck says where SAVE goes.
        /// </summary>
        [Test]
        public void NoTape_SaysSo_AndSaysWhereSaveGoes()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            ITapeTransport deck = m.TapeDeck;

            Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape));
            deck.Play();
            Assert.That(m.TapeDeck.IsPlaying, Is.False, "nothing to play");
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape));
            Assert.That(deck.MotorControlled, Is.False);
            Assert.That(deck.LengthSeconds, Is.EqualTo(0.0));
            Assert.That(deck.BlockCount, Is.EqualTo(0));

            Assert.That(deck.RecordMode, Is.EqualTo(TapeRecordMode.ByItself));
            Assert.That(deck.Note, Does.Contain("saved-001.tap").And.Contain("never written"));
            deck.Record();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape), "there is no record key");
        }

        /// <summary>
        /// The time is the real playing time of the pulses, and the named places are the headers with the time each
        /// starts at.
        /// </summary>
        [Test]
        public void Time_IsThePlayingTimeOfThePulses_AndHeadersAreTheNamedPlaces()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            byte[] tap = TwoPrograms();
            Assert.That(m.PutTapeIn("two.tap", tap, play: false, out string problem), Is.True, problem);
            ITapeTransport deck = m.TapeDeck;

            long[] times = BlockTimes(tap);
            Assert.That(times.Length, Is.EqualTo(4));
            long all = times[0] + times[1] + times[2] + times[3];
            Assert.That(deck.LengthSeconds, Is.EqualTo(all / TStatesPerSecond));
            Assert.That(deck.LengthSeconds, Is.GreaterThan(15.0), "two headers with five seconds of pilot tone each, and the pauses");

            Assert.That(deck.BlockCount, Is.EqualTo(2), "the data blocks have no name");
            Assert.That(m.TapeDeck.BlockCount, Is.EqualTo(4), "the deck itself counts every block");
            Assert.That(deck.GetBlock(0).Name, Is.EqualTo("ONE"));
            Assert.That(deck.GetBlock(0).StartSeconds, Is.EqualTo(0.0));
            Assert.That(deck.GetBlock(1).Name, Is.EqualTo("TWO"));
            Assert.That(deck.GetBlock(1).StartSeconds, Is.EqualTo((times[0] + times[1]) / TStatesPerSecond));
            Assert.Throws<ArgumentOutOfRangeException>(() => deck.GetBlock(2));
            Assert.Throws<ArgumentOutOfRangeException>(() => deck.SeekBlock(2));

            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped), "put in without play");
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));
            Assert.That(deck.CurrentBlockName, Is.EqualTo("ONE"));

            // One second of tape is 3 500 000 T-states, whatever the pulses are.
            deck.Play();
            m.TapeDeck.Advance(3_500_000);
            Assert.That(deck.PositionSeconds, Is.EqualTo(1.0));
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));

            // Into the second block: the name is still the one of the header before it.
            m.TapeDeck.Advance((int)(times[0] - 3_500_000) + 1000);
            Assert.That(m.TapeDeck.Position, Is.EqualTo(1));
            Assert.That(deck.PositionSeconds, Is.EqualTo((times[0] + 1000) / TStatesPerSecond));
            Assert.That(deck.CurrentBlockName, Is.EqualTo("ONE"));
        }

        /// <summary>
        /// While the machine runs, the time of a playing tape moves on; the stop key holds it and lowers the EAR
        /// input; the play key lets it go on.
        /// </summary>
        [Test]
        public void TimeMovesWhileTheMachinePlays_StopHoldsIt_PlayGoesOn()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            Assert.That(m.PutTapeIn("two.tap", TwoPrograms(), play: true, out string problem), Is.True, problem);
            ITapeTransport deck = m.TapeDeck;
            m.Reset();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));

            double last = deck.PositionSeconds;
            Assert.That(last, Is.EqualTo(0.0));
            int moved = 0;
            bool earWasHigh = false;
            for (int i = 0; i < 20; i++)
            {
                m.Run(50_000);
                double now = deck.PositionSeconds;
                Assert.That(now, Is.GreaterThanOrEqualTo(last), "a playing tape does not go back");
                if (now > last) moved++;
                last = now;
                earWasHigh |= (m.Bus.ReadIO(0xFEFE) & 0x40) != 0;
            }
            Assert.That(moved, Is.EqualTo(20), "the time moved in every run");
            Assert.That(earWasHigh, Is.True, "the pilot tone reached the EAR input");
            Assert.That(m.Ula.EarBit, Is.False, "the loudspeaker bit, which shares the pin, is low");

            // Stopped while the pilot tone is high, so that a low EAR input afterwards is the work of the stop key.
            for (int i = 0; i < 5000 && (m.Bus.ReadIO(0xFEFE) & 0x40) == 0; i++) m.Run(20);
            Assert.That(m.Bus.ReadIO(0xFEFE) & 0x40, Is.EqualTo(0x40));
            last = deck.PositionSeconds;

            deck.Stop();
            m.Run(50_000);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
            double held = deck.PositionSeconds;
            Assert.That(held, Is.EqualTo(last), "the stop key holds the tape at once");
            m.Run(200_000);
            Assert.That(deck.PositionSeconds, Is.EqualTo(held));
            Assert.That(m.Bus.ReadIO(0xFEFE) & 0x40, Is.EqualTo(0), "a stopped tape gives a low EAR input");
            Assert.That(deck.Note, Does.Not.Contain("stopped itself"));

            deck.Play();
            m.Run(50_000);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            Assert.That(deck.PositionSeconds, Is.GreaterThan(held));
        }

        /// <summary>
        /// A move to a time goes to the start of the block that plays then; rewind, wind to the end and a move to a
        /// named place leave the keys as they are.
        /// </summary>
        [Test]
        public void Seek_Rewind_AndWindToEnd_MoveTheTapeAndLeaveTheKeys()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            byte[] tap = TwoPrograms();
            Assert.That(m.PutTapeIn("two.tap", tap, play: true, out string problem), Is.True, problem);
            ITapeTransport deck = m.TapeDeck;
            long[] times = BlockTimes(tap);
            double secondBlock = times[0] / TStatesPerSecond;
            double thirdBlock = (times[0] + times[1]) / TStatesPerSecond;

            // A time in the middle of the second block: its start, because a block loads only from its pilot tone.
            deck.SeekSeconds(secondBlock + 0.5);
            Assert.That(m.TapeDeck.Position, Is.EqualTo(1));
            Assert.That(deck.PositionSeconds, Is.EqualTo(secondBlock));
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            Assert.That(FirstGaps(m.TapeDeck, 3), Is.EqualTo(new[] { 2168, 2168, 2168 }), "the pilot tone of that block");

            deck.SeekBlock(1);
            Assert.That(m.TapeDeck.Position, Is.EqualTo(2));
            Assert.That(deck.PositionSeconds, Is.EqualTo(thirdBlock));
            Assert.That(deck.CurrentBlockName, Is.EqualTo("TWO"));

            deck.WindToEnd();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
            Assert.That(deck.PositionSeconds, Is.EqualTo(deck.LengthSeconds));
            Assert.That(deck.CurrentBlockName, Is.EqualTo("TWO"));

            deck.SeekSeconds(1_000_000);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));

            deck.Rewind();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing), "the play key was down all the time");
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));
            Assert.That(deck.CurrentBlockName, Is.EqualTo("ONE"));

            deck.Stop();
            deck.SeekSeconds(thirdBlock + 1.0);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped), "stopped by hand stays stopped");
            Assert.That(deck.PositionSeconds, Is.EqualTo(thirdBlock));
            deck.WindToEnd();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
            deck.Rewind();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
            deck.SeekSeconds(-3);
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));
        }

        /// <summary>
        /// A tape that plays to its end says that it is at the end.
        /// </summary>
        [Test]
        public void PlayedToTheEnd_IsAtTheEnd()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            Assert.That(m.PutTapeIn("two.tap", TwoPrograms(), play: true, out string problem), Is.True, problem);
            ITapeTransport deck = m.TapeDeck;

            for (int i = 0; i < 200 && m.TapeDeck.IsPlaying; i++) m.TapeDeck.Advance(3_500_000);

            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
            Assert.That(deck.PositionSeconds, Is.EqualTo(deck.LengthSeconds));
        }

        /// <summary>
        /// A <c>.tzx</c> file: its group names and its texts are named places; a block that stops the tape gives the
        /// state Stopped with a note that says why, and the play key goes on.
        /// </summary>
        [Test]
        public void Tzx_GroupsAndTextsAreNamedPlaces_AndAStopBlockSaysWhy()
        {
            List<byte> tzx = new List<byte>();
            tzx.AddRange(Encoding.ASCII.GetBytes("ZXTape!"));
            tzx.Add(0x1A);
            tzx.Add(1);
            tzx.Add(20);
            AddTzxText(tzx, 0x30, "Side A");
            AddTzxText(tzx, 0x21, "Loader");
            AddTzxStandard(tzx, Header("GAME"));
            tzx.Add(0x22);
            tzx.Add(0x20);   // ID 20 with a pause of 0: stop the tape
            tzx.Add(0);
            tzx.Add(0);
            AddTzxText(tzx, 0x21, "Level 2");
            AddTzxStandard(tzx, TapFile.MakeBlock(0xFF, new byte[40]));
            tzx.Add(0x22);

            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            Assert.That(m.PutTapeIn("game.tzx", tzx.ToArray(), play: true, out string problem), Is.True, problem);
            ITapeTransport deck = m.TapeDeck;

            Assert.That(deck.BlockCount, Is.EqualTo(4));
            Assert.That(deck.GetBlock(0).Name, Is.EqualTo("Side A"));
            Assert.That(deck.GetBlock(1).Name, Is.EqualTo("Loader"));
            Assert.That(deck.GetBlock(2).Name, Is.EqualTo("GAME"));
            Assert.That(deck.GetBlock(3).Name, Is.EqualTo("Level 2"));
            Assert.That(deck.GetBlock(2).StartSeconds, Is.EqualTo(0.0), "marks take no time");
            double level2 = deck.GetBlock(3).StartSeconds;
            Assert.That(level2, Is.GreaterThan(5.0), "after the header with its pilot tone");

            for (int i = 0; i < 50 && m.TapeDeck.IsPlaying; i++) m.TapeDeck.Advance(3_500_000);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
            Assert.That(deck.Note, Does.Contain("stopped itself").And.Contain("saved-001.tap"));
            Assert.That(deck.PositionSeconds, Is.EqualTo(level2));

            deck.Play();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            Assert.That(deck.Note, Does.Not.Contain("stopped itself"));
            m.TapeDeck.Advance(3_500_000);
            Assert.That(deck.CurrentBlockName, Is.EqualTo("Level 2"));
            Assert.That(deck.PositionSeconds, Is.EqualTo(level2 + 1.0));

            // A move to a time inside the last block goes to that block, past the marks that take no time.
            deck.SeekSeconds(level2 + 0.5);
            Assert.That(deck.PositionSeconds, Is.EqualTo(level2));
            Assert.That(deck.CurrentBlockName, Is.EqualTo("Level 2"));
        }

        /// <summary>
        /// A name with a character that is no plain letter shows a question mark for it; a data block of 19 bytes is
        /// no header.
        /// </summary>
        [Test]
        public void HeaderName_ShowsOnlyPlainCharacters()
        {
            byte[] header = Header("a b");
            header[2 + 5] = 0x7F;   // the copyright sign of the Spectrum
            header[2 + 6] = 0x60;   // the pound sign of the Spectrum
            Assert.That(TapeGroupBlock.HeaderName(header), Is.EqualTo("a b  ??"));

            Assert.That(TapeGroupBlock.HeaderName(TapFile.MakeBlock(0xFF, new byte[17])), Is.Empty, "flag $FF: data");
            Assert.That(TapeGroupBlock.HeaderName(TapFile.MakeBlock(0x00, new byte[16])), Is.Empty, "18 bytes: no header");
            Assert.That(TapeGroupBlock.HeaderName(Header(string.Empty)), Is.Empty, "a name of blanks is no name");
        }

        /// <summary>
        /// The commands of the cassette deck, typed: they work the Spectrum's deck and say how it stands.
        /// </summary>
        [Test]
        public void TapeCommands_WorkTheDeck()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            TapeCommandBench bench = new TapeCommandBench(m);

            Assert.That(bench.Run("tape.status"), Is.True);
            Assert.That(bench.Lines[0], Is.EqualTo("tape (slot tape): No tape."));
            bench.Run("tape.play");
            Assert.That(bench.LastError, Does.Contain("no tape in the deck"));

            byte[] tap = TwoPrograms();
            long[] times = BlockTimes(tap);
            Assert.That(m.PutTapeIn("two.tap", tap, play: false, out string problem), Is.True, problem);

            bench.Lines.Clear();
            bench.Run("tape.status");
            string status = string.Join("\n", bench.Lines);
            Assert.That(bench.Lines[0], Does.StartWith("tape (slot tape): Stopped, 0:00 / 0:").And.EndWith(", at \"ONE\"."));
            Assert.That(status, Does.Contain("the computer does not switch it"));
            Assert.That(status, Does.Contain("Record: by itself, no key."));
            Assert.That(status, Does.Contain("Bytes: 0 of " + tap.Length));
            Assert.That(status, Does.Contain("saved-001.tap"));
            Assert.That(status, Does.Contain("place 1  0:00  ONE"));
            Assert.That(status, Does.Contain("place 2  " + TapeDecks.TimeText((times[0] + times[1]) / TStatesPerSecond) + "  TWO"));

            bench.Run("tape.play");
            Assert.That(m.TapeDeck.IsPlaying, Is.True);
            Assert.That(bench.LastLine, Does.Contain("Playing"));

            bench.Run("tape.seek two");
            Assert.That(m.TapeDeck.Position, Is.EqualTo(2));
            Assert.That(m.TapeDeck.IsPlaying, Is.True);
            Assert.That(bench.LastLine, Does.Contain("at \"TWO\""));

            bench.Run("tape.seek --place 1");
            Assert.That(m.TapeDeck.Position, Is.EqualTo(0));

            bench.Run("tape.seek 0:08");
            Assert.That(m.TapeDeck.Position, Is.EqualTo(1), "eight seconds is in the second block");

            bench.Run("tape.seek nowhere");
            Assert.That(bench.LastError, Does.Contain("no place 'nowhere'"));
            bench.Run("tape.seek --place 3");
            Assert.That(bench.LastError, Does.Contain("a number from 1 to 2"));
            bench.Run("tape.seek");
            Assert.That(bench.LastError, Does.Contain("One of them, not both"));
            bench.Run("tape.seek 5 --place 1");
            Assert.That(bench.LastError, Does.Contain("One of them, not both"));
            Assert.That(m.TapeDeck.Position, Is.EqualTo(1), "a refused move leaves the tape");

            bench.Run("tape.stop");
            Assert.That(m.TapeDeck.IsPlaying, Is.False);
            Assert.That(bench.LastLine, Does.Contain("Stopped"));

            bench.Run("tape.end");
            Assert.That(m.TapeDeck.IsAtEnd, Is.True);
            Assert.That(bench.LastLine, Does.Contain("At the end"));

            bench.Run("tape.rewind");
            Assert.That(m.TapeDeck.Position, Is.EqualTo(0));
            Assert.That(m.TapeDeck.IsPlaying, Is.False, "stopped by hand stays stopped");

            int errors = bench.Errors.Count;
            bench.Run("tape.record");
            Assert.That(bench.Errors.Count, Is.EqualTo(errors), "not an error: the deck records by itself");
            Assert.That(bench.LastLine, Does.Contain("records by itself").And.Contain("saved-001.tap"));

            bench.Run("tape.status --slot floppy");
            Assert.That(bench.LastError, Does.Contain("floppy"));
        }

        // Two programs, each a header and a data block, as the bytes of a .tap file.
        private static byte[] TwoPrograms()
        {
            return TapFile.Write(new[] { Header("ONE"), TapFile.MakeBlock(0xFF, new byte[300]), Header("TWO"), TapFile.MakeBlock(0xFF, new byte[500]) });
        }

        // A header block of 19 bytes: the flag 0, the kind 0, ten characters of name, six more bytes, the checksum.
        private static byte[] Header(string name)
        {
            byte[] body = new byte[17];
            for (int i = 0; i < 10; i++) body[1 + i] = (byte)(i < name.Length ? name[i] : ' ');
            return TapFile.MakeBlock(0x00, body);
        }

        // The playing time of each block of a .tap file in T-states, counted by playing each block alone.
        private static long[] BlockTimes(byte[] tap)
        {
            TapeBlock[] blocks = TapFile.Read(tap);
            long[] times = new long[blocks.Length];
            for (int i = 0; i < blocks.Length; i++)
            {
                TapeSignal unheard = default;
                blocks[i].Restart();
                while (blocks[i].NextPulse(ref unheard, out int duration)) times[i] += duration;
            }
            return times;
        }

        // The first gaps between the edges of the signal from where the deck stands.
        private static int[] FirstGaps(TapeDeck deck, int count)
        {
            int[] gaps = new int[count];
            int found = 0;
            bool level = deck.Level;
            int since = 0;
            for (int t = 0; t < 10_000_000 && found < count; t++)
            {
                deck.Advance(1);
                since++;
                if (deck.Level != level)
                {
                    level = deck.Level;
                    gaps[found++] = since;
                    since = 0;
                }
            }
            return gaps;
        }

        // A .tzx block that is one length byte and a text: ID 21 (group start) and ID 30 (text description).
        private static void AddTzxText(List<byte> tzx, byte id, string text)
        {
            tzx.Add(id);
            tzx.Add((byte)text.Length);
            tzx.AddRange(Encoding.ASCII.GetBytes(text));
        }

        // A .tzx block ID 10, standard speed data: the pause in milliseconds, the length, the bytes.
        private static void AddTzxStandard(List<byte> tzx, byte[] block)
        {
            tzx.Add(0x10);
            tzx.Add(0xE8);
            tzx.Add(0x03);
            tzx.Add((byte)(block.Length & 0xFF));
            tzx.Add((byte)(block.Length >> 8));
            tzx.AddRange(block);
        }
    }
}
