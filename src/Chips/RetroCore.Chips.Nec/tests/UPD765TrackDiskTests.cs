//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Nec.Floppy.UPD765;

namespace RetroCore.Chips.Nec.Tests
{
    /// <summary>
    /// The uPD765 with a disk that keeps its ID fields (<see cref="IFloppyTrackDisk"/>), on a board that has the chip
    /// alone: the drive is picked by the unit lines, and every byte is moved by the processor through the data
    /// register (the non-DMA mode). The expected answers are from NEC's data sheet of December 1978.
    /// </summary>
    [TestFixture]
    public sealed class UPD765TrackDiskTests
    {
        // The chip at port 0: the main status register and the data register.
        private const uint PortMsr = 4;
        private const uint PortData = 5;

        // Main status register: request for master, data direction (1 = chip to processor), execution phase in the
        // non-DMA mode, busy.
        private const byte RQM = 0x80;
        private const byte DIO = 0x40;
        private const byte EXM = 0x20;
        private const byte CB = 0x10;

        // One turn of a disk at 300 turns a minute, in Clocks of one microsecond.
        private const int OneTurn = 200_000;

        /// <summary>
        /// READ DATA hands the sector over byte by byte through the data register. The main status register shows the
        /// execution phase in bit 5 while it lasts. With no Terminal Count the command goes on to the sector after
        /// the last one and ends with EN ("When the FDC tries to access a Sector beyond the final Sector of a
        /// Cylinder, this flag is set").
        /// </summary>
        [Test]
        public void ReadData_WithoutDma_GivesTheSectorThroughTheDataRegister()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            Fill(disk.Track(0, 0)[2].Data, 0x31);
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x46, 0x00, 0, 0, 3, 2, 3, 0x2A, 0xFF });

            Assert.That(run.Data.Count, Is.EqualTo(512));
            for (int i = 0; i < 512; i++) Assert.That(run.Data[i], Is.EqualTo((byte)(0x31 + i)), "byte " + i);
            Assert.That(run.SawExecutionBit, Is.True, "bit 5 of the main status register during the execution phase");
            Assert.That(run.Result.Count, Is.EqualTo(7));
            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x40), "ST0: abnormal termination");
            Assert.That(run.Result[1], Is.EqualTo(0x80), "ST1: EN");
            Assert.That(run.Result[2], Is.EqualTo(0x00), "ST2");
            Assert.That(fdc.ReadPort(PortMsr), Is.EqualTo(RQM), "idle again, bit 5 off");
        }

        /// <summary>
        /// The Terminal Count ends READ DATA at the end of the sector, with normal termination. The ID in the result
        /// is the one of the data sheet's Table 2: R + 1 when the last sector of the command was not reached.
        /// </summary>
        [Test]
        public void ReadData_EndedByTheTerminalCount_EndsNormally()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x46, 0x00, 0, 0, 1, 2, 9, 0x2A, 0xFF }, terminalCountAfter: 512);

            Assert.That(run.Data.Count, Is.EqualTo(512));
            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x00), "ST0: normal termination");
            Assert.That(run.Result[1], Is.EqualTo(0x00), "ST1");
            Assert.That(run.Result[3], Is.EqualTo(0), "C");
            Assert.That(run.Result[4], Is.EqualTo(0), "H");
            Assert.That(run.Result[5], Is.EqualTo(2), "R");
            Assert.That(run.Result[6], Is.EqualTo(2), "N");
        }

        /// <summary>
        /// A sector whose data has a checksum error is handed over, and then the command ends with DE in status
        /// register 1 and DD in status register 2 ("if a CRC error occurs in the Data Field the FDC sets the DE flag
        /// ... sets the DD flag in Status Register 2 to a 1, and terminates the Read Data Command").
        /// </summary>
        [Test]
        public void ReadData_OfASectorWithADataError_EndsWithDeAndDd()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            disk.Track(0, 0)[0].Status1 = 0x20;
            disk.Track(0, 0)[0].Status2 = 0x20;
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x46, 0x00, 0, 0, 1, 2, 9, 0x2A, 0xFF });

            Assert.That(run.Data.Count, Is.EqualTo(512), "the sector is handed over, and no second one");
            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x40), "ST0: abnormal termination");
            Assert.That(run.Result[1], Is.EqualTo(0x20), "ST1: DE");
            Assert.That(run.Result[2], Is.EqualTo(0x20), "ST2: DD");
        }

        /// <summary>
        /// A sector whose ID field has the checksum error gives no data: DE without DD ("If the FDC detects a CRC
        /// error in the ID field, this flag is set" is DE; DD is for the data field).
        /// </summary>
        [Test]
        public void ReadData_OfASectorWithAnIdError_GivesNoData()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            disk.Track(0, 0)[0].Status1 = 0x20;
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x46, 0x00, 0, 0, 1, 2, 9, 0x2A, 0xFF });

            Assert.That(run.Data.Count, Is.EqualTo(0));
            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x40));
            Assert.That(run.Result[1], Is.EqualTo(0x20), "ST1: DE");
            Assert.That(run.Result[2], Is.EqualTo(0x00), "ST2: no DD");
        }

        /// <summary>
        /// A sector that is not on the track: ND, after the index hole has passed twice ("If the FDC detects the
        /// Index Hole twice without finding the right sector ... sets the ND (No Data) flag").
        /// </summary>
        [Test]
        public void ReadData_OfASectorThatIsNotThere_EndsWithNdAfterTwoIndexHoles()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x46, 0x00, 0, 0, 0x41, 2, 0x41, 0x2A, 0xFF });

            Assert.That(run.Data.Count, Is.EqualTo(0));
            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x40));
            Assert.That(run.Result[1], Is.EqualTo(0x04), "ST1: ND");
            Assert.That(run.Clocks, Is.GreaterThan(OneTurn), "more than one turn");
            Assert.That(run.Clocks, Is.LessThanOrEqualTo((2 * OneTurn) + 1000), "no more than two turns");
        }

        /// <summary>
        /// A sector whose ID field names another cylinder: ND and WC ("when the contents of C on the medium is
        /// different from that stored in the IDR, this flag is set").
        /// </summary>
        [Test]
        public void ReadData_OfASectorWithAnotherCylinderInItsId_SetsWc()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x46, 0x00, 5, 0, 1, 2, 1, 0x2A, 0xFF });

            Assert.That(run.Result[1], Is.EqualTo(0x04), "ST1: ND");
            Assert.That(run.Result[2], Is.EqualTo(0x10), "ST2: WC");
        }

        /// <summary>
        /// A track that was never formatted has no ID address mark: MA, for READ DATA and for READ ID ("If the FDC
        /// cannot detect the ID Address Mark after encountering the index hole twice, then this flag is set").
        /// </summary>
        /// <param name="command">
        /// The command byte: READ DATA or READ ID.
        /// </param>
        [TestCase(0x46)]
        [TestCase(0x4A)]
        public void ATrackThatWasNeverFormatted_EndsWithMa(int command)
        {
            MemoryDisk disk = new MemoryDisk(1, 1);
            UPD765FDC fdc = BoardWith(disk);

            Run run = command == 0x4A
                ? Command(fdc, null, new byte[] { 0x4A, 0x00 })
                : Command(fdc, null, new byte[] { 0x46, 0x00, 0, 0, 1, 2, 1, 0x2A, 0xFF });

            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x40));
            Assert.That(run.Result[1], Is.EqualTo(0x01), "ST1: MA");
        }

        /// <summary>
        /// READ DATA of a sector with the deleted data mark hands it over, sets CM and ends after this sector ("the
        /// FDC sets the CM (Control Mark) flag in Status Register 2 to a 1 (high), and terminates the Read Data
        /// Command, unless SK = 1").
        /// </summary>
        [Test]
        public void ReadData_OfADeletedSector_SetsCmAndEndsAfterIt()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            disk.Track(0, 0)[0].Status2 = 0x40;
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x46, 0x00, 0, 0, 1, 2, 9, 0x2A, 0xFF });

            Assert.That(run.Data.Count, Is.EqualTo(512));
            Assert.That(run.Result[2] & 0x40, Is.EqualTo(0x40), "ST2: CM");
        }

        /// <summary>
        /// With SK set the sector with the deleted data mark is passed over and the next one is read ("If SK = 1,
        /// the FDC skips the sector with the Deleted Data Address Mark and reads the next sector").
        /// </summary>
        [Test]
        public void ReadData_WithSk_PassesOverADeletedSector()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            disk.Track(0, 0)[0].Status2 = 0x40;
            Fill(disk.Track(0, 0)[0].Data, 0x10);
            Fill(disk.Track(0, 0)[1].Data, 0x77);
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x66, 0x00, 0, 0, 1, 2, 2, 0x2A, 0xFF });

            Assert.That(run.Data.Count, Is.EqualTo(512));
            Assert.That(run.Data[0], Is.EqualTo(0x77), "the data of sector 2");
            Assert.That(run.Result[2] & 0x40, Is.EqualTo(0x00), "ST2: no CM");
        }

        /// <summary>
        /// READ DELETED DATA is the mirror: a sector with the normal data mark sets CM.
        /// </summary>
        [Test]
        public void ReadDeletedData_OfANormalSector_SetsCm()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            disk.Track(0, 0)[1].Status2 = 0x40;
            UPD765FDC fdc = BoardWith(disk);

            Run normal = Command(fdc, null, new byte[] { 0x4C, 0x00, 0, 0, 1, 2, 1, 0x2A, 0xFF });
            Assert.That(normal.Data.Count, Is.EqualTo(512));
            Assert.That(normal.Result[2] & 0x40, Is.EqualTo(0x40), "ST2: CM for the normal sector");

            Run deleted = Command(fdc, null, new byte[] { 0x4C, 0x00, 0, 0, 2, 2, 2, 0x2A, 0xFF });
            Assert.That(deleted.Data.Count, Is.EqualTo(512));
            Assert.That(deleted.Result[2] & 0x40, Is.EqualTo(0x00), "ST2: no CM for the deleted sector");
        }

        /// <summary>
        /// READ ID gives an ID field of the track the head is on, with normal termination.
        /// </summary>
        [Test]
        public void ReadId_GivesAnIdFieldOfTheTrack()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x4A, 0x00 });

            Assert.That(run.Result.Count, Is.EqualTo(7));
            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x00), "ST0: normal termination");
            Assert.That(run.Result[3], Is.EqualTo(0), "C");
            Assert.That(run.Result[4], Is.EqualTo(0), "H");
            Assert.That(run.Result[5], Is.InRange(1, 9), "R");
            Assert.That(run.Result[6], Is.EqualTo(2), "N");
        }

        /// <summary>
        /// READ ID on a track whose ID fields all have a checksum error: ND ("During executing the READ ID Command,
        /// if the FDC cannot read the ID field without an error, then this flag is set").
        /// </summary>
        [Test]
        public void ReadId_OnATrackOfBadIdFields_EndsWithNd()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 2, 2);
            disk.Track(0, 0)[0].Status1 = 0x20;
            disk.Track(0, 0)[1].Status1 = 0x20;
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x4A, 0x00 });

            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x40));
            Assert.That(run.Result[1], Is.EqualTo(0x04), "ST1: ND");
        }

        /// <summary>
        /// WRITE DATA takes the sector byte by byte through the data register and puts it on the disk; WRITE DELETED
        /// DATA also gives the sector the deleted data mark.
        /// </summary>
        /// <param name="command">
        /// The command byte.
        /// </param>
        /// <param name="deleted">
        /// Whether the sector has the deleted data mark afterwards.
        /// </param>
        [TestCase(0x45, false)]
        [TestCase(0x49, true)]
        public void WriteData_WithoutDma_PutsTheSectorOnTheDisk(int command, bool deleted)
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            UPD765FDC fdc = BoardWith(disk);
            byte[] data = new byte[512];
            Fill(data, 0x63);

            Run run = Command(fdc, data, new byte[] { (byte)command, 0x00, 0, 0, 4, 2, 4, 0x2A, 0xFF });

            Assert.That(run.Written, Is.EqualTo(512));
            Assert.That(run.Result[1], Is.EqualTo(0x80), "ST1: EN, the end without a Terminal Count");
            Assert.That(disk.Track(0, 0)[3].Data, Is.EqualTo(data));
            Assert.That(disk.Track(0, 0)[3].Status2 & 0x40, Is.EqualTo(deleted ? 0x40 : 0x00));
        }

        /// <summary>
        /// A write to a write-protected disk ends with NW and writes nothing ("if the FDC detects a write protect
        /// signal from the FDD, then this flag is set").
        /// </summary>
        /// <param name="format">
        /// <c>true</c> for FORMAT A TRACK, <c>false</c> for WRITE DATA.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void AWriteToAProtectedDisk_EndsWithNw(bool format)
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            disk.IsWriteProtected = true;
            UPD765FDC fdc = BoardWith(disk);

            Run run = format
                ? Command(fdc, new byte[36], new byte[] { 0x4D, 0x00, 2, 9, 0x52, 0xE5 })
                : Command(fdc, new byte[512], new byte[] { 0x45, 0x00, 0, 0, 1, 2, 1, 0x2A, 0xFF });

            Assert.That(run.Written, Is.EqualTo(0));
            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x40));
            Assert.That(run.Result[1], Is.EqualTo(0x02), "ST1: NW");
            Assert.That(disk.Writes + disk.Formats, Is.EqualTo(0));
        }

        /// <summary>
        /// FORMAT A TRACK asks for four bytes for each sector (C, H, R and N) and hands the disk the new ID fields,
        /// the gap and the filler byte.
        /// </summary>
        [Test]
        public void FormatATrack_TakesFourBytesForEachSector()
        {
            MemoryDisk disk = new MemoryDisk(1, 1);
            UPD765FDC fdc = BoardWith(disk);
            byte[] ids = new byte[36];
            for (int i = 0; i < 9; i++)
            {
                ids[(i * 4) + 0] = 0;
                ids[(i * 4) + 1] = 0;
                ids[(i * 4) + 2] = (byte)(0x41 + i);
                ids[(i * 4) + 3] = 2;
            }

            Run run = Command(fdc, ids, new byte[] { 0x4D, 0x00, 2, 9, 0x52, 0xE5 });

            Assert.That(run.Written, Is.EqualTo(36));
            Assert.That(run.Result.Count, Is.EqualTo(7));
            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x00), "ST0: normal termination");
            List<MemorySector> track = disk.Track(0, 0);
            Assert.That(track.Count, Is.EqualTo(9));
            for (int i = 0; i < 9; i++)
            {
                Assert.That(track[i].Sector, Is.EqualTo(0x41 + i));
                Assert.That(track[i].SizeCode, Is.EqualTo(2));
                Assert.That(track[i].Data.Length, Is.EqualTo(512));
                Assert.That(track[i].Data[0], Is.EqualTo(0xE5));
                Assert.That(track[i].Data[511], Is.EqualTo(0xE5));
            }
            Assert.That(disk.LastGap3, Is.EqualTo(0x52));
        }

        /// <summary>
        /// A read or a write for side 1 of a drive with one head ends with NR ("If a read or write command is issued
        /// to Side 1 of a single sided drive, then this flag is set").
        /// </summary>
        [Test]
        public void ACommandForSide1OfADriveWithOneHead_EndsWithNr()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x46, 0x04, 0, 1, 1, 2, 1, 0x2A, 0xFF });

            Assert.That(run.Result[0] & 0xC8, Is.EqualTo(0x48), "ST0: abnormal termination and NR");
        }

        /// <summary>
        /// A byte the processor does not take in time is lost: OR ("If the FDC is not serviced by the main-systems
        /// during data transfers, within a certain time interval, this flag is set").
        /// </summary>
        [Test]
        public void ReadData_WhenTheProcessorDoesNotTakeTheBytes_EndsWithOr()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, null, new byte[] { 0x46, 0x00, 0, 0, 1, 2, 1, 0x2A, 0xFF }, takeData: false);

            Assert.That(run.Result[0] & 0xC0, Is.EqualTo(0x40));
            Assert.That(run.Result[1] & 0x10, Is.EqualTo(0x10), "ST1: OR");
        }

        /// <summary>
        /// In the non-DMA mode the interrupt line rises for each byte and falls when the byte is read, and the data
        /// request line is never used.
        /// </summary>
        [Test]
        public void WithoutDma_TheInterruptLineRisesForEachByte()
        {
            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            UPD765FDC fdc = BoardWith(disk);
            int rises = 0;
            int requests = 0;
            fdc.OnIRQ += active => { if (active) rises++; };
            fdc.OnDRQ += active => { if (active) requests++; };

            Run run = Command(fdc, null, new byte[] { 0x46, 0x00, 0, 0, 1, 2, 9, 0x2A, 0xFF }, terminalCountAfter: 512);

            Assert.That(run.Data.Count, Is.EqualTo(512));
            Assert.That(rises, Is.EqualTo(513), "one for each byte and one for the result");
            Assert.That(requests, Is.EqualTo(0));
        }

        /// <summary>
        /// The board says which drive a unit number reaches, and SENSE DRIVE STATUS shows the lines of that drive: no
        /// drive gives neither "ready" nor "write protected"; an empty drive gives "write protected" when the board
        /// says its drives do; a drive with a disk is ready.
        /// </summary>
        [Test]
        public void SenseDriveStatus_ShowsTheDriveTheUnitLinesReach()
        {
            UPD765FDC fdc = new UPD765FDC(0, 8, "FDC");
            fdc.UseOwnLines(unit => unit & 1);
            fdc.EmptyDriveReadsWriteProtected = true;
            fdc.InstallDrive(0, 42, 1);

            Assert.That(DriveStatus(fdc, 1) & 0x60, Is.EqualTo(0x00), "no drive on unit 1");
            Assert.That(DriveStatus(fdc, 0) & 0x60, Is.EqualTo(0x40), "an empty drive on unit 0");

            MemoryDisk disk = MemoryDisk.Formatted(1, 9, 2);
            Assert.That(fdc.InsertTrackDisk(1, disk), Is.False, "no disk into a drive that is not there");
            Assert.That(fdc.InsertTrackDisk(0, disk), Is.True);
            Assert.That(DriveStatus(fdc, 0) & 0x60, Is.EqualTo(0x20), "ready, not protected");
            Assert.That(DriveStatus(fdc, 2) & 0x60, Is.EqualTo(0x20), "unit 2 reaches the same drive");
            Assert.That(DriveStatus(fdc, 2) & 0x03, Is.EqualTo(0x02), "and the status names the unit of the command");

            disk.IsWriteProtected = true;
            Assert.That(DriveStatus(fdc, 0) & 0x60, Is.EqualTo(0x60), "ready and protected");

            fdc.EjectDisk(0);
            Assert.That(DriveStatus(fdc, 0) & 0x60, Is.EqualTo(0x40), "empty again");

            // A second drive is put in and taken away again, with its disk.
            fdc.InstallDrive(1, 42, 1);
            Assert.That(DriveStatus(fdc, 1) & 0x60, Is.EqualTo(0x40), "an empty drive on unit 1");
            Assert.That(fdc.InsertTrackDisk(1, MemoryDisk.Formatted(1, 9, 2)), Is.True);
            Assert.That(DriveStatus(fdc, 1) & 0x60, Is.EqualTo(0x20));
            fdc.RemoveDrive(1);
            Assert.That(DriveStatus(fdc, 1) & 0x60, Is.EqualTo(0x00), "no drive on unit 1 again");
            Assert.That(fdc.IsDriveReady(1), Is.False);
            Assert.That(fdc.InsertTrackDisk(1, disk), Is.False);
        }

        /// <summary>
        /// A disk the image cannot format (no room in the file) ends FORMAT A TRACK with abnormal termination and EC.
        /// </summary>
        [Test]
        public void FormatATrack_TheDiskRefuses_EndsWithEc()
        {
            MemoryDisk disk = new MemoryDisk(1, 1);
            disk.RefuseFormat = true;
            UPD765FDC fdc = BoardWith(disk);

            Run run = Command(fdc, new byte[36], new byte[] { 0x4D, 0x00, 2, 9, 0x52, 0xE5 });

            Assert.That(run.Result[0] & 0xD0, Is.EqualTo(0x50), "ST0: abnormal termination and EC");
        }

        // ── Private methods ──────────────────────────────────────────────────────

        // A board with the chip alone and one drive with one head, the disk in it, and the chip told to work without
        // DMA (SPECIFY with ND = 1).
        private static UPD765FDC BoardWith(MemoryDisk disk)
        {
            UPD765FDC fdc = new UPD765FDC(0, 8, "FDC");
            fdc.UseOwnLines(unit => unit & 1);
            fdc.InstallDrive(0, 42, 1);
            Assert.That(fdc.InsertTrackDisk(0, disk), Is.True);
            fdc.WritePort(PortData, 0x03);
            fdc.WritePort(PortData, 0xAF);
            fdc.WritePort(PortData, 0x03);
            return fdc;
        }

        private static byte DriveStatus(UPD765FDC fdc, int unit)
        {
            fdc.WritePort(PortData, 0x04);
            fdc.WritePort(PortData, (byte)unit);
            return fdc.ReadPort(PortData);
        }

        private static void Fill(byte[] data, int first)
        {
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(first + i);
        }

        // Gives the chip a command, moves the bytes of its execution phase and reads its result. The Terminal Count
        // is given after `terminalCountAfter` bytes (never when it is -1); with `takeData` false the processor leaves
        // the bytes where they are.
        private static Run Command(UPD765FDC fdc, byte[]? toDisk, byte[] command, int terminalCountAfter = -1, bool takeData = true)
        {
            for (int i = 0; i < command.Length; i++)
            {
                Assert.That(fdc.ReadPort(PortMsr) & (RQM | DIO), Is.EqualTo(RQM), "the chip takes command byte " + i);
                fdc.WritePort(PortData, command[i]);
            }

            // Time passes one microsecond a Clock; the processor looks at the main status register each time, as a
            // program does that polls it.
            Run run = new Run();
            SchedulerTick tick = new SchedulerTick(0, 0);
            while (run.Clocks < 3 * OneTurn)
            {
                byte status = fdc.ReadPort(PortMsr);
                if ((status & EXM) != 0) run.SawExecutionBit = true;
                if ((status & (RQM | EXM)) == (RQM | EXM) && takeData)
                {
                    if ((status & DIO) != 0)
                    {
                        run.Data.Add(fdc.ReadPort(PortData));
                        if (run.Data.Count == terminalCountAfter) fdc.TerminalCount();
                    }
                    else
                    {
                        fdc.WritePort(PortData, toDisk![run.Written]);
                        run.Written++;
                        if (run.Written == terminalCountAfter) fdc.TerminalCount();
                    }
                    continue;
                }
                if ((status & (RQM | DIO | EXM | CB)) == (RQM | DIO | CB)) break;
                fdc.Clock(tick);
                run.Clocks++;
            }

            while ((fdc.ReadPort(PortMsr) & (RQM | DIO | CB)) == (RQM | DIO | CB) && run.Result.Count < 8)
                run.Result.Add(fdc.ReadPort(PortData));
            Assert.That(run.Result.Count, Is.GreaterThan(0), "the command reaches its result phase");
            return run;
        }

        // ── Nested types ─────────────────────────────────────────────────────────

        // What one command did.
        private sealed class Run
        {
            public List<byte> Data { get; } = new List<byte>();

            public List<byte> Result { get; } = new List<byte>();

            public int Written { get; set; }

            public int Clocks { get; set; }

            public bool SawExecutionBit { get; set; }
        }

        // One sector of the disk the tests keep in memory.
        private sealed class MemorySector
        {
            public byte Cylinder { get; set; }

            public byte Head { get; set; }

            public byte Sector { get; set; }

            public byte SizeCode { get; set; }

            public byte Status1 { get; set; }

            public byte Status2 { get; set; }

            public byte[] Data { get; set; } = Array.Empty<byte>();
        }

        // A disk kept in memory: for each track the sectors in the order they pass the head.
        private sealed class MemoryDisk : IFloppyTrackDisk
        {
            private readonly List<MemorySector>[] _tracks;

            public MemoryDisk(int cylinders, int sides)
            {
                Cylinders = cylinders;
                Sides = sides;
                _tracks = new List<MemorySector>[cylinders * sides];
                for (int i = 0; i < _tracks.Length; i++) _tracks[i] = new List<MemorySector>();
            }

            public int Cylinders { get; }

            public int Sides { get; }

            public bool IsWriteProtected { get; set; }

            public bool RefuseFormat { get; set; }

            public int Writes { get; private set; }

            public int Formats { get; private set; }

            public byte LastGap3 { get; private set; }

            // A disk of one side with sectors 1 to `sectors` of size code `sizeCode` on every track.
            public static MemoryDisk Formatted(int cylinders, int sectors, int sizeCode)
            {
                MemoryDisk disk = new MemoryDisk(cylinders, 1);
                for (int c = 0; c < cylinders; c++)
                {
                    for (int s = 0; s < sectors; s++)
                    {
                        disk._tracks[c].Add(new MemorySector
                        {
                            Cylinder = (byte)c,
                            Sector = (byte)(s + 1),
                            SizeCode = (byte)sizeCode,
                            Data = new byte[128 << sizeCode],
                        });
                    }
                }
                return disk;
            }

            public List<MemorySector> Track(int cylinder, int side) => _tracks[(cylinder * Sides) + side];

            public int SectorCount(int cylinder, int side) => Has(cylinder, side) ? Track(cylinder, side).Count : 0;

            public int Gap3Length(int cylinder, int side) => 0x52;

            public FloppySectorId SectorId(int cylinder, int side, int index)
            {
                MemorySector s = Track(cylinder, side)[index];
                return new FloppySectorId(s.Cylinder, s.Head, s.Sector, s.SizeCode, s.Status1, s.Status2, s.Data.Length);
            }

            public int ReadSector(int cylinder, int side, int index, byte[] buffer)
            {
                byte[] data = Track(cylinder, side)[index].Data;
                Array.Copy(data, buffer, data.Length);
                return data.Length;
            }

            public bool WriteSector(int cylinder, int side, int index, byte[] data, int count, bool deleted)
            {
                if (IsWriteProtected) return false;
                MemorySector s = Track(cylinder, side)[index];
                Array.Copy(data, s.Data, Math.Min(count, s.Data.Length));
                s.Status1 = 0;
                s.Status2 = (byte)(deleted ? 0x40 : 0x00);
                Writes++;
                return true;
            }

            public bool FormatTrack(int cylinder, int side, FloppySectorId[] sectors, int count, byte gap3, byte fill)
            {
                if (IsWriteProtected || RefuseFormat || !Has(cylinder, side)) return false;
                List<MemorySector> track = Track(cylinder, side);
                track.Clear();
                for (int i = 0; i < count; i++)
                {
                    byte[] data = new byte[sectors[i].Size];
                    Array.Fill(data, fill);
                    track.Add(new MemorySector { Cylinder = sectors[i].Cylinder, Head = sectors[i].Head, Sector = sectors[i].Sector, SizeCode = sectors[i].SizeCode, Data = data });
                }
                LastGap3 = gap3;
                Formats++;
                return true;
            }

            private bool Has(int cylinder, int side) => cylinder >= 0 && cylinder < Cylinders && side >= 0 && side < Sides;
        }
    }
}
