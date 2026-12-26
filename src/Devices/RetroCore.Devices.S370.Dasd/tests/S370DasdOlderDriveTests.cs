//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroIO.Storage.Ckd;

namespace RetroCore.Devices.S370.Dasd.Tests
{
    /// <summary>
    /// The older drive profiles (3330-11, 3340, 3375, 2314, 2311), through the real
    /// <see cref="S370ChannelSubsystem"/>. Each check names the manual page it comes from.
    /// </summary>
    [TestFixture]
    public sealed class S370DasdOlderDriveTests
    {
        private const byte CeDe = 0x0C;
        private const byte Uc = 0x02;

        [Test]
        public void Ibm3330_11_sense_id_is_figure_4_3()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3330Model11(), "3330-11", 2);
            Assert.That(Run(rig, S370DasdCommand.SenseId, 7), Is.EqualTo(new byte[] { 0xFF, 0x38, 0x80, 0x01, 0x33, 0x30, 0x11 }), "GA26-1661-9 page 4-59");
        }

        [Test]
        public void Ibm3330_11_sense_byte_6_carries_cylinder_512_and_256()
        {
            // GA26-1661-9 page 8-7: Model 11, bit 1 = cylinder 512, bit 2 = cylinder 256, bits 3-7 head.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3330Model11(), "3330-11", 808, CkdImageFormat.Compressed);
            rig.Bytes(0x500, 0, 0, 0x03, 0x01, 0, 2);
            rig.Bytes(0x510, 0x03, 0x01, 0, 2, 9);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            rig.Ccw(0x118, S370DasdCommand.ReadData, 0x1000, 0, 8);
            Assert.That(Status(rig.Run(0x100)) & Uc, Is.EqualTo(Uc), "no record 9: no record found");
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[1], Is.EqualTo(0x08));
            Assert.That(sense[4], Is.EqualTo(0x38), "page 8-6: drive A = 111000, controller bits 0-1 zero");
            Assert.That(sense[5], Is.EqualTo(0x01), "cylinder low");
            Assert.That(sense[6], Is.EqualTo(0x40 | 0x20 | 2), "cylinder 0x301: 512 and 256 bits, head 2");
        }

        [Test]
        public void Ibm3330_11_read_sector_after_set_sector_is_the_value_minus_four()
        {
            // GA26-1661-9 page 4-57 (3330/3350 on the 3880); the 3830-1 gives minus three.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3330Model11(), "3330-11", 2);
            rig.Bytes(0x500, 0, 0, 0, 0, 0, 0);
            rig.Bytes(0x508, 20);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SetSector, 0x508, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.ReadSector, 0x600, 0, 1);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(rig.Memory[0x600], Is.EqualTo(16));
        }

        [TestCase(false, (byte)0x01)]
        [TestCase(true, (byte)0x02)]
        public void Ibm3340_sense_id_is_figure_4_3(bool seventy, byte model)
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3340(seventy), seventy ? "3340-70" : "3340-35", 2);
            Assert.That(Run(rig, S370DasdCommand.SenseId, 7), Is.EqualTo(new byte[] { 0xFF, 0x38, 0x80, 0x01, 0x33, 0x40, model }), "GA26-1661-9 page 4-59");
        }

        [Test]
        public void Ibm3340_read_sector_after_set_sector_is_the_value_minus_three()
        {
            // GA26-1661-9 page 4-57: minus three for the 3340 or 3344.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3340(false), "3340-35", 2);
            Assert.That(SetThenReadSector(rig, 20), Is.EqualTo(17));
        }

        [Test]
        public void Ibm3340_sense_bytes_4_to_6_are_chapter_10()
        {
            // GA26-1661-9 pages 10-6, 10-7: byte 4 bit 0 = drive A; byte 6 bit 1 cylinder 512, bits 4-7 head.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3340(true), "3340-70", 696, CkdImageFormat.Compressed);
            byte[] sense = MissRecord(rig, 0x0201, 11);
            Assert.That(sense[4], Is.EqualTo(0x80));
            Assert.That(sense[5], Is.EqualTo(0x01));
            Assert.That(sense[6], Is.EqualTo(0x40 | 11));
        }

        [Test]
        public void Ibm3375_sense_id_is_figure_4_3()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3375(), "3375", 2);
            Assert.That(Run(rig, S370DasdCommand.SenseId, 7), Is.EqualTo(new byte[] { 0xFF, 0x38, 0x80, 0x01, 0x33, 0x75, 0x00 }), "GA26-1661-9 page 4-59");
        }

        [Test]
        public void Ibm3375_sense_bytes_4_to_6_are_chapter_11()
        {
            // GA26-1661-9 pages 11-6, 11-7: byte 4 bits 5-7 device address; byte 6 bit 0 cylinder 512, bit 1 256, bits 4-7 head.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3375(), "3375", 959, CkdImageFormat.Compressed);
            byte[] sense = MissRecord(rig, 0x0301, 11);
            Assert.That(sense[4], Is.EqualTo(0x00));
            Assert.That(sense[5], Is.EqualTo(0x01));
            Assert.That(sense[6], Is.EqualTo(0x80 | 0x40 | 11));
        }

        [Test]
        public void Ibm3375_has_no_record_overflow()
        {
            // GA26-1661-9 page 1-6: record overflow is not applicable on 3375s, so Write Special
            // CKD is not in its command set (command reject, invalid command, message 1 - page 11-9).
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3375(), "3375", 2);
            rig.Ccw(0x100, S370DasdCommand.WriteSpecialCkd, 0x600, 0, 8);
            Assert.That(Status(rig.Run(0x100)) & Uc, Is.EqualTo(Uc));
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[0], Is.EqualTo(0x80));
            Assert.That(sense[7] & 0x0F, Is.EqualTo(1));
        }

        [Test]
        public void Ibm2314_sense_is_six_bytes_figure_23()
        {
            // A26-3599-4 Figure 23 (page 24): byte 1 bit 4 no record found; byte 3 bit 1 on line;
            // byte 4 bits 4-7 the module (A); byte 5 zero without overflow incomplete.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm2314(), "2314", 2);
            rig.Memory.AsSpan(0x900, 24).Fill(0xEE);
            byte[] sense = MissRecord(rig, 1, 19);
            Assert.That(sense[3], Is.EqualTo(0x40));
            Assert.That(sense[4], Is.EqualTo(0x00));
            Assert.That(sense[5], Is.EqualTo(0x00));
            Assert.That(sense[6], Is.EqualTo(0xEE), "only six bytes are sent");
        }

        [TestCase(S370DasdCommand.SetSector)]
        [TestCase(S370DasdCommand.ReadSector)]
        [TestCase(S370DasdCommand.SenseId)]
        [TestCase(S370DasdCommand.SpaceCount)]
        [TestCase(S370DasdCommand.ReadMultipleCkd)]
        public void Ibm2314_command_not_in_figure_19_is_command_reject(byte command)
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm2314(), "2314", 2);
            rig.Ccw(0x100, command, 0x600, DasdTestRig.SLI, 8);
            Assert.That(Status(rig.Run(0x100)) & Uc, Is.EqualTo(Uc));
            Assert.That(Sense(rig, 6)[0], Is.EqualTo(0x80));
        }

        [TestCase(1, 7294, true)]
        [TestCase(1, 7295, false)]
        [TestCase(2, 3520, true)]
        [TestCase(2, 3521, false)]
        [TestCase(4, 1693, true)]
        [TestCase(4, 1694, false)]
        public void Ibm2314_track_holds_the_figure_14_records(int records, int length, bool fits)
        {
            // A26-3599-4 Figure 14 (page 13): equal keyless records per track with the standard record 0.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm2314(), "2314", 2);
            Assert.That(WriteRecords(rig, records, length), Is.EqualTo(fits ? 0 : 0x40), "byte 1 bit 1: track overrun");
        }

        [TestCase(1, 3625, true)]
        [TestCase(1, 3626, false)]
        [TestCase(2, 1740, true)]
        [TestCase(2, 1741, false)]
        public void Ibm2311_track_holds_the_x20_1705_records(int records, int length, bool fits)
        {
            // X20-1705-1: 3625 bytes a track; a data record is 61 + 537 DL / 512, the last DL.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm2311(), "2311", 2);
            Assert.That(WriteRecords(rig, records, length), Is.EqualTo(fits ? 0 : 0x40));
        }

        [Test]
        public void Ibm2311_sense_byte_3_is_the_2311_status_of_figure_16()
        {
            // GA26-5988-7 Figure 16 (page 19): bit 0 ready, bits 1 and 4 on line, bit 5 end of
            // cylinder; byte 4 not used.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm2311(), "2311", 2);
            byte[] sense = MissRecord(rig, 1, 9);
            Assert.That(sense[3], Is.EqualTo(0xC8));
            Assert.That(sense[4], Is.EqualTo(0x00));
        }

        [Test]
        public void Ibm2311_seek_ends_with_device_end_after_the_motion()
        {
            // GA26-5988-7: device end "indicates seek complete following a seek"; 25 ms to the
            // next cylinder (Figure 41).
            using var rig = new DasdTestRig(S370DasdProfile.Ibm2311(), "2311", 2);
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 0);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, 0, 6);
            Assert.That(Status(rig.Run(0x100)) & 0x04, Is.EqualTo(0), "no device end with the seek");
        }

        [Test]
        public void Ibm3350_on_3830_2_sense_io_type_is_page_47()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350On3830Model2(), "3350", 2);
            Assert.That(Run(rig, S370DasdCommand.SenseId, 7), Is.EqualTo(new byte[] { 0xFF, 0x38, 0x30, 0x02, 0x33, 0x50, 0x00 }), "GA26-1617-5 page 47");
        }

        [Test]
        public void Ibm3350_on_3830_2_seek_ends_before_the_motion_does()
        {
            // GA26-1617-5 page 22: the motion starts after the address transfer; the 3880 would
            // give channel end and device end together and move later.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350On3830Model2(), "3350", 2);
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 0);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, 0, 6);
            Assert.That(Status(rig.Run(0x100)) & 0x04, Is.EqualTo(0), "no device end with the seek");
        }

        [Test]
        public void Ibm3350_on_3830_2_sense_bytes_4_to_6_are_figures_35_and_36()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350On3830Model2(), "3350", 555, CkdImageFormat.Compressed);
            byte[] sense = MissRecord(rig, 0x0201, 29);
            Assert.That(sense[4], Is.EqualTo(0x80), "drive 0 by its bit");
            Assert.That(sense[5], Is.EqualTo(0x01));
            Assert.That(sense[6], Is.EqualTo(0x40 | 29), "cylinder 512, head 29");
        }

        private static int WriteRecords(DasdTestRig rig, int records, int length)
        {
            rig.Bytes(0x500, 0, 0, 0, 0, 0, 1);
            rig.Bytes(0x510, 0, 0, 0, 1, 0);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            uint at = 0x118;
            for (int r = 1; r <= records; r++)
            {
                uint count = (uint)(0x2000 + (r * 16));
                rig.Bytes(count, 0, 0, 0, 1, (byte)r, 0, (byte)(length >> 8), (byte)length);
                rig.Ccw(at, S370DasdCommand.WriteCkd, count, (byte)(DasdTestRig.CC | DasdTestRig.SLI), 8);
                at += 8;
            }

            // The CCW count covers only the count area: page 57 gives zeros for the rest.
            rig.Ccw(at - 8, S370DasdCommand.WriteCkd, (uint)(0x2000 + (records * 16)), DasdTestRig.SLI, 8);
            int status = Status(rig.Run(0x100));
            if ((status & Uc) == 0) return 0;

            // The control unit is busy erasing the rest of the track after a format write.
            rig.Tick(30_000_000);
            return Sense(rig, 6)[1];
        }

        private static int SetThenReadSector(DasdTestRig rig, byte sector)
        {
            rig.Bytes(0x500, 0, 0, 0, 0, 0, 0);
            rig.Bytes(0x508, sector);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SetSector, 0x508, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.ReadSector, 0x600, 0, 1);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            return rig.Memory[0x600];
        }

        private static byte[] MissRecord(DasdTestRig rig, int cylinder, int head)
        {
            rig.Bytes(0x500, 0, 0, (byte)(cylinder >> 8), (byte)cylinder, 0, (byte)head);
            rig.Bytes(0x510, (byte)(cylinder >> 8), (byte)cylinder, 0, (byte)head, 99);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            rig.Ccw(0x118, S370DasdCommand.ReadData, 0x1000, 0, 8);
            Assert.That(Status(rig.Run(0x100)) & Uc, Is.EqualTo(Uc), "no record 99: no record found");
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[1], Is.EqualTo(0x08));
            return sense;
        }

        private static int Status(ulong csw) => (int)((csw >> 24) & 0xFF);

        private static byte[] Run(DasdTestRig rig, byte command, int count)
        {
            rig.Ccw(0x100, command, 0x600, DasdTestRig.SLI, (ushort)count);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            return rig.Slice(0x600, count);
        }

        private static byte[] Sense(DasdTestRig rig, int count)
        {
            rig.Ccw(0x300, S370DasdCommand.Sense, 0x900, DasdTestRig.SLI, (ushort)count);
            Assert.That(Status(rig.Run(0x300)), Is.EqualTo(CeDe));
            return rig.Slice(0x900, count);
        }
    }
}
