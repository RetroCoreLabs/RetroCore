//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Buses.SCSI;
using RetroCore.Devices.SCSI;
using NUnit.Framework;

namespace RetroCore.Devices.SCSI.Tests
{
    // ═══════════════════════════════════════════════════════════════
    //  TME Split-File Format Tests
    // ═══════════════════════════════════════════════════════════════

    [TestFixture]
    [Category("SCSI")]
    public class SCSITapeFileSplitTests
    {
        /// <summary>
        /// The folder of the Sun install tape: <c>TestData/SunTape</c> in the data folder.
        /// </summary>
        /// <remarks>
        /// It holds the ten tape files of the tape, named <c>01</c> to <c>10</c>. The tape is the folder:
        /// the reader takes every file in it whose name starts with a digit as one tape file, so no other
        /// such file may be there.
        /// </remarks>
        private const string SunTapeArea = "SunTape";

        /// <summary>
        /// The names of the ten tape files, in tape order.
        /// </summary>
        private static readonly string[] s_tapeFiles = { "01", "02", "03", "04", "05", "06", "07", "08", "09", "10" };

        private string _testTapeDir = null!;

        /// <summary>
        /// Finds the tape folder in the data folder. The tape is a Sun install tape and is not
        /// kept in the source code; when one of its ten files is not installed every test of this
        /// class fails, with a text that names the folder and the file.
        /// </summary>
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            for (int i = 0; i < s_tapeFiles.Length; i++)
            {
                RetroCore.Testing.TestDataFiles.Require(SunTapeArea, s_tapeFiles[i]);
            }
            _testTapeDir = RetroCore.Testing.TestDataFiles.Folder(SunTapeArea);
        }

        [Test]
        public void LoadDirectory_FindsAllSegments()
        {
            using TapeFile tape = new TapeFile();
            bool loaded = tape.LoadDirectory(_testTapeDir);

            Assert.That(loaded, Is.True);
            Assert.That(tape.IsLoaded, Is.True);
            Assert.That(tape.SegmentCount, Is.EqualTo(10));
            Assert.That(tape.CurrentSegmentIndex, Is.EqualTo(0));
            Assert.That(tape.Format, Is.EqualTo(TapeFormat.SplitFile));
        }

        [Test]
        public void LoadDirectory_NonexistentPath_ReturnsFalse()
        {
            using TapeFile tape = new TapeFile();
            bool loaded = tape.LoadDirectory(@"C:\nonexistent\path\99999");
            Assert.That(loaded, Is.False);
            Assert.That(tape.IsLoaded, Is.False);
        }

        [Test]
        public void AutoDetect_Directory_LoadsSplitFile()
        {
            using TapeFile tape = new TapeFile();
            bool loaded = tape.Load(_testTapeDir);
            Assert.That(loaded, Is.True);
            Assert.That(tape.Format, Is.EqualTo(TapeFormat.SplitFile));
        }

        [Test]
        public void ReadBlock_FirstSegment_ReadsData()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);

            byte[] buf = new byte[512];
            (TapeStatus status, uint bytesRead) = tape.ReadBlock(buf, 512);

            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(bytesRead, Is.EqualTo(512u));

            bool hasNonZero = false;
            for (int i = 0; i < 512; i++)
            {
                if (buf[i] != 0) { hasNonZero = true; break; }
            }
            Assert.That(hasNonZero, Is.True, "First block should contain non-zero data");
        }

        [Test]
        public void ReadBlock_AtEOF_ReturnsFilemark()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);

            // Segment 01 is 26,624 bytes = 52 blocks of 512 bytes
            byte[] buf = new byte[512];
            int blockCount = 0;
            TapeStatus lastStatus = TapeStatus.Ok;

            while (lastStatus == TapeStatus.Ok)
            {
                (TapeStatus status, _) = tape.ReadBlock(buf, 512);
                lastStatus = status;
                if (status == TapeStatus.Ok)
                    blockCount++;
            }

            Assert.That(lastStatus, Is.EqualTo(TapeStatus.Filemark));
            Assert.That(blockCount, Is.EqualTo(52)); // 26624 / 512 = 52
            Assert.That(tape.CurrentSegmentIndex, Is.EqualTo(1));
        }

        [Test]
        public void ReadBlock_ContinuesAfterFilemark()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);

            byte[] buf = new byte[512];
            TapeStatus status;
            do { (status, _) = tape.ReadBlock(buf, 512); } while (status == TapeStatus.Ok);
            Assert.That(status, Is.EqualTo(TapeStatus.Filemark));

            (status, uint bytesRead) = tape.ReadBlock(buf, 512);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(bytesRead, Is.EqualTo(512u));
        }

        [Test]
        public void Rewind_ReturnsToFirstSegment()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);

            byte[] buf = new byte[512];
            for (int i = 0; i < 10; i++) tape.ReadBlock(buf, 512);

            tape.Rewind(false);
            Assert.That(tape.CurrentSegmentIndex, Is.EqualTo(0));

            (TapeStatus status, uint bytesRead) = tape.ReadBlock(buf, 512);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(bytesRead, Is.EqualTo(512u));
        }

        [Test]
        public void SpaceFilemarks_SkipsSegments()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);

            (TapeStatus status, uint skipped) = tape.SpaceFilemarks(3);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(skipped, Is.EqualTo(3u));
            Assert.That(tape.CurrentSegmentIndex, Is.EqualTo(3));
        }

        [Test]
        public void SpaceFilemarksReverse_GoesBack()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);

            tape.SpaceFilemarks(5);
            (TapeStatus status, uint skipped) = tape.SpaceFilemarksReverse(2);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(skipped, Is.EqualTo(2u));
            Assert.That(tape.CurrentSegmentIndex, Is.EqualTo(3));
        }

        [Test]
        public void SpaceFilemarks_PastEnd_ReturnsEOD()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);

            (TapeStatus status, uint skipped) = tape.SpaceFilemarks(100);
            Assert.That(status, Is.EqualTo(TapeStatus.EndOfData));
            Assert.That(skipped, Is.LessThan(100u));
        }

        [Test]
        public void SpaceFilemarksReverse_PastBeginning_ReturnsBOM()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);

            (TapeStatus status, _) = tape.SpaceFilemarksReverse(1);
            Assert.That(status, Is.EqualTo(TapeStatus.BeginningOfMedium));
        }

        [Test]
        public void ReadPosition_TracksBlockCount()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);

            (_, uint pos0) = tape.ReadPosition();
            Assert.That(pos0, Is.EqualTo(0u));

            byte[] buf = new byte[512];
            for (int i = 0; i < 5; i++) tape.ReadBlock(buf, 512);

            (_, uint pos5) = tape.ReadPosition();
            Assert.That(pos5, Is.EqualTo(5u));
        }

        [Test]
        public void IsReadOnly_ReturnsTrue()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);
            Assert.That(tape.IsReadOnly(), Is.True);
        }

        [Test]
        public void SpaceEOD_MovesToEnd()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);
            Assert.That(tape.SpaceToEndOfData(), Is.EqualTo(TapeStatus.EndOfData));
        }

        [Test]
        public void Segment05_Is512Bytes_SingleBlock()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadDirectory(_testTapeDir);

            tape.SpaceFilemarks(4); // Skip to segment 05 (index 4)

            byte[] buf = new byte[512];
            (TapeStatus s1, uint b1) = tape.ReadBlock(buf, 512);
            Assert.That(s1, Is.EqualTo(TapeStatus.Ok));
            Assert.That(b1, Is.EqualTo(512u));

            (TapeStatus s2, _) = tape.ReadBlock(buf, 512);
            Assert.That(s2, Is.EqualTo(TapeStatus.Filemark));
        }
    }

    // ═══════════════════════════════════════════════════════════════
    //  CPTP Format Tests
    // ═══════════════════════════════════════════════════════════════

    [TestFixture]
    [Category("SCSI")]
    public class SCSITapeFileCptpTests
    {
        private string _testCptpFile = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _testCptpFile = Path.Combine(TestContext.CurrentContext.TestDirectory,
                "..", "..", "..", "SCSI", "TestData", "test.cptp");
            _testCptpFile = Path.GetFullPath(_testCptpFile);

            if (!File.Exists(_testCptpFile))
                Assert.Ignore($"Test CPTP file not found: {_testCptpFile}");
        }

        // test.cptp contains:
        //   BLK 10 "0123456789"
        //   BLK 5  "ABCDE"
        //   MRK
        //   BLK 8  "HELLO!!X"
        //   MRK
        //   BLK 3  "XYZ"
        //   EOT

        [Test]
        public void LoadFile_DetectsCptpFormat()
        {
            using TapeFile tape = new TapeFile();
            bool loaded = tape.LoadFile(_testCptpFile);

            Assert.That(loaded, Is.True);
            Assert.That(tape.IsLoaded, Is.True);
            Assert.That(tape.Format, Is.EqualTo(TapeFormat.CPTP));
        }

        [Test]
        public void AutoDetect_File_LoadsCptp()
        {
            using TapeFile tape = new TapeFile();
            bool loaded = tape.Load(_testCptpFile);
            Assert.That(loaded, Is.True);
            Assert.That(tape.Format, Is.EqualTo(TapeFormat.CPTP));
        }

        [Test]
        public void CptpIndex_CorrectRecordCount()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            // 4 data blocks + 2 filemarks = 6 records (EOT not counted)
            Assert.That(tape.CptpRecordCount, Is.EqualTo(6));
        }

        [Test]
        public void ReadBlock_FirstBlock_Returns10Bytes()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            byte[] buf = new byte[1024];
            (TapeStatus status, uint bytesRead) = tape.ReadBlock(buf, 1024);

            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(bytesRead, Is.EqualTo(10u));

            // Verify data: "0123456789"
            Assert.That((char)buf[0], Is.EqualTo('0'));
            Assert.That((char)buf[9], Is.EqualTo('9'));
        }

        [Test]
        public void ReadBlock_SecondBlock_Returns5Bytes()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            byte[] buf = new byte[1024];
            tape.ReadBlock(buf, 1024); // Read first block

            (TapeStatus status, uint bytesRead) = tape.ReadBlock(buf, 1024);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(bytesRead, Is.EqualTo(5u));

            // Verify data: "ABCDE"
            Assert.That((char)buf[0], Is.EqualTo('A'));
            Assert.That((char)buf[4], Is.EqualTo('E'));
        }

        [Test]
        public void ReadBlock_AfterTwoBlocks_ReturnsFilemark()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            byte[] buf = new byte[1024];
            tape.ReadBlock(buf, 1024); // Block 1: "0123456789"
            tape.ReadBlock(buf, 1024); // Block 2: "ABCDE"

            (TapeStatus status, uint bytesRead) = tape.ReadBlock(buf, 1024);
            Assert.That(status, Is.EqualTo(TapeStatus.Filemark));
            Assert.That(bytesRead, Is.EqualTo(0u));
        }

        [Test]
        public void ReadBlock_AfterFilemark_ReadsNextBlock()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            byte[] buf = new byte[1024];
            tape.ReadBlock(buf, 1024); // "0123456789"
            tape.ReadBlock(buf, 1024); // "ABCDE"
            tape.ReadBlock(buf, 1024); // FILEMARK

            (TapeStatus status, uint bytesRead) = tape.ReadBlock(buf, 1024);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(bytesRead, Is.EqualTo(8u));

            // "HELLO!!X"
            Assert.That((char)buf[0], Is.EqualTo('H'));
            Assert.That((char)buf[7], Is.EqualTo('X'));
        }

        [Test]
        public void ReadBlock_FullSequence()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            byte[] buf = new byte[1024];

            // Block 1: "0123456789" (10 bytes)
            (TapeStatus status, uint bytesRead) r1 = tape.ReadBlock(buf, 1024);
            Assert.That(r1.status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(r1.bytesRead, Is.EqualTo(10u));

            // Block 2: "ABCDE" (5 bytes)
            (TapeStatus status, uint bytesRead) r2 = tape.ReadBlock(buf, 1024);
            Assert.That(r2.status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(r2.bytesRead, Is.EqualTo(5u));

            // Filemark 1
            (TapeStatus status, uint bytesRead) r3 = tape.ReadBlock(buf, 1024);
            Assert.That(r3.status, Is.EqualTo(TapeStatus.Filemark));

            // Block 3: "HELLO!!X" (8 bytes)
            (TapeStatus status, uint bytesRead) r4 = tape.ReadBlock(buf, 1024);
            Assert.That(r4.status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(r4.bytesRead, Is.EqualTo(8u));

            // Filemark 2
            (TapeStatus status, uint bytesRead) r5 = tape.ReadBlock(buf, 1024);
            Assert.That(r5.status, Is.EqualTo(TapeStatus.Filemark));

            // Block 4: "XYZ" (3 bytes)
            (TapeStatus status, uint bytesRead) r6 = tape.ReadBlock(buf, 1024);
            Assert.That(r6.status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(r6.bytesRead, Is.EqualTo(3u));
            Assert.That((char)buf[0], Is.EqualTo('X'));
            Assert.That((char)buf[2], Is.EqualTo('Z'));

            // End of data
            (TapeStatus status, uint bytesRead) r7 = tape.ReadBlock(buf, 1024);
            Assert.That(r7.status, Is.EqualTo(TapeStatus.EndOfData));
        }

        [Test]
        public void Rewind_ResetsToBeginning()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            byte[] buf = new byte[1024];
            tape.ReadBlock(buf, 1024); // Read first block
            tape.ReadBlock(buf, 1024); // Read second block

            tape.Rewind(false);

            (TapeStatus status, uint bytesRead) = tape.ReadBlock(buf, 1024);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(bytesRead, Is.EqualTo(10u));
            Assert.That((char)buf[0], Is.EqualTo('0'));
        }

        [Test]
        public void SpaceFilemarks_SkipsToSecondFile()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            (TapeStatus status, uint skipped) = tape.SpaceFilemarks(1);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(skipped, Is.EqualTo(1u));

            // Next read should be "HELLO!!X"
            byte[] buf = new byte[1024];
            (TapeStatus rs, uint rb) = tape.ReadBlock(buf, 1024);
            Assert.That(rs, Is.EqualTo(TapeStatus.Ok));
            Assert.That(rb, Is.EqualTo(8u));
            Assert.That((char)buf[0], Is.EqualTo('H'));
        }

        [Test]
        public void SpaceFilemarks_SkipTwo_ReachesThirdFile()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            (TapeStatus status, uint skipped) = tape.SpaceFilemarks(2);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(skipped, Is.EqualTo(2u));

            byte[] buf = new byte[1024];
            (TapeStatus rs, uint rb) = tape.ReadBlock(buf, 1024);
            Assert.That(rs, Is.EqualTo(TapeStatus.Ok));
            Assert.That(rb, Is.EqualTo(3u));
            Assert.That((char)buf[0], Is.EqualTo('X'));
        }

        [Test]
        public void SpaceFilemarks_PastEnd_ReturnsEOD()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            (TapeStatus status, uint skipped) = tape.SpaceFilemarks(100);
            Assert.That(status, Is.EqualTo(TapeStatus.EndOfData));
        }

        [Test]
        public void SpaceFilemarksReverse_GoesBack()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            tape.SpaceFilemarks(2); // Skip to after second filemark

            (TapeStatus status, uint skipped) = tape.SpaceFilemarksReverse(1);
            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(skipped, Is.EqualTo(1u));
        }

        [Test]
        public void ReadPosition_TracksBlocks()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            (_, uint pos0) = tape.ReadPosition();
            Assert.That(pos0, Is.EqualTo(0u));

            byte[] buf = new byte[1024];
            tape.ReadBlock(buf, 1024); // Block 1
            tape.ReadBlock(buf, 1024); // Block 2

            (_, uint pos2) = tape.ReadPosition();
            Assert.That(pos2, Is.EqualTo(2u));

            tape.ReadBlock(buf, 1024); // Filemark — doesn't increment

            (_, uint pos2b) = tape.ReadPosition();
            Assert.That(pos2b, Is.EqualTo(2u)); // Still 2, filemark didn't count

            tape.ReadBlock(buf, 1024); // Block 3

            (_, uint pos3) = tape.ReadPosition();
            Assert.That(pos3, Is.EqualTo(3u));
        }

        [Test]
        public void SpaceEOD_MovesToEnd()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            TapeStatus status = tape.SpaceToEndOfData();
            Assert.That(status, Is.EqualTo(TapeStatus.EndOfData));

            byte[] buf = new byte[1024];
            (TapeStatus rs, _) = tape.ReadBlock(buf, 1024);
            Assert.That(rs, Is.EqualTo(TapeStatus.EndOfData));
        }

        [Test]
        public void IsReadOnly_ReturnsTrue()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);
            Assert.That(tape.IsReadOnly(), Is.True);
        }

        [Test]
        public void LoadFile_NotCptp_ReturnsFalse()
        {
            // Try to load a non-CPTP file
            string tempFile = Path.GetTempFileName();
            try
            {
                File.WriteAllText(tempFile, "This is not a CPTP file");
                using TapeFile tape = new TapeFile();
                bool loaded = tape.LoadFile(tempFile);
                Assert.That(loaded, Is.False);
            }
            finally
            {
                File.Delete(tempFile);
            }
        }

        [Test]
        public void Rewind_AfterEOD_CanReadAgain()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_testCptpFile);

            // Read everything to EOD
            byte[] buf = new byte[1024];
            TapeStatus status;
            do { (status, _) = tape.ReadBlock(buf, 1024); } while (status != TapeStatus.EndOfData);

            // Rewind and verify first block again
            tape.Rewind(false);
            (TapeStatus rs, uint rb) = tape.ReadBlock(buf, 1024);
            Assert.That(rs, Is.EqualTo(TapeStatus.Ok));
            Assert.That(rb, Is.EqualTo(10u));
            Assert.That((char)buf[0], Is.EqualTo('0'));
        }
    }

    // ═══════════════════════════════════════════════════════════════
    //  CPTP Real Tape File Test (SunOS 4.0.3 sun3x)
    // ═══════════════════════════════════════════════════════════════

    [TestFixture]
    [Category("SCSI")]
    public class SCSITapeFileCptpRealTests
    {
        private string _realCptpFile = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _realCptpFile = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetTestDataRoot(), "SunTape", "sunos403-1");

            if (!File.Exists(_realCptpFile))
                Assert.Ignore($"File not installed. Wanted: {_realCptpFile}. Put the SunOS 4.0.3 sun3x tape there to run these tests.");
        }

        [Test]
        public void LoadRealTape_Succeeds()
        {
            using TapeFile tape = new TapeFile();
            bool loaded = tape.LoadFile(_realCptpFile);

            Assert.That(loaded, Is.True);
            Assert.That(tape.Format, Is.EqualTo(TapeFormat.CPTP));
            Assert.That(tape.CptpRecordCount, Is.GreaterThan(0));
        }

        [Test]
        public void ReadFirstBlock_GetsBootData()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_realCptpFile);

            // First block of sunos403-1 is 32768 bytes (from hex dump: CPTP:BLK 032768)
            byte[] buf = new byte[65536];
            (TapeStatus status, uint bytesRead) = tape.ReadBlock(buf, 65536);

            Assert.That(status, Is.EqualTo(TapeStatus.Ok));
            Assert.That(bytesRead, Is.EqualTo(32768u));

            // First two bytes should be 0x4E 0xFA (68K BRA instruction — Sun boot block)
            Assert.That(buf[0], Is.EqualTo(0x4E));
            Assert.That(buf[1], Is.EqualTo(0xFA));
        }

        [Test]
        public void RewindAndReread_SameData()
        {
            using TapeFile tape = new TapeFile();
            tape.LoadFile(_realCptpFile);

            byte[] buf1 = new byte[65536];
            tape.ReadBlock(buf1, 65536);

            tape.Rewind(false);

            byte[] buf2 = new byte[65536];
            tape.ReadBlock(buf2, 65536);

            // First 32 bytes should match
            for (int i = 0; i < 32; i++)
                Assert.That(buf2[i], Is.EqualTo(buf1[i]), $"Mismatch at byte {i}");
        }
    }
}
