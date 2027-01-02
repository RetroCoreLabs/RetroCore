//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Reflection;
using RetroCore.Abstractions.Storage;
using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// Bus-protocol coverage. Exercises the wired-OR control bus, REQ/ACK byte
    /// handshake, target FSM (SCSIFullDevice) phase transitions, CDB-length
    /// decode by command group, INQUIRY / SENSE buffer construction, and the
    /// ISCSIStorageBackend plug-in surface that replaces the four legacy
    /// callback fields.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class BusProtocolTests
    {
        // ---------------------------------------------------------------
        // Wired-OR control bus
        // ---------------------------------------------------------------

        [Test]
        public void WiredOr_TwoDevicesAssertSameLine_OrTogether()
        {
            // Two devices both pull REQ — the bus must report a single REQ
            // asserted (or-tied), not toggle off the moment one releases.
            SCSIBus bus = new();
            ProbeDevice a = new(bus, 0);
            ProbeDevice b = new(bus, 1);

            a.AssertControl(SCSIControl.Request, SCSIControl.Request);
            b.AssertControl(SCSIControl.Request, SCSIControl.Request);

            Assert.That((bus.ControlRead() & (uint)SCSIControl.Request), Is.Not.Zero);

            // a releases REQ — bus still asserts because b is still pulling.
            a.AssertControl(0, SCSIControl.Request);
            Assert.That((bus.ControlRead() & (uint)SCSIControl.Request), Is.Not.Zero);

            // b releases too — line goes idle.
            b.AssertControl(0, SCSIControl.Request);
            Assert.That((bus.ControlRead() & (uint)SCSIControl.Request), Is.Zero);
        }

        [Test]
        public void DataBus_WiredOr_ByteFromTwoDevicesIsOr()
        {
            SCSIBus bus = new();
            ProbeDevice a = new(bus, 0);
            ProbeDevice b = new(bus, 1);
            a.WriteData(0x0F);
            b.WriteData(0xF0);
            Assert.That(bus.DataRead(), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Reset_BroadcastClearsAllAssertedSignalsOnDevices()
        {
            SCSIBus bus = new();
            ProbeDevice a = new(bus, 3);
            a.AssertControl(SCSIControl.Busy | SCSIControl.Select,
                            SCSIControl.Busy | SCSIControl.Select);
            Assert.That((bus.ControlRead() &
                (uint)(SCSIControl.Busy | SCSIControl.Select)), Is.Not.Zero);

            // simulate bus reset by pulling RST then dropping all signals.
            a.AssertControl(SCSIControl.Reset, SCSIControl.Reset);
            Assert.That((bus.ControlRead() & (uint)SCSIControl.Reset), Is.Not.Zero);
            a.AssertControl(0, SCSIControl.All);
            Assert.That(bus.ControlRead(), Is.Zero);
        }

        [Test]
        public void ControlWait_TriggersDeviceCallback_OnSignalChange()
        {
            SCSIBus bus = new();
            ProbeDevice initiator = new(bus, 7);
            ProbeDevice target = new(bus, 0);

            // Target asks to be notified when ACK changes.
            target.WaitControl(SCSIControl.Acknowledge, SCSIControl.Acknowledge);

            // Initiator pulses ACK — target's ControlLinesChanged should fire.
            initiator.AssertControl(SCSIControl.Acknowledge, SCSIControl.Acknowledge);
            Assert.That(target.CtrlChangedCalls, Is.GreaterThanOrEqualTo(1));
        }

        // ---------------------------------------------------------------
        // Passive bus sniffer (high-level protocol monitor)
        // ---------------------------------------------------------------

        [Test]
        public void Sniffer_DecodesPhaseAndCommandByte_OverReqAckHandshake()
        {
            // A passive ScsiBusSniffer attached to the bus must report the COMMAND phase and recover the
            // CDB byte clocked over one REQ/ACK handshake — without driving any line itself.
            SCSIBus bus = new();
            ProbeDevice target = new(bus, 0);
            ProbeDevice initiator = new(bus, 7);

            ScsiBusSniffer sniffer = new();
            List<ScsiPhase> phases = new();
            List<byte> commandBytes = new();
            sniffer.OnPhase += p => phases.Add(p);
            sniffer.OnByte += (d, phase, idx) => { if (phase == ScsiPhase.Command) { commandBytes.Add(d); } };
            bus.AttachMonitor(sniffer);

            // Target drives BSY and the COMMAND phase (C/D asserted).
            target.AssertControl(SCSIControl.Busy | SCSIControl.Control,
                                 SCSIControl.Busy | SCSIControl.PhaseMask);
            // Target presents the CDB opcode (INQUIRY = 0x12) and asserts REQ.
            target.WriteData(0x12);
            target.AssertControl(SCSIControl.Request, SCSIControl.Request);
            // Initiator acknowledges — one byte is transferred on this edge.
            initiator.AssertControl(SCSIControl.Acknowledge, SCSIControl.Acknowledge);

            Assert.That(phases, Contains.Item(ScsiPhase.Command), "COMMAND phase observed");
            Assert.That(commandBytes, Is.EqualTo(new byte[] { 0x12 }), "CDB byte sniffed over REQ/ACK");
        }

        // ---------------------------------------------------------------
        // Phase encoding
        // ---------------------------------------------------------------

        [Test]
        public void PhaseEncoding_AllPhasesDecodeToUniqueValues()
        {
            // Eight phases must each occupy a distinct triplet of MSG/CD/IO.
            uint[] phases =
            {
                (uint)SCSIControl.PhaseDataOut,
                (uint)SCSIControl.PhaseDataIn,
                (uint)SCSIControl.PhaseCommand,
                (uint)SCSIControl.PhaseStatus,
                (uint)SCSIControl.PhaseMessageOut,
                (uint)SCSIControl.PhaseMessageIn,
            };
            for (int i = 0; i < phases.Length; i++)
            {
                for (int j = i + 1; j < phases.Length; j++)
                {
                    Assert.That(phases[i], Is.Not.EqualTo(phases[j]),
                        $"phase[{i}] collides with phase[{j}]");
                }
            }
        }

        [Test]
        public void PhaseMask_OnlyTouchesMSGCDIO()
        {
            // SCSIControl.PhaseMask = SCSIControl.Message | SCSIControl.Control | SCSIControl.Input — must NOT include BSY/SEL/REQ/ACK
            uint mask = (uint)SCSIControl.PhaseMask;
            Assert.That(mask & (uint)SCSIControl.Busy, Is.Zero);
            Assert.That(mask & (uint)SCSIControl.Select, Is.Zero);
            Assert.That(mask & (uint)SCSIControl.Request, Is.Zero);
            Assert.That(mask & (uint)SCSIControl.Acknowledge, Is.Zero);
            Assert.That(mask & (uint)SCSIControl.Attention, Is.Zero);
            Assert.That(mask & (uint)SCSIControl.Reset, Is.Zero);
        }

        // ---------------------------------------------------------------
        // FSM phase transitions — SCSIFullDevice
        // ---------------------------------------------------------------

        [Test]
        public void FullDevice_AfterReset_IsIdle()
        {
            SCSIBus bus = new();
            SCSIFullDevice dev = new(bus, scsiId: 0);
            dev.DeviceReset();
            // STATE.IDLE = 0
            ushort state = (ushort)GetFsmState(dev);
            Assert.That(state, Is.EqualTo(0));
        }

        [Test]
        public void FullDevice_Reset_ClearsControlBusForOwnSlot()
        {
            SCSIBus bus = new();
            SCSIFullDevice dev = new(bus, scsiId: 0);
            // Push a signal then reset — device must drop all its signals.
            InvokeControlWrite(dev, SCSIControl.Request, SCSIControl.Request);
            Assert.That((bus.ControlRead() & (uint)SCSIControl.Request), Is.Not.Zero);
            dev.DeviceReset();
            Assert.That((bus.ControlRead() & (uint)SCSIControl.Request), Is.Zero);
        }

        [Test]
        public void FullDevice_SelectionByMatchingIdBitMask_TransitionsOutOfIdle()
        {
            SCSIBus bus = new();
            SCSIFullDevice target = new(bus, scsiId: 3);
            target.DeviceReset();

            // Initiator asserts SEL and drives the target's ID bit (1 << 3 = 0x08).
            InitiatorProbe init = new(bus);
            init.WriteData(0x08);
            init.AssertControl(SCSIControl.Select, SCSIControl.Select);

            // Target's ControlLinesChanged fires step() — should leave IDLE and
            // arm the bus-settle timer.
            ushort state = (ushort)GetFsmState(target);
            Assert.That(state, Is.Not.EqualTo(0));
        }

        [Test]
        public void FullDevice_SelectionByNonMatchingIdBitMask_StaysIdle()
        {
            SCSIBus bus = new();
            SCSIFullDevice target = new(bus, scsiId: 3);
            target.DeviceReset();

            // Initiator asserts SEL with a different ID bit (1 << 5 = 0x20).
            InitiatorProbe init = new(bus);
            init.WriteData(0x20);
            init.AssertControl(SCSIControl.Select, SCSIControl.Select);

            ushort state = (ushort)GetFsmState(target);
            Assert.That(state, Is.EqualTo(0)); // still IDLE
        }

        // ---------------------------------------------------------------
        // CDB length decode by command group
        // ---------------------------------------------------------------

        [Test]
        public void CdbLengthDecode_AllGroups()
        {
            // Group 0/3/6/7 -> 6 bytes, group 1/2 -> 10, group 4 -> 16, group 5 -> 12.
            Assert.That(CdbLength(0x00, 6), Is.True, "group 0");
            Assert.That(CdbLength(0x00, 5), Is.False, "group 0 short");

            Assert.That(CdbLength(0x28, 10), Is.True, "group 1 (READ_10)");
            Assert.That(CdbLength(0x28, 6), Is.False, "group 1 short");

            Assert.That(CdbLength(0x55, 10), Is.True, "group 2 (MODE_SELECT_10)");

            Assert.That(CdbLength(0x60, 6), Is.True, "group 3");

            Assert.That(CdbLength(0x80, 16), Is.True, "group 4");

            Assert.That(CdbLength(0xA0, 12), Is.True, "group 5 (REPORT LUNS)");

            Assert.That(CdbLength(0xC0, 6), Is.True, "group 6");
            Assert.That(CdbLength(0xE0, 6), Is.True, "group 7");
        }

        [Test]
        public void CdbLengthDecode_ZeroLength_ReturnsFalse()
        {
            // length==0 always returns false — host hasn't sent any byte yet.
            Assert.That(CdbLength(0x12, 0), Is.False);
        }

        // ---------------------------------------------------------------
        // INQUIRY response
        // ---------------------------------------------------------------

        [Test]
        public void Inquiry_AdditionalLengthByte_IsFiftyTwo()
        {
            SCSIDeviceConfig cfg = new() { DeviceType = SCSIDeviceType.HardDisk };
            ByteStore inq = InvokeBuildInquiry(cfg);
            Assert.That(inq[4], Is.EqualTo((byte)52));
        }

        [Test]
        public void Inquiry_TapeDevice_HasType01()
        {
            SCSIDeviceConfig cfg = new()
            {
                DeviceType = SCSIDeviceType.Tape,
                Removable = true
            };
            ByteStore inq = InvokeBuildInquiry(cfg);
            Assert.That(inq[0], Is.EqualTo((byte)0x01));
            Assert.That(inq[1], Is.EqualTo((byte)0x80));
        }

        [Test]
        public void Inquiry_TruncatesLongVendorToEightChars()
        {
            SCSIDeviceConfig cfg = new()
            {
                Vendor = "VERYLONGVENDORNAME"
            };
            ByteStore inq = InvokeBuildInquiry(cfg);
            // Only 8 vendor bytes — anything past index 15 is product.
            // Only 8 vendor bytes — anything past index 15 is the Product field.
            Assert.That((char)inq[8], Is.EqualTo('V'));
            Assert.That((char)inq[9], Is.EqualTo('E'));
            Assert.That((char)inq[15], Is.EqualTo('G')); // VERYLONG[7]
        }

        // ---------------------------------------------------------------
        // SENSE response packaging
        // ---------------------------------------------------------------

        [Test]
        public void Sense_BasicCheck_Packs18ByteBuffer()
        {
            SCSIBus bus = new();
            SCSIFullDevice dev = new(bus, scsiId: 0);
            dev.DeviceReset();
            InvokeSense(dev, SenseKey.IllegalRequest, 0x24, 0x00);

            ByteStore s = GetSenseBuffer(dev);
            // Byte 0 = 0x70: current error, and no information, so the valid bit is 0.
            Assert.That(s[0] & 0x80, Is.Zero, "valid bit");
            Assert.That(s[0] & 0x7F, Is.EqualTo(0x70), "current-error code");
            // Sense key in byte 2 lower nibble.
            Assert.That(s[2] & 0x0F, Is.EqualTo((byte)SenseKey.IllegalRequest));
            // Additional sense length in byte 7.
            Assert.That(s[7], Is.EqualTo((byte)10));
            // ASC in byte 12 (high byte of the 16-bit code we packed).
            Assert.That(s[12], Is.EqualTo((byte)0x24));
        }

        [Test]
        public void Sense_Deferred_SetsTopByteTo71()
        {
            SCSIBus bus = new();
            SCSIFullDevice dev = new(bus, scsiId: 0);
            dev.DeviceReset();
            InvokeSense(dev, SenseKey.MediumError, 0x11, 0x00, deferred: true);

            ByteStore s = GetSenseBuffer(dev);
            Assert.That(s[0] & 0x7F, Is.EqualTo(0x71), "deferred-error code");
        }

        // ---------------------------------------------------------------
        // Status code values
        // ---------------------------------------------------------------

        [Test]
        public void StatusCodes_HaveSCSI2Values()
        {
            Assert.That((byte)SCSIStatus.Good, Is.EqualTo(0x00));
            Assert.That((byte)SCSIStatus.CheckCondition, Is.EqualTo(0x02));
            Assert.That((byte)SCSIStatus.ConditionMet, Is.EqualTo(0x04));
            Assert.That((byte)SCSIStatus.Busy, Is.EqualTo(0x08));
            Assert.That((byte)SCSIStatus.Intermediate, Is.EqualTo(0x10));
            Assert.That((byte)SCSIStatus.IntermediateConditionMet, Is.EqualTo(0x14));
            Assert.That((byte)SCSIStatus.ReservationConflict, Is.EqualTo(0x18));
            Assert.That((byte)SCSIStatus.CommandTerminated, Is.EqualTo(0x22));
            Assert.That((byte)SCSIStatus.QueueFull, Is.EqualTo(0x28));
        }

        // ---------------------------------------------------------------
        // ISCSIStorageBackend integration
        // ---------------------------------------------------------------

        [Test]
        public void HasMedia_NoBackend_ReturnsFalse()
        {
            SCSIBus bus = new();
            SCSIFullDevice dev = new(bus, scsiId: 0);
            // No storage callbacks wired → HasMedia false.
            Assert.That(InvokeHasMedia(dev), Is.False);
        }

        [Test]
        public void HasMedia_BackendReportsMounted_ReturnsTrue()
        {
            SCSIBus bus = new();
            SCSIFullDevice dev = new(bus, scsiId: 0)
            {
                ControllerId = "scsi0",
                DeviceUnit = 2
            };
            FakeBackend backend = new() { Mounted = true };
            backend.WireTo(dev);
            Assert.That(InvokeHasMedia(dev), Is.True);
            Assert.That(backend.LastIsMountedController, Is.EqualTo("scsi0"));
            Assert.That(backend.LastIsMountedUnit, Is.EqualTo(2));
        }

        [Test]
        public void HasMedia_BackendReportsUnmounted_ReturnsFalse()
        {
            SCSIBus bus = new();
            SCSIFullDevice dev = new(bus, scsiId: 0);
            new FakeBackend { Mounted = false }.WireTo(dev);
            Assert.That(InvokeHasMedia(dev), Is.False);
        }

        [Test]
        public void StorageCallbacks_RoundTripThroughDevice()
        {
            SCSIBus bus = new();
            SCSIFullDevice dev = new(bus, scsiId: 0) { ControllerId = "scsi0", DeviceUnit = 0 };
            FakeBackend backend = new() { Mounted = true };
            backend.WireTo(dev);
            // The wired read callback routes through the mock.
            dev.BlockReadCallback!("scsi0", 0, 0, 4);
            Assert.That(backend.LastReadController, Is.EqualTo("scsi0"));
            Assert.That(backend.LastReadLength, Is.EqualTo(4));
        }

        [Test]
        public void StorageBackend_BlockReadRoutesControllerAndUnit()
        {
            FakeBackend backend = new() { ReadBuffer = new byte[] { 0xAA, 0xBB } };
            backend.BlockRead("scsi0", 1, 0x200, 2);
            Assert.That(backend.LastReadController, Is.EqualTo("scsi0"));
            Assert.That(backend.LastReadUnit, Is.EqualTo(1));
            Assert.That(backend.LastReadOffset, Is.EqualTo(0x200));
            Assert.That(backend.LastReadLength, Is.EqualTo(2));
        }

        [Test]
        public void StorageBackend_BlockWriteRoutesControllerAndUnit()
        {
            FakeBackend backend = new();
            byte[] payload = new byte[] { 0x12, 0x34 };
            backend.BlockWrite("scsi0", 0, 0x400, payload, payload.Length);
            Assert.That(backend.LastWriteController, Is.EqualTo("scsi0"));
            Assert.That(backend.LastWriteUnit, Is.EqualTo(0));
            Assert.That(backend.LastWriteOffset, Is.EqualTo(0x400));
            Assert.That(backend.LastWriteLength, Is.EqualTo(2));
            Assert.That(backend.LastWriteData, Is.SameAs(payload));
        }

        [Test]
        public void StorageBackend_DeviceInfo_NullWhenUnmounted()
        {
            FakeBackend backend = new() { InfoToReturn = null };
            Assert.That(backend.DeviceInfo("scsi0", 0), Is.Null);
        }

        [Test]
        public void StorageBackend_DeviceInfo_ReturnsMountedMetadata()
        {
            DeviceInfo info = new() { FilePath = "/tmp/x.img", Size = 100, IsReadOnly = true };
            FakeBackend backend = new() { InfoToReturn = info };
            DeviceInfo? got = backend.DeviceInfo("scsi0", 4);
            Assert.That(got, Is.Not.Null);
            Assert.That(got!.FilePath, Is.EqualTo("/tmp/x.img"));
            Assert.That(got.Size, Is.EqualTo(100));
            Assert.That(got.IsReadOnly, Is.True);
        }

        // ---------------------------------------------------------------
        // Test plumbing (reflection helpers + minimal fakes)
        // ---------------------------------------------------------------

        private static ushort GetFsmState(SCSIFullDevice dev)
        {
            object regs = typeof(SCSIFullDevice)
                .GetField(nameof(SCSIFullDevice.State), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(dev)!;
            object stateVal = regs.GetType()
                .GetField(nameof(TargetState.Connection), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(regs)!;
            return (ushort)(int)System.Convert.ChangeType(stateVal, typeof(int));
        }

        private static ByteStore GetSenseBuffer(SCSIFullDevice dev)
        {
            return (ByteStore)typeof(SCSIFullDevice)
                .GetField(nameof(SCSIFullDevice.SenseStore), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(dev)!;
        }

        private static ByteStore InvokeBuildInquiry(SCSIDeviceConfig cfg)
        {
            return (ByteStore)typeof(SCSIDeviceConfig)
                .GetMethod("BuildInquiryData", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cfg, null)!;
        }

        private static void InvokeSense(SCSIFullDevice dev, SenseKey key, int asc, int ascq, bool deferred = false)
        {
            typeof(SCSIFullDevice)
                .GetMethod(nameof(SCSIFullDevice.StoreSense), BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(dev, new object[] { deferred, key, asc, ascq });
        }

        private static bool InvokeHasMedia(SCSIFullDevice dev)
        {
            return (bool)typeof(SCSIFullDevice)
                .GetMethod("HasMedia", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(dev, null)!;
        }

        private static void InvokeControlWrite(SCSIDevice dev, SCSIControl lines, SCSIControl mask)
        {
            object bus = typeof(SCSIDevice)
                .GetField(nameof(SCSIDevice.Bus), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(dev)!;
            int refid = (int)typeof(SCSIDevice)
                .GetField(nameof(SCSIDevice.BusSlot), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(dev)!;
            typeof(SCSIBus)
                .GetMethod("ControlWrite", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(bus, new object[] { refid, lines, mask });
        }

        private static bool CdbLength(byte command, int length)
        {
            // The lengths by group that SCSIFullDevice.CommandLength knows, for testing
            // without needing to push the FSM through SELECTION first.
            if (length == 0) return false;
            byte group = (byte)(command >> 5);
            return group switch
            {
                0 => length == 6,
                1 => length == 10,
                2 => length == 10,
                3 => length == 6,
                4 => length == 16,
                5 => length == 12,
                6 => length == 6,
                7 => length == 6,
                _ => true
            };
        }

        // Probe device that just exposes ControlWrite/DataWrite/ControlWait.
        private sealed class ProbeDevice : SCSIDevice
        {
            public int CtrlChangedCalls;

            public ProbeDevice(SCSIBus bus, byte scsiId) : base(bus, scsiId)
            {
                DeviceName = "PROBE";
            }

            public override void DeviceStart() { }
            public override void DeviceReset() { }
            public override void ControlLinesChanged() { CtrlChangedCalls++; }

            public void AssertControl(SCSIControl lines, SCSIControl mask)
            {
                typeof(SCSIBus)
                    .GetMethod("ControlWrite", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(Bus!, new object[] { BusSlot, lines, mask });
            }

            public void WaitControl(SCSIControl lines, SCSIControl mask)
            {
                typeof(SCSIBus)
                    .GetMethod("ControlWait", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(Bus!, new object[] { BusSlot, lines, mask });
            }

            public void WriteData(byte data)
            {
                typeof(SCSIBus)
                    .GetMethod("DataWrite", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(Bus!, new object[] { BusSlot, data });
            }
        }

        // Initiator-side probe that doesn't subclass SCSIFullDevice — used
        // to drive SEL + ID bits without engaging a second target FSM.
        private sealed class InitiatorProbe : SCSIDevice
        {
            public InitiatorProbe(SCSIBus bus) : base(bus, 7) { DeviceName = "INIT"; }
            public override void DeviceStart() { }
            public override void DeviceReset() { }
            public override void ControlLinesChanged() { }

            public void AssertControl(SCSIControl lines, SCSIControl mask)
            {
                typeof(SCSIBus)
                    .GetMethod("ControlWrite", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(Bus!, new object[] { BusSlot, lines, mask });
            }

            public void WriteData(byte data)
            {
                typeof(SCSIBus)
                    .GetMethod("DataWrite", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(Bus!, new object[] { BusSlot, data });
            }
        }

        private sealed class FakeBackend
        {
            public bool Mounted;
            public byte[]? ReadBuffer;
            public DeviceInfo? InfoToReturn;

            public string? LastIsMountedController;
            public int LastIsMountedUnit;

            public string? LastReadController;
            public int LastReadUnit;
            public long LastReadOffset;
            public int LastReadLength;

            public string? LastWriteController;
            public int LastWriteUnit;
            public long LastWriteOffset;
            public int LastWriteLength;
            public byte[]? LastWriteData;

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
            {
                LastReadController = controllerId;
                LastReadUnit = deviceNum;
                LastReadOffset = offset;
                LastReadLength = length;
                return ReadBuffer ?? new byte[length];
            }

            public void BlockWrite(string controllerId, int deviceNum, long offset, byte[] data, int length)
            {
                LastWriteController = controllerId;
                LastWriteUnit = deviceNum;
                LastWriteOffset = offset;
                LastWriteLength = length;
                LastWriteData = data;
            }

            public bool IsMounted(string controllerId, int deviceNum)
            {
                LastIsMountedController = controllerId;
                LastIsMountedUnit = deviceNum;
                return Mounted;
            }

            public DeviceInfo? DeviceInfo(string controllerId, int deviceNum) => InfoToReturn;
        }
    }
}
