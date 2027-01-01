//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Atari ST raw <c>.st</c> floppy tests driven through the WD1772's public
    /// register interface — proving geometry detection AND the sector-offset
    /// formula together (a wrong geometry yields wrong bytes). The focus is the
    /// SINGLE-SIDED 360 KB layout (80 tracks × 1 side × 9 sectors), the format of
    /// the user's "tos206uk" boot disk that reported "drive A: not responding".
    /// </summary>
    /// <remarks>
    /// Each logical sector is tagged with its LSN / track / sector so a read can
    /// assert it returned the RIGHT sector for the detected geometry. The ST FDC is
    /// the WD1772 (28-pin), exactly as wired on the machine.
    /// </remarks>
    [TestFixture]
    public class WD17XXAtariStFloppyTests
    {
        private const int Bps = 512;

        /// <summary>
        /// Build an LSN-tagged single-sided ST image: <paramref name="tracks"/> ×
        /// 1 side × <paramref name="spt"/> sectors of 512 bytes. Sector layout:
        /// byte0-1 = LSN (big-endian), byte2 = track, byte3 = sector (1-based),
        /// last byte = 0xAA sentinel.
        /// </summary>
        private static byte[] MakeSingleSidedSt(int tracks, int spt, bool badBpb)
        {
            byte[] d = new byte[tracks * 1 * spt * Bps];
            int lsnCount = tracks * spt;
            for (int lsn = 0; lsn < lsnCount; lsn++)
            {
                int off = lsn * Bps;
                int track = lsn / spt;
                int sector = (lsn % spt) + 1;
                d[off + 0] = (byte)(lsn >> 8);
                d[off + 1] = (byte)lsn;
                d[off + 2] = (byte)track;
                d[off + 3] = (byte)sector;
                d[off + Bps - 1] = 0xAA;
            }

            if (badBpb)
            {
                // Reproduce the user's disk: an executable boot sector whose BPB
                // fields are NOT a clean FAT BPB — BytesPerSector = 0, a TotalSectors
                // that disagrees with the file size. Geometry must fall back to the
                // file-size heuristic, NOT trust this BPB.
                d[0x00] = 0xE9; d[0x01] = 0x00; d[0x02] = 0x4E;   // BRA.W boot code
                d[0x0B] = 0x00; d[0x0C] = 0x00;                   // bytes/sector = 0 (!)
                d[0x13] = 0xD0; d[0x14] = 0x00;                   // total sectors = 208 (≠ file)
                d[0x18] = 0x09; d[0x19] = 0x00;                   // sectors/track = 9
                d[0x1A] = 0x01; d[0x1B] = 0x00;                   // sides = 1
                // NOTE: byte 3 of LSN 0 (sector tag) is overwritten by the BPB here,
                // so LSN-0 content checks are skipped for the bad-BPB image; the
                // geometry/offset is still proven by reads of later sectors.
            }
            return d;
        }

        private static WD17XXFDC MountSt(byte[] image, string name = "boot.st")
        {
            // The ST controller is the WD1772 (28-pin), matching the real machine.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "WD1772", chip: ChipType.WD1772);
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, image, name, writeProtected: true);
            return fdc;
        }

        /// <summary>Restore to track 0, then read sector <paramref name="sector"/> at track 0 and return its first 4 tag bytes.</summary>
        private static (int lsn, int track, int sector) ReadTrack0Sector(WD17XXFDC fdc, int sector)
        {
            fdc.Write(0, 0x08);             // Restore → track 0
            fdc.Write(2, (byte)sector);     // Sector register
            fdc.Write(0, 0x80);             // Read Sector
            fdc.Read(0);                    // status / clear INTRQ
            byte[] s = DrainSector(fdc);
            return ((s[0] << 8) | s[1], s[2], s[3]);
        }

        /// <summary>Seek the head to <paramref name="track"/> then read sector <paramref name="sector"/>; returns its tag bytes.</summary>
        private static (int lsn, int track, int sector) SeekAndReadSector(WD17XXFDC fdc, int track, int sector)
        {
            fdc.Write(0, 0x08);             // Restore → track 0 (known datum)
            fdc.Read(0);
            fdc.Write(3, (byte)track);      // DATA register = target track
            fdc.Write(0, 0x1B);             // Seek (rate 3)
            fdc.Read(0);                    // clear INTRQ
            fdc.Write(2, (byte)sector);     // Sector register
            fdc.Write(0, 0x80);             // Read Sector
            fdc.Read(0);
            byte[] s = DrainSector(fdc);
            return ((s[0] << 8) | s[1], s[2], s[3]);
        }

        /// <summary>Drain a full 512-byte sector from the Data Register so the FDC finishes the command cleanly between reads.</summary>
        private static byte[] DrainSector(WD17XXFDC fdc)
        {
            byte[] s = new byte[Bps];
            for (int i = 0; i < Bps; i++) s[i] = fdc.Read(3);
            return s;
        }

        // ── Single-sided 360 KB geometry + offsets ──────────────────────────

        [Test]
        public void SingleSided360k_Track0Sector1_IsLsn0()
        {
            byte[] disk = MakeSingleSidedSt(tracks: 80, spt: 9, badBpb: false);
            Assert.That(disk.Length, Is.EqualTo(368640), "must be the 360 KB single-sided size");
            WD17XXFDC fdc = MountSt(disk);

            (int lsn, int track, int sector) = ReadTrack0Sector(fdc, 1);
            Assert.That(lsn, Is.EqualTo(0), "track 0 sector 1 must be logical sector 0");
            Assert.That(track, Is.EqualTo(0));
            Assert.That(sector, Is.EqualTo(1));
        }

        [Test]
        public void SingleSided360k_Track0Sector9_IsLsn8()
        {
            WD17XXFDC fdc = MountSt(MakeSingleSidedSt(80, 9, false));
            (int lsn, _, int sector) = ReadTrack0Sector(fdc, 9);
            Assert.That(lsn, Is.EqualTo(8), "track 0 sector 9 must be logical sector 8 (single-sided, 9 SPT)");
            Assert.That(sector, Is.EqualTo(9));
        }

        [Test]
        public void SingleSided360k_Track1Sector1_IsLsn9_NotLsn18()
        {
            // The single-sided vs double-sided trap: on a SINGLE-sided disk, track 1
            // sector 1 is LSN 9 (one track = 9 sectors). If the offset formula treated
            // the disk as double-sided it would land on LSN 18 — this asserts the
            // single-sided stride.
            WD17XXFDC fdc = MountSt(MakeSingleSidedSt(80, 9, false));
            (int lsn, int track, _) = SeekAndReadSector(fdc, track: 1, sector: 1);
            Assert.That(lsn, Is.EqualTo(9), "single-sided: track 1 sector 1 = LSN 9");
            Assert.That(track, Is.EqualTo(1));
        }

        [Test]
        public void SingleSided360k_Track10Sector5_IsCorrectLsn()
        {
            WD17XXFDC fdc = MountSt(MakeSingleSidedSt(80, 9, false));
            (int lsn, int track, int sector) = SeekAndReadSector(fdc, track: 10, sector: 5);
            Assert.That(lsn, Is.EqualTo(10 * 9 + 4), "track 10 sector 5 = LSN 94");
            Assert.That(track, Is.EqualTo(10));
            Assert.That(sector, Is.EqualTo(5));
        }

        // ── The user's disk: non-standard BPB must not derail geometry ──────

        [Test]
        public void BadBpb360k_StillReadsCorrectSectors()
        {
            // Faithful reproduction of the tos206uk boot disk: BytesPerSector=0,
            // TotalSectors=208 (≠ 720). Geometry must fall back to 80×1×9 and reads
            // must still return the right sectors — proving the "not responding" is
            // NOT a geometry/offset failure in the FDC.
            byte[] disk = MakeSingleSidedSt(tracks: 80, spt: 9, badBpb: true);
            Assert.That(disk.Length, Is.EqualTo(368640));
            WD17XXFDC fdc = MountSt(disk);

            // LSN 0's tag is partly overwritten by the BPB, so check a later sector.
            (int lsn, int track, int sector) = SeekAndReadSector(fdc, track: 5, sector: 3);
            Assert.That(lsn, Is.EqualTo(5 * 9 + 2), "bad-BPB disk: track 5 sector 3 = LSN 47");
            Assert.That(track, Is.EqualTo(5));
            Assert.That(sector, Is.EqualTo(3));
        }

        // ── Double-sided: external side select (PSG bit 0 → SetSide) ────────

        /// <summary>Build an LSN-tagged double-sided ST image (cylinder-interleaved: T0S0, T0S1, T1S0, …).</summary>
        private static byte[] MakeDoubleSidedSt(int tracks, int spt)
        {
            byte[] d = new byte[tracks * 2 * spt * Bps];
            int lsnCount = tracks * 2 * spt;
            for (int lsn = 0; lsn < lsnCount; lsn++)
            {
                int off = lsn * Bps;
                int sector = (lsn % spt) + 1;
                int sideTrack = lsn / spt;       // which (track,side) block
                int side = sideTrack & 1;
                int track = sideTrack >> 1;
                d[off + 0] = (byte)(lsn >> 8);
                d[off + 1] = (byte)lsn;
                d[off + 2] = (byte)track;
                d[off + 3] = (byte)sector;
                d[off + 4] = (byte)side;
                d[off + Bps - 1] = 0xAA;
            }
            return d;
        }

        /// <summary>Set the external side, restore, seek to <paramref name="track"/>, read <paramref name="sector"/>; return (lsn, side).</summary>
        private static (int lsn, int side) SideSeekRead(WD17XXFDC fdc, int side, int track, int sector)
        {
            fdc.SetSide(side);              // PSG-driven head side (before the command latches it)
            fdc.Write(0, 0x08);             // Restore → track 0
            fdc.Read(0);
            fdc.Write(3, (byte)track);      // DATA = target track
            fdc.Write(0, 0x1B);             // Seek
            fdc.Read(0);
            fdc.Write(2, (byte)sector);     // Sector register
            fdc.Write(0, 0x80);             // Read Sector
            fdc.Read(0);
            byte[] s = DrainSector(fdc);
            return ((s[0] << 8) | s[1], s[4]);   // s[4] = side tag
        }

        [Test]
        public void DoubleSided720k_Side0AndSide1_ReadDifferentData()
        {
            // The standard ST 720 KB disk. With the PSG side line wired, side 0 and
            // side 1 of the same track must read DIFFERENT sectors (LSN 0 vs LSN 9 on
            // track 0). Before the fix the side was ignored and both read side 0.
            byte[] disk = MakeDoubleSidedSt(tracks: 80, spt: 9);
            Assert.That(disk.Length, Is.EqualTo(737280), "720 KB double-sided");
            WD17XXFDC fdc = MountSt(disk, "ds.st");

            (int lsn0, int side0) = SideSeekRead(fdc, side: 0, track: 0, sector: 1);
            (int lsn1, int side1) = SideSeekRead(fdc, side: 1, track: 0, sector: 1);

            Assert.That(side0, Is.EqualTo(0), "side-0 read must land on side 0");
            Assert.That(lsn0, Is.EqualTo(0), "track 0 side 0 sector 1 = LSN 0");
            Assert.That(side1, Is.EqualTo(1), "side-1 read must land on side 1 (PSG side wired)");
            Assert.That(lsn1, Is.EqualTo(9), "track 0 side 1 sector 1 = LSN 9");
        }

        [Test]
        public void DoubleSided720k_Track1Side0_IsLsn18()
        {
            WD17XXFDC fdc = MountSt(MakeDoubleSidedSt(80, 9), "ds.st");
            (int lsn, int side) = SideSeekRead(fdc, side: 0, track: 1, sector: 1);
            Assert.That(side, Is.EqualTo(0));
            Assert.That(lsn, Is.EqualTo(18), "track 1 side 0 sector 1 = LSN 18 (cylinder-interleaved)");
        }

        [Test]
        public void SingleSided360k_Side1Probe_FailsRecordNotFound()
        {
            // The key to format auto-detection: on a SINGLE-sided disk, a read of
            // side 1 must fail RECORD_NOT_FOUND (there is no side 1), NOT silently
            // return another track's data. That failure is how TOS concludes the disk
            // is single-sided. (Before the fix the side was ignored AND the position
            // check compared the side against the track count, so this wrongly
            // succeeded and TOS mis-detected a double-sided disk → "not responding".)
            WD17XXFDC fdc = MountSt(MakeSingleSidedSt(80, 9, false));
            fdc.SetSide(1);                 // PSG selects side 1
            fdc.Write(0, 0x08);             // Restore
            fdc.Read(0);
            fdc.Write(2, 1);                // Sector register = 1
            fdc.Write(0, 0x80);             // Read Sector
            byte status = fdc.Read(0);
            Assert.That((status & 0x10), Is.EqualTo(0x10),
                "side 1 of a single-sided disk must report RECORD_NOT_FOUND (status bit 4)");
        }

        [Test]
        public void SingleSided360k_Side0_StillReadsAfterSideWiring()
        {
            // Regression guard: with the side line wired, the single-sided side-0 path
            // (the default, PSG bit0=1 → side 0) must keep reading correctly.
            WD17XXFDC fdc = MountSt(MakeSingleSidedSt(80, 9, false));
            fdc.SetSide(0);
            (int lsn, int track, int sector) = SeekAndReadSector(fdc, track: 3, sector: 2);
            Assert.That(lsn, Is.EqualTo(3 * 9 + 1), "track 3 sector 2 = LSN 29");
            Assert.That(track, Is.EqualTo(3));
            Assert.That(sector, Is.EqualTo(2));
        }

        // ── Real disk file: does the FDC read it linearly? ──────────────────

        [Test]
        public void RealTos206Disk_ReadsLinearlyMatchingRawBytes()
        {
            // The user's actual disk. Read several sectors through the FDC and compare
            // each to the raw file at the single-sided 80×9 offset. If they all match,
            // the FDC reads the real disk correctly and the "not responding" is NOT a
            // chip read failure (it is geometry-detection in TOS or the DMA path).
            string path = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "AtariST", "Media", "Disks",
                "tos206uk-english-disk-10-01-1991-requires_tos_1_04_or_later.st");
            if (!File.Exists(path))
            {
                Assert.Ignore($"Real disk not present at {path}; staging it enables this end-to-end check.");
            }

            byte[] image = File.ReadAllBytes(path);
            TestContext.Out.WriteLine($"[disk] size={image.Length} ({image.Length / 512} sectors)");
            WD17XXFDC fdc = MountSt(image, "tos206uk.st");

            // Track 0 sector 1 — the boot sector. Compare the first 16 bytes.
            fdc.Write(0, 0x08);
            fdc.Write(2, 1);
            fdc.Write(0, 0x80);
            fdc.Read(0);
            for (int i = 0; i < 16; i++)
            {
                byte got = fdc.Read(3);
                Assert.That(got, Is.EqualTo(image[i]), $"boot-sector byte {i} mismatch (FDC vs raw file)");
            }

            // Track 1 sector 1 at the single-sided offset = raw byte 9*512.
            (int _, int track, int sector) = SeekAndReadSector(fdc, track: 1, sector: 1);
            Assert.That(track, Is.GreaterThanOrEqualTo(0));   // tags are real disk data, not synthetic
            Assert.That(sector, Is.GreaterThanOrEqualTo(0));

            // Re-read track 1 sector 1 fully and compare to the raw SS-80 offset.
            fdc.SetSide(0);
            fdc.Write(0, 0x08);
            fdc.Read(0);
            fdc.Write(3, 1);
            fdc.Write(0, 0x1B);
            fdc.Read(0);
            fdc.Write(2, 1);
            fdc.Write(0, 0x80);
            fdc.Read(0);
            int baseOff = 1 * 9 * 512;   // SS-80: track 1, sector 1
            for (int i = 0; i < 16; i++)
            {
                byte got = fdc.Read(3);
                Assert.That(got, Is.EqualTo(image[baseOff + i]),
                    $"track-1 sector-1 byte {i} mismatch — FDC offset disagrees with single-sided 80×9 layout");
            }
        }

        // ── Multi-sector read (the directory-read path) ─────────────────────

        [Test]
        public void SingleSided360k_MultiSectorRead_ReadsConsecutiveSectors()
        {
            // GEMDOS reads the FAT + root directory as runs of consecutive sectors.
            // The WD "Read Sector, multiple" command (0x90) auto-increments the sector
            // register and delivers sector after sector, with ONE completion /INTRQ at
            // the end. A broken multi-sector read hangs (no final INTRQ) → the OS
            // times out → "drive A: not responding". Read sectors 1..3 of track 0 and
            // verify all three sectors' tag bytes arrive in order.
            WD17XXFDC fdc = MountSt(MakeSingleSidedSt(80, 9, false));
            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(0, 0x08);             // Restore → track 0
            fdc.Read(0);
            fdc.Write(2, 1);                // start sector = 1
            fdc.Write(0, 0x90);            // Read Sector, MULTIPLE
            fdc.Read(0);

            // Drain three sectors' worth (3 × 512) and pick the per-sector tag bytes.
            byte[] buf = new byte[3 * Bps];
            for (int i = 0; i < buf.Length; i++) buf[i] = fdc.Read(3);

            // Sector 1 = LSN 0, sector 2 = LSN 1, sector 3 = LSN 2.
            Assert.That(buf[0 * Bps + 1], Is.EqualTo(0), "sector 1 = LSN 0");
            Assert.That(buf[1 * Bps + 1], Is.EqualTo(1), "sector 2 = LSN 1");
            Assert.That(buf[2 * Bps + 1], Is.EqualTo(2), "sector 3 = LSN 2");
            Assert.That(buf[2 * Bps + 3], Is.EqualTo(3), "third sector's sector tag = 3");
        }

        // ── Out-of-range protection ─────────────────────────────────────────

        [Test]
        public void SingleSided360k_ReadSector10_FailsRecordNotFound()
        {
            // A single-sided 9-SPT disk has no sector 10; the read must report an
            // error (RECORD_NOT_FOUND), not silently return another sector's bytes.
            WD17XXFDC fdc = MountSt(MakeSingleSidedSt(80, 9, false));
            fdc.Write(0, 0x08);             // Restore
            fdc.Write(2, 10);               // Sector register = 10 (does not exist)
            fdc.Write(0, 0x80);             // Read Sector
            byte status = fdc.Read(0);
            Assert.That((status & 0x10), Is.EqualTo(0x10),
                "reading a non-existent sector must set RECORD_NOT_FOUND (status bit 4)");
        }

        // ── Empty-but-present drive (Atari ST drive detection) ──────────────

        /// <summary>
        /// By default (single-drive boards: Dragon / CoCo / BBC) a RESTORE with NO disk
        /// inserted never reaches track 0. It reports SEEK_ERROR when the command has its V
        /// flag set (WD1770/1772 data sheet, page 50). This guards that the Atari ST opt-in
        /// below does NOT change the default.
        /// </summary>
        [TestCase(0x0C, 0x10)]              // Restore with verify
        [TestCase(0x08, 0x00)]              // Restore without
        public void EmptyDrive_Default_RestoreReturnsSeekErrorWhenVerifying(byte command, int seekError)
        {
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "WD1772", chip: ChipType.WD1772);
            // No floppy inserted, AllowEmptyDrivePresent left at its default (false).
            fdc.Write(0, command);
            byte status = fdc.Read(0);
            Assert.That(status & 0x10, Is.EqualTo(seekError), "SEEK_ERROR (bit 4)");
            Assert.That((status & 0x04), Is.EqualTo(0x00),
                "TRACK_00 (bit 2) must be CLEAR when the restore never reaches track 0");
        }

        // ── Read Address / Read Track (Type III) ────────────────────────────

        /// <summary>
        /// Read Address (0xC0) returns the current track's sector ID field — track, side,
        /// sector, size code, then a real CRC — and copies the ID track byte into the
        /// Sector Register. Successive commands step through the sectors round-robin.
        /// </summary>
        [Test]
        public void ReadAddress_ReturnsIdField_AndLoadsSectorRegisterWithTrack()
        {
            WD17XXFDC fdc = MountSt(MakeSingleSidedSt(80, 9, false));  // 80 trk, 1 side, 9 sec, 512
            fdc.Write(0, 0x08);             // Restore → track 0
            fdc.Read(0);

            byte[] id = new byte[6];
            fdc.Write(0, 0xC0);             // Read Address
            for (int i = 0; i < 6; i++) id[i] = fdc.Read(3);

            Assert.That(id[0], Is.EqualTo((byte)0), "ID track = current track 0");
            Assert.That(id[1], Is.EqualTo((byte)0), "ID side = 0");
            Assert.That(id[2], Is.InRange((byte)1, (byte)9), "ID sector in 1..9");
            Assert.That(id[3], Is.EqualTo((byte)0x02), "ID size code = 0x02 (512 bytes)");
            // The WD177x copies the ID track byte into the Sector Register during Read Address.
            Assert.That(fdc.Read(2), Is.EqualTo((byte)0), "Sector Register loaded with the ID track byte (0)");

            // A second Read Address returns the next sector ID (round-robin).
            byte[] id2 = new byte[6];
            fdc.Write(0, 0xC0);
            for (int i = 0; i < 6; i++) id2[i] = fdc.Read(3);
            Assert.That(id2[2], Is.Not.EqualTo(id[2]), "successive Read Address commands step through the IDs");
        }

        /// <summary>
        /// Read Track (0xE0) returns a standard raw MFM track image: a track-scanning
        /// protection must find the 3x0xA1 sync + IDAM (0xFE) and the track must be the
        /// standard double-density length, not packed sector data.
        /// </summary>
        [Test]
        public void ReadTrack_ReturnsRawTrack_WithSyncAndAddressMarks()
        {
            // Each sector in MakeSingleSidedSt is tagged: data byte 2 = track number. Read
            // Track on TRACK 1 must therefore embed track-1 data, not track-0 (guards the
            // per-track offset stride).
            WD17XXFDC fdc = MountSt(MakeSingleSidedSt(80, 9, false));
            fdc.Write(0, 0x08);             // Restore → track 0
            fdc.Read(0);
            fdc.Write(3, 1);                // Data register = target track 1
            fdc.Write(0, 0x1B);            // Seek → track 1
            fdc.Read(0);

            byte[] track = new byte[8192];
            int n = 0;
            fdc.Write(0, 0xE0);             // Read Track
            int guard = 0;
            while ((fdc.Read(0) & 0x02) != 0 && guard++ < 8192)   // while DRQ
            {
                byte b = fdc.Read(3);
                if (n < track.Length) track[n++] = b;
            }

            Assert.That(n, Is.EqualTo(6250), "250000 bits a second at 300 turns a minute");

            // Find an IDAM (3x 0xA1 + 0xFE) and the following DAM (3x 0xA1 + 0xFB); the data
            // field's byte 2 (track tag) must be the track we seeked to (1), not 0.
            bool foundIdam = false, dataIsTrack1 = false;
            for (int i = 0; i + 3 < n; i++)
            {
                if (track[i] == 0xA1 && track[i + 1] == 0xA1 && track[i + 2] == 0xA1 && track[i + 3] == 0xFE)
                    foundIdam = true;
                if (track[i] == 0xA1 && track[i + 1] == 0xA1 && track[i + 2] == 0xA1 && track[i + 3] == 0xFB)
                {
                    // data starts at i+4; byte 2 of the sector payload = track tag.
                    if (i + 4 + 2 < n && track[i + 4 + 2] == 1) dataIsTrack1 = true;
                }
            }
            Assert.That(foundIdam, Is.True, "the raw track must contain a 3xA1+IDAM sync mark");
            Assert.That(dataIsTrack1, Is.True, "the data field must carry track-1's data (per-track offset stride)");
        }

        /// <summary>
        /// A guest that polls the Type I status register waiting for the index pulse (a
        /// common copy-protection idiom) must eventually see the INDEX bit (S1 = 0x02) set,
        /// and it must NOT be stuck on — it pulses once per simulated revolution. Drives the
        /// status-read fallback that advances the rotation phase per read.
        /// </summary>
        [Test]
        public void IndexPulse_AppearsWhenPollingTypeIStatus()
        {
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "WD1772", chip: ChipType.WD1772);
            fdc.SetAllowEmptyDrivePresent(true);
            fdc.Write(0, 0x08);             // Restore → Type I status active

            int sawSet = 0, sawClear = 0;
            for (int i = 0; i < 200; i++)
            {
                byte s = fdc.Read(0);
                if ((s & 0x02) != 0) sawSet++; else sawClear++;
            }
            Assert.That(sawSet, Is.GreaterThan(0), "the INDEX bit must be seen set within a revolution of status reads");
            Assert.That(sawClear, Is.GreaterThan(0), "the INDEX bit must also be seen clear — it pulses, not stuck on");
        }

        /// <summary>
        /// With <c>AllowEmptyDrivePresent</c> enabled (the Atari ST), a connected-but-empty
        /// drive completes RESTORE successfully (TRACK_00 set, no SEEK_ERROR) so the host
        /// can DETECT the drive and show its desktop icon. This is what lets a disk be
        /// inserted after boot without rebooting.
        /// </summary>
        /// <remarks>
        /// The "empty drive read fails" half is a DEFERRED completion (the chip schedules
        /// the NOT_READY/INTRQ after a settle delay, mirroring real hardware, so an
        /// interrupt-driven host's stack isn't corrupted). It needs a scheduler tick to
        /// apply, so it is exercised at the machine/boot level rather than here.
        /// </remarks>
        [Test]
        public void EmptyDrive_AllowEmptyPresent_RestoreSucceeds()
        {
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "WD1772", chip: ChipType.WD1772);
            fdc.SetAllowEmptyDrivePresent(true);

            fdc.Write(0, 0x08);             // Restore on the empty-but-present drive
            byte restore = fdc.Read(0);
            Assert.That((restore & 0x10), Is.EqualTo(0x00),
                "an empty-but-present drive must NOT seek-error on RESTORE (drive is detectable)");
            Assert.That((restore & 0x04), Is.EqualTo(0x04),
                "RESTORE to track 0 must set TRACK_00 (bit 2)");
        }
    }
}
