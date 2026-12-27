//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Devices.IEC.Lle;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Writing with the real 1571 ROM (310654-05) where the 1571 differs from the 1541: its
    /// 1571 mode (2 MHz, both sides of the disk, set with the DOS command <c>U0&gt;M1</c>) and
    /// the block writer of the GEOS 1571 disk driver, which watches byte-ready on VIA1 port A
    /// bit 7 instead of the CPU's overflow flag. The tests that are the same on both drives
    /// are in <see cref="LleDriveWriteTests"/>.
    /// </summary>
    public class Lle1571WriteTests
    {
        private const string StatusOk = "00, OK,00,00";

        private string _tempDir = string.Empty;
        private LleDriveTestRig _rig = null!;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "retrocore-lle1571write-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        private void Start(byte[] imageBytes, string fileName)
        {
            _rig = new LleDriveTestRig("1571", Path.Combine(_tempDir, fileName), imageBytes, false);
        }

        // Puts the drive in 1571 mode and has the ROM read the disk's BAM again, so it knows
        // the disk has two sides.
        private void Enter1571Mode()
        {
            _rig.Host.Command("U0>M1");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "U0>M1");
            _rig.Host.Command("I0");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "I0 in 1571 mode");
        }

        [Test]
        public void Mode1571_BlockWrite_OnTheSecondSide_IsInTheD71File()
        {
            const int Track = 60;     // side 1, physical track 25, speed zone 1
            const int Sector = 11;
            Start(BlankCbmDisk.Build70(), "side2.d71");
            Enter1571Mode();
            LleIecTestHost host = _rig.Host;

            host.Open(2, "#2");       // buffer 2 = drive memory $0500
            byte[] block = LleDriveTestRig.Pattern(256, 77);
            _rig.MemoryWrite(0x0500, block);
            host.Command("U2:2,0," + Track + "," + Sector);
            Assert.That(host.Status(), Is.EqualTo(StatusOk), "block write");
            Assert.That(_rig.Drive.Mechanism.Disk!.Side, Is.EqualTo(1), "the ROM selected the second side");
            Assert.That(_rig.Drive.CurrentTrack, Is.EqualTo(Track - 35), "the head is on physical track 25");

            _rig.MemoryWrite(0x0500, new byte[256]);
            host.Command("U1:2,0," + Track + "," + Sector);
            Assert.That(host.Status(), Is.EqualTo(StatusOk), "block read");
            Assert.That(_rig.PeekPage(0x0500), Is.EqualTo(block), "read back through the ROM");
            host.Close(2);

            byte[] sector = new byte[256];
            CbmDiskImage reopened = _rig.EjectAndReopen();
            reopened.ReadRawSector(Track, Sector, sector);
            Assert.That(sector, Is.EqualTo(block), "track 60 of the image file");
            reopened.ReadRawSector(Track - 35, Sector, sector);
            Assert.That(sector, Is.EqualTo(new byte[256]), "the same physical track on the first side is untouched");
        }

        [Test]
        public void Mode1571_Save_GoesToTheSecondSide_WhenTheFirstIsFull()
        {
            // A blank double-sided disk whose BAM says every block of the first side is used,
            // so the DOS has to put the file on the second side.
            byte[] blank = BlankCbmDisk.Build70();
            int bam = BlankCbmDisk.Offset(18, 0);
            for (int i = 4; i < 4 + 35 * 4; i++)
            {
                blank[bam + i] = 0;
            }
            Start(blank, "side1full.d71");
            Enter1571Mode();
            byte[] program = LleDriveTestRig.Pattern(600, 21);

            _rig.Host.Save("OVER", program);
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk));
            Assert.That(_rig.Host.Load("OVER"), Is.EqualTo(program), "LOAD through the drive ROM");

            CbmDiskImage reopened = _rig.EjectAndReopen();
            Assert.That(reopened.ReadFile("OVER"), Is.EqualTo(program), "the file as read from the image FILE by new code");
            byte[] directory = new byte[256];
            reopened.ReadRawSector(18, 1, directory);
            Assert.That(directory[3], Is.GreaterThan((byte)35), "the file's first block is on a track of the second side");
            Assert.That(reopened.BlocksFree, Is.EqualTo(683 - 19 - 3), "side 2 less its BAM track, less the file's 3 blocks");
            Assert.That(_rig.Drive.Mechanism.WriteBack, Is.Null, "the disk is out");
        }

        [Test]
        public void Mode1571_Format_OfAnEmptyD71_GivesAValidDoubleSidedDisk()
        {
            Start(new byte[BlankCbmDisk.Size70], "format.d71");
            _rig.Host.Command("U0>M1");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "U0>M1");

            _rig.Host.Command("N0:TWO SIDES,D7");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk));

            CbmDiskImage reopened = _rig.EjectAndReopen();
            Assert.That(reopened.DiskName, Is.EqualTo("TWO SIDES"));
            Assert.That(reopened.DiskId, Is.EqualTo("D7"));
            Assert.That(reopened.BlocksFree, Is.EqualTo(BlankCbmDisk.BlocksFree70));
            Assert.That(reopened.Directory().Count, Is.EqualTo(0));

            // BAM (track 18 sector 0, up to the disk name) and the second BAM (track 53 sector
            // 0), byte for byte against an empty double-sided disk as BlankCbmDisk lays it out.
            byte[] expected = BlankCbmDisk.Build70();
            byte[] sector = new byte[256];
            reopened.ReadRawSector(18, 0, sector);
            for (int i = 0; i < 0x90; i++)
            {
                Assert.That(sector[i], Is.EqualTo(expected[BlankCbmDisk.Offset(18, 0) + i]), $"BAM byte ${i:X2}");
            }
            for (int i = 0xDD; i < 0x100; i++)
            {
                Assert.That(sector[i], Is.EqualTo(expected[BlankCbmDisk.Offset(18, 0) + i]), $"BAM byte ${i:X2} (free count of a side 1 track)");
            }
            reopened.ReadRawSector(53, 0, sector);
            for (int i = 0; i < 256; i++)
            {
                Assert.That(sector[i], Is.EqualTo(expected[BlankCbmDisk.Offset(53, 0) + i]), $"second BAM byte ${i:X2}");
            }
        }

        /// <summary>
        /// A one-sided <c>.d64</c> file formatted by the 1571 in 1571 mode. A <c>.d64</c> file
        /// has no room for side two, so from the first write to side two the drive works on a
        /// new <c>.d71</c> file beside it and the <c>.d64</c> is left as it was before the
        /// format (Ronny's decision of 2026-12-26). Before that decision side two stayed in
        /// memory and was lost at the eject, without a word.
        /// </summary>
        [Test]
        public void Mode1571_Format_OfAD64File_MakesAD71FileBesideIt_AndLeavesTheD64AsItWas()
        {
            // A one-sided disk with a file on it, so "as it was" means something.
            CbmDiskImage maker = new CbmDiskImage(BlankCbmDisk.Build35());
            Assert.That(maker.WriteFile("KEEP ME", LleDriveTestRig.Pattern(700, 5)), Is.True);
            byte[] before = new byte[BlankCbmDisk.Size35];
            byte[] sector = new byte[256];
            for (int track = 1, at = 0; track <= 35; track++)
            {
                for (int s = 0; s < CbmDiskImage.SectorsOnTrack(track); s++, at += 256)
                {
                    maker.ReadRawSector(track, s, sector);
                    Array.Copy(sector, 0, before, at, 256);
                }
            }
            Start(before, "one side.d64");
            string d64 = _rig.ImagePath;
            string d71 = Path.Combine(_tempDir, "one side.d71");
            List<string> notices = new List<string>();
            _rig.Drive.Mechanism.ImageFileChanged += (string left, string made) => notices.Add(left + " -> " + made);

            _rig.Host.Command("U0>M1");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "U0>M1");
            _rig.Host.Command("N0:TWO SIDES,D7");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "format in 1571 mode");

            Assert.That(File.Exists(d71), Is.True, "a .d71 file with the same name appeared beside the .d64");
            Assert.That(File.ReadAllBytes(d64), Is.EqualTo(before), "the .d64 file is byte for byte what it was before the format");
            Assert.That(notices, Is.EqualTo(new[] { d64 + " -> " + d71 }), "the drive told once, with both files");
            Assert.That(_rig.Drive.Mechanism.WriteBack!.Image.BackingPath, Is.EqualTo(d71), "the drive goes on with the .d71 file");
            Assert.That(_rig.Drive.Mechanism.WriteBack.SectorsNotInImage, Is.EqualTo(0), "nothing written is held in memory only");

            // The directory through the drive's ROM: the empty two-sided disk.
            Assert.That(BlocksFreeInDirectory(_rig.Host.Load("$")), Is.EqualTo(BlankCbmDisk.BlocksFree70), "blocks free as the ROM's directory gives them");

            // A file saved now is on the .d71, and a new drive with that file loads it.
            byte[] program = LleDriveTestRig.Pattern(900, 33);
            _rig.Host.Save("ON TWO SIDES", program);
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "save");
            _rig.Drive.MountDisk(null);

            Assert.That(notices.Count, Is.EqualTo(1), "the drive told once, also after the save and the eject");
            Assert.That(Directory.GetFiles(_tempDir).Length, Is.EqualTo(2), "the folder holds the .d64 and the one .d71");
            Assert.That(File.ReadAllBytes(d64), Is.EqualTo(before), "the .d64 file is still what it was after the save and the eject");
            CbmDiskImage twoSided = new CbmDiskImage(File.ReadAllBytes(d71));
            Assert.That(twoSided.IsDoubleSided, Is.True, "the new file is a two-sided image");
            Assert.That(twoSided.DiskName, Is.EqualTo("TWO SIDES"));
            Assert.That(twoSided.BlocksFree, Is.EqualTo(BlankCbmDisk.BlocksFree70 - 4), "900 bytes take 4 blocks of 254");
            twoSided.ReadRawSector(53, 0, sector);
            byte[] blank70 = BlankCbmDisk.Build70();
            for (int i = 0; i < 256; i++)
            {
                Assert.That(sector[i], Is.EqualTo(blank70[BlankCbmDisk.Offset(53, 0) + i]), $"second BAM byte ${i:X2}");
            }

            LleDriveTestRig second = new LleDriveTestRig("1571", Path.Combine(_tempDir, "again.d71"), File.ReadAllBytes(d71), false);
            second.Host.Command("U0>M1");
            Assert.That(second.Host.Status(), Is.EqualTo(StatusOk), "second drive: U0>M1");
            Assert.That(second.Host.Load("ON TWO SIDES"), Is.EqualTo(program), "a new drive with the .d71 loads the file");
        }

        /// <summary>
        /// A <c>.d71</c> file of the same name that is there already is never written over:
        /// the new file gets <c> (2)</c> in its name, and the next one <c> (3)</c>.
        /// </summary>
        [Test]
        public void Mode1571_Format_OfAD64File_NeverWritesOverAD71FileThatIsThere()
        {
            byte[] there = LleDriveTestRig.Pattern(BlankCbmDisk.Size70, 9);
            string first = Path.Combine(_tempDir, "disk.d71");
            string second = Path.Combine(_tempDir, "disk (2).d71");
            File.WriteAllBytes(first, there);
            File.WriteAllBytes(second, there);
            Start(BlankCbmDisk.Build35(), "disk.d64");

            _rig.Host.Command("U0>M1");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "U0>M1");
            _rig.Host.Command("N0:THIRD,D3");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "format in 1571 mode");
            _rig.Drive.MountDisk(null);

            Assert.That(File.ReadAllBytes(first), Is.EqualTo(there), "disk.d71 is as it was");
            Assert.That(File.ReadAllBytes(second), Is.EqualTo(there), "disk (2).d71 is as it was");
            CbmDiskImage made = new CbmDiskImage(File.ReadAllBytes(Path.Combine(_tempDir, "disk (3).d71")));
            Assert.That(made.DiskName, Is.EqualTo("THIRD"));
            Assert.That(made.BlocksFree, Is.EqualTo(BlankCbmDisk.BlocksFree70));
        }

        /// <summary>
        /// Files saved to the <c>.d64</c> before the command that writes side two stay in the
        /// <c>.d64</c>: the file is put back to what it held before the run of writes that
        /// reached side two (the head had not written for 2 seconds before it), not to what it
        /// held at the mount.
        /// </summary>
        [Test]
        public void Mode1571_Format_OfAD64File_KeepsWhatWasSavedToTheD64BeforeTheFormat()
        {
            Start(BlankCbmDisk.Build35(), "work.d64");
            byte[] program = LleDriveTestRig.Pattern(500, 61);
            _rig.Host.Save("EARLIER", program);
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "save in 1541 mode");

            // Three seconds pass, as when the next command is typed. The motor is still on
            // then (the ROM was measured to keep it on for up to 23 s after a save), so the
            // drive cannot go by the motor to know that a new piece of work begins.
            _rig.Host.Run(3_000_000);
            Assert.That(_rig.Drive.Mechanism.MotorOn, Is.True, "the motor is still on 3 s after the save");
            byte[] afterSave = File.ReadAllBytes(_rig.ImagePath);
            Assert.That(new CbmDiskImage(afterSave).ReadFile("EARLIER"), Is.EqualTo(program), "the saved file is in the .d64");

            _rig.Host.Command("U0>M1");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "U0>M1");
            _rig.Host.Command("N0:WIPED,W1");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "format in 1571 mode");
            _rig.Drive.MountDisk(null);

            Assert.That(File.ReadAllBytes(_rig.ImagePath), Is.EqualTo(afterSave), "the .d64 is what it was after the save, before the format");
            Assert.That(new CbmDiskImage(File.ReadAllBytes(Path.Combine(_tempDir, "work.d71"))).DiskName, Is.EqualTo("WIPED"));
        }

        /// <summary>
        /// A 40-track <c>.d64</c> cannot become a <c>.d71</c> (a <c>.d71</c> holds 35 tracks
        /// per side), so the drive does not write its side two: the format in 1571 mode ends
        /// with an error from the ROM, no <c>.d71</c> is made, and nothing is held in memory
        /// only.
        /// </summary>
        [Test]
        public void Mode1571_Format_OfA40TrackD64File_EndsWithAnError_AndMakesNoD71()
        {
            Start(new byte[196608], "forty.d64");
            int notices = 0;
            _rig.Drive.Mechanism.ImageFileChanged += (string left, string made) => notices++;

            _rig.Host.Command("U0>M1");
            Assert.That(_rig.Host.Status(), Is.EqualTo(StatusOk), "U0>M1");
            _rig.Host.Command("N0:FORTY,F0");
            string status = _rig.Host.Status();
            TestContext.Out.WriteLine("status after the format: " + status);

            Assert.That(status, Is.Not.EqualTo(StatusOk), "the ROM reports that the format failed");
            Assert.That(notices, Is.EqualTo(0));
            Assert.That(Directory.GetFiles(_tempDir).Length, Is.EqualTo(1), "no file was made beside the .d64");
            Assert.That(_rig.Drive.Mechanism.WriteBack!.SectorsNotInImage, Is.EqualTo(0), "nothing written is held in memory only");
        }

        // The number in front of "BLOCKS FREE" in a directory as LOAD"$" gives it: the last
        // line's line number, low byte first (the directory is sent as a BASIC program).
        private static int BlocksFreeInDirectory(byte[] directory)
        {
            byte[] words = System.Text.Encoding.ASCII.GetBytes("BLOCKS FREE");
            for (int at = directory.Length - words.Length; at >= 2; at--)
            {
                int same = 0;
                while (same < words.Length && directory[at + same] == words[same])
                {
                    same++;
                }
                if (same == words.Length)
                {
                    return directory[at - 2] | (directory[at - 1] << 8);
                }
            }
            return -1;
        }

        [Test]
        public void GeosWriter1571_WritesASector_OnTheFirstSide()
        {
            const int Track = 12;
            const int Sector = 9;
            Start(BlankCbmDisk.Build70(), "geos1571.d71");
            LleIecTestHost host = _rig.Host;
            // A block read of the track first: the ROM reads the BAM (disk ID), moves the head
            // to the track and leaves the motor running - the state the GEOS driver has made
            // (its own seek and motor code) before its writer runs.
            host.Open(2, "#3");
            host.Command("U1:2,0," + Track + ",0");
            Assert.That(host.Status(), Is.EqualTo(StatusOk));

            _rig.MemoryWrite(0x0500, GeosWriterProgram(Track, Sector, false));
            _rig.MemoryExecute(0x0500);
            Assert.That(host.Status(), Is.EqualTo(StatusOk));
            Assert.That(_rig.Drive.Peek(0x00), Is.EqualTo((byte)0x01), "the writer leaves 1 in $00 when it wrote the block");
            Assert.That(_rig.Drive.ReadMode, Is.True);

            byte[] sector = new byte[256];
            _rig.EjectAndReopen().ReadRawSector(Track, Sector, sector);
            Assert.That(sector, Is.EqualTo(ExpectedGeosBlock()));
        }

        [Test]
        public void GeosWriter1571_WritesASector_OnTheSecondSide()
        {
            const int Track = 40;     // side 1, physical track 5
            const int Sector = 13;
            Start(BlankCbmDisk.Build70(), "geos1571side2.d71");
            Enter1571Mode();
            LleIecTestHost host = _rig.Host;
            host.Open(2, "#3");
            host.Command("U1:2,0," + Track + ",0");
            Assert.That(host.Status(), Is.EqualTo(StatusOk));
            Assert.That(_rig.Drive.CurrentTrack, Is.EqualTo(Track - 35));

            _rig.MemoryWrite(0x0500, GeosWriterProgram(Track, Sector, true));
            _rig.MemoryExecute(0x0500);
            Assert.That(host.Status(), Is.EqualTo(StatusOk));
            Assert.That(_rig.Drive.Peek(0x00), Is.EqualTo((byte)0x01), "the writer leaves 1 in $00 when it wrote the block");

            byte[] sector = new byte[256];
            CbmDiskImage reopened = _rig.EjectAndReopen();
            reopened.ReadRawSector(Track, Sector, sector);
            Assert.That(sector, Is.EqualTo(ExpectedGeosBlock()), "track 40 of the image file");
            reopened.ReadRawSector(Track - 35, Sector, sector);
            Assert.That(sector, Is.EqualTo(new byte[256]), "track 5 of the first side is untouched");
        }

        private static byte[] ExpectedGeosBlock()
        {
            byte[] expected = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                expected[i] = (byte)(i ^ 0xC3);
            }
            return expected;
        }

        /// <summary>
        /// The block writer of the GEOS 1571 disk driver as a drive program for address $0500:
        /// GEOS source <c>drv/drv1571.s</c>, labels <c>D_DUNK11_0</c> (entered with A = $10, the
        /// write case) to the <c>rts</c> before <c>D_DUNK12</c>, instruction for instruction.
        /// </summary>
        /// <remarks>
        /// Around it is what the same driver does elsewhere, so the writer finds the drive as
        /// GEOS leaves it: <c>SEI</c> and the switch to 2 MHz (<c>DriveStart</c>: bit 5 of
        /// $180F, then <c>JSR $A483</c>); the side select (<c>DriveLoop</c>: bit 2 of $180F
        /// clear for tracks up to 35, set above); and on the way out the switch back to 1 MHz
        /// (<c>e048e</c>) and <c>$EC</c> to $1C0C (<c>Drv_ExitTurbo</c>). Two things are NOT
        /// GEOS's: a loop that fills the data buffer $0700 with X EOR $C3 (GEOS receives the
        /// block from the computer), and the checksum in $3A, which this program gets from the
        /// ROM routine $F5E9 (GEOS adds it up while receiving). The two bytes at the end are
        /// the track and sector as they stand in the sector header (GEOS's <c>e06f9</c>): for
        /// the second side that is the track number 36-70.
        /// </remarks>
        /// <param name="track">Track as in the sector header, 1-70.</param>
        /// <param name="sector">Sector.</param>
        /// <param name="secondSide">True to select the second side.</param>
        /// <returns>The program bytes.</returns>
        internal static byte[] GeosWriterProgram(int track, int sector, bool secondSide)
        {
            List<byte> p = new List<byte>();
            void Add(params byte[] bytes)
            {
                for (int i = 0; i < bytes.Length; i++)
                {
                    p.Add(bytes[i]);
                }
            }

            Add(0x78);                          // SEI
            Add(0xA2, 0x00);                    // LDX #$00             fill $0700 with X EOR $C3
            Add(0x8A);                          // TXA
            Add(0x49, 0xC3);                    // EOR #$C3
            Add(0x9D, 0x00, 0x07);              // STA $0700,X
            Add(0xE8);                          // INX
            Add(0xD0, 0xF7);                    // BNE -9
            Add(0xAD, 0x0F, 0x18);              // LDA $180F            (DriveStart) 2 MHz
            Add(0x09, 0x20);                    // ORA #%00100000
            Add(0x8D, 0x0F, 0x18);              // STA $180F
            Add(0x20, 0x83, 0xA4);              // JSR $A483
            Add(0xAD, 0x0F, 0x18);              // LDA $180F            (DriveLoop) side
            if (secondSide)
            {
                Add(0x09, 0x04);                // ORA #$04
            }
            else
            {
                Add(0x29, 0xFB);                // AND #$FB
            }
            Add(0x8D, 0x0F, 0x18);              // STA $180F
            Add(0xA9, 0x00, 0x85, 0x30);        // LDA #$00 / STA $30   data buffer $0700
            Add(0xA9, 0x07, 0x85, 0x31);        // LDA #$07 / STA $31
            Add(0x20, 0xE9, 0xF5);              // JSR $F5E9            checksum of the buffer
            Add(0x85, 0x3A);                    // STA $3A
            Add(0xA9, 0x10);                    // LDA #$10             the write case
            // D_DUNK11_0:
            Add(0x85, 0x45);                    // STA $45
            int patchHigh = p.Count + 1;
            Add(0xA9, 0x00, 0x85, 0x33);        // LDA #>e06f9 / STA $33
            int patchLow = p.Count + 1;
            Add(0xA9, 0x00, 0x85, 0x32);        // LDA #<e06f9 / STA $32
            // D_DUNK11_1:
            Add(0xA9, 0x07, 0x85, 0x31);        // LoadB $31, 7
            Add(0xBA, 0x86, 0x49);              // TSX / STX $49
            Add(0xA2, 0x01, 0x86, 0x00);        // LDX #1 / STX $00
            Add(0xCA);                          // DEX
            Add(0x8E, 0xAB, 0x02);              // STX $02AB
            Add(0x8E, 0xFE, 0x02);              // STX $02FE
            Add(0x86, 0x3F);                    // STX $3F
            Add(0xA9, 0xEE, 0x8D, 0x0C, 0x1C);  // LoadB $1C0C, $EE
            // D_DUNK11_3:
            Add(0x20, 0x8F, 0xF7);              // JSR $F78F            buffer to GCR
            Add(0x20, 0x0F, 0x97);              // JSR $970F            wait for the block header
            Add(0xA0, 0x09);                    // LDY #9
            Add(0x2C, 0x0F, 0x18);              // BIT $180F            D_DUNK11_4
            Add(0x30, 0xFB);                    // BMI D_DUNK11_4
            Add(0x2C, 0x00, 0x1C);              // BIT $1C00
            Add(0x88);                          // DEY
            Add(0xD0, 0xF5);                    // BNE D_DUNK11_4
            Add(0xA9, 0xFF, 0x8D, 0x03, 0x1C);  // LDA #$FF / STA $1C03
            Add(0xAD, 0x0C, 0x1C);              // LDA $1C0C
            Add(0x29, 0x1F);                    // AND #$1F
            Add(0x09, 0xC0);                    // ORA #$C0
            Add(0x8D, 0x0C, 0x1C);              // STA $1C0C            write mode
            Add(0xA9, 0xFF);                    // LDA #$FF
            Add(0xA0, 0x05);                    // LDY #5
            Add(0x8D, 0x01, 0x1C);              // STA $1C01
            Add(0x2C, 0x0F, 0x18);              // BIT $180F            D_DUNK11_5
            Add(0x30, 0xFB);                    // BMI D_DUNK11_5
            Add(0x2C, 0x00, 0x1C);              // BIT $1C00
            Add(0x88);                          // DEY
            Add(0xD0, 0xF5);                    // BNE D_DUNK11_5
            Add(0xA0, 0xBB);                    // LDY #$BB
            Add(0xB9, 0x00, 0x01);              // LDA $0100,Y          D_DUNK11_7
            Add(0x2C, 0x0F, 0x18);              // BIT $180F
            Add(0x30, 0xFB);                    // BMI *-3
            Add(0x8D, 0x01, 0x1C);              // STA $1C01
            Add(0xC8);                          // INY
            Add(0xD0, 0xF2);                    // BNE D_DUNK11_7
            Add(0xB1, 0x30);                    // LDA ($30),Y          D_DUNK11_8
            Add(0x2C, 0x0F, 0x18);              // BIT $180F
            Add(0x30, 0xFB);                    // BMI *-3
            Add(0x8D, 0x01, 0x1C);              // STA $1C01
            Add(0xC8);                          // INY
            Add(0xD0, 0xF3);                    // BNE D_DUNK11_8
            Add(0x2C, 0x0F, 0x18);              // BIT $180F
            Add(0x30, 0xFB);                    // BMI *-3
            Add(0xAD, 0x0C, 0x1C);              // LDA $1C0C
            Add(0x09, 0xE0);                    // ORA #$E0
            Add(0x8D, 0x0C, 0x1C);              // STA $1C0C            read mode
            Add(0xA9, 0x00, 0x8D, 0x03, 0x1C);  // LoadB $1C03, 0
            Add(0x85, 0x50);                    // STA $50
            Add(0xA9, 0x01);                    // LDA #1
            Add(0x85, 0x00);                    // STA $00
            // The way out.
            Add(0xAD, 0x0F, 0x18);              // LDA $180F            (e048e) 1 MHz
            Add(0x29, 0xDF);                    // AND #$DF
            Add(0x8D, 0x0F, 0x18);              // STA $180F
            Add(0x20, 0x83, 0xA4);              // JSR $A483
            Add(0xA9, 0xEC, 0x8D, 0x0C, 0x1C);  // LoadB $1C0C, $EC     (Drv_ExitTurbo)
            Add(0x58);                          // CLI
            Add(0x60);                          // RTS
            int data = p.Count;                 // e06f9: track, sector
            Add((byte)track, (byte)sector);

            byte[] program = p.ToArray();
            program[patchHigh] = (byte)((0x0500 + data) >> 8);
            program[patchLow] = (byte)((0x0500 + data) & 0xFF);
            Assert.That(program.Length, Is.LessThanOrEqualTo(256), "the program must fit in one drive buffer");
            return program;
        }
    }
}
