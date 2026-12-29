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
    /// Writing to disk with the real drive ROMs: the same tests run on the 1541 (ROM 251968-03)
    /// and on the 1571 (ROM 310654-05, in the 1541 mode it starts in). A computer with no
    /// KERNAL (<see cref="LleIecTestHost"/>) talks to the drive over the serial bus; the drive
    /// ROM does everything else, and each test then opens the image FILE again with new code
    /// and looks at the bytes in it.
    /// </summary>
    /// <param name="model">"1541" or "1571".</param>
    [TestFixture("1541")]
    [TestFixture("1571")]
    public class LleDriveWriteTests(string model)
    {
        private const string StatusOk = "00, OK,00,00";

        private string _tempDir = string.Empty;

        // The running set-up of one test.
        private LleDriveTestRig _rig = null!;
        private LleGcrDriveBoard _drive = null!;
        private LleIecTestHost _host = null!;
        private string _path = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "retrocore-llewrite-" + Guid.NewGuid().ToString("N"));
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

        private void Start(byte[] imageBytes, string fileName, bool writeProtected = false)
        {
            _path = Path.Combine(_tempDir, fileName);
            _rig = new LleDriveTestRig(model, _path, imageBytes, writeProtected);
            _drive = _rig.Drive;
            _host = _rig.Host;
        }

        private CbmDiskImage EjectAndReopen()
        {
            return _rig.EjectAndReopen();
        }

        private static byte[] Pattern(int length, int seed)
        {
            return LleDriveTestRig.Pattern(length, seed);
        }

        private void MemoryWrite(int address, byte[] data)
        {
            _rig.MemoryWrite(address, data);
        }

        private void MemoryExecute(int address)
        {
            _rig.MemoryExecute(address);
        }

        // ── Power-on ──

        [Test]
        public void PowerOn_RomReachesItsIdleLoopInTime()
        {
            Start(BlankCbmDisk.Build35(), "poweron.d64");
            Assert.That(_drive.IsHalted, Is.False);
            // The drive answers its status only when its ROM is up: 73 is the power-on message.
            string status = _host.Status();
            Assert.That(status, Does.StartWith("73,"), "power-on status of the DOS");
            Assert.That(_host.Status(), Is.EqualTo(StatusOk), "reading the status clears it");
        }

        // ── SAVE, LOAD, scratch ──

        [Test]
        public void Save_IsInTheImageFile_AfterTheDiskIsTakenOut()
        {
            Start(BlankCbmDisk.Build35(), "save.d64");
            byte[] program = Pattern(600, 3);
            program[0] = 0x01;
            program[1] = 0x08;

            _host.Save("TESTFILE", program);
            Assert.That(_host.Status(), Is.EqualTo(StatusOk));

            // The drive ROM reads it back from the tracks it wrote.
            Assert.That(_host.Load("TESTFILE"), Is.EqualTo(program), "LOAD through the drive ROM");

            CbmDiskImage reopened = EjectAndReopen();
            Assert.That(reopened.ReadFile("TESTFILE"), Is.EqualTo(program), "the file as read from the image FILE by new code");
            Assert.That(reopened.BlocksFree, Is.EqualTo(BlankCbmDisk.BlocksFree35 - 3), "600 bytes take 3 blocks of 254");
            Assert.That(_drive.Mechanism.WriteBack, Is.Null, "the disk is out");
        }

        /// <summary>
        /// A drive that was asked to read while it was empty, as the C128 does when it is switched on, reads the
        /// disk that is put in afterwards. The ROM moved the head while it looked for a disk, and counts from there.
        /// </summary>
        [Test]
        public void Load_WorksFromADiskPutInAfterTheDriveLookedForOne()
        {
            Start(BlankCbmDisk.Build35(), "late.d64");
            byte[] program = Pattern(600, 3);
            _host.Save("LATE", program);
            _drive.MountDisk(null);
            _drive.Reset();
            _host.Run(LleDriveTestRig.PowerOnMicroseconds);
            _host.Status();
            _host.Open(2, "#");
            _host.Command("U1:2 0 1 0");   // track 1, sector 0: the boot sector
            string empty = _host.Status();
            _host.Close(2);
            Assert.That(empty, Does.Not.StartWith("00,"), "no disk");

            _drive.MountD64(new CbmDiskImage(File.ReadAllBytes(_path), _path));

            Assert.That(_host.Load("LATE"), Is.EqualTo(program));
            Assert.That(_host.Status(), Is.EqualTo(StatusOk));
        }

        [Test]
        public void Scratch_FreesTheBlocks_InTheImageFile()
        {
            Start(BlankCbmDisk.Build35(), "scratch.d64");
            byte[] program = Pattern(300, 9);
            _host.Save("GONE", program);
            Assert.That(_host.Status(), Is.EqualTo(StatusOk));

            _host.Command("S0:GONE");
            Assert.That(_host.Status(), Is.EqualTo("01, FILES SCRATCHED,01,00"));

            CbmDiskImage reopened = EjectAndReopen();
            Assert.That(reopened.ReadFile("GONE"), Is.Null);
            Assert.That(reopened.BlocksFree, Is.EqualTo(BlankCbmDisk.BlocksFree35));
        }

        [Test]
        public void Save_OnAWriteProtectedDisk_GivesDosError26_AndTheFileIsUntouched()
        {
            byte[] blank = BlankCbmDisk.Build35();
            Start(blank, "protected.d64", writeProtected: true);

            // The DOS refuses already when the file is opened for writing, and then does not
            // take data on the channel (measured: it does not acknowledge the bytes), so the
            // test asks for the status right after the open, as a computer would after its
            // KERNAL reported the time-out.
            _host.Open(1, "NOPE");
            Assert.That(_host.Status(), Does.StartWith("26,"), "26 = WRITE PROTECT ON");

            // A block write straight to a sector is refused the same way.
            _host.Open(2, "#");
            _host.Command("U2:2,0,1,0");
            Assert.That(_host.Status(), Does.StartWith("26,"), "block write on a protected disk");

            _drive.MountDisk(null);
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(blank), "not one byte of the image file changed");
        }

        // ── Block write in every speed zone ──

        [Test]
        public void BlockWrite_AndBlockRead_WorkInEachOfTheFourSpeedZones()
        {
            Start(BlankCbmDisk.Build35(), "zones.d64");
            // Channel 2 on buffer 2, which is drive memory $0500-$05FF.
            _host.Open(2, "#2");
            Assert.That(_host.Status(), Is.EqualTo(StatusOk), "opening a channel clears the power-on message (measured)");

            int[] tracks = { 1, 20, 25, 31 };
            int[] sectors = { 20, 18, 17, 16 };   // the last sector of each track
            for (int i = 0; i < tracks.Length; i++)
            {
                byte[] block = Pattern(256, 40 + i);
                MemoryWrite(0x0500, block);
                _host.Command("U2:2,0," + tracks[i] + "," + sectors[i]);
                Assert.That(_host.Status(), Is.EqualTo(StatusOk), $"block write, track {tracks[i]}");
                Assert.That(_drive.CurrentTrack, Is.EqualTo(tracks[i]));
                Assert.That(_drive.Mechanism.Zone, Is.EqualTo(GcrSpeedZone.OfTrack(tracks[i])),
                    $"the ROM selects zone {GcrSpeedZone.OfTrack(tracks[i])} for track {tracks[i]}");

                // Wipe the buffer, then let the ROM read the sector back off the track.
                MemoryWrite(0x0500, new byte[256]);
                _host.Command("U1:2,0," + tracks[i] + "," + sectors[i]);
                Assert.That(_host.Status(), Is.EqualTo(StatusOk), $"block read, track {tracks[i]}");
                byte[] back = _rig.PeekPage(0x0500);
                Assert.That(back, Is.EqualTo(block), $"read back through the ROM, track {tracks[i]}");
            }
            _host.Close(2);

            CbmDiskImage reopened = EjectAndReopen();
            byte[] sector = new byte[256];
            for (int i = 0; i < tracks.Length; i++)
            {
                reopened.ReadRawSector(tracks[i], sectors[i], sector);
                Assert.That(sector, Is.EqualTo(Pattern(256, 40 + i)), $"image file, track {tracks[i]} sector {sectors[i]}");
            }
            Assert.That(_drive.Mechanism.WriteBack, Is.Null);
        }

        // ── Drive programs: M-W then M-E ──

        [Test]
        public void DriveProgram_WritesASectorThroughTheJobQueue()
        {
            const int Track = 5;
            const int Sector = 7;
            Start(BlankCbmDisk.Build35(), "jobqueue.d64");
            _host.Command("I0");   // the ROM reads the BAM and learns the disk ID it puts in headers
            Assert.That(_host.Status(), Is.EqualTo(StatusOk));

            // Fills buffer 1 ($0400) with X EOR $5A, then asks the disk controller to write it:
            // job code $90 (write) into job slot 1 ($01), its track and sector in $08/$09, and
            // waits until the controller has replaced the job code with a result (bit 7 clear).
            byte[] program =
            {
                0xA2, 0x00,             // LDX #$00
                0x8A,                   // TXA
                0x49, 0x5A,             // EOR #$5A
                0x9D, 0x00, 0x04,       // STA $0400,X
                0xE8,                   // INX
                0xD0, 0xF7,             // BNE -9
                0xA9, Track,            // LDA #track
                0x85, 0x08,             // STA $08
                0xA9, Sector,           // LDA #sector
                0x85, 0x09,             // STA $09
                0xA9, 0x90,             // LDA #$90
                0x85, 0x01,             // STA $01
                0x58,                   // CLI
                0xA5, 0x01,             // LDA $01
                0x30, 0xFC,             // BMI -4
                0x60,                   // RTS
            };
            MemoryWrite(0x0500, program);
            MemoryExecute(0x0500);
            Assert.That(_host.Status(), Is.EqualTo(StatusOk));
            Assert.That(_drive.Peek(0x01), Is.EqualTo((byte)0x01), "job result 1 = done without error");

            byte[] expected = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                expected[i] = (byte)(i ^ 0x5A);
            }
            byte[] sector = new byte[256];
            EjectAndReopen().ReadRawSector(Track, Sector, sector);
            Assert.That(sector, Is.EqualTo(expected));
        }

        [Test]
        public void DriveProgram_WritesASectorWithTheRegisterSequenceOfTheGeosDiskDriver()
        {
            const int Track = 9;
            const int Sector = 4;
            Start(BlankCbmDisk.Build35(), "geoswriter.d64");
            // A block read of the same track first: the ROM reads the BAM (disk ID), moves the
            // head to the track and leaves the motor running, which is the state the GEOS
            // driver has made before its writer runs.
            _host.Open(2, "#3");
            _host.Command("U1:2,0," + Track + ",0");
            Assert.That(_host.Status(), Is.EqualTo(StatusOk));

            byte[] program = GeosWriterProgram(Track, Sector);
            MemoryWrite(0x0500, program);
            MemoryExecute(0x0500);
            Assert.That(_host.Status(), Is.EqualTo(StatusOk));
            Assert.That(_drive.Peek(0x00), Is.EqualTo((byte)0x01), "the writer leaves 1 in $00 when it wrote the block");
            Assert.That(_drive.ReadMode, Is.True);

            byte[] expected = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                expected[i] = (byte)(i ^ 0xA5);
            }
            byte[] sector = new byte[256];
            EjectAndReopen().ReadRawSector(Track, Sector, sector);
            Assert.That(sector, Is.EqualTo(expected));
        }

        /// <summary>
        /// The block writer of the GEOS 1541 disk driver as a drive program for address $0500:
        /// GEOS source <c>drv/drv1541.s</c>, labels <c>D_DUNK11_0</c> (entered with A = $10, the
        /// write case) to <c>D_DUNK11_9</c>, instruction for instruction. Before it, a loop
        /// fills the driver's data buffer $0700 with X EOR $A5; around it are the driver's
        /// <c>SEI</c> (DriveStart) and its way out (<c>Drv_ExitTurbo</c>: $EC to $1C0C, then the
        /// interrupts back on). The track and sector the driver receives from the computer are
        /// the two bytes at the end.
        /// </summary>
        /// <param name="track">Track to write.</param>
        /// <param name="sector">Sector to write.</param>
        /// <returns>The program bytes.</returns>
        internal static byte[] GeosWriterProgram(int track, int sector)
        {
            List<byte> p = new List<byte>();
            void Add(params byte[] bytes)
            {
                for (int i = 0; i < bytes.Length; i++)
                {
                    p.Add(bytes[i]);
                }
            }

            Add(0x78);                          // SEI                  (DriveStart)
            Add(0xA2, 0x00);                    // LDX #$00             fill $0700 with X EOR $A5
            Add(0x8A);                          // TXA
            Add(0x49, 0xA5);                    // EOR #$A5
            Add(0x9D, 0x00, 0x07);              // STA $0700,X
            Add(0xE8);                          // INX
            Add(0xD0, 0xF7);                    // BNE -9
            Add(0xA9, 0x00, 0x85, 0x30);        // LDA #$00 / STA $30   buffer pointer low
            Add(0xA9, 0x10);                    // LDA #$10             the write case
            // D_DUNK11_0:
            Add(0x85, 0x45);                    // STA $45
            int patchHigh = p.Count + 1;
            Add(0xA9, 0x00, 0x85, 0x33);        // LDA #>DDatas / STA $33
            int patchLow = p.Count + 1;
            Add(0xA9, 0x00, 0x85, 0x32);        // LDA #<DDatas / STA $32
            // D_DUNK11_1:
            Add(0xA9, 0x07, 0x85, 0x31);        // LoadB $31, 7
            Add(0xBA, 0x86, 0x49);              // TSX / STX $49
            Add(0xA2, 0x01, 0x86, 0x00);        // LDX #1 / STX $00
            Add(0xCA, 0x86, 0x3F);              // DEX / STX $3F
            Add(0xA9, 0xEE, 0x8D, 0x0C, 0x1C);  // LoadB $1C0C, $EE
            // D_DUNK11_3:
            Add(0x20, 0xE9, 0xF5);              // JSR $F5E9            parity of the data buffer
            Add(0x85, 0x3A);                    // STA $3A
            Add(0xAD, 0x00, 0x1C);              // LDA $1C00
            Add(0x29, 0x10);                    // AND #$10             write protect?
            Add(0xD0, 0x04);                    // BNE D_DUNK11_4
            Add(0xA9, 0x08);                    // LDA #$08
            int branchToEnd = p.Count + 1;
            Add(0xD0, 0x00);                    // BNE D_DUNK11_9
            // D_DUNK11_4:
            Add(0x20, 0x8F, 0xF7);              // JSR $F78F            buffer to GCR
            Add(0x20, 0x10, 0xF5);              // JSR $F510            wait for the block header
            Add(0xA2, 0x09);                    // LDX #9
            Add(0x50, 0xFE);                    // BVC *                D_DUNK11_5
            Add(0xB8);                          // CLV
            Add(0xCA);                          // DEX
            Add(0xD0, 0xFA);                    // BNE D_DUNK11_5
            Add(0xA9, 0xFF, 0x8D, 0x03, 0x1C);  // LDA #$FF / STA $1C03
            Add(0xAD, 0x0C, 0x1C);              // LDA $1C0C
            Add(0x29, 0x1F);                    // AND #$1F
            Add(0x09, 0xC0);                    // ORA #$C0
            Add(0x8D, 0x0C, 0x1C);              // STA $1C0C            write mode
            Add(0xA9, 0xFF);                    // LDA #$FF
            Add(0xA2, 0x05);                    // LDX #5
            Add(0x8D, 0x01, 0x1C);              // STA $1C01
            Add(0xB8);                          // CLV
            Add(0x50, 0xFE);                    // BVC *                D_DUNK11_6
            Add(0xB8);                          // CLV
            Add(0xCA);                          // DEX
            Add(0xD0, 0xFA);                    // BNE D_DUNK11_6
            Add(0xA0, 0xBB);                    // LDY #$BB
            Add(0xB9, 0x00, 0x01);              // LDA $0100,Y          D_DUNK11_7
            Add(0x50, 0xFE);                    // BVC *
            Add(0xB8);                          // CLV
            Add(0x8D, 0x01, 0x1C);              // STA $1C01
            Add(0xC8);                          // INY
            Add(0xD0, 0xF4);                    // BNE D_DUNK11_7
            Add(0xB1, 0x30);                    // LDA ($30),Y          D_DUNK11_8
            Add(0x50, 0xFE);                    // BVC *
            Add(0xB8);                          // CLV
            Add(0x8D, 0x01, 0x1C);              // STA $1C01
            Add(0xC8);                          // INY
            Add(0xD0, 0xF5);                    // BNE D_DUNK11_8
            Add(0x50, 0xFE);                    // BVC *
            Add(0xAD, 0x0C, 0x1C);              // LDA $1C0C
            Add(0x09, 0xE0);                    // ORA #$E0
            Add(0x8D, 0x0C, 0x1C);              // STA $1C0C            read mode
            Add(0xA9, 0x00, 0x8D, 0x03, 0x1C);  // LoadB $1C03, 0
            Add(0x85, 0x50);                    // STA $50
            Add(0xA9, 0x01);                    // LDA #1
            // D_DUNK11_9:
            int end = p.Count;
            Add(0x85, 0x00);                    // STA $00
            Add(0xA9, 0xEC, 0x8D, 0x0C, 0x1C);  // LoadB $1C0C, $EC     (Drv_ExitTurbo)
            Add(0x58);                          // CLI
            Add(0x60);                          // RTS
            int data = p.Count;                 // DDatas: track, sector
            Add((byte)track, (byte)sector);

            byte[] program = p.ToArray();
            program[branchToEnd] = (byte)(end - (branchToEnd + 1));
            program[patchHigh] = (byte)((0x0500 + data) >> 8);
            program[patchLow] = (byte)((0x0500 + data) & 0xFF);
            Assert.That(program.Length, Is.LessThanOrEqualTo(256), "the program must fit in one drive buffer");
            return program;
        }

        // ── Format ──

        [Test]
        public void Format_OfAnEmptyImage_GivesAValidEmptyDisk()
        {
            Start(new byte[BlankCbmDisk.Size35], "format.d64");

            _host.Command("N0:NEW DISK,R7");
            Assert.That(_host.Status(), Is.EqualTo(StatusOk));

            CbmDiskImage reopened = EjectAndReopen();
            Assert.That(reopened.DiskName, Is.EqualTo("NEW DISK"));
            Assert.That(reopened.DiskId, Is.EqualTo("R7"));
            Assert.That(reopened.DosType, Is.EqualTo("2A"));
            Assert.That(reopened.BlocksFree, Is.EqualTo(BlankCbmDisk.BlocksFree35));
            Assert.That(reopened.Directory().Count, Is.EqualTo(0));
            Assert.That(_drive.Mechanism.WriteBack, Is.Null);

            // The BAM and the first directory sector, byte for byte, against an empty disk as
            // BlankCbmDisk lays it out (name and ID aside, which are checked above).
            byte[] expectedImage = BlankCbmDisk.Build35();
            byte[] bam = new byte[256];
            reopened.ReadRawSector(18, 0, bam);
            for (int i = 0; i < 0x90; i++)
            {
                Assert.That(bam[i], Is.EqualTo(expectedImage[BlankCbmDisk.Offset(18, 0) + i]), $"BAM byte ${i:X2}");
            }
            byte[] dir = new byte[256];
            reopened.ReadRawSector(18, 1, dir);
            Assert.That(dir[0], Is.EqualTo((byte)0x00));
            Assert.That(dir[1], Is.EqualTo((byte)0xFF));
            for (int i = 2; i < 256; i++)
            {
                Assert.That(dir[i], Is.EqualTo((byte)0x00), $"directory byte ${i:X2}");
            }

            // A disk the ROM formatted takes a SAVE and gives the file back.
            _drive.MountD64(new CbmDiskImage(File.ReadAllBytes(_path), _path));
            _host.Run(GcrDriveMechanism.DiskChangeMicroseconds * 2);
            byte[] program = Pattern(700, 5);
            _host.Save("AFTER", program);
            Assert.That(_host.Status(), Is.EqualTo(StatusOk));
            Assert.That(EjectAndReopen().ReadFile("AFTER"), Is.EqualTo(program));
        }
    }
}
