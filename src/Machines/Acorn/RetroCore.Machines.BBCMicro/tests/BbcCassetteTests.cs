//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Tests for the cassette stack: the UEF parser (plain + gzip), the
    /// <see cref="BbcCassette"/> byte stream, and the machine's cassette→ACIA feed.
    /// </summary>
    [TestFixture]
    public class BbcCassetteTests
    {
        // A synthetic UEF: a &0100 implicit-data block {2A,2B,2C} and a &0104
        // defined-format block whose 3-byte descriptor precedes data {55,66}.
        private static readonly byte[] ExpectedBytes = { 0x2A, 0x2B, 0x2C, 0x55, 0x66 };

        private static byte[] BuildUef()
        {
            List<byte> b = new List<byte>();
            foreach (char c in "UEF File!") b.Add((byte)c);
            b.Add(0x00);           // signature terminator
            b.Add(0x0A); b.Add(0x00);   // version 0.10
            AddChunk(b, 0x0100, new byte[] { 0x2A, 0x2B, 0x2C });
            AddChunk(b, 0x0104, new byte[] { 0x08, 0x00, 0x01, 0x55, 0x66 });
            // A tone chunk carrying no tape data — must be skipped.
            AddChunk(b, 0x0110, new byte[] { 0x00, 0x05 });
            return b.ToArray();
        }

        private static void AddChunk(List<byte> b, int id, byte[] data)
        {
            b.Add((byte)(id & 0xFF));
            b.Add((byte)((id >> 8) & 0xFF));
            int len = data.Length;
            b.Add((byte)(len & 0xFF));
            b.Add((byte)((len >> 8) & 0xFF));
            b.Add((byte)((len >> 16) & 0xFF));
            b.Add((byte)((len >> 24) & 0xFF));
            b.AddRange(data);
        }

        private static byte[] Gzip(byte[] raw)
        {
            using MemoryStream ms = new MemoryStream();
            using (GZipStream gz = new GZipStream(ms, CompressionMode.Compress))
                gz.Write(raw, 0, raw.Length);
            return ms.ToArray();
        }

        // ── UEF parser ───────────────────────────────────────────────────────────

        [Test]
        public void UefParser_ExtractsTapeBytes_FromBothChunkTypes()
        {
            byte[] result = UefParser.Parse(BuildUef());
            Assert.That(result, Is.EqualTo(ExpectedBytes));
        }

        [Test]
        public void UefParser_HandlesGzippedImages()
        {
            byte[] result = UefParser.Parse(Gzip(BuildUef()));
            Assert.That(result, Is.EqualTo(ExpectedBytes));
        }

        [Test]
        public void UefParser_RejectsNonUefData()
        {
            Assert.Throws<ArgumentException>(() => UefParser.Parse(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }));
        }

        // ── BbcCassette ──────────────────────────────────────────────────────────

        [Test]
        public void Cassette_LoadStreamsBytesInOrder_ThenEndsOfTape()
        {
            BbcCassette tape = new BbcCassette();
            tape.LoadFromBytes(BuildUef());

            Assert.That(tape.IsMounted, Is.True);
            Assert.That(tape.MotorRunning, Is.True, "mounting a tape starts the motor");
            Assert.That(tape.Length, Is.EqualTo(ExpectedBytes.Length));

            for (int i = 0; i < ExpectedBytes.Length; i++)
            {
                Assert.That(tape.TryReadByte(out byte v), Is.True);
                Assert.That(v, Is.EqualTo(ExpectedBytes[i]));
            }
            Assert.That(tape.HasData, Is.False);
            Assert.That(tape.TryReadByte(out _), Is.False, "no bytes past end of tape");
        }

        [Test]
        public void Cassette_RewindAndUnload()
        {
            BbcCassette tape = new BbcCassette();
            tape.LoadFromBytes(BuildUef());
            tape.TryReadByte(out _);
            tape.Rewind();
            Assert.That(tape.Position, Is.EqualTo(0));

            tape.Unload();
            Assert.That(tape.IsMounted, Is.False);
            Assert.That(tape.MotorRunning, Is.False);
            Assert.That(tape.HasData, Is.False);
        }

        // ── Machine integration: the run loop feeds the tape into the ACIA ───────

        [Test]
        public void Machine_WithMotorRunning_FeedsTapeBytesDuringRun()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            m.Cassette.LoadFromBytes(BuildUef());
            m.Reset();

            Assert.That(m.Cassette.Position, Is.EqualTo(0));
            m.Run(200_000);   // plenty of cycles for several cassette bytes
            // The feed loop consumed bytes off the tape (proves the wiring runs).
            Assert.That(m.Cassette.Position, Is.GreaterThan(0));
        }

        [Test]
        public void Machine_MotorStopped_DoesNotAdvanceTape()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            m.Cassette.LoadFromBytes(BuildUef());
            m.Cassette.MotorRunning = false;
            m.Reset();

            m.Run(200_000);
            Assert.That(m.Cassette.Position, Is.EqualTo(0), "a stopped motor must not play the tape");
        }

        // ── The keys, the state and the time of the cassette row ────────────────

        // A UEF with one &0100 chunk of 600 data bytes: five seconds at 120 bytes a second.
        private static byte[] BuildFiveSecondUef()
        {
            List<byte> b = new List<byte>();
            string mark = "UEF File!";
            for (int i = 0; i < mark.Length; i++) b.Add((byte)mark[i]);
            b.Add(0x00);
            b.Add(0x0A);
            b.Add(0x00);
            byte[] data = new byte[600];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)i;
            AddChunk(b, 0x0100, data);
            return b.ToArray();
        }

        [Test]
        public void Player_KeysStateAndTime()
        {
            BbcCassette tape = new BbcCassette();
            ITapeTransport deck = tape;

            Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape));
            deck.Play();
            Assert.That(tape.MotorRunning, Is.False, "nothing to play");
            Assert.That(deck.Note, Is.Empty);

            tape.LoadFromBytes(BuildFiveSecondUef());
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing), "a tape that goes in plays");
            Assert.That(deck.MotorControlled, Is.False, "the motor line of the computer is not modelled");
            Assert.That(deck.LengthSeconds, Is.EqualTo(5.0));
            Assert.That(deck.PositionSeconds, Is.EqualTo(0.0));
            Assert.That(deck.RecordMode, Is.EqualTo(TapeRecordMode.None));
            Assert.That(deck.Note, Does.Contain("does not record"));
            Assert.That(deck.BlockCount, Is.EqualTo(0));
            Assert.That(deck.CurrentBlockName, Is.Empty);
            Assert.Throws<ArgumentOutOfRangeException>(() => deck.GetBlock(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => deck.SeekBlock(0));

            for (int i = 0; i < 120; i++) tape.TryReadByte(out _);
            Assert.That(deck.PositionSeconds, Is.EqualTo(1.0), "120 bytes are a second");

            deck.Stop();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
            Assert.That(tape.MotorRunning, Is.False);
            deck.Record();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped), "there is no record key");
            deck.Play();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));

            deck.SeekSeconds(2.5);
            Assert.That(tape.Position, Is.EqualTo(300));
            Assert.That(tape.TryReadByte(out byte next), Is.True);
            Assert.That(next, Is.EqualTo((byte)(300 & 0xFF)), "the byte at that place");
            deck.SeekSeconds(-1);
            Assert.That(tape.Position, Is.EqualTo(0));
            deck.SeekSeconds(99);
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
            Assert.That(deck.PositionSeconds, Is.EqualTo(5.0));

            deck.Rewind();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing), "the play key stayed down");
            deck.WindToEnd();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));

            tape.Unload();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape));
        }

        [Test]
        public void Machine_GivesTheDeck_TimeMovesWhileItRuns_AndStopHoldsIt()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ITapeDeckMachine decks = m;
            Assert.That(decks.GetTapeDeck("tape", 0), Is.Null, "this deck has no byte counter");
            ITapeTransport deck = decks.GetTapeTransport("tape", 0)!;
            Assert.That(deck, Is.SameAs(m.Cassette));
            Assert.That(decks.GetTapeTransport("tape", 1), Is.Null);
            Assert.That(decks.GetTapeTransport("disk", 0), Is.Null);
            Assert.That(TapeDecks.TryFind(m, null, 0, out ITapeTransport? found, out string slot, out int unit, out string problem), Is.True, problem);
            Assert.That(found, Is.SameAs(m.Cassette));
            Assert.That(slot, Is.EqualTo("tape"));
            Assert.That(unit, Is.EqualTo(0));

            m.Cassette.LoadFromBytes(BuildFiveSecondUef());
            m.Reset();
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));

            double last = 0.0;
            int moved = 0;
            for (int i = 0; i < 10; i++)
            {
                m.Run(100_000);
                double now = deck.PositionSeconds;
                Assert.That(now, Is.GreaterThanOrEqualTo(last));
                if (now > last) moved++;
                last = now;
            }
            Assert.That(moved, Is.EqualTo(10), "the time moved in every run");

            deck.Stop();
            m.Run(300_000);
            Assert.That(deck.PositionSeconds, Is.EqualTo(last), "the stop key holds the tape");
            Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));

            deck.Play();
            m.Run(300_000);
            Assert.That(deck.PositionSeconds, Is.GreaterThan(last));
        }
    }
}
