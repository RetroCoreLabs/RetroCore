//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Reflection;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using NUnit.Framework;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// Direct WRITE_6 / WRITE_10 byte-accumulation tests. The existing
    /// <see cref="SCSIConfigurableHDDTests"/> Write6/Write10 tests only verify that the command returns
    /// <c>SCSIStatus.Good</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// They DO NOT push any data through <c>TakeReceivedByte</c> and they DO NOT verify the backend
    /// receives the bytes at the expected LBA offset.
    /// </para>
    /// <para>
    /// This fixture exists because SunOS 4.1.1 boot corrupts the working disk image (fsck "UNKNOWN FILE
    /// TYPE I=27456"). The bus-level DMA path was already proven byte-perfect; the next layer up is the
    /// SCSI target's <c>TakeReceivedByte</c> accumulator + <c>WriteBlock</c> call. If multi-sector writes
    /// land at wrong LBAs or partial sectors get flushed, fsck finds the corruption.
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class SCSIConfigurableHDDWriteDataTests
    {
        private const int SectorSize = 512;
        private const int TotalSectors = 256;

        private SCSIBus _bus = null!;
        private SCSIConfigurableHDD _hdd = null!;
        private InMemoryBackend _backend = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp() => SCSIConfigurableHDDRegistration.Register();

        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();
            SCSIDeviceConfig cfg = new()
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 8,
                Heads = 8,
                SectorsPerTrack = 4,
                SectorBytes = (ushort)SectorSize,
                Vendor = "TESTCORP",
                Product = "TestHDD",
                Revision = "1.00",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                RotationRateRPM = 7200,
                ByteTransferNs = 100,
                SeekTimeMs = 0
            };
            _backend = new InMemoryBackend(TotalSectors * SectorSize);
            _backend.Mounted = true;
            _hdd = (SCSIConfigurableHDD)SCSIDeviceFactory.Create(_bus, 0, 0, cfg);
            _hdd.ControllerId = "scsi0";
            _hdd.DeviceUnit = 0;
            _backend.WireTo(_hdd);
            _hdd.DeviceStart();
        }

        // ── Single-sector WRITE_6 ─────────────────────────────────────────

        [Test]
        public void Write6_OneSector_AtLba0_LandsBytesInBackend()
        {
            // CDB: 0x0A (WRITE_6), LBA bytes [1..3] = 0, count [4] = 1
            SendCommand(0x0A, 0, 0, 0, 1, 0);

            // Push 512 bytes via TakeReceivedByte the same way the SCSI bus
            // would deliver them during DATA OUT phase.
            for (int i = 0; i < SectorSize; i++)
            {
                _hdd.TakeReceivedByte(TargetStore.DiskData, i, (byte)(0xA0 + (i & 0x0F)));
            }

            // Backend at offset 0 should now have the pattern.
            byte[] expected = new byte[SectorSize];
            for (int i = 0; i < SectorSize; i++) expected[i] = (byte)(0xA0 + (i & 0x0F));

            byte[] got = _backend.ReadRaw(0, SectorSize);
            Assert.That(got, Is.EqualTo(expected),
                "Backend at LBA 0 must contain the bytes pushed via scsi_put_data.");
            Assert.That(_backend.LastWriteOffset, Is.EqualTo(0L),
                "WriteBlock should have written at offset LBA*SectorSize = 0.");
            Assert.That(_backend.LastWriteLength, Is.EqualTo(SectorSize));
        }

        // ── WRITE_6 at non-zero LBA ──────────────────────────────────────

        [Test]
        public void Write6_OneSector_AtLba5_LandsAtCorrectOffset()
        {
            const int Lba = 5;
            SendCommand(0x0A, 0, 0, (byte)Lba, 1, 0);

            for (int i = 0; i < SectorSize; i++)
            {
                _hdd.TakeReceivedByte(TargetStore.DiskData, i, (byte)(0xB0 + (i & 0x0F)));
            }

            byte[] got = _backend.ReadRaw(Lba * (long)SectorSize, SectorSize);
            for (int i = 0; i < SectorSize; i++)
            {
                Assert.That(got[i], Is.EqualTo((byte)(0xB0 + (i & 0x0F))),
                    $"Byte {i} at LBA {Lba} mismatch");
            }
            Assert.That(_backend.LastWriteOffset, Is.EqualTo((long)Lba * SectorSize));
        }

        // ── Multi-sector WRITE_6 ─────────────────────────────────────────

        /// <summary>
        /// Critical regression candidate: SunOS multi-sector writes during
        /// fsck cleanup / utmp updates. If sectors past the first land at
        /// the wrong offset, this catches it.
        /// </summary>
        [Test]
        public void Write6_MultiSector_AtLba10_ThreeSectors_LandAtCorrectOffsets()
        {
            const int Lba = 10;
            const int Blocks = 3;
            SendCommand(0x0A, 0, 0, (byte)Lba, (byte)Blocks, 0);

            int totalBytes = Blocks * SectorSize;
            for (int i = 0; i < totalBytes; i++)
            {
                // Pattern encodes (sector_within_command, byte_offset_within_sector)
                int secIdx = i / SectorSize;
                int byteOff = i % SectorSize;
                byte val = (byte)((secIdx << 6) | (byteOff & 0x3F));
                _hdd.TakeReceivedByte(TargetStore.DiskData, i, val);
            }

            // Verify each sector landed in the right place.
            for (int s = 0; s < Blocks; s++)
            {
                byte[] sec = _backend.ReadRaw((Lba + s) * (long)SectorSize, SectorSize);
                for (int i = 0; i < SectorSize; i++)
                {
                    byte expected = (byte)((s << 6) | (i & 0x3F));
                    Assert.That(sec[i], Is.EqualTo(expected),
                        $"Sector {s} (LBA {Lba + s}) byte {i}: expected 0x{expected:X2}, got 0x{sec[i]:X2}");
                }
            }
            // Last write should be the LAST sector of the command.
            Assert.That(_backend.LastWriteOffset, Is.EqualTo((long)(Lba + Blocks - 1) * SectorSize),
                "Last WriteBlock offset must be the final sector's offset.");
        }

        // ── WRITE_10 multi-sector ────────────────────────────────────────

        [Test]
        public void Write10_MultiSector_AtLba100_LandAtCorrectOffsets()
        {
            const int Lba = 100;
            const int Blocks = 4;
            // CDB: 0x2A (WRITE_10), LBA [2..5] = 4-byte BE, count [7..8] = 2-byte BE
            SendCommand(0x2A,
                0,
                0, 0, 0, (byte)Lba,
                0,
                0, (byte)Blocks,
                0);

            int totalBytes = Blocks * SectorSize;
            for (int i = 0; i < totalBytes; i++)
            {
                int secIdx = i / SectorSize;
                int byteOff = i % SectorSize;
                byte val = (byte)((secIdx << 6) | (byteOff & 0x3F));
                _hdd.TakeReceivedByte(TargetStore.DiskData, i, val);
            }

            for (int s = 0; s < Blocks; s++)
            {
                byte[] sec = _backend.ReadRaw((Lba + s) * (long)SectorSize, SectorSize);
                for (int i = 0; i < SectorSize; i++)
                {
                    byte expected = (byte)((s << 6) | (i & 0x3F));
                    Assert.That(sec[i], Is.EqualTo(expected),
                        $"WRITE_10 sector {s} (LBA {Lba + s}) byte {i}");
                }
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────

        private void SendCommand(params byte[] cdb)
        {
            ByteStore cmd = (ByteStore)typeof(SCSIFullDevice)
                .GetField(nameof(SCSIFullDevice.MainStore), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(_hdd)!;
            for (int i = 0; i < cdb.Length && i < 16; i++) cmd[i] = cdb[i];
            _hdd.ExecuteCommand();
        }

        // ── In-memory backend ────────────────────────────────────────────

        private sealed class InMemoryBackend
        {
            private readonly byte[] _store;
            public bool Mounted;
            public long LastWriteOffset;
            public int LastWriteLength;

            public InMemoryBackend(int size) { _store = new byte[size]; }

            /// <summary>
            /// Wire this in-memory mock as the standard block-device callbacks on <paramref name="dev"/>.
            /// </summary>
            /// <param name="dev">
            /// The drive that is to read and write this medium.
            /// </param>
            public void WireTo(SCSIFullDevice dev)
            {
                dev.BlockReadCallback = BlockRead;
                dev.BlockWriteCallback = (c, u, o, d) => BlockWrite(c, u, o, d, d.Length);
                dev.IsMountedCallback = IsMounted;
                dev.DeviceInfoCallback = DeviceInfo;
            }

            public byte[] BlockRead(string controllerId, int deviceNum, long offset, int length)
            {
                byte[] buf = new byte[length];
                System.Array.Copy(_store, (int)offset, buf, 0, length);
                return buf;
            }

            public void BlockWrite(string controllerId, int deviceNum, long offset, byte[] data, int length)
            {
                LastWriteOffset = offset;
                LastWriteLength = length;
                System.Array.Copy(data, 0, _store, (int)offset, length);
            }

            public bool IsMounted(string controllerId, int deviceNum) => Mounted;

            public DeviceInfo? DeviceInfo(string controllerId, int deviceNum) => null;

            public byte[] ReadRaw(long offset, int length)
            {
                byte[] buf = new byte[length];
                System.Array.Copy(_store, (int)offset, buf, 0, length);
                return buf;
            }
        }
    }
}
