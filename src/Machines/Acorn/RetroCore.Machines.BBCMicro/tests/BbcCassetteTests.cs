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
    }
}
