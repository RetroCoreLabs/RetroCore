//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Storage;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.Machines.Coco.Floppy;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Phase 2 register-level tests for <see cref="CocoDiskController"/> — DSKREG
    /// decode, the WD179x register window, and /INTRQ → NMI routing. Full Disk
    /// BASIC / NitrOS-9 boot integration also needs the Disk BASIC controller ROM
    /// and the HALT handshake; these lock the controller interface those rest on.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("Floppy")]
    public class CocoDiskControllerTests
    {
        [Test]
        public void MapsTheFf40ToFf4bWindow()
        {
            CocoDiskController fdc = new CocoDiskController();
            Assert.That(fdc.StartAddress, Is.EqualTo(0xFF40u));
            Assert.That(fdc.EndAddress, Is.EqualTo(0xFF4Bu));
            Assert.That(fdc.IsMappedAddress(0xFF40), Is.True);
            Assert.That(fdc.IsMappedAddress(0xFF48), Is.True);
            Assert.That(fdc.IsMappedAddress(0xFF4C), Is.False);
        }

        [Test]
        public void DskReg_DecodesDriveSelect_Motor_Halt()
        {
            CocoDiskController fdc = new CocoDiskController();

            fdc.WriteByte(0xFF40, 0x01); // drive 0
            Assert.That(fdc.SelectedDrive, Is.EqualTo(0));

            fdc.WriteByte(0xFF40, 0x02); // drive 1
            Assert.That(fdc.SelectedDrive, Is.EqualTo(1));

            fdc.WriteByte(0xFF40, 0x04); // drive 2
            Assert.That(fdc.SelectedDrive, Is.EqualTo(2));

            fdc.WriteByte(0xFF40, 0x40); // drive 3 (bit 6)
            Assert.That(fdc.SelectedDrive, Is.EqualTo(3));

            fdc.WriteByte(0xFF40, 0x01 | 0x08 | 0x80); // drive 0 + motor + halt
            Assert.That(fdc.SelectedDrive, Is.EqualTo(0));
            Assert.That(fdc.MotorEnabled, Is.True);
            Assert.That(fdc.HaltEnabled, Is.True);
            Assert.That(fdc.DskReg, Is.EqualTo((byte)0x89));
        }

        [Test]
        public void StatusRegister_IsReadable()
        {
            CocoDiskController fdc = new CocoDiskController();
            // $FF48 is the WD179x command/status register; a reset chip returns a
            // real status byte (not the 0xFF unmapped sentinel).
            byte status = fdc.ReadByte(0xFF48);
            Assert.That(status, Is.Not.EqualTo((byte)0xFF),
                "the WD179x status register should answer at $FF48");
        }

        [Test]
        public void ForceInterrupt_RaisesNmi_WhenNmiEnabled()
        {
            CocoDiskController fdc = new CocoDiskController();
            fdc.TimingMode = FdcTimingMode.Instant;

            bool nmi = false;
            fdc.OnNmi += a => nmi = a;

            // NMI reaches the CPU only when DSKREG b5 (density / NMI-enable) is set
            // — faithful to MAME update_lines(): NMI = /INTRQ && (dskreg & 0x20).
            fdc.WriteByte(0xFF40, 0x20); // density / NMI-enable

            // Force Interrupt with immediate-interrupt condition (I3) asserts /INTRQ.
            fdc.WriteByte(0xFF48, 0xD8);

            Assert.That(nmi, Is.True, "Force-Interrupt (0xD8) with NMI-enable should assert NMI");
        }

        [Test]
        public void ForceInterrupt_DoesNotRaiseNmi_WhenNmiDisabled()
        {
            CocoDiskController fdc = new CocoDiskController();
            fdc.TimingMode = FdcTimingMode.Instant;

            bool nmi = false;
            fdc.OnNmi += a => nmi = a;

            // DSKREG b5 left clear → /INTRQ must NOT propagate to NMI.
            fdc.WriteByte(0xFF48, 0xD8);

            Assert.That(nmi, Is.False, "Force-Interrupt without NMI-enable (b5) must NOT assert NMI");
        }

        [Test]
        public void HaltLine_AssertsWhenHaltEnabledAndNoDataRequest()
        {
            CocoDiskController fdc = new CocoDiskController();
            fdc.TimingMode = FdcTimingMode.Instant;

            bool? halt = null;
            fdc.OnHalt += a => halt = a;

            // No active command → /DRQ idles high → HALT stays deasserted even
            // with halt-enable set (this is what avoids deadlocking the CPU on the
            // DSKREG write that precedes the read command).
            fdc.WriteByte(0xFF40, 0x80); // halt-enable, no command
            Assert.That(halt is null or false,
                "halt-enable alone (with /DRQ idle high) must not assert HALT");
        }

        /// <summary>
        /// DSKREG bit 6 is the drive cable's side-select line when one of DS0-DS2 is
        /// also set: drive 0 + bit 6 reads side 1 of drive 0. On its own bit 6 selects
        /// drive 3 (side 0). The controller chip has no part in choosing the side.
        /// </summary>
        [Test]
        public void DskRegBit6_WithDriveSelect0_ReadsSide1()
        {
            CocoDiskController fdc = new CocoDiskController();
            fdc.TimingMode = FdcTimingMode.Instant;

            // Double-sided 40-track OS-9 floppy; bytes 254-255 of each sector hold its LSN.
            const int sectors = 40 * 2 * 18;
            byte[] image = new byte[sectors * 256];
            for (int lsn = 0; lsn < sectors; lsn++)
            {
                image[lsn * 256 + 254] = (byte)(lsn >> 8);
                image[lsn * 256 + 255] = (byte)(lsn & 0xFF);
            }
            image[0] = 0x00; image[1] = (byte)(sectors >> 8); image[2] = (byte)(sectors & 0xFF); // DD.TOT
            image[3] = 18;     // DD.TKS
            image[16] = 0x03;  // DD.FMT: double-sided
            image[18] = 18;    // DD.SPT
            WireInMemory(fdc.GetDrive(0)!, image);

            Assert.That(ReadTrack0Sector1(fdc, 0x01 | 0x08), Is.EqualTo(0), "drive 0, side 0: LSN 0");
            Assert.That(ReadTrack0Sector1(fdc, 0x01 | 0x40 | 0x08), Is.EqualTo(18), "drive 0 + bit 6 = side 1: LSN 18");

            fdc.WriteByte(0xFF40, 0x40);
            Assert.That(fdc.SelectedDrive, Is.EqualTo(3), "bit 6 alone still selects drive 3");
        }

        // Selects the drive / side with `dskReg`, restores to track 0, reads sector 1 and
        // returns the LSN stamped in bytes 254-255.
        private static int ReadTrack0Sector1(CocoDiskController fdc, byte dskReg)
        {
            fdc.WriteByte(0xFF40, dskReg);
            fdc.WriteByte(0xFF48, 0x08);   // Restore
            fdc.WriteByte(0xFF4A, 1);      // sector 1
            fdc.WriteByte(0xFF48, 0x80);   // Read Sector
            byte[] data = new byte[256];
            int n = 0;
            while (n < 256 && (fdc.ReadByte(0xFF48) & 0x02) != 0)
                data[n++] = fdc.ReadByte(0xFF4B);
            Assert.That(n, Is.EqualTo(256), "a whole sector should be delivered");
            return (data[254] << 8) | data[255];
        }

        // Backs one drive with an in-memory image through the same block callbacks a
        // machine's StorageManager supplies, then inserts it through the production path.
        private static void WireInMemory(WD17XXFDC drive, byte[] data)
        {
            BlockReadDelegate read = (cid, unit, pos, count) =>
            {
                byte[] buf = new byte[count];
                long avail = data.Length - pos;
                if (avail > count) avail = count;
                if (avail > 0) System.Array.Copy(data, pos, buf, 0, avail);
                return buf;
            };
            BlockWriteDelegate write = (cid, unit, pos, bytes) => { };
            IsMountedDelegate isMounted = (cid, unit) => unit == 0;
            DeviceInfoDelegate info = (cid, unit) => unit == 0
                ? new DeviceInfo { FilePath = "boot.dsk", Size = data.Length, IsReadOnly = true }
                : null;
            drive.WireStorageCallbacks("coco-floppy0", read, write, isMounted, info);
            Assert.That(drive.InsertMountedFloppy(writeProtected: true), Is.True);
        }
    }
}
