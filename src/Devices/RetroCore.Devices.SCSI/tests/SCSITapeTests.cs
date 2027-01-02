//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using NUnit.Framework;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// Per-command coverage for <see cref="SCSITape"/> driven by the
    /// new <see cref="ISCSIStorageBackend"/> wiring instead of the
    /// legacy callback fields.
    /// </summary>
    /// <remarks>
    /// The original SCSITapeDeviceTests fixture lives in
    /// <c>Emulated.Tests\SCSI\SCSITapeDeviceTests.cs</c> and continues
    /// to exercise the legacy Emulated.HW port (callback-based mount
    /// chain + StorageManager). This fixture covers the NuGet port
    /// where mount status flows through ISCSIStorageBackend; the SCSI
    /// CDB dispatch surface is identical so per-command behaviour is
    /// preserved by construction.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    [Category("Tape")]
    public class SCSITapeTests
    {
        private SCSIBus _bus = null!;
        private SCSITape _tape = null!;
        private NullBackend _backend = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            SCSITapeRegistration.Register();
        }

        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();
            SCSIDeviceConfig config = SCSIDevicePresets.GenericTape;
            _tape = (SCSITape)SCSIDeviceFactory.Create(_bus, 4, 0, config);
            _tape.ControllerId = "scsi0";
            _tape.DeviceUnit = 4;
            _backend = new NullBackend();
            _backend.WireTo(_tape);
            _tape.DeviceStart();
        }

        // ----------------------------------------------------------
        // Factory dispatch
        // ----------------------------------------------------------

        [Test]
        public void Factory_DispatchesTapeType()
        {
            Assert.That(_tape, Is.InstanceOf<SCSITape>());
        }

        // ----------------------------------------------------------
        // Basic SCSI command dispatch — no tape loaded
        // ----------------------------------------------------------

        [Test]
        public void TestUnitReady_NoTape_ReportsCheckCondition()
        {
            SendCommand(0x00, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        [Test]
        public void RequestSense_NoTape_ReturnsGood()
        {
            SendCommand(0x03, 0, 0, 0, 18, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void Inquiry_ReturnsTapeDeviceType()
        {
            SendCommand(0x12, 0, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            // Byte 0: peripheral device type = SequentialAccess (0x01 = tape)
            Assert.That(cmd[0] & 0x1F, Is.EqualTo(0x01));
        }

        [Test]
        public void ReadBlockLimits_ReturnsGood()
        {
            // READ BLOCK LIMITS (0x05) — 6-byte CDB
            SendCommand(0x05, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        // ----------------------------------------------------------
        // StorageBackend wiring
        // ----------------------------------------------------------

        [Test]
        public void TryLoadFromStorage_BackendNotMounted_ReturnsFalse()
        {
            _backend.Mounted = false;
            bool loaded = _tape.TryLoadFromStorageManager();
            Assert.That(loaded, Is.False);
        }

        [Test]
        public void TryLoadFromStorage_NoStorageBackend_ReturnsFalse()
        {
            _tape.IsMountedCallback = null;
            _tape.DeviceInfoCallback = null;
            bool loaded = _tape.TryLoadFromStorageManager();
            Assert.That(loaded, Is.False);
        }

        [Test]
        public void TryLoadFromStorage_BackendNullDeviceInfo_ReturnsFalse()
        {
            _backend.Mounted = true;
            _backend.DeviceInfoResult = null;
            bool loaded = _tape.TryLoadFromStorageManager();
            Assert.That(loaded, Is.False);
        }

        // ----------------------------------------------------------
        // Helpers
        // ----------------------------------------------------------

        private void SendCommand(params byte[] cdb)
        {
            ByteStore cmd = CmdBuf();
            for (int i = 0; i < cdb.Length && i < 16; i++)
            {
                cmd[i] = cdb[i];
            }
            _tape.ExecuteCommand();
        }

        private SCSIStatus LastStatus() => TestHelpers.LastStatus(_tape);
        private ByteStore CmdBuf() => TestHelpers.CmdBuf(_tape);

        private sealed class NullBackend
        {
            public bool Mounted;
            public DeviceInfo? DeviceInfoResult;

            /// <summary>
            /// Wire this mock as the standard block-device callbacks on <paramref name="dev"/>.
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
                => new byte[length];

            public void BlockWrite(string controllerId, int deviceNum, long offset, byte[] data, int length) { }

            public bool IsMounted(string controllerId, int deviceNum) => Mounted;

            public DeviceInfo? DeviceInfo(string controllerId, int deviceNum) => DeviceInfoResult;
        }
    }
}
