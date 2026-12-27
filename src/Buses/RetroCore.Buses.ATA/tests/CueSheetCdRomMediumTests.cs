//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.ATA.Tests
{
    /// <summary>
    /// The CUE sheet reader and the disc it builds from a sheet and its BIN files: track
    /// starts at INDEX 01, pre-gaps from INDEX 00 and from PREGAP, several files, the user data
    /// of each track type, and the refusals that keep a broken sheet from becoming half a disc.
    /// </summary>
    /// <remarks>
    /// Most discs here are built in memory and handed to the reader through its file-open
    /// delegate; the tests of <see cref="CueSheetCdRomMedium.OpenFile"/> and
    /// <see cref="CdRomImage"/> write real files to a folder of their own under the system
    /// temporary folder and remove it afterwards.
    /// </remarks>
    [TestFixture]
    [Category("ATA")]
    public class CueSheetCdRomMediumTests
    {
        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-cue-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        // ── Layout ──────────────────────────────────────────────────────────────

        [Test]
        public void CueSheet_DataPlusTwoAudioTracks_TrackStartsMatchIndex01()
        {
            // One BIN: 300 data sectors, then track 2 with a 2-second INDEX 00 pre-gap and 150
            // sectors of its own, then track 3 with a 1-second pre-gap and 75 sectors.
            List<byte[]> sectors = new List<byte[]>();
            for (int i = 0; i < 300; i++)
            {
                sectors.Add(TestDiscSectors.Mode1((uint)i, 1, i));
            }
            for (int i = 0; i < 150 + 150 + 75 + 75; i++)
            {
                sectors.Add(TestDiscSectors.Audio(2, i));
            }
            string cue =
                "FILE \"disc.bin\" BINARY\n" +
                "  TRACK 01 MODE1/2352\n" +
                "    INDEX 01 00:00:00\n" +
                "  TRACK 02 AUDIO\n" +
                "    INDEX 00 00:04:00\n" +   // sector 300
                "    INDEX 01 00:06:00\n" +   // sector 450
                "  TRACK 03 AUDIO\n" +
                "    INDEX 00 00:08:00\n" +   // sector 600
                "    INDEX 01 00:09:00\n";    // sector 675
            using CueSheetCdRomMedium disc = Build(cue, "disc.bin", TestDiscSectors.Join(sectors));

            Assert.That(disc.TrackCount, Is.EqualTo(3));
            Assert.That(disc.BlockCount, Is.EqualTo(750u), "lead-out after the last sector");
            AssertTrack(disc.GetTrack(0), 1, CdTrackFormat.Mode1Raw, 0, 0, 300, 0x4);
            AssertTrack(disc.GetTrack(1), 2, CdTrackFormat.Audio, 300, 450, 600, 0x0);
            AssertTrack(disc.GetTrack(2), 3, CdTrackFormat.Audio, 600, 675, 750, 0x0);
        }

        [Test]
        public void CueSheet_OneFilePerTrack_PregapInTheFile_MapsEveryBlockToItsFile()
        {
            // The common layout of a disc dumped one file per track: each audio file starts with
            // its 2-second pre-gap (INDEX 00 at 00:00:00, INDEX 01 at 00:02:00).
            byte[] data = BuildFile(200, s => TestDiscSectors.Mode1((uint)s, 1, s));
            byte[] audio = BuildFile(150 + 100, s => TestDiscSectors.Audio(2, s));
            string cue =
                "FILE \"Game (Track 1).bin\" BINARY\n" +
                "  TRACK 01 MODE1/2352\n" +
                "    INDEX 01 00:00:00\n" +
                "FILE \"Game (Track 2).bin\" BINARY\n" +
                "  TRACK 02 AUDIO\n" +
                "    INDEX 00 00:00:00\n" +
                "    INDEX 01 00:02:00\n";
            using CueSheetCdRomMedium disc = Build(cue, "Game (Track 1).bin", data, "Game (Track 2).bin", audio);

            AssertTrack(disc.GetTrack(1), 2, CdTrackFormat.Audio, 200, 350, 450, 0x0);
            byte[] raw = new byte[2352];
            disc.ReadRawSector(200, raw);
            Assert.That(raw, Is.EqualTo(TestDiscSectors.Audio(2, 0)), "block 200 is the first sector of the second file (its pre-gap)");
            disc.ReadRawSector(449, raw);
            Assert.That(raw, Is.EqualTo(TestDiscSectors.Audio(2, 249)), "block 449 is the last sector of the second file");
            disc.ReadRawSector(199, raw);
            Assert.That(raw, Is.EqualTo(TestDiscSectors.Mode1(199, 1, 199)), "block 199 is the last sector of the first file");
        }

        [Test]
        public void CueSheet_PregapAtTheEndOfThePreviousFile_BelongsToTheNextTrack()
        {
            // INDEX 00 of track 2 lies in the first file, INDEX 01 in the second.
            byte[] first = BuildFile(100 + 50, s => s < 100 ? TestDiscSectors.Mode1((uint)s, 1, s) : TestDiscSectors.Audio(2, s));
            byte[] second = BuildFile(80, s => TestDiscSectors.Audio(3, s));
            string cue =
                "FILE \"a.bin\" BINARY\n" +
                "  TRACK 01 MODE1/2352\n" +
                "    INDEX 01 00:00:00\n" +
                "  TRACK 02 AUDIO\n" +
                "    INDEX 00 00:01:25\n" +   // sector 100
                "FILE \"b.bin\" BINARY\n" +
                "    INDEX 01 00:00:00\n";
            using CueSheetCdRomMedium disc = Build(cue, "a.bin", first, "b.bin", second);

            AssertTrack(disc.GetTrack(1), 2, CdTrackFormat.Audio, 100, 150, 230, 0x0);
            byte[] raw = new byte[2352];
            disc.ReadRawSector(150, raw);
            Assert.That(raw, Is.EqualTo(TestDiscSectors.Audio(3, 0)));
        }

        [Test]
        public void CueSheet_PregapAndPostgapCommands_AddBlocksThatAreInNoFile()
        {
            byte[] data = BuildFile(100, s => TestDiscSectors.Mode1((uint)s, 1, s));
            byte[] audio = BuildFile(75, s => TestDiscSectors.Audio(2, s));
            string cue =
                "FILE \"d.bin\" BINARY\n" +
                "  TRACK 01 MODE1/2352\n" +
                "    INDEX 01 00:00:00\n" +
                "    POSTGAP 00:00:10\n" +
                "FILE \"a.bin\" BINARY\n" +
                "  TRACK 02 AUDIO\n" +
                "    PREGAP 00:02:00\n" +
                "    INDEX 01 00:00:00\n";
            using CueSheetCdRomMedium disc = Build(cue, "d.bin", data, "a.bin", audio);

            AssertTrack(disc.GetTrack(0), 1, CdTrackFormat.Mode1Raw, 0, 0, 110, 0x4);
            AssertTrack(disc.GetTrack(1), 2, CdTrackFormat.Audio, 110, 260, 335, 0x0);
            byte[] raw = new byte[2352];
            disc.ReadRawSector(150, raw);
            Assert.That(raw, Is.EqualTo(new byte[2352]), "a PREGAP block of an audio track is digital silence");
            disc.ReadRawSector(105, raw);
            Assert.That(raw[15], Is.EqualTo((byte)0), "a POSTGAP block of a data track is a Mode 0 sector");
            Assert.That(raw[1], Is.EqualTo((byte)0xFF), "with the sync field");
            Assert.That(raw[14], Is.EqualTo((byte)0x30), "and its own address in the header: block 105 = 00:03:30, frame 30h in BCD");
            disc.ReadRawSector(260, raw);
            Assert.That(raw, Is.EqualTo(TestDiscSectors.Audio(2, 0)), "INDEX 01 of track 2 is the first sector of its file");
        }

        [Test]
        public void CueSheet_OneFileWithTwoSectorSizes_FindsTheSecondTrackByItsBytes()
        {
            // 10 blocks of 2048 bytes, then 5 audio sectors of 2352, all in one file: the INDEX
            // time counts sectors, so track 2 starts 10 x 2048 bytes into the file.
            List<byte[]> parts = new List<byte[]>();
            for (int s = 0; s < 10; s++)
            {
                parts.Add(TestDiscSectors.UserData(4, s));
            }
            for (int s = 0; s < 5; s++)
            {
                parts.Add(TestDiscSectors.Audio(2, s));
            }
            using CueSheetCdRomMedium disc = Build(
                "FILE \"m.bin\" BINARY\n TRACK 01 MODE1/2048\n  INDEX 01 00:00:00\n TRACK 02 AUDIO\n  INDEX 01 00:00:10\n",
                "m.bin", TestDiscSectors.Join(parts));

            AssertTrack(disc.GetTrack(1), 2, CdTrackFormat.Audio, 10, 10, 15, 0x0);
            byte[] raw = new byte[2352];
            disc.ReadRawSector(11, raw);
            Assert.That(raw, Is.EqualTo(TestDiscSectors.Audio(2, 1)));
        }

        [Test]
        public void CueSheet_Track1Pregap_IsNotAddressable()
        {
            byte[] data = BuildFile(150 + 20, s => TestDiscSectors.Mode1((uint)s, 1, s));
            string cue =
                "FILE \"d.bin\" BINARY\n" +
                "  TRACK 01 MODE1/2352\n" +
                "    INDEX 00 00:00:00\n" +
                "    INDEX 01 00:02:00\n";
            using CueSheetCdRomMedium disc = Build(cue, "d.bin", data);

            Assert.That(disc.BlockCount, Is.EqualTo(20u), "block 0 is INDEX 01 (MSF 00:02:00)");
            AssertTrack(disc.GetTrack(0), 1, CdTrackFormat.Mode1Raw, 0, 0, 20, 0x4);
            byte[] raw = new byte[2352];
            disc.ReadRawSector(0, raw);
            Assert.That(raw, Is.EqualTo(TestDiscSectors.Mode1(150, 1, 150)));
        }

        // ── Reading each track type ─────────────────────────────────────────────

        [Test]
        public void CueSheet_Mode1_2352_ReadBlockReturnsUserData()
        {
            using CueSheetCdRomMedium disc = Build(
                "FILE \"d.bin\" BINARY\n TRACK 01 MODE1/2352\n  INDEX 01 00:00:00\n",
                "d.bin", BuildFile(10, s => TestDiscSectors.Mode1((uint)s, 1, s)));
            byte[] block = new byte[2048];
            disc.ReadBlock(7, block);
            for (int i = 0; i < 2048; i++)
            {
                Assert.That(block[i], Is.EqualTo(TestDiscSectors.Pattern(1, 7, 16 + i)), "user data is bytes 16-2063 of a Mode 1 sector");
            }
        }

        [Test]
        public void CueSheet_Mode1_2048_ReadBlockReturnsTheFileBlock()
        {
            using CueSheetCdRomMedium disc = Build(
                "FILE \"d.iso\" BINARY\n TRACK 01 MODE1/2048\n  INDEX 01 00:00:00\n",
                "d.iso", BuildFile(10, s => TestDiscSectors.UserData(4, s)));
            Assert.That(disc.GetTrack(0).Format, Is.EqualTo(CdTrackFormat.Mode1UserData));
            byte[] block = new byte[2048];
            disc.ReadBlock(9, block);
            Assert.That(block, Is.EqualTo(TestDiscSectors.UserData(4, 9)));
            Assert.Throws<InvalidOperationException>(() => disc.ReadRawSector(9, new byte[2352]), "a 2048-byte track holds no raw sectors");
        }

        [Test]
        public void CueSheet_Mode2_2352_Form1ReadBlockReturnsUserData_Form2Refuses()
        {
            using CueSheetCdRomMedium disc = Build(
                "FILE \"x.bin\" BINARY\n TRACK 01 MODE2/2352\n  INDEX 01 00:00:00\n",
                "x.bin", BuildFile(4, s => TestDiscSectors.Mode2((uint)s, s == 3, 5, s)));
            byte[] block = new byte[2048];
            disc.ReadBlock(2, block);
            Assert.That(block[0], Is.EqualTo(TestDiscSectors.Pattern(5, 2, 24)), "Form 1 user data starts at byte 24");
            Assert.Throws<InvalidOperationException>(() => disc.ReadBlock(3, block), "a Form 2 sector has no 2048-byte user data");
        }

        [Test]
        public void CueSheet_AudioTrack_RawSectorIsTheWrittenSamples()
        {
            using CueSheetCdRomMedium disc = Build(
                "FILE \"a.bin\" BINARY\n TRACK 01 AUDIO\n  INDEX 01 00:00:00\n",
                "a.bin", BuildFile(5, s => TestDiscSectors.Audio(6, s)));
            byte[] raw = new byte[2352];
            disc.ReadRawSector(4, raw);
            Assert.That(raw, Is.EqualTo(TestDiscSectors.Audio(6, 4)));
            Assert.That(disc.GetTrack(0).Control, Is.EqualTo((byte)0x0), "an audio track has the data bit clear");
            Assert.Throws<InvalidOperationException>(() => disc.ReadBlock(4, new byte[2048]), "an audio sector has no user data block");
        }

        [Test]
        public void CueSheet_Flags_SetTheControlBits()
        {
            using CueSheetCdRomMedium disc = Build(
                "FILE \"a.bin\" BINARY\n TRACK 01 AUDIO\n  FLAGS DCP PRE\n  INDEX 01 00:00:00\n",
                "a.bin", BuildFile(2, s => TestDiscSectors.Audio(6, s)));
            Assert.That(disc.GetTrack(0).Control, Is.EqualTo((byte)0x03), "PRE = bit 0, DCP = bit 1 (SFF-8020i Table 132)");
        }

        [Test]
        public void IsoMedium_IsOneDataTrack()
        {
            using StreamCdRomMedium iso = new StreamCdRomMedium(new MemoryStream(new byte[5 * 2048]), ownsStream: true);
            ICdRomMedium disc = iso;
            Assert.That(disc.TrackCount, Is.EqualTo(1));
            AssertTrack(disc.GetTrack(0), 1, CdTrackFormat.Mode1UserData, 0, 0, 5, 0x4);
            Assert.Throws<InvalidOperationException>(() => disc.ReadRawSector(0, new byte[2352]));
        }

        // ── Refusals ────────────────────────────────────────────────────────────

        [Test]
        public void CueSheet_MissingBinFile_MountFailsNamingTheFile()
        {
            string cuePath = Path.Combine(_folder, "game.cue");
            File.WriteAllText(cuePath, "FILE \"game.bin\" BINARY\n TRACK 01 MODE1/2352\n  INDEX 01 00:00:00\n");

            FileNotFoundException ex = Assert.Throws<FileNotFoundException>(() => CueSheetCdRomMedium.OpenFile(cuePath))!;
            Assert.That(ex.Message, Does.Contain("game.bin"));
            Assert.That(CdRomImage.Problem(cuePath), Does.Contain("game.bin"), "the media tab is told the same before a mount");
        }

        [Test]
        public void CueSheet_FileNotAWholeNumberOfSectors_IsRefusedNamingTheFile()
        {
            InvalidDataException ex = Assert.Throws<InvalidDataException>(() => Build(
                "FILE \"short.bin\" BINARY\n TRACK 01 MODE1/2352\n  INDEX 01 00:00:00\n",
                "short.bin", new byte[2352 + 100]))!;
            Assert.That(ex.Message, Does.Contain("short.bin"));
        }

        [TestCase("FILE \"a.bin\" WAVE\n TRACK 01 AUDIO\n  INDEX 01 00:00:00\n", "line 1", TestName = "CueSheet_WaveFile_IsRefused")]
        [TestCase("FILE \"a.bin\" BINARY\n TRACK 01 CDG\n  INDEX 01 00:00:00\n", "line 2", TestName = "CueSheet_UnknownTrackType_IsRefused")]
        [TestCase("FILE \"a.bin\" BINARY\n TRACK 01 AUDIO\n  INDEX 00 00:00:00\n", "INDEX 01", TestName = "CueSheet_TrackWithoutIndex01_IsRefused")]
        [TestCase("FILE \"a.bin\" BINARY\n TRACK 01 AUDIO\n  INDEX 01 00:00:00\n TRACK 03 AUDIO\n  INDEX 01 00:01:00\n", "line 4", TestName = "CueSheet_TrackNumberGap_IsRefused")]
        [TestCase("FILE \"a.bin\" BINARY\n TRACK 01 AUDIO\n  INDEX 01 00:00:75\n", "line 3", TestName = "CueSheet_FrameOf75_IsRefused")]
        [TestCase("FILE \"a.bin\" BINARY\n TRACK 01 AUDIO\n  INDEX 01 00:00:00\n BOGUS 1\n", "BOGUS", TestName = "CueSheet_UnknownCommand_IsRefused")]
        [TestCase(" TRACK 01 AUDIO\n  INDEX 01 00:00:00\n", "before any FILE", TestName = "CueSheet_TrackBeforeFile_IsRefused")]
        [TestCase("REM nothing\n", "no TRACK", TestName = "CueSheet_NoTrack_IsRefused")]
        public void CueSheet_BrokenSheet_IsRefusedSayingWhere(string text, string expected)
        {
            InvalidDataException ex = Assert.Throws<InvalidDataException>(() => CueSheet.Parse(text))!;
            Assert.That(ex.Message, Does.Contain(expected));
        }

        [Test]
        public void CueSheet_RemarksTitlesAndCrlf_AreReadPast()
        {
            CueSheet sheet = CueSheet.Parse(
                "REM GENRE Game\r\nCATALOG 0000000000000\r\nPERFORMER \"Someone\"\r\nTITLE \"A Disc\"\r\n" +
                "FILE \"name with spaces.bin\" BINARY\r\n  TRACK 01 MODE1/2352\r\n    TITLE \"Data\"\r\n    INDEX 01 00:00:00\r\n");
            Assert.That(sheet.Files.Count, Is.EqualTo(1));
            Assert.That(sheet.Files[0].Name, Is.EqualTo("name with spaces.bin"));
            Assert.That(sheet.Tracks.Count, Is.EqualTo(1));
        }

        // ── Opening from disk ───────────────────────────────────────────────────

        [Test]
        public void CdRomImage_OpenFile_TakesCueAndIso()
        {
            File.WriteAllBytes(Path.Combine(_folder, "Track01.bin"), BuildFile(30, s => TestDiscSectors.Mode1((uint)s, 1, s)));
            File.WriteAllBytes(Path.Combine(_folder, "Track02.bin"), BuildFile(20, s => TestDiscSectors.Audio(2, s)));
            string cuePath = Path.Combine(_folder, "mixed.cue");
            File.WriteAllText(cuePath,
                "FILE \"Track01.bin\" BINARY\n TRACK 01 MODE1/2352\n  INDEX 01 00:00:00\n" +
                "FILE \"track02.BIN\" BINARY\n TRACK 02 AUDIO\n  INDEX 01 00:00:00\n");
            string isoPath = Path.Combine(_folder, "plain.iso");
            File.WriteAllBytes(isoPath, new byte[4 * 2048]);

            ICdRomMedium cue = CdRomImage.OpenFile(cuePath);
            try
            {
                Assert.That(cue.TrackCount, Is.EqualTo(2), "a file named in another case is still found");
                Assert.That(CdRomImage.Describe(cue), Is.EqualTo("2 tracks (1 data, 1 audio), 50 sectors"));
            }
            finally
            {
                (cue as IDisposable)?.Dispose();
            }
            ICdRomMedium iso = CdRomImage.OpenFile(isoPath);
            Assert.That(iso.BlockCount, Is.EqualTo(4u));
            (iso as IDisposable)?.Dispose();
            Assert.That(CdRomImage.Problem(cuePath), Is.Null);
        }

        [Test]
        public void CdRomImage_OpenStream_RefusesACueSheet()
        {
            ArgumentException ex = Assert.Throws<ArgumentException>(() => CdRomImage.OpenStream(new MemoryStream(new byte[10]), "game.cue"))!;
            Assert.That(ex.Message, Does.Contain("from its file"));
        }

        // A BIN file is raw sectors with no track list: only its CUE sheet says where each track
        // starts and what kind it is. So a BIN never goes into the drive alone; the user is told
        // to mount the sheet instead, by name when one beside it names the BIN.

        [Test]
        public void CdRomImage_LoneBin_WithItsCueBeside_IsRefused_NamingTheCue()
        {
            string binPath = Path.Combine(_folder, "Game (Track 1).bin");
            File.WriteAllBytes(binPath, BuildFile(30, s => TestDiscSectors.Mode1((uint)s, 1, s)));
            File.WriteAllText(Path.Combine(_folder, "other.cue"), "FILE \"other.bin\" BINARY\n TRACK 01 MODE1/2352\n  INDEX 01 00:00:00\n");
            File.WriteAllText(Path.Combine(_folder, "game.cue"), "FILE \"game (track 1).BIN\" BINARY\n TRACK 01 MODE1/2352\n  INDEX 01 00:00:00\n");

            ArgumentException ex = Assert.Throws<ArgumentException>(() => CdRomImage.OpenFile(binPath))!;
            Assert.That(ex.Message, Does.Contain("Mount game.cue instead"), "the sheet that names the BIN, not the other one");
            Assert.That(CdRomImage.Problem(binPath), Is.EqualTo(ex.Message), "the media tab is told the same before a mount");
            Assert.That(CdRomImage.CueSheetBeside(binPath), Is.EqualTo(Path.Combine(_folder, "game.cue")));
        }

        // Discs copied from DOS often have names in capitals. Linux tells .CUE and .cue apart.
        [TestCase("GAME.CUE")]
        [TestCase("Game.Cue")]
        public void CdRomImage_LoneBin_FindsItsCue_WhateverTheCaseOfTheExtension(string cueName)
        {
            string binPath = Path.Combine(_folder, "GAME.BIN");
            File.WriteAllBytes(binPath, new byte[4 * 2048]);
            File.WriteAllText(Path.Combine(_folder, cueName), "FILE \"GAME.BIN\" BINARY\n TRACK 01 MODE1/2352\n  INDEX 01 00:00:00\n");

            Assert.That(CdRomImage.CueSheetBeside(binPath), Is.EqualTo(Path.Combine(_folder, cueName)));
            Assert.That(CdRomImage.Problem(binPath), Does.Contain("Mount " + cueName + " instead"));
        }

        [Test]
        public void CdRomImage_LoneBin_WithNoCue_IsRefused_InPlainWords()
        {
            string binPath = Path.Combine(_folder, "game.bin");
            File.WriteAllBytes(binPath, new byte[4 * 2048]);

            string? problem = CdRomImage.Problem(binPath);
            Assert.That(problem, Does.Contain("no CUE sheet beside it"));
            Assert.That(problem, Does.Contain("game.bin"));
            Assert.That(CdRomImage.CueSheetBeside(binPath), Is.Null);
        }

        [Test]
        public void CdRomImage_OpenStream_RefusesABin()
        {
            ArgumentException ex = Assert.Throws<ArgumentException>(() => CdRomImage.OpenStream(new MemoryStream(new byte[2048]), "game.bin"))!;
            Assert.That(ex.Message, Does.Contain("CUE sheet"));
        }

        [Test]
        public void CdRomImage_FileExtensions_OfferBin_SoTheUserIsTold()
        {
            Assert.That(CdRomImage.FileExtensions, Does.Contain(".bin"));
            Assert.That(CdRomImage.FileExtensions, Does.Contain(".cue"));
            Assert.That(CdRomImage.FileExtensions, Does.Contain(".iso"));
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        private delegate byte[] SectorMaker(int sector);

        private static byte[] BuildFile(int count, SectorMaker make)
        {
            List<byte[]> sectors = new List<byte[]>(count);
            for (int i = 0; i < count; i++)
            {
                sectors.Add(make(i));
            }
            return TestDiscSectors.Join(sectors);
        }

        // A disc from a sheet and in-memory files, given as name, bytes, name, bytes ...
        private static CueSheetCdRomMedium Build(string cue, params object[] files)
        {
            Dictionary<string, byte[]> map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i += 2)
            {
                map[(string)files[i]] = (byte[])files[i + 1];
            }
            return new CueSheetCdRomMedium(CueSheet.Parse(cue), name => new MemoryStream(map[name], writable: false));
        }

        private static void AssertTrack(CdTrack t, int number, CdTrackFormat format, uint pregap, uint start, uint end, byte control)
        {
            Assert.That(t.Number, Is.EqualTo(number), "track number");
            Assert.That(t.Format, Is.EqualTo(format), "track " + number + " format");
            Assert.That(t.PregapLba, Is.EqualTo(pregap), "track " + number + " pre-gap (INDEX 00)");
            Assert.That(t.StartLba, Is.EqualTo(start), "track " + number + " start (INDEX 01)");
            Assert.That(t.EndLba, Is.EqualTo(end), "track " + number + " end");
            Assert.That(t.Control, Is.EqualTo(control), "track " + number + " control nibble");
        }
    }
}
