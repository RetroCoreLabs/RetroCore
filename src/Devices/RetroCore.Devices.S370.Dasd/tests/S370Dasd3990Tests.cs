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
    /// A 3390 on a 3990 Model 3 through the real <see cref="S370ChannelSubsystem"/>: Sense,
    /// Sense ID and Read Device Characteristics as the StorageTek 9500 SVA Reference MP4005C
    /// documents the 3990-3 interface (IBM's GA32-0099 has not been found).
    /// </summary>
    [TestFixture]
    public sealed class S370Dasd3990Tests
    {
        private const byte CeDe = 0x0C;

        // 3390 model 1: 1113 primary cylinders (SVA reference Appendix A bytes 12-13 = 0459).
        private const int Model1Cylinders = 1113;

        [Test]
        public void New_chain_during_the_erase_after_a_format_write_gets_control_unit_busy_then_control_unit_end()
        {
            // GC26-4497-0 page 15: control unit busy while the storage path is busy; the sequence as
            // on the 3880 (GA26-1661-9 pages 2-7, 2-9). TK5 MVS does this to its 3390 (tk5res).
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", Model1Cylinders, CkdImageFormat.Compressed);
            rig.Bytes(0x500, 0x00, 0x00, 0x00, 0x01, 0x00, 0x02);
            rig.Bytes(0x506, 0xC0);
            rig.Bytes(0x510, 0x00, 0x01, 0x00, 0x02, 0x00);
            rig.Bytes(0x700, 0x00, 0x01, 0x00, 0x02, 0x01, 0x00, 0x00, 0x04, 0x01, 0x02, 0x03, 0x04);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x506, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x118, DasdTestRig.TIC, 0x110, 0, 0);
            rig.Ccw(0x120, S370DasdCommand.WriteCkd, 0x700, 0, 12);
            Assert.That((int)((rig.Run(0x100) >> 24) & 0xFF), Is.EqualTo(0x0C), "the format write ends normally");

            rig.Ccw(0x200, S370DasdCommand.NoOperation, 0, 0, 1);
            rig.Put32(72, 0x200);
            Assert.That(rig.Channels.StartIo(DasdTestRig.Address, false), Is.EqualTo(1));
            Assert.That((int)((rig.ReadCsw() >> 24) & 0xFF), Is.EqualTo(0x50), "busy and status modifier");
            Assert.That((int)((rig.WaitInterruption() >> 24) & 0xFF), Is.EqualTo(0x20), "control unit end");
            Assert.That((int)((rig.Run(0x200) >> 24) & 0xFF), Is.EqualTo(0x0C), "free again");
        }

        [Test]
        public void Sense_after_a_multitrack_read_stopped_by_the_file_mask_is_32_bytes_file_protected()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", Model1Cylinders, CkdImageFormat.Compressed);
            rig.WriteTrack(0x123, 2);

            // Seek cylinder 0x123 head 2; file mask 18: "inhibit all seek commands and head
            // switching"; Read Count multitrack on a track with only R0 reaches index and needs
            // the next head.
            rig.Bytes(0x500, 0, 0, 0x01, 0x23, 0, 2);
            rig.Bytes(0x506, 0x18);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x506, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.ReadCount | S370DasdCommand.Multitrack, 0x600, 0, 8);
            ulong csw = rig.Run(0x100);
            Assert.That(UnitStatus(csw), Is.EqualTo(CeDe | 0x02), "CE DE UC");

            byte[] sense = Sense(rig, 32);
            Assert.That(sense[0], Is.EqualTo(0x00));
            Assert.That(sense[1], Is.EqualTo(0x04), "byte 1 bit 5 file protected (page 151)");
            Assert.That(sense[7], Is.EqualTo(0x00), "format 0 message 0 (page 164)");
            Assert.That(sense[5], Is.EqualTo(0x23), "byte 5 cylinder low (page 152)");
            Assert.That(sense[6], Is.EqualTo(0x12), "byte 6 cylinder 256 in bits 0-3, head 2 in bits 4-7 (page 153)");
            Assert.That(sense[27], Is.EqualTo(0xE0), "byte 27 compatibility layout, device and track valid (page 161)");
            Assert.That(sense[29], Is.EqualTo(0x01), "byte 29 cylinder high (page 162)");
            Assert.That(sense[30], Is.EqualTo(0x23), "byte 30 cylinder low");
            Assert.That(sense[31], Is.EqualTo(0x02), "byte 31 head");
        }

        [Test]
        public void Unsolicited_sense_on_a_3990_is_format_0_message_0_with_byte_27_set()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", Model1Cylinders, CkdImageFormat.Compressed);
            byte[] sense = Sense(rig, 32);
            for (int i = 0; i < 32; i++)
            {
                if (i == 27) continue;
                Assert.That(sense[i], Is.EqualTo(0), "byte " + i + " (page 44: format 0 message 0)");
            }

            Assert.That(sense[27], Is.EqualTo(0xC0), "byte 27 compatibility layout, device valid");
        }

        [Test]
        public void Sense_id_of_a_3390_model_1_on_a_3990_3_is_the_12_bytes_of_table_2_15()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", Model1Cylinders, CkdImageFormat.Compressed);
            byte[] id = Run12(rig, S370DasdCommand.SenseId, 12);
            Assert.That(id, Is.EqualTo(new byte[] { 0xFF, 0x39, 0x90, 0xCC, 0x33, 0x90, 0x02, 0x00, 0x40, 0xFA, 0x01, 0x00 }));
        }

        [Test]
        public void Sense_id_of_a_3390_model_3_gives_model_0A()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", 3339, CkdImageFormat.Compressed);
            byte[] id = Run12(rig, S370DasdCommand.SenseId, 12);
            Assert.That(id[6], Is.EqualTo(0x0A), "Table 2-15: 0A = A34/A38/B34/B38/B3C");
        }

        [Test]
        public void Sense_id_without_a_volume_gives_zero_device_bytes()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", Model1Cylinders, CkdImageFormat.Compressed);
            rig.Disk.Unmount();
            byte[] id = Run12(rig, S370DasdCommand.SenseId, 12);
            Assert.That(id, Is.EqualTo(new byte[] { 0xFF, 0x39, 0x90, 0xCC, 0x00, 0x00, 0x00, 0x00, 0x40, 0xFA, 0x01, 0x00 }), "page 45: bytes 4-6 zero");
        }

        [Test]
        public void Read_device_characteristics_of_a_3390_model_1_is_table_A_1()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", Model1Cylinders + 1, CkdImageFormat.Compressed);
            byte[] rdc = Run12(rig, S370DasdCommand.ReadDeviceCharacteristics, 64);
            byte[] expected =
            {
                0x39, 0x90, 0xCC, 0x33, 0x90, 0x02, 0xD0, 0x00, 0x10, 0x96, 0x20, 0x26, 0x04, 0x59, 0x00, 0x0F,
                0xE0, 0x00, 0xE5, 0xA2, 0x05, 0x94, 0x02, 0x22, 0x13, 0x09, 0x06, 0x74, 0x04, 0x59, 0x00, 0x0F,
                0x04, 0x5B, 0x00, 0x0F, 0x04, 0x81, 0x00, 0x1E, 0x26, 0x26, 0x06, 0x00, 0xDF, 0xEE, 0x00, 0x00,
                0x06, 0x77, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            };
            Assert.That(rdc, Is.EqualTo(expected));
        }

        [TestCase(5, 0x02, 0x26, 5)]
        [TestCase(2000, 0x06, 0x27, 2000)]
        [TestCase(10017, 0x0C, 0x32, 10017)]
        public void Read_device_characteristics_of_other_sizes(int cylinders, int model, int type, int primary)
        {
            // This test used to ask for NotSupportedException: SVA reference Appendix A gives the
            // model 9 column, and a size between the models is answered as the next larger model
            // with its own cylinders (reference behaviour, no IBM source found).
            byte[] rdc = S370DasdProfile.Ibm3390().Ibm3390Characteristics(cylinders)!;
            Assert.That((int)rdc[5], Is.EqualTo(model));
            Assert.That((int)rdc[11], Is.EqualTo(type));
            Assert.That((rdc[12] << 8) | rdc[13], Is.EqualTo(primary));
            if (cylinders == 10017) Assert.That(rdc.AsSpan(28, 12).ToArray(), Is.EqualTo(new byte[] { 0x27, 0x21, 0x00, 0xB4, 0x27, 0x27, 0x00, 0xB4, 0x27, 0x4B, 0x00, 0x5A }), "model 9 column");
        }

        [Test]
        public void Read_device_characteristics_on_a_3880_without_its_features_is_command_reject()
        {
            // GA26-1661-9 page 4-69: only with the 3380 Extended Attachment (or Feature 3005);
            // an invalid command is message 0 on a 3380 (page 12-12).
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 2);
            rig.Ccw(0x100, S370DasdCommand.ReadDeviceCharacteristics, 0x600, 0, 64);
            Assert.That(UnitStatus(rig.Run(0x100)), Is.EqualTo(0x02), "unit check in initial status");
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[0], Is.EqualTo(0x80));
            Assert.That(sense[7], Is.EqualTo(0x00));
        }

        private static int UnitStatus(ulong csw) => (int)((csw >> 24) & 0xFF);

        private static byte[] Sense(DasdTestRig rig, int count)
        {
            rig.Ccw(0x300, S370DasdCommand.Sense, 0x900, DasdTestRig.SLI, (ushort)count);
            ulong csw = rig.Run(0x300);
            Assert.That(UnitStatus(csw), Is.EqualTo(CeDe));
            Assert.That((int)(csw & 0xFFFF), Is.EqualTo(0), "residual count: the 3990 gives exactly " + count + " bytes");
            return rig.Slice(0x900, count);
        }

        private static byte[] Run12(DasdTestRig rig, byte command, int count)
        {
            rig.Ccw(0x100, command, 0x600, DasdTestRig.SLI, (ushort)count);
            ulong csw = rig.Run(0x100);
            Assert.That(UnitStatus(csw), Is.EqualTo(CeDe));
            Assert.That((int)(csw & 0xFFFF), Is.EqualTo(0), "residual count");
            return rig.Slice(0x600, count);
        }
    }
}
