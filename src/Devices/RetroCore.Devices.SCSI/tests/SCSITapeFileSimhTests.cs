//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using RetroCore.Buses.SCSI;
using RetroCore.Devices.SCSI;

using NUnit.Framework;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// The SIMH standard tape format: each record is a 4-byte little-endian length, the data, one
    /// pad byte when the length is odd, and the length again; a zero word is a tape mark.
    /// </summary>
    /// <remarks>
    /// Source: "SIMH Magtape Representation and Handling" (Bob Supnik). The bitsavers Sun-2 SunOS 3.5
    /// tapes are in this format; walked record by record on 2026-11-01, each is 512-byte records,
    /// a tape mark after every file and two at the end, with nothing after them.
    /// The images here are written by the tests, so nothing is skipped when a file is missing.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public sealed class SCSITapeFileSimhTests
    {
        private string _dir = string.Empty;

        private delegate void TapeWriter(BinaryWriter w);

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "simh-tape-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }

        [Test]
        public void Load_ReadsRecordsAndTapeMarks_InOrder_WithOddLengthsPadded()
        {
            // The same tape as the CPTP sample (test.cptp), closed the way the real tapes are: two
            // tape marks. "ABCDE" and "XYZ" are odd, so each is followed by a pad byte.
            string path = Write("sample.tap", w =>
            {
                Record(w, "0123456789");
                Record(w, "ABCDE");
                Mark(w);
                Record(w, "HELLO!!X");
                Mark(w);
                Record(w, "XYZ");
                Mark(w);
                Mark(w);
            });

            using TapeFile tape = new TapeFile();

            Assert.That(tape.Load(path), Is.True);
            Assert.That(tape.Format, Is.EqualTo(TapeFormat.Simh));
            Assert.That(tape.CptpRecordCount, Is.EqualTo(8), "4 data records and 4 tape marks");
            AssertRead(tape, "0123456789");
            AssertRead(tape, "ABCDE");
            AssertMark(tape);
            AssertRead(tape, "HELLO!!X");
            AssertMark(tape);
            AssertRead(tape, "XYZ");
            AssertMark(tape);
            AssertMark(tape);
            byte[] buf = new byte[64];
            (TapeStatus status, uint _) = tape.ReadBlock(buf, (uint)buf.Length);
            Assert.That(status, Is.EqualTo(TapeStatus.EndOfData));

            tape.Rewind(false);
            AssertRead(tape, "0123456789");
        }

        [Test]
        public void SpaceFilemarks_SkipsToTheSecondFile()
        {
            string path = Write("files.tap", w =>
            {
                Record(w, "first");
                Mark(w);
                Record(w, "second");
                Mark(w);
            });
            using TapeFile tape = new TapeFile();
            Assert.That(tape.Load(path), Is.True);

            (TapeStatus status, uint skipped) = tape.SpaceFilemarks(1);

            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(skipped, Is.EqualTo(1u));
            AssertRead(tape, "second");
        }

        [Test]
        public void FixedBlockReads_Take512ByteBlocks_AsTheSun2TapeDriveDoes()
        {
            byte[] a = Pattern(512, 1);
            byte[] b = Pattern(512, 2);
            string path = Write("blocks.tap", w =>
            {
                Record(w, a);
                Record(w, b);
                Mark(w);
            });
            using TapeFile tape = new TapeFile();
            Assert.That(tape.Load(path), Is.True);
            byte[] buf = new byte[512];

            (TapeStatus s1, uint n1) = tape.ReadFixedBlock(buf, 512);
            Assert.That(s1, Is.EqualTo(TapeStatus.Ok));
            Assert.That(n1, Is.EqualTo(512u));
            Assert.That(buf, Is.EqualTo(a));
            (TapeStatus s2, uint _) = tape.ReadFixedBlock(buf, 512);
            Assert.That(s2, Is.EqualTo(TapeStatus.Ok));
            Assert.That(buf, Is.EqualTo(b));
            (TapeStatus s3, uint _) = tape.ReadFixedBlock(buf, 512);
            Assert.That(s3, Is.EqualTo(TapeStatus.Filemark));
        }

        [Test]
        public void EraseGapsAreSkipped_AndEndOfMediumEndsTheTape()
        {
            string path = Write("gaps.tap", w =>
            {
                Word(w, 0xFFFFFFFE);
                Record(w, "after a gap");
                Word(w, 0xFFFFFFFE);
                Word(w, 0xFFFFFFFE);
                Mark(w);
                Word(w, 0xFFFFFFFF);
                // Past the end of medium: never read.
                Record(w, "never");
            });
            using TapeFile tape = new TapeFile();

            Assert.That(tape.Load(path), Is.True);
            Assert.That(tape.CptpRecordCount, Is.EqualTo(2), "one record and one tape mark; the gaps are not records");
            AssertRead(tape, "after a gap");
            AssertMark(tape);
        }

        [Test]
        public void ErrorRecords_ReservedWords_AndBrokenFraming_AreRefused()
        {
            // An error record: bit 31 of the length (the reader cannot report a bad block yet).
            AssertRefused("error.tap", w =>
            {
                Word(w, 0x80000004);
                w.Write(Encoding.ASCII.GetBytes("ABCD"));
                Word(w, 0x80000004);
            });
            // A reserved marker value.
            AssertRefused("reserved.tap", w => Word(w, 0xFF000001));
            // Bits 30:24 must be zero.
            AssertRefused("highbits.tap", w =>
            {
                Word(w, 0x01000004);
                w.Write(Encoding.ASCII.GetBytes("ABCD"));
                Word(w, 0x01000004);
            });
            // Trailer differs from the leading length.
            AssertRefused("mismatch.tap", w =>
            {
                Word(w, 4);
                w.Write(Encoding.ASCII.GetBytes("ABCD"));
                Word(w, 5);
            });
            // An odd record written without its pad byte (the E11 layout): not guessed at.
            AssertRefused("unpadded.tap", w =>
            {
                Word(w, 3);
                w.Write(Encoding.ASCII.GetBytes("XYZ"));
                Word(w, 3);
                Mark(w);
            });
            // Cut off in the middle of a record.
            AssertRefused("truncated.tap", w =>
            {
                Word(w, 512);
                w.Write(new byte[100]);
            });
            // Plain text is neither CPTP nor SIMH.
            AssertRefused("text.tap", w => w.Write(Encoding.ASCII.GetBytes("This is not a tape")));
        }

        /// <summary>
        /// Reads a real SIMH tape from a path given on the command line, and checks every record.
        /// </summary>
        /// <remarks>
        /// Run by name with the tape's path, for example a bitsavers Sun-2 tape:
        /// <code>
        /// dotnet test --filter Name=RealTape_FromTheCommandLine_ReadsToTheEnd -- TestRunParameters.Parameter(name="simhTape", value="SunOS352-update-Sun2-MC68010.tap")
        /// </code>
        /// Fails when no path is given, rather than passing without reading anything.
        /// </remarks>
        [Test]
        [Explicit("needs a real tape image; give its path as the simhTape test parameter")]
        public void RealTape_FromTheCommandLine_ReadsToTheEnd()
        {
            string? path = TestContext.Parameters.Get("simhTape");
            Assert.That(path, Is.Not.Null.And.Not.Empty, "give the tape's path as the simhTape test parameter");
            using TapeFile tape = new TapeFile();
            Assert.That(tape.Load(path!), Is.True, "the tape loads as SIMH");
            Assert.That(tape.Format, Is.EqualTo(TapeFormat.Simh));

            byte[] buf = new byte[1 << 24];
            int records = 0;
            int marks = 0;
            long bytes = 0;
            List<string> files = new List<string>();
            int inFile = 0;
            while (true)
            {
                (TapeStatus status, uint n) = tape.ReadBlock(buf, (uint)buf.Length);
                if (status == TapeStatus.EndOfData)
                {
                    break;
                }
                if (status == TapeStatus.Filemark)
                {
                    marks++;
                    files.Add(inFile.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    inFile = 0;
                    continue;
                }
                Assert.That(status, Is.EqualTo(TapeStatus.Ok));
                records++;
                inFile++;
                bytes += n;
            }
            TestContext.Out.WriteLine(path + ": " + records + " records, " + bytes + " bytes, " + marks + " tape marks; records per file: " + string.Join(" ", files));
            Assert.That(records, Is.GreaterThan(0));
            Assert.That(marks, Is.GreaterThan(0));
        }

        // BinaryWriter writes little endian, which is the byte order SIMH uses.
        private static void Word(BinaryWriter w, uint value)
        {
            w.Write(value);
        }

        private static void Mark(BinaryWriter w)
        {
            Word(w, 0);
        }

        private static void Record(BinaryWriter w, string text)
        {
            Record(w, Encoding.ASCII.GetBytes(text));
        }

        private static void Record(BinaryWriter w, byte[] data)
        {
            Word(w, (uint)data.Length);
            w.Write(data);
            if ((data.Length & 1) != 0)
            {
                w.Write((byte)0);
            }
            Word(w, (uint)data.Length);
        }

        private static byte[] Pattern(int length, int seed)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = (byte)(i * seed + seed);
            }
            return data;
        }

        private static void AssertRead(TapeFile tape, string expected)
        {
            byte[] buf = new byte[64];
            (TapeStatus status, uint n) = tape.ReadBlock(buf, (uint)buf.Length);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok), "a data record holding " + expected);
            Assert.That(Encoding.ASCII.GetString(buf, 0, (int)n), Is.EqualTo(expected));
        }

        private static void AssertMark(TapeFile tape)
        {
            byte[] buf = new byte[64];
            (TapeStatus status, uint _) = tape.ReadBlock(buf, (uint)buf.Length);
            Assert.That(status, Is.EqualTo(TapeStatus.Filemark));
        }

        private string Write(string name, TapeWriter body)
        {
            string path = Path.Combine(_dir, name);
            using (FileStream fs = File.Create(path))
            using (BinaryWriter w = new BinaryWriter(fs))
            {
                body(w);
            }
            return path;
        }

        private void AssertRefused(string name, TapeWriter body)
        {
            string path = Write(name, body);
            using TapeFile tape = new TapeFile();
            Assert.That(tape.Load(path), Is.False, name + " is refused");
            Assert.That(tape.IsLoaded, Is.False, name);
        }
    }
}
