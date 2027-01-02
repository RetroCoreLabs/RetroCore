//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Buses.SCSI;
using RetroCore.Devices.SCSI;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The SCSI bus trace with real traffic: an NCR 5380, driven by programmed I/O as a driver
    /// does it (arbitrate, select, hand over the command, take the data, status and message),
    /// reads block 1 of a real SCSI disk. The bus's own trace, the one the bus.* commands use,
    /// holds the six command bytes, the 512 data bytes of the block, the status and the message.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public sealed class NCR5380ScsiTraceTests
    {
        private const int ClockSpeed = 40_000_000;
        private const byte OwnId = 7;
        private const byte TargetId = 0;

        // 5380 registers and bits (NCR 5380 data sheet).
        private const byte RegData = 0;           // read: current data; write: output data
        private const byte RegIcr = 1;
        private const byte RegMode = 2;
        private const byte RegTcr = 3;
        private const byte RegCsbs = 4;
        private const byte IcrAssertData = 0x01;
        private const byte IcrAssertSel = 0x04;
        private const byte IcrAssertBsy = 0x08;
        private const byte IcrAssertAck = 0x10;
        private const byte IcrAip = 0x40;
        private const byte ModeArbitrate = 0x01;
        private const byte CsbsSel = 0x02;
        private const byte CsbsIo = 0x04;
        private const byte CsbsCd = 0x08;
        private const byte CsbsMsg = 0x10;
        private const byte CsbsReq = 0x20;
        private const byte CsbsBsy = 0x40;

        private SCSIBus _bus = null!;
        private NCR5380SCSI _chip = null!;
        private byte[] _disk = null!;

        // What WaitFor waits for: true when the chip or the bus has come to that state.
        private delegate bool BusCondition();

        [SetUp]
        public void SetUp()
        {
            SCSIConfigurableHDDRegistration.Register();
            _bus = new SCSIBus { ZeroWaits = true };
            _chip = new NCR5380SCSI(_bus, OwnId, ClockSpeed);
            SCSIDeviceConfig cfg = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Cylinders = 4,
                Heads = 2,
                SectorsPerTrack = 2,
                SectorBytes = 512,
                Vendor = "HCL",
                Product = "TraceTest",
                Revision = "1.00",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                RotationRateRPM = 3600,
                ByteTransferNs = 100,
                SeekTimeMs = 0,
                UnitAttention = false,
            };
            SCSIConfigurableHDD hdd = (SCSIConfigurableHDD)SCSIDeviceFactory.Create(_bus, TargetId, ClockSpeed, cfg);
            hdd.ControllerId = "scsi0";
            hdd.DeviceUnit = 0;
            _disk = new byte[4 * 2 * 2 * 512];
            for (int i = 0; i < 512; i++)
            {
                _disk[512 + i] = (byte)(i * 3 + 1);   // block 1
            }
            hdd.BlockReadCallback = (c, u, offset, length) =>
            {
                byte[] buf = new byte[length];
                Array.Copy(_disk, (int)offset, buf, 0, length);
                return buf;
            };
            hdd.BlockWriteCallback = (c, u, o, d) => { };
            hdd.IsMountedCallback = (c, u) => true;
            hdd.DeviceInfoCallback = (c, u) => new DeviceInfo { FilePath = ":memory:", Size = _disk.Length, IsReadOnly = false };
            hdd.DeviceStart();
            _chip.DeviceStart();
            _chip.DeviceReset();
        }

        /// <summary>
        /// READ(6) of block 1, traced with a filter for bytes only: the trace holds the six command bytes
        /// in the COMMAND phase, the 512 bytes of block 1 in DATA IN, and the status and message bytes, in
        /// that order.
        /// </summary>
        /// <remarks>
        /// With every kind on, the control edges come too, among them the selection with both ids on the
        /// data lines (81h). Built and off, the trace is not on the bus.
        /// </remarks>
        [Test]
        public void ARealRead6_IsRecordedByteByByte()
        {
            ScsiBusActivitySource trace = (ScsiBusActivitySource)_bus.GetBusTrace("SCSI", null);
            Assert.That(trace.IsHooked, Is.False, "off: not on the bus");
            Assert.That(trace.TrySetFilter("kind:data", out string error), Is.True, error);
            trace.SetTracing(true);

            List<byte> data = new List<byte>();
            byte[] cdb = { 0x08, 0x00, 0x00, 0x01, 0x01, 0x00 };   // READ(6), block 1, one block
            RunCommand(cdb, data, out byte status, out byte message);

            BusTraceRecorder r = trace.Recorder;
            List<string> lines = new List<string>();
            for (int i = 0; i < r.Count; i++)
            {
                lines.Add(trace.DescribeRecord(r.Get(i)));
            }
            TestContext.Out.WriteLine("[scsi trace] " + r.Count + " records; first: " + string.Join(" | ", lines.GetRange(0, Math.Min(8, lines.Count))));

            Assert.That(status, Is.EqualTo(0), "GOOD status");
            Assert.That(data.Count, Is.EqualTo(512), "the initiator got the block");
            Assert.That(r.Count, Is.EqualTo(6 + 512 + 2), "command, data, status, message");
            for (int i = 0; i < 6; i++)
            {
                Assert.That(lines[i], Is.EqualTo("COMMAND byte " + cdb[i].ToString("X2") + "h" + (i == 0 ? " (READ(6))" : string.Empty) + ", target 0"));
            }
            for (int i = 0; i < 512; i++)
            {
                BusTraceRecord record = r.Get(6 + i);
                Assert.That(record.Address, Is.EqualTo(1u), "DATA IN");
                Assert.That(record.Value, Is.EqualTo((uint)_disk[512 + i]), "byte " + i);
            }
            Assert.That(lines[518], Is.EqualTo("STATUS byte 00h (GOOD), target 0"));
            Assert.That(lines[519], Is.EqualTo("MESSAGE IN byte " + message.ToString("X2") + "h (COMMAND COMPLETE), target 0"));
        }

        /// <summary>
        /// The command block in words: when the COMMAND phase ends the trace holds one command
        /// record, read as the operation, the logical unit, the block address and the length
        /// (SCSI-2 X3T9.2/375R revision 10L, table 122 READ(6): byte 1 bits 7-5 the logical unit,
        /// bits 4-0 and bytes 2-3 the 21-bit block address, byte 4 the transfer length), with the
        /// raw bytes after it. It comes after the six command bytes and before the data.
        /// </summary>
        [Test]
        public void ARealRead6_IsReadAsACommandBlockInWords()
        {
            ScsiBusActivitySource trace = (ScsiBusActivitySource)_bus.GetBusTrace("SCSI", null);
            Assert.That(trace.TrySetFilter("kind:command", out string error), Is.True, error);
            trace.SetTracing(true);
            RunCommand(new byte[] { 0x08, 0x00, 0x00, 0x02, 0x03, 0x00 }, new List<byte>(), out _, out _);
            trace.SetTracing(false);

            BusTraceRecorder r = trace.Recorder;
            Assert.That(r.Count, Is.EqualTo(1), "one command record");
            Assert.That(trace.DescribeRecord(r.Get(0)), Is.EqualTo(
                "COMMAND block READ(6), target 0: logical unit 0, block 2, 3 blocks [08 00 00 02 03 00]"));
        }

        /// <summary>
        /// With bytes and blocks both kept, the command record comes after the six command bytes
        /// of its COMMAND phase.
        /// </summary>
        [Test]
        public void TheCommandRecord_FollowsItsBytes()
        {
            ScsiBusActivitySource trace = (ScsiBusActivitySource)_bus.GetBusTrace("SCSI", null);
            Assert.That(trace.TrySetFilter("kind:data,command phase:command", out string error), Is.True, error);
            trace.SetTracing(true);
            RunCommand(new byte[] { 0x08, 0x00, 0x00, 0x01, 0x01, 0x00 }, new List<byte>(), out _, out _);
            trace.SetTracing(false);
            Assert.That(trace.Recorder.Count, Is.EqualTo(7), "six bytes, then the block");
            Assert.That(trace.Recorder.Get(6).Kind, Is.EqualTo(BusActivityKind.Command));
        }

        /// <summary>
        /// Two commands in a row to one disk, as every driver sends them: after the first ends
        /// (the target lets BSY go, the bus is free) the second arbitration and selection are
        /// answered and the second block is read. The trace of every edge is printed.
        /// </summary>
        [Test]
        public void TwoCommandsInARow_AreBothAnswered()
        {
            ScsiBusActivitySource trace = (ScsiBusActivitySource)_bus.GetBusTrace("SCSI", null);
            Assert.That(trace.TrySetFilter("kind:control", out string error), Is.True, error);
            trace.SetTracing(true);
            List<byte> first = new List<byte>();
            List<byte> second = new List<byte>();
            try
            {
                RunCommand(new byte[] { 0x08, 0x00, 0x00, 0x01, 0x01, 0x00 }, first, out byte status1, out _);
                Assert.That(status1, Is.EqualTo(0), "first: GOOD");
                RunCommand(new byte[] { 0x08, 0x00, 0x00, 0x01, 0x01, 0x00 }, second, out byte status2, out _);
                Assert.That(status2, Is.EqualTo(0), "second: GOOD");
                Assert.That(second, Is.EqualTo(first), "the same block twice");
            }
            finally
            {
                trace.SetTracing(false);
                BusTraceRecorder r = trace.Recorder;
                for (int i = 0; i < r.Count; i++)
                {
                    TestContext.Out.WriteLine("[edge " + i + "] " + trace.DescribeRecord(r.Get(i)));
                }
            }
        }

        /// <summary>
        /// A target: filter keeps only what happens while the named device is selected: the
        /// target here is id 0, so target:0 keeps every byte of the command.
        /// A word that is not an id is refused.
        /// </summary>
        [Test]
        public void TargetFilter_KeepsOnlyTheSelectedDevice()
        {
            ScsiBusActivitySource trace = (ScsiBusActivitySource)_bus.GetBusTrace("SCSI", null);
            Assert.That(trace.TrySetFilter("kind:data target:9", out string bad), Is.False);
            Assert.That(bad, Does.Contain("not a SCSI id"));
            Assert.That(trace.TrySetFilter("kind:data target:0", out string error), Is.True, error);
            trace.SetTracing(true);
            RunCommand(new byte[] { 0x08, 0x00, 0x00, 0x01, 0x01, 0x00 }, new List<byte>(), out _, out _);
            trace.SetTracing(false);
            Assert.That(trace.Recorder.Count, Is.EqualTo(6 + 512 + 2), "target 0: the whole command");
        }

        /// <summary>
        /// The fields the bus hands out give the right numbers for a recorded event: a filter for what is shown,
        /// over everything recorded of one READ(6) of a 512-byte block from id 0, lets through the bytes of each phase.
        /// </summary>
        /// <param name="filter">The filter.</param>
        /// <param name="expected">How many events it lets through.</param>
        [TestCase("kind:data", 6 + 512 + 2)]
        [TestCase("kind:data phase:command", 6)]
        [TestCase("kind:data phase:2", 6)]
        [TestCase("kind:data phase:data-in", 512)]
        [TestCase("kind:data phase:status,msg-in", 2)]
        [TestCase("kind:data who:0", 6 + 512 + 2)]
        [TestCase("kind:data target:3", 0)]
        [TestCase("kind:data phase:command value:08", 1)]
        [TestCase("kind:command", 1)]
        [TestCase("kind:command target:0", 1)]
        [TestCase("kind:data,command -phase:data-in", 6 + 2 + 1)]
        public void TheFieldsPickTheEventsForWhatIsShown(string filter, int expected)
        {
            ScsiBusActivitySource trace = (ScsiBusActivitySource)_bus.GetBusTrace("SCSI", null);
            trace.SetTracing(true);
            RunCommand(new byte[] { 0x08, 0x00, 0x00, 0x01, 0x01, 0x00 }, new List<byte>(), out _, out _);
            trace.SetTracing(false);

            Assert.That(BusRecordFilter.TryCompile(filter, trace, trace.DescribeRecord, out BusRecordFilter? shown, out string error), Is.True, error);
            int count = 0;
            for (int i = 0; i < trace.Recorder.Count; i++)
            {
                if (shown!.Shows(trace.Recorder.Get(i))) count++;
            }
            Assert.That(count, Is.EqualTo(expected));
        }

        /// <summary>
        /// A term with a minus sign takes those events away from what is recorded, and a keeping term on a field the
        /// bus's own test does not know (value:) limits it too.
        /// </summary>
        /// <param name="filter">The recording filter.</param>
        /// <param name="expected">How many events one READ(6) of a 512-byte block leaves.</param>
        [TestCase("kind:data -phase:data-in", 6 + 2)]
        [TestCase("kind:data -phase:data-in,command", 2)]
        [TestCase("kind:data -value:00-FF", 0)]
        [TestCase("kind:data phase:command value:08", 1)]
        public void ATermWithMinus_TakesThoseEventsAwayFromWhatIsRecorded(string filter, int expected)
        {
            ScsiBusActivitySource trace = (ScsiBusActivitySource)_bus.GetBusTrace("SCSI", null);
            Assert.That(trace.TrySetFilter(filter, out string error), Is.True, error);
            trace.SetTracing(true);
            RunCommand(new byte[] { 0x08, 0x00, 0x00, 0x01, 0x01, 0x00 }, new List<byte>(), out _, out _);
            trace.SetTracing(false);
            Assert.That(trace.Recorder.Count, Is.EqualTo(expected));
        }

        /// <summary>
        /// A target: filter naming a device that is never selected keeps nothing.
        /// </summary>
        [Test]
        public void TargetFilter_ForADeviceNeverSelected_KeepsNothing()
        {
            ScsiBusActivitySource trace = (ScsiBusActivitySource)_bus.GetBusTrace("SCSI", null);
            Assert.That(trace.TrySetFilter("target:3", out string error), Is.True, error);
            trace.SetTracing(true);
            RunCommand(new byte[] { 0x08, 0x00, 0x00, 0x01, 0x01, 0x00 }, new List<byte>(), out byte status, out _);
            trace.SetTracing(false);
            Assert.That(status, Is.EqualTo(0), "the command ran");
            Assert.That(trace.Recorder.Count, Is.EqualTo(0), "target 3 was never selected");
        }

        /// <summary>
        /// With every kind on, the trace also holds the control edges, among them SEL raised with
        /// both ids on the data lines; off again, it leaves the bus.
        /// </summary>
        [Test]
        public void ControlEdgesShowTheSelection()
        {
            ScsiBusActivitySource trace = (ScsiBusActivitySource)_bus.GetBusTrace("SCSI", null);
            trace.SetTracing(true);
            RunCommand(new byte[] { 0x08, 0x00, 0x00, 0x01, 0x01, 0x00 }, new List<byte>(), out _, out _);
            trace.SetTracing(false);

            BusTraceRecorder r = trace.Recorder;
            int controls = 0;
            bool selection = false;
            for (int i = 0; i < r.Count; i++)
            {
                BusTraceRecord record = r.Get(i);
                if (record.Kind != BusActivityKind.Control) continue;
                controls++;
                if ((record.Value & (uint)RetroCore.Buses.SCSI.SCSIControl.Select) != 0 && (record.Member & 0xFF) == 0x81) selection = true;
            }
            Assert.That(controls, Is.GreaterThan(520), "at least one REQ/ACK edge per byte");
            Assert.That(selection, Is.True, "SEL with ids 7 and 0 (81h) on the data lines");
            Assert.That(trace.IsHooked, Is.False, "off: not on the bus");
        }

        // Clocks the chip and the bus until the condition holds; fails the test when it never does.
        private void WaitFor(BusCondition condition, string what)
        {
            for (int i = 0; i < 200_000; i++)
            {
                if (condition()) return;
                _chip.Clock(default(RetroCore.Abstractions.Scheduling.SchedulerTick));
                _bus.Clock();
            }
            Assert.Fail("Timed out waiting for " + what + ".");
        }

        // One command by programmed I/O, as a 5380 driver does it.
        private void RunCommand(byte[] cdb, List<byte> data, out byte status, out byte message)
        {
            status = 0xFF;
            message = 0xFF;

            // Arbitrate.
            _chip.WriteRegister(RegData, (byte)(1 << OwnId));
            _chip.WriteRegister(RegMode, ModeArbitrate);
            WaitFor(() => (_chip.ReadRegister(RegIcr) & IcrAip) != 0, "arbitration");
            _chip.WriteRegister(RegIcr, (byte)(IcrAssertBsy | IcrAssertSel));
            _chip.WriteRegister(RegMode, 0);

            // The Target Command Register back to no phase. The last command left it at MESSAGE
            // IN, and as initiator the 5380 drives the data lines only while the bus phase matches
            // it (NCR 5380 data sheet SP-1051, port 1 bit 0 ASSERT DATA BUS); in selection the
            // phase lines are all false, so without this the target's id never reaches the bus
            // and a second command is never answered.
            _chip.WriteRegister(RegTcr, 0);

            // Select the target: both ids on the data lines, then let BSY go.
            _chip.WriteRegister(RegData, (byte)((1 << OwnId) | (1 << TargetId)));
            _chip.WriteRegister(RegIcr, (byte)(IcrAssertBsy | IcrAssertSel | IcrAssertData));
            _chip.WriteRegister(RegIcr, (byte)(IcrAssertSel | IcrAssertData));
            WaitFor(() => (_chip.ReadRegister(RegCsbs) & CsbsBsy) != 0, "the target to answer the selection");
            _chip.WriteRegister(RegIcr, 0);

            // The target leads the phases; take or give one byte per REQ until it lets the bus go.
            int cdbIndex = 0;
            while (true)
            {
                WaitFor(() => (_chip.ReadRegister(RegCsbs) & (CsbsReq | CsbsBsy)) != CsbsBsy, "REQ or bus free");
                byte csbs = _chip.ReadRegister(RegCsbs);
                if ((csbs & CsbsBsy) == 0) break;
                bool io = (csbs & CsbsIo) != 0;
                bool cd = (csbs & CsbsCd) != 0;
                bool msg = (csbs & CsbsMsg) != 0;
                _chip.WriteRegister(RegTcr, (byte)((io ? 1 : 0) | (cd ? 2 : 0) | (msg ? 4 : 0)));
                if (!io)
                {
                    byte b = cdbIndex < cdb.Length ? cdb[cdbIndex++] : (byte)0;
                    _chip.WriteRegister(RegData, b);
                    _chip.WriteRegister(RegIcr, IcrAssertData);
                    _chip.WriteRegister(RegIcr, (byte)(IcrAssertData | IcrAssertAck));
                }
                else
                {
                    byte b = _chip.ReadRegister(RegData);
                    if (msg && cd) message = b;
                    else if (cd) status = b;
                    else data.Add(b);
                    _chip.WriteRegister(RegIcr, IcrAssertAck);
                }
                WaitFor(() => (_chip.ReadRegister(RegCsbs) & CsbsReq) == 0, "REQ to drop");
                _chip.WriteRegister(RegIcr, 0);
            }
            _ = CsbsSel;
        }
    }
}
