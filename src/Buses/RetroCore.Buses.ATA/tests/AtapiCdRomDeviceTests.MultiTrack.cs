//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.ATA.Tests
{
    // The drive with discs of several tracks, made from CUE sheets: the TOC with audio
    // tracks, READ (10) on raw sectors, audio and pre-gaps, READ CD per Table 99, READ HEADER,
    // READ SUB-CHANNEL in a pre-gap, and SET CD SPEED.
    //
    // Disc A (mixed mode): track 1 MODE1/2352, blocks 0-299; track 2 AUDIO, pre-gap (INDEX 00,
    // in its file) 300-449, start 450, end 600; track 3 AUDIO, PREGAP command 600-674, start
    // 675, lead-out 750.
    // Disc B: track 1 MODE1/2048, blocks 0-199; track 2 MODE1/2352 with a 2-second PREGAP,
    // 200-349, start 350, lead-out 450.
    // Disc C: track 1 MODE2/2352, 10 blocks, Form 1 for blocks 0-5 and Form 2 for 6-9.
    public partial class AtapiCdRomDeviceTests
    {
        // ── READ TOC ────────────────────────────────────────────────────────────

        [Test]
        public void ReadToc_ListsAudioTracksWithControl10h()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0x43, 0, 0, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(new byte[]
            {
                0x00, 0x22, 0x01, 0x03,
                0x00, 0x14, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x00, 0x10, 0x02, 0x00, 0x00, 0x00, 0x01, 0xC2,
                0x00, 0x10, 0x03, 0x00, 0x00, 0x00, 0x02, 0xA3,
                0x00, 0x10, 0xAA, 0x00, 0x00, 0x00, 0x02, 0xEE,
            }), "track 1 data (control 4) at 0, tracks 2 and 3 audio (control 0) at their INDEX 01, 450 and 675, lead-out 750");
        }

        [Test]
        public void ReadToc_Msf_LeadOutAtDiscEnd()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0x43, 0x02, 0, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(r);
            Assert.That(Slice(r.Data, 12, 24), Is.EqualTo(new byte[]
            {
                0x00, 0x10, 0x02, 0x00, 0x00, 0x00, 8, 0,
                0x00, 0x10, 0x03, 0x00, 0x00, 0x00, 11, 0,
                0x00, 0x10, 0xAA, 0x00, 0x00, 0x00, 12, 0,
            }), "track 2 at 00:08:00, track 3 at 00:11:00, lead-out at 00:12:00");
        }

        [Test]
        public void ReadToc_StartingTrack3_ListsTrack3AndTheLeadOut()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0x43, 0, 0, 0, 0, 0, 3, 0, 0xFF));
            AssertGood(r);
            Assert.That(r.Data.Length, Is.EqualTo(4 + 16));
            Assert.That(r.Data[2], Is.EqualTo((byte)1), "first track number is the disc's");
            Assert.That(r.Data[3], Is.EqualTo((byte)3), "last track number");
            Assert.That(r.Data[6], Is.EqualTo((byte)3));
            Assert.That(r.Data[14], Is.EqualTo((byte)0xAA));
        }

        [Test]
        public void ReadToc_StartingTrackPastTheLast_IsInvalidField()
        {
            UseDisc(DiscA());
            AssertCheckCondition(Packet(Cdb(0x43, 0, 0, 0, 0, 0, 4, 0, 0xFF)), 0x5, 0x24, 0x00);
        }

        [Test]
        public void ReadToc_FullToc_HasEveryTrackAndTheLastTrackNumber()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0x43, 0, 0x02, 0, 0, 0, 0, 0x01, 0x00));
            AssertGood(r);
            Assert.That(r.Data.Length, Is.EqualTo(4 + (6 * 11)));
            Assert.That(Slice(r.Data, 4, 11), Is.EqualTo(new byte[] { 0x01, 0x14, 0x00, 0xA0, 0, 0, 0, 0, 0x01, 0x00, 0x00 }), "A0h: first track 1, disc type 00h");
            Assert.That(Slice(r.Data, 15, 11), Is.EqualTo(new byte[] { 0x01, 0x10, 0x00, 0xA1, 0, 0, 0, 0, 0x03, 0x00, 0x00 }), "A1h: last track 3");
            Assert.That(Slice(r.Data, 26, 11), Is.EqualTo(new byte[] { 0x01, 0x10, 0x00, 0xA2, 0, 0, 0, 0, 0, 12, 0 }), "A2h: lead-out 00:12:00");
            Assert.That(Slice(r.Data, 48, 11), Is.EqualTo(new byte[] { 0x01, 0x10, 0x00, 0x02, 0, 0, 0, 0, 0, 8, 0 }), "track 2 at 00:08:00");
        }

        [Test]
        public void ReadToc_FullToc_Mode2FirstTrack_DiscTypeIsXa()
        {
            UseDisc(DiscC());
            PacketResult r = Packet(Cdb(0x43, 0, 0x02, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(r);
            Assert.That(r.Data[4 + 9], Is.EqualTo((byte)0x20), "A0h PSEC 20h: CD-ROM XA disc with first track in Mode 2 (Table 131)");
        }

        [Test]
        public void ReadCapacity_IsTheBlockBeforeTheLeadOut()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0x25));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(new byte[] { 0, 0, 0x02, 0xED, 0, 0, 0x08, 0x00 }), "last block 749, 2048 bytes a block");
        }

        // ── READ (10) ───────────────────────────────────────────────────────────

        [Test]
        public void Read10_RawMode1Track_ReturnsBytes16To2063OfEachSector()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Read10(5, 3));
            AssertGood(r);
            Assert.That(r.Data.Length, Is.EqualTo(3 * 2048));
            for (int b = 0; b < 3; b++)
            {
                for (int i = 0; i < 2048; i++)
                {
                    Assert.That(r.Data[(b * 2048) + i], Is.EqualTo(TestDiscSectors.Pattern(1, 5 + b, 16 + i)), "block " + (5 + b) + " byte " + i);
                }
            }
        }

        [Test]
        public void Read10_OnAudioTrack_IllegalModeForTrack()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Read10(460, 1));
            Assert.That(r.Data.Length, Is.EqualTo(0), "no data from an audio block");
            byte[] sense = AssertCheckConditionSense(r, 0x5, 0x64);
            Assert.That(sense[2] & 0x20, Is.EqualTo(0x20), "ILI set (10.8.12: 'the device shall set the ILI bit')");
            Assert.That(SenseInfo(sense), Is.EqualTo(460u));
        }

        [Test]
        public void Read10_IntoAnAudioTrack_SendsTheDataBlocksThenStops()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Read10(298, 4));
            Assert.That(r.Data.Length, Is.EqualTo(2 * 2048), "blocks 298 and 299 are data and are sent");
            Assert.That(r.Data[0], Is.EqualTo(TestDiscSectors.Pattern(1, 298, 16)));
            byte[] sense = AssertCheckConditionSense(r, 0x5, 0x64);
            Assert.That(SenseInfo(sense), Is.EqualTo(300u), "the first block not sent");
        }

        [Test]
        public void Read10_IntoAPregap_EndOfUserArea()
        {
            UseDisc(DiscB());
            PacketResult r = Packet(Read10(199, 2));
            Assert.That(r.Data, Is.EqualTo(TestDiscSectors.UserData(4, 199)), "block 199, the last of track 1, is sent");
            byte[] sense = AssertCheckConditionSense(r, 0x5, 0x63);
            Assert.That(sense[2] & 0x20, Is.EqualTo(0), "no ILI for a pre-gap");
            Assert.That(SenseInfo(sense), Is.EqualTo(200u));
        }

        [Test]
        public void Read10_PregapThatHoldsMode1Sectors_EndOfUserArea()
        {
            // Index 0 decides, not what the sector holds (section 8: "a pre-gap area is
            // encountered (i.e. a block with index equal to 0)").
            UseDisc(DiscD());
            AssertCheckConditionSense(Packet(Read10(110, 1)), 0x5, 0x63);
            PacketResult r = Packet(Read10(250, 1));
            AssertGood(r);
            Assert.That(r.Data[0], Is.EqualTo(TestDiscSectors.Pattern(7, 150, 16)), "block 250 is INDEX 01 of track 2, sector 150 of its file");
        }

        [Test]
        public void Read10_AfterAPregapCommand_ReadsTheNextFileFromItsStart()
        {
            UseDisc(DiscB());
            PacketResult r = Packet(Read10(350, 2));
            AssertGood(r);
            for (int b = 0; b < 2; b++)
            {
                Assert.That(r.Data[b * 2048], Is.EqualTo(TestDiscSectors.Pattern(5, b, 16)), "block " + (350 + b) + " is sector " + b + " of the second file");
                Assert.That(r.Data[(b * 2048) + 2047], Is.EqualTo(TestDiscSectors.Pattern(5, b, 16 + 2047)));
            }
        }

        [Test]
        public void Read10_Mode2Form1_ReturnsUserDataFromByte24()
        {
            UseDisc(DiscC());
            PacketResult r = Packet(Read10(1, 2));
            AssertGood(r);
            Assert.That(r.Data.Length, Is.EqualTo(4096));
            Assert.That(r.Data[0], Is.EqualTo(TestDiscSectors.Pattern(6, 1, 24)));
            Assert.That(r.Data[2048 + 100], Is.EqualTo(TestDiscSectors.Pattern(6, 2, 124)));
        }

        [Test]
        public void Read10_Mode2Form2_IllegalModeForTrack()
        {
            UseDisc(DiscC());
            PacketResult r = Packet(Read10(5, 2));
            Assert.That(r.Data.Length, Is.EqualTo(2048), "block 5 (Form 1) is sent");
            byte[] sense = AssertCheckConditionSense(r, 0x5, 0x64);
            Assert.That(sense[2] & 0x20, Is.EqualTo(0x20), "ILI set");
            Assert.That(SenseInfo(sense), Is.EqualTo(6u));
        }

        // ── READ CD (Table 99) ──────────────────────────────────────────────────

        [Test]
        public void ReadCd_CdDaSectorType_Returns2352Bytes()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0xBE, 0x04, 0, 0, 0x01, 0xC2, 0, 0, 2, 0x10, 0));
            AssertGood(r);
            byte[] expected = new byte[2 * 2352];
            Buffer.BlockCopy(TestDiscSectors.Audio(2, 150), 0, expected, 0, 2352);
            Buffer.BlockCopy(TestDiscSectors.Audio(2, 151), 0, expected, 2352, 2352);
            Assert.That(r.Data, Is.EqualTo(expected), "blocks 450 and 451 are sectors 150 and 151 of the audio file");
        }

        [Test]
        public void ReadCd_AudioPregap_IsAudio()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0xBE, 0x04, 0, 0, 0x01, 0x2C, 0, 0, 1, 0xF8, 0));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(TestDiscSectors.Audio(2, 0)), "block 300, INDEX 00 of track 2; every Table 99 row sends the 2352 audio bytes");
        }

        [Test]
        public void ReadCd_AnyType_DataThenAudio_StopsAtTheChange()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0xBE, 0, 0, 0, 0x01, 0x2B, 0, 0, 2, 0x10, 0));
            Assert.That(r.Data.Length, Is.EqualTo(2048), "block 299 is sent");
            AssertCheckConditionSense(r, 0x5, 0x63);
        }

        [Test]
        public void ReadCd_WholeSector_F8_OnRawMode1()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0xBE, 0x08, 0, 0, 0, 5, 0, 0, 1, 0xF8, 0));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(TestDiscSectors.Mode1(5, 1, 5)));
        }

        [TestCase((byte)0x30, 12, 2052, TestName = "ReadCd_RawMode1_HeaderAndUserData_2052Bytes")]
        [TestCase((byte)0xA0, 0, 16, TestName = "ReadCd_RawMode1_SyncAndHeader_16Bytes")]
        [TestCase((byte)0x18, 16, 2336, TestName = "ReadCd_RawMode1_UserDataAndEdc_2336Bytes")]
        [TestCase((byte)0xB0, 0, 2064, TestName = "ReadCd_RawMode1_SyncHeaderUserData_2064Bytes")]
        [TestCase((byte)0x70, 12, 2052, TestName = "ReadCd_RawMode1_AllHeadersAndUserData_IsRow30h")]
        public void ReadCd_RawMode1_SendsTheTable99Bytes(byte flags, int start, int count)
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0xBE, 0, 0, 0, 0, 7, 0, 0, 1, flags, 0));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(Slice(TestDiscSectors.Mode1(7, 1, 7), start, count)));
        }

        [TestCase((byte)0x28, TestName = "ReadCd_RawMode1_HeaderAndEdc_IsInvalidField")]
        [TestCase((byte)0x90, TestName = "ReadCd_RawMode1_SyncAndUserData_IsInvalidField")]
        [TestCase((byte)0x80, TestName = "ReadCd_RawMode1_SyncOnly_IsInvalidField")]
        public void ReadCd_RawMode1_IllegalRow_IsInvalidField(byte flags)
        {
            UseDisc(DiscA());
            AssertCheckCondition(Packet(Cdb(0xBE, 0, 0, 0, 0, 7, 0, 0, 1, flags, 0)), 0x5, 0x24, 0x00);
        }

        [Test]
        public void ReadCd_Form2UserData_Returns2328Bytes()
        {
            UseDisc(DiscC());
            PacketResult r = Packet(Cdb(0xBE, 0x14, 0, 0, 0, 6, 0, 0, 1, 0x10, 0));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(Slice(TestDiscSectors.Mode2(6, true, 6, 6), 24, 2328)), "user data and spare (Table 94: 2324 + 4)");
        }

        [Test]
        public void ReadCd_Form1Expected_StopsAtTheFirstForm2Block()
        {
            UseDisc(DiscC());
            PacketResult r = Packet(Cdb(0xBE, 0x10, 0, 0, 0, 5, 0, 0, 2, 0x10, 0));
            Assert.That(r.Data, Is.EqualTo(Slice(TestDiscSectors.Mode2(5, false, 6, 5), 24, 2048)), "block 5 is Form 1 and is sent");
            byte[] sense = AssertCheckConditionSense(r, 0x5, 0x64);
            Assert.That(SenseInfo(sense), Is.EqualTo(6u));
        }

        [Test]
        public void ReadCd_Mode1Expected_OnAudio_IllegalMode()
        {
            UseDisc(DiscA());
            AssertCheckCondition(Packet(Cdb(0xBE, 0x08, 0, 0, 0x01, 0xC2, 0, 0, 1, 0x10, 0)), 0x5, 0x64, 0x00);
        }

        [Test]
        public void ReadCd_AudioWithC2Flags_Adds294ZeroBytes()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0xBE, 0x04, 0, 0, 0x01, 0xC2, 0, 0, 1, 0x12, 0));
            AssertGood(r);
            Assert.That(r.Data.Length, Is.EqualTo(2352 + 294));
            Assert.That(Slice(r.Data, 0, 2352), Is.EqualTo(TestDiscSectors.Audio(2, 150)));
            Assert.That(Slice(r.Data, 2352, 294), Is.EqualTo(new byte[294]));
        }

        [Test]
        public void ReadCdMsf_AudioTrack_ReadsByAbsoluteTime()
        {
            UseDisc(DiscA());
            // 00:08:00 to 00:08:01: block 450, the first of track 2.
            PacketResult r = Packet(Cdb(0xB9, 0x04, 0, 0, 8, 0, 0, 8, 1, 0x10, 0));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(TestDiscSectors.Audio(2, 150)));
        }

        // ── READ HEADER, READ SUB-CHANNEL ───────────────────────────────────────

        [Test]
        public void ReadHeader_RawSector_GivesItsModeAndAddress()
        {
            UseDisc(DiscC());
            PacketResult msf = Packet(Cdb(0x44, 0x02, 0, 0, 0, 3, 0, 0, 8));
            AssertGood(msf);
            Assert.That(msf.Data, Is.EqualTo(new byte[] { 0x02, 0, 0, 0, 0, 0, 2, 3 }), "Mode 2, 00:02:03 from the sector header");
            PacketResult lba = Packet(Cdb(0x44, 0, 0, 0, 0, 3, 0, 0, 8));
            Assert.That(lba.Data, Is.EqualTo(new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 3 }));
        }

        [Test]
        public void ReadHeader_AudioBlock_IllegalMode()
        {
            UseDisc(DiscA());
            AssertCheckCondition(Packet(Cdb(0x44, 0, 0, 0, 0x01, 0xC2, 0, 0, 8)), 0x5, 0x64, 0x00);
        }

        [Test]
        public void ReadSubChannel_InAnAudioPregap_Index0AndNegativeRelativeAddress()
        {
            UseDisc(DiscA());
            Packet(Cdb(0xBE, 0x04, 0, 0, 0x01, 0x36, 0, 0, 1, 0x10, 0)); // block 310

            PacketResult lba = Packet(Cdb(0x42, 0, 0x40, 0x01, 0, 0, 0, 0, 16));
            AssertGood(lba);
            Assert.That(lba.Data, Is.EqualTo(new byte[] { 0, 0x00, 0, 12, 0x01, 0x10, 0x02, 0x00, 0, 0, 0x01, 0x36, 0xFF, 0xFF, 0xFF, 0x74 }),
                "audio track 2, index 0, absolute 310, relative -140");
            PacketResult msf = Packet(Cdb(0x42, 0x02, 0x40, 0x01, 0, 0, 0, 0, 16));
            Assert.That(Slice(msf.Data, 8, 8), Is.EqualTo(new byte[] { 0, 0, 6, 10, 0, 0, 1, 65 }),
                "absolute 00:06:10, relative 00:01:65 counting down to INDEX 01");
        }

        [Test]
        public void ReadSubChannel_InAnAudioTrack_Index1()
        {
            UseDisc(DiscA());
            Packet(Cdb(0xBE, 0x04, 0, 0, 0x01, 0xCC, 0, 0, 1, 0x10, 0)); // block 460
            PacketResult r = Packet(Cdb(0x42, 0, 0x40, 0x01, 0, 0, 0, 0, 16));
            AssertGood(r);
            Assert.That(Slice(r.Data, 5, 3), Is.EqualTo(new byte[] { 0x10, 0x02, 0x01 }));
            Assert.That(Slice(r.Data, 12, 4), Is.EqualTo(new byte[] { 0, 0, 0, 10 }));
        }

        [Test]
        public void ReadSubChannel_IsrcOfTrack3_IsNotValid_Track4IsInvalidField()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0x42, 0, 0x40, 0x03, 0, 0, 3, 0, 24));
            AssertGood(r);
            Assert.That(r.Data[5], Is.EqualTo((byte)0x30), "ADR 3 with the audio track's control 0");
            Assert.That(r.Data[8] & 0x80, Is.EqualTo(0), "TCVal clear");
            AssertCheckCondition(Packet(Cdb(0x42, 0, 0x40, 0x03, 0, 0, 4, 0, 24)), 0x5, 0x24, 0x00);
        }

        // ── MODE SENSE, SET CD SPEED ────────────────────────────────────────────

        [Test]
        public void ModeSense_MixedDisc_MediumType03h()
        {
            UseDisc(DiscA());
            PacketResult r = Packet(Cdb(0x5A, 0, 0x01, 0, 0, 0, 0, 0, 0xFF));
            Assert.That(r.Data[2], Is.EqualTo((byte)0x03), "120 mm CD-ROM data and audio combined (Table 59)");
        }

        [Test]
        public void SetCdSpeed_IsTaken_AndShownAsTheCurrentSpeed()
        {
            AssertGood(Packet(Cdb(0xBB, 0, 0x01, 0x60)));
            Assert.That(CurrentSpeed(), Is.EqualTo(352), "2X asked for, 2X current");
            AssertGood(Packet(Cdb(0xBB, 0, 0xFF, 0xFF)));
            Assert.That(CurrentSpeed(), Is.EqualTo(706), "FFFFh: the fastest the drive has");
        }

        [Test]
        public void SetCdSpeed_BelowOneX_IsInvalidField_AndLeavesTheSpeed()
        {
            AssertCheckCondition(Packet(Cdb(0xBB, 0, 0x00, 0xAF)), 0x5, 0x24, 0x00);
            Assert.That(CurrentSpeed(), Is.EqualTo(706));
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        private int CurrentSpeed()
        {
            PacketResult r = Packet(Cdb(0x5A, 0, 0x2A, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(r);
            return (r.Data[8 + 14] << 8) | r.Data[8 + 15];
        }

        // Swap the test disc for `disc` and clear the medium-change unit attention.
        private void UseDisc(ICdRomMedium disc)
        {
            Assert.That(_cd.EjectMedium(), Is.True);
            _cd.InsertMedium(disc);
            ClearUnitAttention();
        }

        // CHECK CONDITION with this sense key and ASC; returns the sense data.
        private byte[] AssertCheckConditionSense(PacketResult r, int key, byte asc)
        {
            Assert.That(r.Status & 0x01, Is.EqualTo(0x01), "CHK set");
            Assert.That(r.Error >> 4, Is.EqualTo(key), "sense key in Error bits 7-4");
            byte[] sense = RequestSense(18);
            Assert.That(sense[2] & 0x0F, Is.EqualTo(key), "sense key");
            Assert.That(sense[12], Is.EqualTo(asc), "additional sense code");
            return sense;
        }

        private static uint SenseInfo(byte[] sense)
        {
            Assert.That(sense[0] & 0x80, Is.EqualTo(0x80), "information field valid");
            return (uint)((sense[3] << 24) | (sense[4] << 16) | (sense[5] << 8) | sense[6]);
        }

        private static CueSheetCdRomMedium DiscA()
        {
            List<byte[]> data = new List<byte[]>();
            for (int s = 0; s < 300; s++)
            {
                data.Add(TestDiscSectors.Mode1((uint)s, 1, s));
            }
            List<byte[]> audio2 = new List<byte[]>();
            for (int s = 0; s < 300; s++)
            {
                audio2.Add(TestDiscSectors.Audio(2, s));
            }
            List<byte[]> audio3 = new List<byte[]>();
            for (int s = 0; s < 75; s++)
            {
                audio3.Add(TestDiscSectors.Audio(3, s));
            }
            return Disc(
                "FILE \"t1.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n" +
                "FILE \"t2.bin\" BINARY\n  TRACK 02 AUDIO\n    INDEX 00 00:00:00\n    INDEX 01 00:02:00\n" +
                "FILE \"t3.bin\" BINARY\n  TRACK 03 AUDIO\n    PREGAP 00:01:00\n    INDEX 01 00:00:00\n",
                "t1.bin", TestDiscSectors.Join(data), "t2.bin", TestDiscSectors.Join(audio2), "t3.bin", TestDiscSectors.Join(audio3));
        }

        private static CueSheetCdRomMedium DiscB()
        {
            List<byte[]> iso = new List<byte[]>();
            for (int s = 0; s < 200; s++)
            {
                iso.Add(TestDiscSectors.UserData(4, s));
            }
            List<byte[]> raw = new List<byte[]>();
            for (int s = 0; s < 100; s++)
            {
                raw.Add(TestDiscSectors.Mode1((uint)(350 + s), 5, s));
            }
            return Disc(
                "FILE \"a.iso\" BINARY\n  TRACK 01 MODE1/2048\n    INDEX 01 00:00:00\n" +
                "FILE \"b.bin\" BINARY\n  TRACK 02 MODE1/2352\n    PREGAP 00:02:00\n    INDEX 01 00:00:00\n",
                "a.iso", TestDiscSectors.Join(iso), "b.bin", TestDiscSectors.Join(raw));
        }

        private static CueSheetCdRomMedium DiscC()
        {
            List<byte[]> raw = new List<byte[]>();
            for (int s = 0; s < 10; s++)
            {
                raw.Add(TestDiscSectors.Mode2((uint)s, s >= 6, 6, s));
            }
            return Disc("FILE \"x.bin\" BINARY\n  TRACK 01 MODE2/2352\n    INDEX 01 00:00:00\n", "x.bin", TestDiscSectors.Join(raw));
        }

        // Disc D: track 1 AUDIO, blocks 0-99; track 2 MODE1/2352 whose file starts with a
        // 2-second pre-gap of real Mode 1 sectors (INDEX 00 at 00:00:00, INDEX 01 at 00:02:00):
        // pre-gap 100-249, start 250, lead-out 260.
        private static CueSheetCdRomMedium DiscD()
        {
            List<byte[]> audio = new List<byte[]>();
            for (int s = 0; s < 100; s++)
            {
                audio.Add(TestDiscSectors.Audio(2, s));
            }
            List<byte[]> data = new List<byte[]>();
            for (int s = 0; s < 160; s++)
            {
                data.Add(TestDiscSectors.Mode1((uint)(100 + s), 7, s));
            }
            return Disc(
                "FILE \"a.bin\" BINARY\n  TRACK 01 AUDIO\n    INDEX 01 00:00:00\n" +
                "FILE \"d.bin\" BINARY\n  TRACK 02 MODE1/2352\n    INDEX 00 00:00:00\n    INDEX 01 00:02:00\n",
                "a.bin", TestDiscSectors.Join(audio), "d.bin", TestDiscSectors.Join(data));
        }

        private static CueSheetCdRomMedium Disc(string cue, params object[] files)
        {
            Dictionary<string, byte[]> map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i += 2)
            {
                map[(string)files[i]] = (byte[])files[i + 1];
            }
            return new CueSheetCdRomMedium(CueSheet.Parse(cue), name => new MemoryStream(map[name], writable: false));
        }
    }
}
