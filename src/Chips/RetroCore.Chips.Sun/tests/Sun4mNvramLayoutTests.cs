//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Mostek;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Checks that the partitions of <see cref="Sun4mNvramLayout"/> can be walked from the first to the last,
    /// as a firmware does at its start: LoPAR, chapter "Non-Volatile Memory". OpenBIOS prints "nvram error
    /// detected, zapping pram" and writes its own default when they cannot.
    /// </summary>
    [TestFixture]
    public class Sun4mNvramLayoutTests
    {
        // The last whole block of 16 bytes in front of the IDPROM at 1FD8h ends here.
        private const int ArchNvramSize = 0x1FD0;
        private const byte NvSigSystem = 0x70;

        // LoPAR, "NVRAM Structure": the bytes of signature, length and name are added, "and add 1 back to the sum if a
        // carry resulted".
        private static int NvpartChecksum(byte[] data, int offset)
        {
            byte sum = 0;
            for (int i = 0; i < 16; i++)
            {
                if (i == 1) continue;
                byte before = sum;
                sum += data[offset + i];
                if (sum < before) sum++;
            }
            return sum;
        }

        private static int NvpartSize(byte[] data, int offset)
        {
            byte lenHi = data[offset + 2];
            byte lenLo = data[offset + 3];
            return ((lenLo | (lenHi << 8))) * 16;
        }

        [Test]
        public void Seed_ProducesBlob_ThatPassesOpenBiosNvconfWalk()
        {
            byte[] blob = new byte[8192];
            Sun4mNvramLayout.Seed(blob, machineId: 0x72);

            // Each length leads to the next header.
            int offset = 0;
            int end = ArchNvramSize;
            bool foundSystem = false;
            int safetyCount = 0;

            while (offset < end)
            {
                Assert.That(safetyCount++, Is.LessThan(256),
                    "partition walk did not terminate — infinite loop indicates malformed length");

                int computed = NvpartChecksum(blob, offset);
                int stored = blob[offset + 1];
                Assert.That(computed, Is.EqualTo(stored),
                    $"partition at +0x{offset:X4} has checksum mismatch (computed=0x{computed:X2}, stored=0x{stored:X2})");

                if (blob[offset + 0] == NvSigSystem)
                    foundSystem = true;

                int partSize = NvpartSize(blob, offset);
                Assert.That(partSize, Is.GreaterThan(0),
                    $"partition at +0x{offset:X4} has zero length, which is not allowed");
                Assert.That(partSize % 16, Is.EqualTo(0),
                    $"partition at +0x{offset:X4} length 0x{partSize:X} is not 16-byte aligned");

                offset += partSize;
            }

            Assert.That(offset, Is.EqualTo(end),
                $"the partitions end at 0x{offset:X4}, not at 0x{end:X4}");
            Assert.That(foundSystem, Is.True,
                "no partition with the settings (70h) found");
        }

        [Test]
        public void Seed_IdpromChecksum_IsValid()
        {
            byte[] blob = new byte[8192];
            Sun4mNvramLayout.Seed(blob, machineId: 0x72);

            // IDPROM at 0x1FD8, 16 bytes. Checksum is XOR of bytes 0..14, stored at byte 15.
            int idprom = 0x1FD8;
            byte expected = 0;
            for (int i = 0; i < 15; i++)
                expected ^= blob[idprom + i];

            Assert.That(blob[idprom + 15], Is.EqualTo(expected),
                "IDPROM checksum byte mismatch");
            Assert.That(blob[idprom + 0], Is.EqualTo((byte)0x01),
                "IDPROM type byte must be 0x01");
            Assert.That(blob[idprom + 1], Is.EqualTo((byte)0x72),
                "IDPROM machine_id must equal the seed value");
        }

        [Test]
        public void Seed_ThroughMk48t08_NvconfWalkAndIdpromAreReadableViaBusInterface()
        {
            // Seed the MK48T08 exactly the way Sun4mMachine does, then read
            // every byte OpenBIOS would consume — partition headers + IDPROM
            // — through the chip's IMemoryDevice.ReadByte path. This is the
            // surface OpenBIOS hits through the system bus; if the bytes
            // don't survive the chip's read path we'd see "zapping pram"
            // and a zero hostid even with a correctly-seeded blob.
            Mostek48T08 chip = new Mostek48T08(startAddress: 0x71200000);
            Sun4mNvramLayout.Seed(chip.NvramData, machineId: 0x80, macAddress: new byte[] { 0x08, 0x00, 0x20, 0x12, 0x34, 0x56 });

            // Walk partitions via the chip's bus ReadByte, with addresses
            // OpenBIOS would emit (base + offset).
            uint baseAddr = 0x71200000;

            byte readVia(uint off) => chip.ReadByte(baseAddr + off);

            // Walk all partitions via the chip.
            int offset = 0;
            int end = ArchNvramSize;
            bool foundSystem = false;
            while (offset < end)
            {
                byte[] header = new byte[16];
                for (int i = 0; i < header.Length; i++) header[i] = readVia((uint)(offset + i));
                int val = NvpartChecksum(header, 0);
                Assert.That(val, Is.EqualTo(readVia((uint)(offset + 1))),
                    $"chip-readback partition checksum mismatch at +0x{offset:X4}");
                if (readVia((uint)offset) == NvSigSystem) foundSystem = true;

                int lenHi = readVia((uint)(offset + 2));
                int lenLo = readVia((uint)(offset + 3));
                int partSize = ((lenLo | (lenHi << 8))) * 16;
                Assert.That(partSize, Is.GreaterThan(0), $"chip-readback partition size 0 at +0x{offset:X4}");
                offset += partSize;
            }
            Assert.That(offset, Is.EqualTo(end), "chip-readback partition walk did not land exactly at end");
            Assert.That(foundSystem, Is.True, "chip-readback found no SYSTEM partition");

            // IDPROM hostid bytes — what OpenBIOS exposes as /idprom and the
            // 'mb86904' init reads to print the hostid. If these are zero
            // here, the user's "UUID of only 000" symptom would be reproduced.
            Assert.That(readVia(0x1FD8 + 0), Is.EqualTo((byte)0x01), "IDPROM type byte via chip");
            Assert.That(readVia(0x1FD8 + 1), Is.EqualTo((byte)0x80), "IDPROM machine_id via chip");
            Assert.That(readVia(0x1FD8 + 2), Is.EqualTo((byte)0x08), "IDPROM MAC[0] via chip");
            Assert.That(readVia(0x1FD8 + 12), Is.EqualTo((byte)0x12), "IDPROM hostid[0] via chip");
            Assert.That(readVia(0x1FD8 + 13), Is.EqualTo((byte)0x34), "IDPROM hostid[1] via chip");
            Assert.That(readVia(0x1FD8 + 14), Is.EqualTo((byte)0x56), "IDPROM hostid[2] via chip");
        }

        [Test]
        public void Seed_EnvVars_AreWritten_AsNullTerminatedChrpStrings()
        {
            byte[] blob = new byte[8192];
            string[] env = new[] { "input-device=keyboard", "output-device=screen" };
            Sun4mNvramLayout.Seed(blob, machineId: 0x80, envVars: env);

            // The data starts behind the 16 bytes of the header. Each entry is a "name=value" string ended
            // by a 0, and one more 0 ends the list (LoPAR, "System (0x70)").
            int p = 0x10;
            System.Collections.Generic.List<string> got = new System.Collections.Generic.List<string>();
            while (blob[p] != 0)
            {
                int start = p;
                while (blob[p] != 0 && p < 0x1FD0) p++;
                got.Add(System.Text.Encoding.ASCII.GetString(blob, start, p - start));
                p++; // skip the NUL
            }

            Assert.That(got.Count, Is.EqualTo(2), "expected 2 env-var entries in NVRAM partition");
            Assert.That(got[0], Is.EqualTo("input-device=keyboard"));
            Assert.That(got[1], Is.EqualTo("output-device=screen"));

            // Validation: the partition still walks cleanly after we wrote
            // bytes into the data area.
            int computed = NvpartChecksum(blob, 0);
            Assert.That(computed, Is.EqualTo((int)blob[1]), "writing env-vars must not invalidate the partition header checksum");
        }

        [Test]
        public void Seed_LeavesClockRegistersUntouched()
        {
            byte[] blob = new byte[8192];
            // Sentinel pattern in the clock window.
            for (int i = 0x1FF8; i < 0x2000; i++) blob[i] = 0xAB;

            Sun4mNvramLayout.Seed(blob, machineId: 0x72);

            for (int i = 0x1FF8; i < 0x2000; i++)
                Assert.That(blob[i], Is.EqualTo((byte)0xAB),
                    $"Seed() must not touch clock register at +0x{i:X4}");
        }
    }
}
