//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base.Storage;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Tests for the ported legacy storage model: <see cref="MachineStorageManager"/>
    /// keyed by <c>(controllerId, deviceNum)</c>, and the
    /// <see cref="MachineBase.AddController"/> callback wiring that hands a
    /// <see cref="DeviceControllerBase"/> (or <see cref="IStorageCallbackReceiver"/>)
    /// its block / character / info delegates. This is the keystone of the
    /// slot-free, controller-first storage design (see
    /// <c>src/docs/storage-port-gap-analysis.md</c> §7).
    /// </summary>
    [TestFixture]
    public class StorageManagerTests
    {
        /// <summary>A controller that exposes the protected callback helpers for testing.</summary>
        private sealed class TestDiskController : DeviceControllerBase
        {
            public byte[] DoReadBlock(int unit, long position, int count) => ReadBlock(unit, position, count);
            public void DoWriteBlock(int unit, long position, byte[] data) => WriteBlock(unit, position, data);
            public int DoReadCharacter(int unit, long position) => ReadCharacter(unit, position);
        }

        /// <summary>A non-DeviceControllerBase controller wired via the escape-hatch interface.</summary>
        private sealed class TestReceiver : IStorageCallbackReceiver
        {
            public int StorageSlotCount => 7;
            public bool Wired;
            public string? WiredId;
            public BlockReadDelegate? ReadBlock;
            public IsMountedDelegate? IsMounted;

            public void WireStorageCallbacks(
                string controllerId,
                BlockReadDelegate readBlock,
                BlockWriteDelegate writeBlock,
                IsMountedDelegate isMounted,
                DeviceInfoDelegate deviceInfo)
            {
                Wired = true;
                WiredId = controllerId;
                ReadBlock = readBlock;
                IsMounted = isMounted;
            }
        }

        private static MachineBaseTests.ToyMachine NewMachine()
        {
            MachineBaseTests.NullBus bus = new MachineBaseTests.NullBus();
            MachineBaseTests.CountingCpu cpu = new MachineBaseTests.CountingCpu(bus);
            return new MachineBaseTests.ToyMachine(bus, cpu);
        }

        private static byte[] Pattern(int length)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++) data[i] = (byte)(i & 0xFF);
            return data;
        }

        [Test]
        public void MountFromData_ReadBlock_RoundTrips()
        {
            var m = NewMachine();
            byte[] image = Pattern(1024);

            Assert.That(m.StorageManager.MountFromData("scsi0", 3, "mem://disk.img", image, readOnly: true), Is.True);
            Assert.That(m.StorageManager.IsMounted("scsi0", 3), Is.True);

            byte[] block = m.StorageManager.ReadBlock("scsi0", 3, position: 512, count: 256);
            Assert.That(block.Length, Is.EqualTo(256));
            Assert.That(block[0], Is.EqualTo((byte)(512 & 0xFF)));
            Assert.That(block[255], Is.EqualTo((byte)((512 + 255) & 0xFF)));
        }

        [Test]
        public void WriteBlock_ReadBack_AndRaisesBlockActivity()
        {
            var m = NewMachine();
            m.StorageManager.MountFromData("scsi0", 0, "mem://rw.img", Pattern(2048), readOnly: false);

            bool sawWrite = false;
            m.StorageManager.BlockActivity += (controllerId, deviceNum, isWrite) =>
            {
                if (controllerId == "scsi0" && deviceNum == 0 && isWrite) sawWrite = true;
            };

            byte[] payload = { 0xDE, 0xAD, 0xBE, 0xEF };
            m.StorageManager.WriteBlock("scsi0", 0, position: 100, data: payload);
            Assert.That(sawWrite, Is.True, "WriteBlock must raise BlockActivity(isWrite:true)");

            byte[] readBack = m.StorageManager.ReadBlock("scsi0", 0, position: 100, count: 4);
            Assert.That(readBack, Is.EqualTo(payload));
        }

        [Test]
        public void Unmount_ClearsMountState()
        {
            var m = NewMachine();
            m.StorageManager.MountFromData("floppy0", 1, "mem://d.img", Pattern(512), readOnly: true);
            Assert.That(m.StorageManager.IsMounted("floppy0", 1), Is.True);

            Assert.That(m.StorageManager.Unmount("floppy0", 1), Is.True);
            Assert.That(m.StorageManager.IsMounted("floppy0", 1), Is.False);
            Assert.That(m.StorageManager.Unmount("floppy0", 1), Is.False, "second unmount is a no-op");
        }

        [Test]
        public void GetDeviceInfo_ReportsSize_Path_ReadOnly()
        {
            var m = NewMachine();
            m.StorageManager.MountFromData("scsi0", 6, "mem://cd.iso", Pattern(4096), readOnly: true);

            DeviceInfo? info = m.StorageManager.GetDeviceInfo("scsi0", 6);
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Size, Is.EqualTo(4096));
            Assert.That(info.FilePath, Is.EqualTo("mem://cd.iso"));
            Assert.That(info.IsReadOnly, Is.True);
            Assert.That(m.StorageManager.GetDeviceInfo("scsi0", 5), Is.Null, "unmounted unit → null info");
        }

        [Test]
        public void HeterogeneousUnits_OnOneBus_AreIndependent()
        {
            // The crux of the redesign: one controller id, different media on
            // different units — exactly the legacy SCSI bus shape.
            var m = NewMachine();
            m.StorageManager.MountFromData("scsi0", 0, "mem://hd.img", Pattern(8192), readOnly: false); // disk
            m.StorageManager.MountFromData("scsi0", 6, "mem://cd.iso", Pattern(2048), readOnly: true);  // cd-rom

            Assert.That(m.StorageManager.GetDeviceInfo("scsi0", 0)!.IsReadOnly, Is.False);
            Assert.That(m.StorageManager.GetDeviceInfo("scsi0", 6)!.IsReadOnly, Is.True);
            Assert.That(m.StorageManager.GetDeviceInfo("scsi0", 0)!.Size, Is.EqualTo(8192));
            Assert.That(m.StorageManager.GetDeviceInfo("scsi0", 6)!.Size, Is.EqualTo(2048));
        }

        [Test]
        public void AddController_DeviceControllerBase_WiresBlockCallbacks()
        {
            var m = NewMachine();
            TestDiskController ctrl = new TestDiskController();

            Assert.That(m.AddController("scsi0", ctrl), Is.True);
            Assert.That(ctrl.ControllerId, Is.EqualTo("scsi0"), "AddController must stamp the ControllerId");
            Assert.That(ctrl.BlockReadCallback, Is.Not.Null);
            Assert.That(ctrl.BlockWriteCallback, Is.Not.Null);
            Assert.That(ctrl.CharacterReadCallback, Is.Not.Null);
            Assert.That(ctrl.DeviceInfoCallback, Is.Not.Null);
            Assert.That(ctrl.IsMountedCallback, Is.Not.Null);

            // The controller reads through the wired callback against media the
            // manager owns under the same controller id.
            m.StorageManager.MountFromData("scsi0", 2, "mem://x.img", Pattern(1024), readOnly: false);
            byte[] block = ctrl.DoReadBlock(2, position: 0, count: 16);
            Assert.That(block[1], Is.EqualTo((byte)1));

            ctrl.DoWriteBlock(2, position: 0, data: new byte[] { 0x55 });
            Assert.That(ctrl.DoReadBlock(2, position: 0, count: 1)[0], Is.EqualTo((byte)0x55));
            Assert.That(ctrl.DoReadCharacter(2, position: 3), Is.EqualTo(3));
        }

        [Test]
        public void AddController_StorageCallbackReceiver_GetsWired()
        {
            var m = NewMachine();
            TestReceiver receiver = new TestReceiver();

            Assert.That(m.AddController("scsi0", receiver), Is.True);
            Assert.That(receiver.Wired, Is.True, "IStorageCallbackReceiver must be wired by AddController");
            Assert.That(receiver.WiredId, Is.EqualTo("scsi0"));
            Assert.That(receiver.ReadBlock, Is.Not.Null);

            m.StorageManager.MountFromData("scsi0", 0, "mem://y.img", Pattern(64), readOnly: true);
            Assert.That(receiver.IsMounted!("scsi0", 0), Is.True);
            Assert.That(receiver.ReadBlock!("scsi0", 0, 10, 2)[0], Is.EqualTo((byte)10));
        }

        [Test]
        public void FileSystemBackend_Mount_ReadsRealFile()
        {
            var m = NewMachine();
            string path = Path.Combine(Path.GetTempPath(), $"retrocore_storage_{Guid.NewGuid():N}.img");
            try
            {
                File.WriteAllBytes(path, Pattern(1536));

                Assert.That(m.StorageManager.Mount("hdd0", 0, path, readOnly: true), Is.True);
                byte[] block = m.StorageManager.ReadBlock("hdd0", 0, position: 768, count: 32);
                Assert.That(block[0], Is.EqualTo((byte)(768 & 0xFF)));
                Assert.That(m.StorageManager.GetDeviceInfo("hdd0", 0)!.Size, Is.EqualTo(1536));
            }
            finally
            {
                m.StorageManager.Unmount("hdd0", 0);
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void MountSnapshot_WritesReadBack_TheFileIsUnchanged()
        {
            // Three whole pages and a short last one; writes across a page boundary and into the
            // short page.
            var m = NewMachine();
            int size = 3 * SnapshotStorageHandle.PageSize + 100;
            byte[] original = Pattern(size);
            string path = Path.Combine(Path.GetTempPath(), $"retrocore_snapshot_{Guid.NewGuid():N}.img");
            try
            {
                File.WriteAllBytes(path, original);
                Assert.That(m.StorageManager.MountSnapshot("hdd0", 0, path), Is.True);
                Assert.That(m.StorageManager.GetDeviceInfo("hdd0", 0)!.IsReadOnly, Is.False);

                byte[] across = new byte[12];
                for (int i = 0; i < across.Length; i++) across[i] = 0xEE;
                m.StorageManager.WriteBlock("hdd0", 0, SnapshotStorageHandle.PageSize - 6, across);
                m.StorageManager.WriteBlock("hdd0", 0, size - 3, new byte[] { 1, 2, 3 });

                byte[] all = m.StorageManager.ReadBlock("hdd0", 0, 0, size);
                byte[] expected = (byte[])original.Clone();
                for (int i = 0; i < across.Length; i++) expected[SnapshotStorageHandle.PageSize - 6 + i] = 0xEE;
                expected[size - 3] = 1;
                expected[size - 2] = 2;
                expected[size - 1] = 3;
                Assert.That(all, Is.EqualTo(expected), "the guest sees its writes, and the bytes around them");
                Assert.That(m.StorageManager.ReadByte("hdd0", 0, SnapshotStorageHandle.PageSize), Is.EqualTo(0xEE));
                Assert.That(m.StorageManager.ReadByte("hdd0", 0, 10), Is.EqualTo(10), "an unwritten page reads from the file");
            }
            finally
            {
                m.StorageManager.Unmount("hdd0", 0);
            }
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original), "the file was never written");
            File.Delete(path);
        }

        [Test]
        public void MountSnapshot_Unmount_DropsTheWrites_AndReleasesTheFile()
        {
            var m = NewMachine();
            string path = Path.Combine(Path.GetTempPath(), $"retrocore_snapshot_{Guid.NewGuid():N}.img");
            File.WriteAllBytes(path, Pattern(1024));
            Assert.That(m.StorageManager.MountSnapshot("hdd0", 0, path), Is.True);
            m.StorageManager.WriteBlock("hdd0", 0, 0, new byte[] { 0xAA });
            Assert.That(m.StorageManager.Unmount("hdd0", 0), Is.True);

            Assert.That(m.StorageManager.MountSnapshot("hdd0", 0, path), Is.True);
            Assert.That(m.StorageManager.ReadByte("hdd0", 0, 0), Is.EqualTo(0), "a fresh snapshot starts from the file");
            Assert.That(m.StorageManager.Unmount("hdd0", 0), Is.True);

            // On Windows an open file cannot be deleted: this throws if unmount left it open.
            File.Delete(path);
            Assert.That(File.Exists(path), Is.False);
        }
    }
}
