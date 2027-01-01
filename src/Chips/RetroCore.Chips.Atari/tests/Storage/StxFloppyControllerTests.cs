//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Chips.Atari.Storage.Stx;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.Storage
{
    /// <summary>
    /// Tests for <see cref="StxFloppyController"/> — the STX-backed WD1772-compatible
    /// controller. Exercises the register protocol the ST DMA uses (Restore/Seek + Read
    /// Sector with the "drain while /DRQ" loop) and the defining feature: a fuzzy sector
    /// reads differently each time (weak bits), which is the protection a plain sector
    /// image cannot reproduce.
    /// </summary>
    [TestFixture]
    public class StxFloppyControllerTests
    {
        private const int RegStatus = 0;
        private const int RegTrack = 1;
        private const int RegSector = 2;
        private const int RegData = 3;
        private const byte CmdRestore = 0x08;
        private const byte CmdReadSector = 0x80;
        private const byte StatusDrq = 0x02;

        // ── Read Sector ─────────────────────────────────────────────────────

        [Test]
        public void ReadSector_StreamsSectorData()
        {
            StxDiskImage img = StxDiskImage.Parse(BuildOneTrackTwoSectors(out byte normalFirst, out _));
            StxFloppyController fdc = new StxFloppyController();
            fdc.InsertDisk(img, writeProtected: true);
            fdc.Reset();

            byte[] data = ReadSector(fdc, sectorId: 1);
            Assert.That(data.Length, Is.EqualTo(512));
            Assert.That(data[0], Is.EqualTo(normalFirst), "first byte of the normal sector");
            Assert.That(data[511], Is.EqualTo((byte)0x5A), "last byte sentinel");
        }

        /// <summary>
        /// The data request line goes active when a sector is ready and inactive when its last byte is taken.
        /// </summary>
        [Test]
        public void ReadSector_TheDataRequestLine_GoesActiveAndInactiveAgain()
        {
            StxFloppyController fdc = new StxFloppyController();
            fdc.InsertDisk(StxDiskImage.Parse(BuildOneTrackTwoSectors(out _, out _)), writeProtected: true);
            fdc.Reset();
            int active = 0;
            int inactive = 0;
            bool line = false;
            fdc.OnDataRequest += now =>
            {
                line = now;
                if (now) active++; else inactive++;
            };

            fdc.WritePort(RegSector, 1);
            fdc.WritePort(RegStatus, CmdReadSector);
            Assert.That(line, Is.True, "a byte is ready");
            Assert.That(inactive, Is.Zero);

            for (int i = 0; i < 511; i++) fdc.ReadPort(RegData);
            Assert.That(line, Is.True, "one byte is left");
            fdc.ReadPort(RegData);

            Assert.That(line, Is.False, "the last byte is taken");
            Assert.That(active, Is.EqualTo(1));
            Assert.That(inactive, Is.EqualTo(1));
        }

        /// <summary>
        /// Force Interrupt ends a read that still has bytes: the data request line goes inactive.
        /// </summary>
        [Test]
        public void ForceInterrupt_DuringARead_TakesTheDataRequestLineAway()
        {
            StxFloppyController fdc = new StxFloppyController();
            fdc.InsertDisk(StxDiskImage.Parse(BuildOneTrackTwoSectors(out _, out _)), writeProtected: true);
            fdc.Reset();
            bool line = false;
            fdc.OnDataRequest += now => line = now;

            fdc.WritePort(RegSector, 1);
            fdc.WritePort(RegStatus, CmdReadSector);
            Assert.That(line, Is.True);

            fdc.WritePort(RegStatus, 0xD0);

            Assert.That(line, Is.False);
            Assert.That(fdc.PeekPort(RegStatus) & StatusDrq, Is.Zero);
        }

        [Test]
        public void ReadSector_NotFound_SetsRecordNotFound()
        {
            StxDiskImage img = StxDiskImage.Parse(BuildOneTrackTwoSectors(out _, out _));
            StxFloppyController fdc = new StxFloppyController();
            fdc.InsertDisk(img, writeProtected: true);
            fdc.Reset();

            fdc.WritePort(RegSector, 99);          // a sector that does not exist
            fdc.WritePort(RegStatus, CmdReadSector);
            byte status = fdc.ReadPort(RegStatus);
            Assert.That(status & 0x10, Is.EqualTo(0x10), "RECORD_NOT_FOUND (bit 4) must be set");
            Assert.That(status & StatusDrq, Is.EqualTo(0), "no /DRQ when the sector is missing");
        }

        // ── Weak bits (the whole point of .stx) ─────────────────────────────

        [Test]
        public void FuzzySector_TwoReads_Differ_ButFixedBitsAgree()
        {
            StxDiskImage img = StxDiskImage.Parse(BuildOneTrackTwoSectors(out _, out byte fuzzyFixed));
            StxFloppyController fdc = new StxFloppyController(weakBitSeed: 0xDEADBEEF);
            fdc.InsertDisk(img, writeProtected: true);
            fdc.Reset();

            byte[] read1 = ReadSector(fdc, sectorId: 2);
            byte[] read2 = ReadSector(fdc, sectorId: 2);

            // The two reads of the fuzzy sector must differ somewhere (weak bits).
            bool anyDiff = false;
            for (int i = 0; i < read1.Length; i++)
                if (read1[i] != read2[i]) { anyDiff = true; break; }
            Assert.That(anyDiff, Is.True, "a fuzzy sector must read differently on repeated reads");

            // PASTI polarity: a SET mask bit is STABLE. The low half has mask 0xFF (stable),
            // so it must be identical across reads and equal the stored data; only the high
            // half (mask 0x00 = weak) moves.
            for (int i = 0; i < 256; i++)
            {
                Assert.That(read1[i], Is.EqualTo(read2[i]), $"stable byte {i} must not change across reads");
                Assert.That(read1[i], Is.EqualTo(fuzzyFixed), $"stable byte {i} keeps the stored value");
            }
        }

        [Test]
        public void NormalSector_TwoReads_AreIdentical()
        {
            StxDiskImage img = StxDiskImage.Parse(BuildOneTrackTwoSectors(out _, out _));
            StxFloppyController fdc = new StxFloppyController();
            fdc.InsertDisk(img, writeProtected: true);
            fdc.Reset();

            byte[] read1 = ReadSector(fdc, sectorId: 1);
            byte[] read2 = ReadSector(fdc, sectorId: 1);
            Assert.That(read1, Is.EqualTo(read2), "a non-fuzzy sector reads identically every time");
        }

        // ── Type I ──────────────────────────────────────────────────────────

        [Test]
        public void Restore_SetsTrack00()
        {
            StxFloppyController fdc = new StxFloppyController();
            fdc.WritePort(RegStatus, CmdRestore);
            byte status = fdc.ReadPort(RegStatus);
            Assert.That(status & 0x04, Is.EqualTo(0x04), "TRACK_00 (bit 2) set after restore");
            Assert.That(status & 0x10, Is.EqualTo(0), "no seek error");
        }

        // Western Digital, Storage Management Products Handbook 1986, pages 1-7 and 1-8. Read Address gives the
        // track the head really is on: every track of the test disk has its own number in the ID field.

        [Test]
        public void StepIn_And_StepOut_MoveTheHead()
        {
            StxFloppyController fdc = WithTracks(0, 1, 2, 3);
            Command(fdc, 0x50);
            Command(fdc, 0x50);
            Assert.That(TrackUnderTheHead(fdc), Is.EqualTo(2), "two steps in");
            Command(fdc, 0x70);
            Assert.That(TrackUnderTheHead(fdc), Is.EqualTo(1), "one step out");
        }

        [TestCase(0x50, 1)]
        [TestCase(0x40, 0)]
        public void Step_CountsOnlyWithTheUpdateBit(byte command, int trackRegister)
        {
            StxFloppyController fdc = WithTracks(0, 1);
            Command(fdc, command);
            Assert.That(fdc.PeekPort(RegTrack), Is.EqualTo(trackRegister));
            Assert.That(TrackUnderTheHead(fdc), Is.EqualTo(1), "the head moves with and without the bit");
        }

        [Test]
        public void PlainStep_GoesTheWayOfTheLastOne()
        {
            StxFloppyController fdc = WithTracks(0, 1, 2, 3);
            Command(fdc, 0x50);
            Command(fdc, 0x30);
            Command(fdc, 0x30);
            Assert.That(TrackUnderTheHead(fdc), Is.EqualTo(3));
            Command(fdc, 0x70);
            Command(fdc, 0x30);
            Assert.That(TrackUnderTheHead(fdc), Is.EqualTo(1));
        }

        [Test]
        public void StepOut_AtTrack0_StaysAndClearsTheTrackRegister()
        {
            StxFloppyController fdc = WithTracks(0, 1);
            fdc.WritePort(RegTrack, 7);
            byte status = Command(fdc, 0x60);
            Assert.That(status & 0x04, Is.EqualTo(0x04), "TRACK_00");
            Assert.That(fdc.PeekPort(RegTrack), Is.EqualTo(0));
            Assert.That(TrackUnderTheHead(fdc), Is.EqualTo(0));
        }

        /// <summary>
        /// The chip steps by the difference of its two registers. Protected disks write another number into
        /// the track register and seek from there.
        /// </summary>
        [Test]
        public void Seek_MovesByTheDifferenceOfTheRegisters()
        {
            StxFloppyController fdc = WithTracks(0, 1, 2, 3, 4);
            Seek(fdc, 1, 0);
            fdc.WritePort(RegTrack, 40);
            Seek(fdc, 43, 0);
            Assert.That(fdc.PeekPort(RegTrack), Is.EqualTo(43));
            Assert.That(TrackUnderTheHead(fdc), Is.EqualTo(4));
        }

        [Test]
        public void Seek_Verify_ComparesTheTrackNumberOnTheDisk()
        {
            StxFloppyController fdc = WithTracks(0, 1, 2, 3, 4);
            Assert.That(Seek(fdc, 3, 0x04) & 0x10, Is.EqualTo(0), "the right track");
            fdc.WritePort(RegTrack, 40);
            Assert.That(Seek(fdc, 41, 0x04) & 0x10, Is.EqualTo(0x10), "track 4 is not 41: seek error");
            fdc.WritePort(RegTrack, 40);
            Assert.That(Seek(fdc, 39, 0) & 0x10, Is.EqualTo(0), "without V nothing is compared");
        }

        [Test]
        public void Restore_FromAnyTrack()
        {
            StxFloppyController fdc = WithTracks(0, 1, 2, 3);
            Seek(fdc, 3, 0);
            byte status = Command(fdc, CmdRestore);
            Assert.That(status & 0x04, Is.EqualTo(0x04), "TRACK_00");
            Assert.That(fdc.PeekPort(RegTrack), Is.EqualTo(0));
            Assert.That(TrackUnderTheHead(fdc), Is.EqualTo(0));
        }

        private static byte Command(StxFloppyController fdc, byte command)
        {
            fdc.WritePort(RegStatus, command);
            return fdc.ReadPort(RegStatus);
        }

        private static byte Seek(StxFloppyController fdc, byte track, byte flags)
        {
            fdc.WritePort(RegData, track);
            return Command(fdc, (byte)(0x10 | flags));
        }

        // Read Address writes the track number it finds into the sector register, so that one is put back.
        private static int TrackUnderTheHead(StxFloppyController fdc)
        {
            byte sector = fdc.PeekPort(RegSector);
            int track = Drain(fdc, 0xC0, 6)[0];
            fdc.WritePort(RegSector, sector);
            return track;
        }

        // A disk with one sector on every track; the ID field has the track's own number.
        private static StxFloppyController WithTracks(params byte[] numbers)
        {
            byte[] file = BuildOneSectorTrack(numbers[0], 1);
            for (int i = 1; i < numbers.Length; i++)
            {
                byte[] next = BuildOneSectorTrack(numbers[i], 1);
                int end = file.Length;
                Array.Resize(ref file, end + next.Length - 16);
                Array.Copy(next, 16, file, end, next.Length - 16);
            }
            file[10] = (byte)numbers.Length;
            StxFloppyController fdc = new StxFloppyController();
            fdc.InsertDisk(StxDiskImage.Parse(file), writeProtected: true);
            fdc.Reset();
            return fdc;
        }

        // ── Looking ─────────────────────────────────────────────────────────

        [Test]
        public void ALookAtTheStatus_LeavesTheInterrupt()
        {
            StxFloppyController fdc = new StxFloppyController();
            bool interrupt = false;
            fdc.OnInterruptRequest += asserted => interrupt = asserted;
            fdc.WritePort(RegStatus, CmdRestore);
            Assert.That(interrupt, Is.True);

            fdc.PeekPort(RegStatus);
            Assert.That(interrupt, Is.True, "a look leaves it");
            fdc.ReadPort(RegStatus);
            Assert.That(interrupt, Is.False, "a read takes it back");
        }

        [Test]
        public void ALookAtTheData_LeavesTheByte()
        {
            StxFloppyController fdc = new StxFloppyController();
            fdc.InsertDisk(StxDiskImage.Parse(BuildOneTrackTwoSectors(out byte normalFirst, out _)), writeProtected: true);
            fdc.Reset();
            fdc.WritePort(RegSector, 1);
            fdc.WritePort(RegStatus, CmdReadSector);

            Assert.That(fdc.PeekPort(RegData), Is.EqualTo(normalFirst));
            Assert.That(fdc.PeekPort(RegData), Is.EqualTo(normalFirst), "still the first");
            Assert.That(fdc.ReadPort(RegData), Is.EqualTo(normalFirst));
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        /// <summary>
        /// Drive the controller through a single Read Sector exactly as the ST DMA does:
        /// set the sector register, issue Read Sector, then drain the data register while
        /// /DRQ is asserted.
        /// </summary>
        private static byte[] ReadSector(StxFloppyController fdc, int sectorId)
        {
            fdc.WritePort(RegSector, (byte)sectorId);
            fdc.WritePort(RegStatus, CmdReadSector);

            byte[] outBuf = new byte[512];
            int n = 0;
            int guard = 0;
            while ((fdc.PeekPort(RegStatus) & StatusDrq) != 0 && guard++ < 0x20000)
            {
                byte b = fdc.ReadPort(RegData);
                if (n < outBuf.Length) outBuf[n++] = b;
            }
            return outBuf;
        }

        /// <summary>
        /// Build a synthetic <c>.stx</c> with one track holding sector 1 (normal) and
        /// sector 2 (fuzzy: low half weak, high half fixed). Returns the normal sector's
        /// first data byte and the fuzzy sector's fixed-half value for assertions.
        /// </summary>
        private static byte[] BuildOneTrackTwoSectors(out byte normalFirst, out byte fuzzyFixed)
        {
            normalFirst = 0xA0;
            fuzzyFixed = 0xB0;

            const int secSize = 512;
            const int sectorCount = 2;
            const int fuzzySize = secSize;                 // one fuzzy sector
            int descBase = 16;
            int fuzzyBase = descBase + sectorCount * 16;
            int dataBase = fuzzyBase + fuzzySize;
            int dataRegion = 2 * secSize;                  // both sectors have data
            int blockSize = dataBase + dataRegion;

            byte[] track = new byte[blockSize];
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(0), (uint)blockSize);
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(4), fuzzySize);
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(8), sectorCount);
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(10), 0x0001);   // SECTOR_BLOCK
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(12), 6250);
            track[14] = 0x00;  // track 0, side 0
            track[15] = 0xCC;

            // Descriptor 0 — normal sector 1, data offset 0.
            WriteDescriptor(track, descBase, dataOffset: 0, idSector: 1, fdcStatus: 0);
            // Descriptor 1 — fuzzy sector 2, data offset 512, FUZZY flag.
            WriteDescriptor(track, descBase + 16, dataOffset: secSize, idSector: 2,
                fdcStatus: StxSector.FlagFuzzy);

            // Fuzzy mask (PASTI: SET bit = STABLE, CLEAR bit = WEAK): low 256 bytes all-stable
            // (0xFF), high 256 bytes all-weak (0x00).
            for (int i = 0; i < 256; i++) track[fuzzyBase + i] = 0xFF;

            // Sector data: sector 1 = normalFirst .. 0x5A sentinel; sector 2 = fuzzyFixed.
            track[dataBase + 0] = normalFirst;
            track[dataBase + 511] = 0x5A;
            for (int i = 0; i < secSize; i++) track[dataBase + secSize + i] = fuzzyFixed;

            // Assemble the full image (16-byte header + the one track block).
            byte[] img = new byte[16 + track.Length];
            img[0] = (byte)'R'; img[1] = (byte)'S'; img[2] = (byte)'Y'; img[3] = 0x00;
            BinaryPrimitives.WriteUInt16LittleEndian(img.AsSpan(4), 3);   // version
            img[10] = 1;                                                  // track count
            Array.Copy(track, 0, img, 16, track.Length);
            return img;
        }

        private static void WriteDescriptor(byte[] block, int at, uint dataOffset, byte idSector, byte fdcStatus)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(at), dataOffset);
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(at + 4), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(at + 6), 0);
            block[at + 8] = 0;          // ID_Track
            block[at + 9] = 0;          // ID_Head
            block[at + 10] = idSector;  // ID_Sector
            block[at + 11] = 2;         // ID_Size = 512
            block[at + 12] = 0;         // ID_CRC hi
            block[at + 13] = 0;         // ID_CRC lo
            block[at + 14] = fdcStatus; // FDC_Status
            block[at + 15] = 0;         // Reserved
        }

        // ── Tier B: Read Address / Read Track / track-gated Read Sector ──────

        [Test]
        public void ReadAddress_ReturnsRecordedId_RoundRobin()
        {
            StxDiskImage img = StxDiskImage.Parse(BuildOneTrackTwoSectors(out _, out _));
            StxFloppyController fdc = new StxFloppyController();
            fdc.InsertDisk(img, writeProtected: true);
            fdc.Reset();

            byte[] id1 = Drain(fdc, 0xC0, 6);     // Read Address
            Assert.That(id1[0], Is.EqualTo((byte)0), "ID_Track");
            Assert.That(id1[2], Is.EqualTo((byte)1), "ID_Sector of the first descriptor");
            Assert.That(id1[3], Is.EqualTo((byte)2), "ID_Size code = 512");

            byte[] id2 = Drain(fdc, 0xC0, 6);
            Assert.That(id2[2], Is.EqualTo((byte)2), "successive Read Address returns the next sector ID");
        }

        [Test]
        public void ReadSector_IdTrackMismatch_IsRecordNotFound()
        {
            // The sector's ID_Track is 5 but the track register is 0 — the real WD177x
            // matches ID_Track against TR, so this must NOT be served (RNF).
            StxDiskImage img = StxDiskImage.Parse(BuildOneSectorTrack(idTrack: 5, idSector: 1));
            StxFloppyController fdc = new StxFloppyController();
            fdc.InsertDisk(img, writeProtected: true);
            fdc.Reset();                         // track register = 0

            fdc.WritePort(RegSector, 1);
            fdc.WritePort(RegStatus, 0x80);      // Read Sector
            byte status = fdc.ReadPort(RegStatus);
            Assert.That(status & 0x10, Is.EqualTo(0x10), "ID_Track != TR must report RECORD_NOT_FOUND");
        }

        [Test]
        public void ReadTrack_ReturnsRecordedTrackImage()
        {
            byte[] image = { 0x4E, 0x4E, 0xA1, 0xA1, 0xA1, 0xFE, 0xDE, 0xAD, 0xBE, 0xEF };
            StxDiskImage img = StxDiskImage.Parse(BuildTrackImageOnly(image));
            StxFloppyController fdc = new StxFloppyController();
            fdc.InsertDisk(img, writeProtected: true);
            fdc.Reset();

            byte[] track = Drain(fdc, 0xE0, image.Length);
            Assert.That(track, Is.EqualTo(image), "Read Track must return the recorded raw track image");
        }

        /// <summary>Issue a command, then drain up to <paramref name="max"/> data bytes while /DRQ is asserted.</summary>
        private static byte[] Drain(StxFloppyController fdc, byte command, int max)
        {
            fdc.WritePort(RegStatus, command);
            byte[] outBuf = new byte[max];
            int n = 0, guard = 0;
            while ((fdc.PeekPort(RegStatus) & StatusDrq) != 0 && guard++ < 0x20000)
            {
                byte b = fdc.ReadPort(RegData);
                if (n < outBuf.Length) outBuf[n++] = b;
            }
            return outBuf;
        }

        /// <summary>One track with one 512-byte sector whose address field carries the given ID_Track / ID_Sector.</summary>
        private static byte[] BuildOneSectorTrack(byte idTrack, byte idSector)
        {
            const int secSize = 512;
            int descBase = 16;
            int dataBase = descBase + 16;            // 1 descriptor, no fuzzy
            int blockSize = dataBase + secSize;

            byte[] track = new byte[blockSize];
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(0), (uint)blockSize);
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(4), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(8), 1);          // 1 sector
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(10), 0x0001);    // SECTOR_BLOCK
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(12), 6250);
            track[14] = idTrack;   // physical track number for the header (and FindTrack)
            track[15] = 0xCC;

            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(descBase), 0);   // DataOffset
            track[descBase + 8] = idTrack;     // ID_Track (the address field)
            track[descBase + 10] = idSector;   // ID_Sector
            track[descBase + 11] = 2;          // size 512
            track[dataBase] = 0x77;            // sector data

            byte[] image = new byte[16 + track.Length];
            image[0] = (byte)'R'; image[1] = (byte)'S'; image[2] = (byte)'Y'; image[3] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(4), 3);
            image[10] = 1;
            Array.Copy(track, 0, image, 16, track.Length);
            return image;
        }

        /// <summary>One track that carries ONLY a raw track image (no sectors), for Read Track.</summary>
        private static byte[] BuildTrackImageOnly(byte[] trackImage)
        {
            const int TrackFlagTrackImage = 1 << 6;
            int blockSize = 16 + 2 + trackImage.Length;   // header + size prefix + image

            byte[] track = new byte[blockSize];
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(0), (uint)blockSize);
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(4), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(8), 0);                      // 0 sectors
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(10), TrackFlagTrackImage);   // track-image flag
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(12), 6250);
            track[14] = 0x00;   // track 0, side 0
            track[15] = 0xCC;
            // size + image (non-sync variant)
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(16), (ushort)trackImage.Length);
            Array.Copy(trackImage, 0, track, 18, trackImage.Length);

            byte[] image = new byte[16 + track.Length];
            image[0] = (byte)'R'; image[1] = (byte)'S'; image[2] = (byte)'Y'; image[3] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(4), 3);
            image[10] = 1;
            Array.Copy(track, 0, image, 16, track.Length);
            return image;
        }
    }
}
