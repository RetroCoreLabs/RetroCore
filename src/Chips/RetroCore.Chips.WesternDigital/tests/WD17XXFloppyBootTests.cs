//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Storage;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Regression tests for the three WD17XX bugs that prevented floppy boot
    /// on the TIKI-100. Found by comparing against the reference C emulator
    /// (disk.c by Asbjorn Djupdal). Each test names the exact bug it guards.
    /// </summary>
    [TestFixture]
    public class WD17XXFloppyBootTests
    {
        [Test]
        public void Restore_SetsTrackRegisterToZero_NotFF()
        {
            // Bug: ExecuteRestore set TrackRegister=0xFF instead of 0.
            // The BIOS reads Track after Restore for format detection.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            InsertDummyDisk(fdc);

            fdc.Write(0, 0x08);     // Restore command with head load
            byte track = fdc.Read(1); // Read Track register
            Assert.That(track, Is.EqualTo((byte)0),
                "Track register must be 0 after Restore, not 0xFF.");
        }

        [Test]
        public void AfterReset_StatusIsThatOfTheRestore()
        {
            // A reset loads 03h in the command register: a Restore with h = 0 and V = 0, which does not load the head
            // (FD179X-02 data sheet, page 2, pin 19, and page 7). The drive is there and empty: nothing but NOT READY
            // and SEEK ERROR may come on, and above all not BUSY.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();

            byte status = fdc.Read(0);
            Assert.That(status & 0x21, Is.Zero,
                "Status after Reset: head not loaded (bit 5), not BUSY (bit 0).");
        }

        [Test]
        public void ForceInterrupt_PreservesStatus_PerWDSpec()
        {
            // WD179X spec: Force Interrupt (I0-I3=0) just clears BUSY,
            // does NOT change other status bits.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            InsertDummyDisk(fdc);

            fdc.Write(0, 0x08);     // Restore → status = HEAD_LOADED | TRACK_00
            byte statusBefore = fdc.Read(0);

            fdc.Write(0, 0xD0);     // Force Interrupt (I0-I3=0)
            byte statusAfter = fdc.Read(0);

            Assert.That(statusAfter, Is.EqualTo(statusBefore),
                "Force Interrupt (I0-I3=0) must preserve status per WD spec.");
        }

        [Test]
        public void ReadSector_SetsDRQ_CleanTypeIIStatus()
        {
            // Bug: ExecuteReadSector had &= BUSY (missing ~) which wiped status
            // to 0x00 — no DRQ. Also, Type I status (HEAD_LOADED, bit 5) must
            // NOT leak into Type II status where bit 5 means RECORD_TYPE
            // (deleted data mark).
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            InsertDummyDisk(fdc);

            fdc.Write(0, 0x08);     // Restore
            fdc.Write(2, 0x01);     // Set Sector register = 1 (first sector)
            fdc.Write(0, 0x88);     // Read Sector
            byte status = fdc.Read(0);

            Assert.That((status & 0x02), Is.EqualTo(0x02),
                "Read Sector status must have DRQ (bit 1) set.");
            Assert.That((status & 0x20), Is.EqualTo(0x00),
                "Read Sector status must NOT have bit 5 set (RECORD_TYPE in Type II = deleted data mark error).");
        }

        [Test]
        public void ReadSector_DataRegisterReturnsSectorBytes()
        {
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();

            byte[] diskData = new byte[40 * 2 * 10 * 512];
            diskData[0] = 0xAA;
            diskData[1] = 0xBB;
            diskData[511] = 0xCC;
            WireInMemoryFloppy(fdc, diskData, fileName: "test.dsk", writeProtected: true);

            fdc.Write(0, 0x08);     // Restore (track 0)
            fdc.Write(2, 0x01);     // Sector register = 1
            fdc.Write(0, 0x88);     // Read Sector

            byte status = fdc.Read(0);
            Assert.That((status & 0x02), Is.EqualTo(0x02), "DRQ should be set.");

            byte b0 = fdc.Read(3);  // Data register → first byte
            byte b1 = fdc.Read(3);  // second byte
            Assert.That(b0, Is.EqualTo((byte)0xAA));
            Assert.That(b1, Is.EqualTo((byte)0xBB));
        }

        private static void InsertDummyDisk(WD17XXFDC fdc)
        {
            byte[] diskData = new byte[40 * 2 * 10 * 512]; // 400KB standard TIKI format
            WireInMemoryFloppy(fdc, diskData, fileName: "dummy.dsk", writeProtected: true);
        }

        /// <summary>
        /// Storage refactor (commit cc0e1141e) moved every chip off
        /// <c>InsertFloppyFile(byte[])</c> and onto the
        /// <c>WireStorageCallbacks</c> contract: a chip pulls bytes through
        /// block delegates supplied by the machine's
        /// <c>MachineStorageManager</c>. The legacy tests in this file
        /// pre-date that move, so we stand up a tiny in-memory storage
        /// backend (one fixed unit on controller "floppy0") and call the
        /// production-path <see cref="WD17XXFDC.InsertMountedFloppy"/>
        /// after wiring. This keeps the test exercising the same code path
        /// real machines use, without dragging in a full
        /// <c>MachineStorageManager</c>.
        /// </summary>
        /// <param name="fdc">Controller under test.</param>
        /// <param name="data">In-memory disk image bytes.</param>
        /// <param name="fileName">Synthetic file path stored in <see cref="DeviceInfo.FilePath"/>; only used for format auto-detection by extension.</param>
        /// <param name="writeProtected">Forwarded to <see cref="WD17XXFDC.InsertMountedFloppy"/>.</param>
        private static void WireInMemoryFloppy(WD17XXFDC fdc, byte[] data, string fileName, bool writeProtected)
        {
            const string ControllerId = "floppy0";
            BlockReadDelegate read = (cid, unit, pos, count) =>
            {
                byte[] buf = new byte[count];
                int avail = (int)System.Math.Min(count, System.Math.Max(0, data.Length - pos));
                if (avail > 0) System.Array.Copy(data, (int)pos, buf, 0, avail);
                return buf;
            };
            BlockWriteDelegate write = (cid, unit, pos, bytes) =>
            {
                int n = System.Math.Min(bytes.Length, System.Math.Max(0, data.Length - (int)pos));
                if (n > 0) System.Array.Copy(bytes, 0, data, (int)pos, n);
            };
            IsMountedDelegate isMounted = (cid, unit) => unit == 0;
            DeviceInfoDelegate deviceInfo = (cid, unit) => unit == 0
                ? new DeviceInfo { FilePath = fileName, Size = data.Length, IsReadOnly = writeProtected }
                : null;

            fdc.WireStorageCallbacks(ControllerId, read, write, isMounted, deviceInfo);
            Assert.That(fdc.InsertMountedFloppy(writeProtected), Is.True,
                "InsertMountedFloppy should succeed with a recognised in-memory floppy image.");
        }
    }
}
