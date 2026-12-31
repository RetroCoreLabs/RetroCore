//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Buses.SCSI;
using NUnit.Framework;
using Buffer = RetroCore.Buses.SCSI.Buffer;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// The Emulex MT-02 preset is <see cref="SCSIDeviceConfig.FixedBlockOnly"/>: a QIC-24
    /// drive with 512-byte physical blocks and no larger records. The Sun-3/60 PROM boots a
    /// tape with READ(6) <c>08 80 00 80 00 00</c> (Fixed bit clear, 32768) and must get the
    /// first 32768 bytes of the tape file, whichever record size the image was dumped with.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    [Category("Tape")]
    public class SCSITapeFixedBlockOnlyTests
    {
        private string _dir = string.Empty;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            SCSITapeRegistration.Register();
        }

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "mt02-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        /// <summary>Tape file 1 as 64 records of 512 bytes (how a QIC dump looks).</summary>
        [Test]
        public void Mt02_PromBootRead_From512ByteRecords_Returns32768BytesOfFile1()
        {
            byte[] file1 = Pattern(32768);
            string path = WriteCptp(_dir, file1, 512);
            AssertPromReadReturns(path, file1);
        }

        /// <summary>Tape file 1 as one 32768-byte record (how a 9-track style dump looks).</summary>
        [Test]
        public void Mt02_PromBootRead_FromOne32KRecord_Returns32768BytesOfFile1()
        {
            byte[] file1 = Pattern(32768);
            string path = WriteCptp(_dir, file1, 32768);
            AssertPromReadReturns(path, file1);
        }

        /// <summary>A byte count that is not whole blocks is an invalid CDB field on a fixed-block-only drive.</summary>
        [Test]
        public void Mt02_VariableReadOfPartBlock_IsRejected()
        {
            string path = WriteCptp(_dir, Pattern(1024), 512);
            SCSITape tape = NewMt02(path);
            Send(tape, 0x08, 0x00, 0x00, 0x01, 0x00, 0x00); // 256 bytes
            Assert.That(TestHelpers.LastStatus(tape), Is.EqualTo(SCSIStatus.SS_CHECK_CONDITION));
        }

        /// <summary>The block stream crosses record boundaries and stops at the filemark.</summary>
        [Test]
        public void TapeFile_ReadFixedBlock_SplitsBigRecords_AndStopsAtFilemark()
        {
            string path = WriteCptp(_dir, Pattern(1536), 1024); // records 1024 + 512, then a filemark
            using tape_file tf = new tape_file();
            Assert.That(tf.Load(path), Is.True);
            byte[] buf = new byte[512];
            byte[] expect = Pattern(1536);
            for (int b = 0; b < 3; b++)
            {
                var (st, n) = tf.read_fixed_block(buf, 512);
                Assert.That(st, Is.EqualTo(tape_status.OK), "block " + b);
                Assert.That(n, Is.EqualTo(512u));
                for (int i = 0; i < 512; i++) Assert.That(buf[i], Is.EqualTo(expect[b * 512 + i]), "block " + b + " byte " + i);
            }
            Assert.That(tf.read_fixed_block(buf, 512).status, Is.EqualTo(tape_status.FILEMARK));
        }

        /// <summary>A tape wound back in the middle of a big record starts at its first byte again.</summary>
        [Test]
        public void TapeFile_RewindInsideARecord_StartsAtTheFirstByte()
        {
            using tape_file tf = new tape_file();
            Assert.That(tf.Load(WriteCptp(_dir, Pattern(1536), 1536)), Is.True);
            byte[] buf = new byte[512];
            tf.read_fixed_block(buf, 512);
            Assert.That(tf.read_position().status, Is.EqualTo(tape_status.OK), "inside the first record");
            tf.rewind(false);
            Assert.That(tf.read_position().status, Is.EqualTo(tape_status.BOM), "wound back");
            tf.read_fixed_block(buf, 512);
            Assert.That(buf, Is.EqualTo(Pattern(512)));
        }

        private void AssertPromReadReturns(string path, byte[] file1)
        {
            SCSITape tape = NewMt02(path);
            // The Sun-3/60 v3.0.1 PROM's boot read: LUN bits 0x80, Fixed clear, 32768.
            Send(tape, 0x08, 0x80, 0x00, 0x80, 0x00, 0x00);
            for (int i = 0; i < file1.Length; i++)
            {
                byte b = tape.scsi_get_data(SBUF.TAPE_RW_BUF_ID, i);
                if (b != file1[i]) Assert.Fail("byte " + i + " is 0x" + b.ToString("X2") + ", tape has 0x" + file1[i].ToString("X2"));
            }
            Assert.That(TestHelpers.LastStatus(tape), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        private static SCSITape NewMt02(string path) => NewDrive(SCSIDevicePresets.EmulexMT02, path);

        /// <summary>A drive of the wanted kind with the tape in it.</summary>
        internal static SCSITape NewDrive(SCSIDeviceConfig kind, string path)
        {
            SCSIBus bus = new SCSIBus();
            SCSITape tape = (SCSITape)SCSIDeviceFactory.Create(bus, 4, 0, kind);
            tape.ControllerId = "scsi0";
            tape.DeviceUnit = 4;
            tape.IsMountedCallback = (c, u) => true;
            tape.DeviceInfoCallback = (c, u) => new RetroCore.Abstractions.Storage.DeviceInfo { FilePath = path, IsReadOnly = true };
            tape.DeviceStart();
            Assert.That(tape.TryLoadFromStorageManager(), Is.True, "CPTP image loads");
            return tape;
        }

        internal static void Send(SCSITape tape, params byte[] cdb)
        {
            Buffer cmd = TestHelpers.CmdBuf(tape);
            for (int i = 0; i < cdb.Length; i++) cmd[i] = cdb[i];
            tape.scsi_command();
        }

        internal static byte[] Pattern(int len)
        {
            byte[] b = new byte[len];
            for (int i = 0; i < len; i++) b[i] = (byte)((i * 7) ^ (i >> 9));
            return b;
        }

        /// <summary>Write <paramref name="data"/> as CPTP records of <paramref name="recordLen"/>, then a filemark and end of tape.</summary>
        internal static string WriteCptp(string folder, byte[] data, int recordLen)
        {
            string path = Path.Combine(folder, "tape.cptp");
            using (FileStream fs = File.Create(path))
            {
                for (int at = 0; at < data.Length; at += recordLen)
                {
                    int len = data.Length - at < recordLen ? data.Length - at : recordLen;
                    byte[] head = Encoding.ASCII.GetBytes("CPTP:BLK " + len.ToString("D6") + "\n");
                    fs.Write(head, 0, head.Length);
                    fs.Write(data, at, len);
                    fs.WriteByte((byte)'\n');
                }
                byte[] tail = Encoding.ASCII.GetBytes("CPTP:MRK\nCPTP:EOT\n");
                fs.Write(tail, 0, tail.Length);
            }
            return path;
        }
    }
}
