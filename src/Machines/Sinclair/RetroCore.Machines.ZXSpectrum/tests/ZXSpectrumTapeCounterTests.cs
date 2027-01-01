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
using RetroCore.Machines.ZXSpectrum.Tape;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The tape counter that the storage window shows for the Spectrum's cassette deck, through
    /// <see cref="ITapeDeckMachine"/> and <see cref="ITapeDeck"/>: what the numbers are for each kind of tape file, and
    /// that the rewind key and the bar really move the tape.
    /// </summary>
    [TestFixture]
    public sealed class ZXSpectrumTapeCounterTests
    {
        // A header block and a block of 6912 bytes (a screen), as bytes of a .tap file: 2 + 19 and 2 + 6914 bytes.
        private const int HeaderInFile = 21;
        private const int ScreenInFile = 6916;

        /// <summary>
        /// The machine gives its deck for the tape slot, unit 0, and for nothing else.
        /// </summary>
        [Test]
        public void Machine_GivesItsDeckForTheTapeSlot()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            ITapeDeckMachine decks = m;

            Assert.That(decks.GetTapeDeck(ZXSpectrumMachine.TapeSlotId, 0), Is.SameAs(m.TapeDeck));
            Assert.That(decks.GetTapeDeck(ZXSpectrumMachine.TapeSlotId, 1), Is.Null);
            Assert.That(decks.GetTapeDeck("floppy", 0), Is.Null);

            ITapeDeck empty = decks.GetTapeDeck(ZXSpectrumMachine.TapeSlotId, 0)!;
            Assert.That(empty.Length, Is.EqualTo(0));
            Assert.That(empty.Position, Is.EqualTo(0));
            Assert.That(empty.BitsPerSecond, Is.EqualTo(3_500_000 / (855 + 1710)), "without a tape: the speed of the ROM's own blocks");
        }

        /// <summary>
        /// A standard <c>.tap</c>: the length is the size of the file, the time shown for the end of the tape is the
        /// real playing time, and the time shown at the start of the second block is about six seconds short, because
        /// the pilot tone and the pause of the header take time and no bytes. The numbers are printed.
        /// </summary>
        [Test]
        public void TapeCounter_StandardTap_TimeIsRightAtTheEndAndSixSecondsOffAfterTheHeader()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            byte[] tap = HeaderAndScreen();
            Assert.That(m.PutTapeIn("screen.tap", tap, play: false, out string problem), Is.True, problem);
            ITapeDeck deck = ((ITapeDeckMachine)m).GetTapeDeck(ZXSpectrumMachine.TapeSlotId, 0)!;

            Assert.That(deck.Length, Is.EqualTo(tap.Length));
            Assert.That(deck.Length, Is.EqualTo(HeaderInFile + ScreenInFile));

            // The header block by the ROM's numbers: 8063 pilot pulses of 2168, sync 667 and 735, 19 bytes of bits,
            // and the pause of one second.
            long headerTime = 0;
            TapeBlock[] header = TapFile.Read(tap.AsSpan(0, HeaderInFile));
            TapeSignal unheard = default;
            header[0].Restart();
            while (header[0].NextPulse(ref unheard, out int duration)) headerTime += duration;
            Assert.That(headerTime, Is.GreaterThan((8063L * 2168) + 667 + 735 + 3_500_000));

            double realEnd = m.TapeDeck.PlayingTime / 3_500_000.0;
            double shownEnd = deck.Length * 8.0 / deck.BitsPerSecond;
            double realSecondBlock = headerTime / 3_500_000.0;
            double shownSecondBlock = HeaderInFile * 8.0 / deck.BitsPerSecond;
            TestContext.Out.WriteLine(
                "bits per second " + deck.BitsPerSecond + "; end of tape: real " + realEnd.ToString("F2") + " s, shown " + shownEnd.ToString("F2")
                + " s; start of block 2: real " + realSecondBlock.ToString("F2") + " s, shown " + shownSecondBlock.ToString("F2") + " s");

            Assert.That(Math.Abs(shownEnd - realEnd), Is.LessThan(0.05), "the time of the whole tape is right");
            Assert.That(realSecondBlock - shownSecondBlock, Is.InRange(5.5, 6.5), "in between the shown time is short by the pilot tone and the pause");
        }

        /// <summary>
        /// While the tape plays in the machine the position moves on, and it never passes the length.
        /// </summary>
        [Test]
        public void Position_MovesWhileTheMachinePlaysTheTape()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            Assert.That(m.PutTapeIn("screen.tap", HeaderAndScreen(), play: true, out string problem), Is.True, problem);
            ITapeDeck deck = ((ITapeDeckMachine)m).GetTapeDeck(ZXSpectrumMachine.TapeSlotId, 0)!;
            m.Reset();

            long last = deck.Position;
            Assert.That(last, Is.EqualTo(0));
            int moved = 0;
            for (int i = 0; i < 400 && deck.Position < HeaderInFile + 1000; i++)
            {
                m.Run(50_000);
                long now = deck.Position;
                Assert.That(now, Is.GreaterThanOrEqualTo(last), "a playing tape does not go back");
                Assert.That(now, Is.LessThanOrEqualTo(deck.Length));
                if (now > last) moved++;
                last = now;
            }

            Assert.That(last, Is.GreaterThanOrEqualTo(HeaderInFile + 1000), "the tape came into the second block");
            Assert.That(moved, Is.GreaterThan(20), "the position moved step by step, also inside a block");
        }

        /// <summary>
        /// The rewind key: the tape is at 0 and plays from its first pulse. A tape that was stopped by hand is wound
        /// back too and stays stopped.
        /// </summary>
        [Test]
        public void Rewind_GoesToTheStart_AndPlaysUnlessStoppedByHand()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            Assert.That(m.PutTapeIn("screen.tap", HeaderAndScreen(), play: true, out string problem), Is.True, problem);
            ITapeDeck deck = ((ITapeDeckMachine)m).GetTapeDeck(ZXSpectrumMachine.TapeSlotId, 0)!;
            m.TapeDeck.Advance(30_000_000);
            Assert.That(deck.Position, Is.GreaterThan(HeaderInFile));

            deck.Rewind();

            Assert.That(deck.Position, Is.EqualTo(0));
            Assert.That(m.TapeDeck.IsPlaying, Is.True);
            Assert.That(FirstGaps(m.TapeDeck, 5), Is.EqualTo(new[] { 2168, 2168, 2168, 2168, 2168 }), "the pilot tone of the header");

            m.TapeDeck.Advance(30_000_000);
            m.StopTape();
            deck.Rewind();
            Assert.That(deck.Position, Is.EqualTo(0));
            Assert.That(m.TapeDeck.IsPlaying, Is.False, "stopped by hand stays stopped");
        }

        /// <summary>
        /// The bar set to the middle of the second block of a <c>.tap</c>: the tape goes to the start of that block,
        /// and the next pulses are its pilot tone, sync pulses and first bits - the same as that block played alone.
        /// </summary>
        [Test]
        public void Position_InTheMiddleOfATapBlock_GoesToTheStartOfThatBlock()
        {
            byte[] tap = HeaderAndScreen();
            TapeDeck deck = new TapeDeck(TapFile.Read(tap));
            ITapeDeck counter = deck;
            deck.Play();

            counter.Position = HeaderInFile + (ScreenInFile / 2);

            Assert.That(counter.Position, Is.EqualTo(HeaderInFile), "the start of the block that holds the place");
            Assert.That(deck.Position, Is.EqualTo(1), "block 2");
            Assert.That(deck.IsPlaying, Is.True);

            TapeDeck alone = new TapeDeck(TapFile.Read(tap.AsSpan(HeaderInFile)));
            alone.Play();
            // 3223 pilot pulses (a data block), two sync pulses and the first bits.
            int[] expected = FirstGaps(alone, 3223 + 2 + 40);
            int[] got = FirstGaps(deck, 3223 + 2 + 40);
            Assert.That(expected[0], Is.EqualTo(2168));
            Assert.That(expected[3223], Is.EqualTo(667));
            Assert.That(expected[3224], Is.EqualTo(735));
            Assert.That(got, Is.EqualTo(expected));
        }

        /// <summary>
        /// The same in a <c>.tzx</c>: a place inside a block - also its last byte - gives the start of that block, and
        /// the next pulses are that block's.
        /// </summary>
        [Test]
        public void Position_InTheMiddleOfATzxBlock_GoesToTheStartOfThatBlock()
        {
            byte[] head = Join(Ascii("ZXTape!"), new byte[] { 0x1A, 1, 20 });                      // 10 bytes
            byte[] text = new byte[] { 0x30, 2, (byte)'h', (byte)'i' };                            // at 10, 4 bytes
            byte[] tone = Join(new byte[] { 0x12 }, Word(1000), Word(50));                         // at 14, 5 bytes
            byte[] rom = Join(new byte[] { 0x10 }, Word(100), Word(4), new byte[] { 0xFF, 1, 2, 0xFC });   // at 19, 9 bytes
            byte[] pulses = Join(new byte[] { 0x13, 3 }, Word(300), Word(400), Word(500));         // at 28, 8 bytes
            TapeDeck deck = new TapeDeck(TzxFile.Read(Join(head, text, tone, rom, pulses)));
            ITapeDeck counter = deck;
            deck.Play();

            Assert.That(counter.Length, Is.EqualTo(36), "the size of the file");

            counter.Position = 33;
            Assert.That(counter.Position, Is.EqualTo(28));
            Assert.That(FirstGaps(deck, 2), Is.EqualTo(new[] { 300, 400 }), "the pulse sequence");

            counter.Position = 27;
            Assert.That(counter.Position, Is.EqualTo(19), "the last byte of the standard block is still that block");
            Assert.That(FirstGaps(deck, 3), Is.EqualTo(new[] { 2168, 2168, 2168 }), "its pilot tone");

            counter.Position = 16;
            Assert.That(counter.Position, Is.EqualTo(14));
            Assert.That(FirstGaps(deck, 4), Is.EqualTo(new[] { 1000, 1000, 1000, 1000 }), "the pure tone");

            counter.Position = 5;
            Assert.That(counter.Position, Is.EqualTo(10), "inside the header of the file: the first block, which is a text and takes no time");
            Assert.That(FirstGaps(deck, 2), Is.EqualTo(new[] { 1000, 1000 }), "so the tone is what plays");
        }

        /// <summary>
        /// A <c>.pzx</c> counts the same way: each block with its tag and size.
        /// </summary>
        [Test]
        public void Position_InAPzx_GoesToTheStartOfTheBlock()
        {
            byte[] first = PzxBlock("PZXT", new byte[] { 1, 0 });                                   // at 0, 10 bytes
            byte[] one = PzxBlock("PULS", Word(0x8000 + 20), Word(700));                            // at 10, 12 bytes
            byte[] two = PzxBlock("PULS", Word(0x8000 + 20), Word(900));                            // at 22, 12 bytes
            TapeDeck deck = new TapeDeck(PzxFile.Read(Join(first, one, two)));
            ITapeDeck counter = deck;
            deck.Play();

            Assert.That(counter.Length, Is.EqualTo(34));
            counter.Position = 30;
            Assert.That(counter.Position, Is.EqualTo(22));
            Assert.That(FirstGaps(deck, 3), Is.EqualTo(new[] { 900, 900, 900 }));
        }

        /// <summary>
        /// A <c>.csw</c> file is one recording with no blocks in it, so the bar moves inside it: the tape goes to the
        /// pulse at that share of the playing time.
        /// </summary>
        [Test]
        public void Position_InACsw_GoesToThePulseAtThatShareOfTheTime()
        {
            // Version 1: the header of 32 bytes, 44100 Hz, RLE; 1000 pulses of 10 samples each.
            byte[] head = new byte[0x20];
            Ascii("Compressed Square Wave").CopyTo(head, 0);
            head[0x16] = 0x1A; head[0x17] = 1; head[0x18] = 1;
            head[0x19] = 0x44; head[0x1A] = 0xAC;   // 44100
            head[0x1B] = 1;
            byte[] data = new byte[1000];
            Array.Fill(data, (byte)10);
            byte[] file = Join(head, data);
            TapeDeck deck = new TapeDeck(CswFile.Read(file));
            ITapeDeck counter = deck;
            deck.Play();

            Assert.That(counter.Length, Is.EqualTo(file.Length));
            long half = file.Length / 2;
            counter.Position = half;

            Assert.That(deck.IsPlaying, Is.True);
            Assert.That(counter.Position, Is.InRange(half - 2, half + 2), "inside the recording, not at its start");

            // About half of the 1000 pulses are left to play.
            int left = 0;
            bool level = deck.Level;
            for (int t = 0; t < 2_000_000 && deck.IsPlaying; t++)
            {
                deck.Advance(1);
                if (deck.Level != level)
                {
                    level = deck.Level;
                    left++;
                }
            }
            Assert.That(left, Is.InRange(480, 520));
        }

        /// <summary>
        /// The wind-to-end key and the edges: a place at or past the length is the end, where the tape stops; a place
        /// below 0 is the start; a tape that stands at its end plays again when it is moved back.
        /// </summary>
        [Test]
        public void Position_AtTheEndStops_AndMovedBackPlaysAgain()
        {
            TapeDeck deck = new TapeDeck(TapFile.Read(HeaderAndScreen()));
            ITapeDeck counter = deck;
            deck.Play();

            counter.Position = counter.Length;
            Assert.That(counter.Position, Is.EqualTo(counter.Length));
            Assert.That(deck.IsPlaying, Is.False);
            Assert.That(deck.StopCause, Is.EqualTo(TapeStopCause.EndOfTape));
            Assert.That(deck.IsAtEnd, Is.True);

            counter.Position = counter.Length + 500;
            Assert.That(counter.Position, Is.EqualTo(counter.Length), "clamped to the length");

            counter.Position = HeaderInFile + 3;
            Assert.That(deck.IsPlaying, Is.True, "the row has no play key: a tape moved back from its end plays");
            Assert.That(counter.Position, Is.EqualTo(HeaderInFile));

            counter.Position = -7;
            Assert.That(counter.Position, Is.EqualTo(0), "clamped to 0");
            Assert.That(deck.Position, Is.EqualTo(0));

            // A tape that ran to its end by playing is moved back the same way.
            deck.Advance(int.MaxValue);
            Assert.That(deck.StopCause, Is.EqualTo(TapeStopCause.EndOfTape));
            Assert.That(counter.Position, Is.EqualTo(counter.Length));
            counter.Rewind();
            Assert.That(deck.IsPlaying, Is.True);
            Assert.That(counter.Position, Is.EqualTo(0));
        }

        /// <summary>
        /// Inside a block the position goes on by the share of the block's time that has played.
        /// </summary>
        [Test]
        public void Position_InsideABlock_FollowsThePlayingTime()
        {
            TapeDeck deck = new TapeDeck(TapFile.Read(HeaderAndScreen()));
            ITapeDeck counter = deck;
            deck.Play();
            deck.Advance(0);

            long headerTime = 0;
            TapeBlock[] header = TapFile.Read(HeaderAndScreen().AsSpan(0, HeaderInFile));
            TapeSignal unheard = default;
            while (header[0].NextPulse(ref unheard, out int duration)) headerTime += duration;

            deck.Advance((int)(headerTime / 2));
            Assert.That(counter.Position, Is.InRange((HeaderInFile / 2) - 1, (HeaderInFile / 2) + 1), "half of the header's time: half of its bytes");

            deck.Advance((int)(headerTime - (headerTime / 2)) + 10);
            Assert.That(counter.Position, Is.InRange(HeaderInFile, HeaderInFile + 1), "the second block has begun");
        }

        /// <summary>
        /// A tape that is sent in pieces grows: the length is what has come in as whole blocks.
        /// </summary>
        [Test]
        public void Length_OfAStreamedTape_GrowsWithItsBlocks()
        {
            byte[] tap = HeaderAndScreen();
            TapeDeck deck = new TapeDeck();
            ITapeDeck counter = deck;
            deck.BeginStream();
            deck.Play();

            deck.FeedStream(tap.AsSpan(0, HeaderInFile + 100));
            Assert.That(counter.Length, Is.EqualTo(HeaderInFile), "the second block is not whole yet");
            deck.FeedStream(tap.AsSpan(HeaderInFile + 100));
            deck.EndStream();
            Assert.That(counter.Length, Is.EqualTo(tap.Length));

            counter.Position = HeaderInFile + 50;
            Assert.That(counter.Position, Is.EqualTo(HeaderInFile));
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        private static byte[] HeaderAndScreen()
        {
            byte[] header = new byte[17];
            header[0] = 3;   // CODE
            for (int i = 1; i <= 10; i++) header[i] = (byte)' ';
            header[11] = 0x00; header[12] = 0x1B;   // 6912 bytes
            header[13] = 0x00; header[14] = 0x40;   // at $4000
            byte[] screen = new byte[6912];
            for (int i = 0; i < screen.Length; i++) screen[i] = (byte)(i * 7);
            return TapFile.Write(new[] { TapFile.MakeBlock(0x00, header), TapFile.MakeBlock(0xFF, screen) });
        }

        // The lengths of the first stretches of equal level that the deck plays from where it stands, T-state by
        // T-state, as the EAR input sees them.
        private static int[] FirstGaps(TapeDeck deck, int count)
        {
            List<int> gaps = new List<int>();
            deck.Advance(0);
            bool level = deck.Level;
            int length = 0;
            for (long t = 0; t < 40_000_000 && gaps.Count < count && deck.IsPlaying; t++)
            {
                deck.Advance(1);
                length++;
                if (deck.Level != level)
                {
                    gaps.Add(length);
                    level = deck.Level;
                    length = 0;
                }
            }
            return gaps.ToArray();
        }

        private static byte[] PzxBlock(string tag, params byte[][] fields)
        {
            byte[] body = Join(fields);
            return Join(Ascii(tag), new[] { (byte)body.Length, (byte)(body.Length >> 8), (byte)0, (byte)0 }, body);
        }

        private static byte[] Word(int value) => new[] { (byte)value, (byte)(value >> 8) };

        private static byte[] Ascii(string text) => System.Text.Encoding.ASCII.GetBytes(text);

        private static byte[] Join(params byte[][] parts)
        {
            int length = 0;
            for (int i = 0; i < parts.Length; i++) length += parts[i].Length;
            byte[] all = new byte[length];
            int at = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i].CopyTo(all, at);
                at += parts[i].Length;
            }
            return all;
        }
    }
}
