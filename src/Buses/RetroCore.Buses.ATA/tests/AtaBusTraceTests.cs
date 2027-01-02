//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Buses.ATA.Tests
{
    /// <summary>
    /// An IDE channel's one trace (<see cref="AtaBus.GetBusTrace"/>): a real READ SECTORS on a
    /// real drive is recorded register by register and word by word, the filter limits what is
    /// recorded, and while nobody records or watches the trace is not on the channel's event.
    /// </summary>
    [TestFixture]
    [Category("ATA")]
    public class AtaBusTraceTests
    {
        private AtaBus _bus = null!;
        private RamAtaDevice _master = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new AtaBus();
            _master = new RamAtaDevice(new TestAtaConfig(), 0);
            _bus.AttachDevice(_master, 0);
            _bus.Reset();
            for (int i = 0; i < 512; i++)
            {
                _master.Storage[5 * 512 + i] = (byte)(i ^ 0x5A);   // sector 5
            }
        }

        /// <summary>
        /// The channel has one trace; built and off, it is not on the channel's event, so the
        /// channel pays nothing. On it is, off it leaves again.
        /// </summary>
        [Test]
        public void OffTheTraceIsNotOnTheChannel()
        {
            AtaBusActivitySource trace = (AtaBusActivitySource)_bus.GetBusTrace("IDE", null);
            Assert.That(_bus.GetBusTrace("other", null), Is.SameAs(trace));
            Assert.That(trace.IsHooked, Is.False);

            trace.SetTracing(true);
            Assert.That(trace.IsHooked, Is.True);
            trace.SetTracing(false);
            Assert.That(trace.IsHooked, Is.False);

            ReadSector5();
            Assert.That(trace.Recorder.Count, Is.EqualTo(0), "nothing is recorded while off");
        }

        /// <summary>
        /// READ SECTORS of sector 5: the task-file writes in order with their values, the command
        /// by name, then the 256 data words with the sector's own bytes, all from the master,
        /// stamped by the clock.
        /// </summary>
        [Test]
        public void ARealSectorReadIsRecordedRegisterByRegisterAndWordByWord()
        {
            ulong now = 0;
            AtaBusActivitySource trace = (AtaBusActivitySource)_bus.GetBusTrace("IDE", () => ++now);
            trace.SetTracing(true);

            ushort[] words = ReadSector5();

            BusTraceRecorder r = trace.Recorder;
            Assert.That(r.Count, Is.EqualTo(6 + 256), "five task-file writes, the command, 256 data words");
            Assert.That(trace.DescribeRecord(r.Get(0)), Is.EqualTo("master: write Sector count = 01h"));
            Assert.That(trace.DescribeRecord(r.Get(1)), Is.EqualTo("master: write LBA low = 05h"));
            Assert.That(trace.DescribeRecord(r.Get(2)), Is.EqualTo("master: write LBA mid = 00h"));
            Assert.That(trace.DescribeRecord(r.Get(3)), Is.EqualTo("master: write LBA high = 00h"));
            Assert.That(trace.DescribeRecord(r.Get(4)), Is.EqualTo("master: write Drive / head = 40h"));
            Assert.That(trace.DescribeRecord(r.Get(5)), Is.EqualTo("master: command 20h (READ SECTORS)"));
            for (int w = 0; w < 256; w++)
            {
                BusTraceRecord record = r.Get(6 + w);
                ushort expected = (ushort)((w * 2 ^ 0x5A) & 0xFF | (((w * 2 + 1) ^ 0x5A) & 0xFF) << 8);
                Assert.That(record.Address, Is.EqualTo(0u));
                Assert.That(record.Kind, Is.EqualTo(BusActivityKind.IoRead));
                Assert.That(record.Value, Is.EqualTo((uint)expected), "data word " + w);
                Assert.That(words[w], Is.EqualTo(expected), "and the host read the same word");
            }
            Assert.That(trace.DescribeRecord(r.Get(6)), Does.StartWith("master: data in  "));
            Assert.That(r.Get(0).Time, Is.EqualTo(1UL));
            Assert.That(r.Get(261).Time, Is.EqualTo(262UL));
        }

        /// <summary>
        /// kind:command keeps only the command; reg:count,lba-low only those two writes; a slave
        /// filter keeps nothing from the master.
        /// </summary>
        /// <param name="filter">
        /// The filter.
        /// </param>
        /// <param name="expected">
        /// How many records it keeps of the sector read.
        /// </param>
        [TestCase("kind:command", 1)]
        [TestCase("kind:data", 256)]
        [TestCase("reg:count,lba-low", 2)]
        [TestCase("kind:write reg:6", 1)]
        [TestCase("drive:1", 0)]
        public void TheFilterLimitsWhatIsRecorded(string filter, int expected)
        {
            AtaBusActivitySource trace = (AtaBusActivitySource)_bus.GetBusTrace("IDE", null);
            Assert.That(trace.TrySetFilter(filter, out string error), Is.True, error);
            trace.SetTracing(true);

            ReadSector5();

            Assert.That(trace.Recorder.Count, Is.EqualTo(expected));
        }

        /// <summary>
        /// The fields the channel hands out give the same answer for a recorded event as its own recording test:
        /// a filter for what is shown, over everything recorded, lets through as many as the recording filter kept.
        /// </summary>
        /// <param name="filter">
        /// The filter.
        /// </param>
        /// <param name="expected">
        /// How many events of a one-sector read it lets through.
        /// </param>
        [TestCase("kind:command", 1)]
        [TestCase("kind:data", 256)]
        [TestCase("reg:count,lba-low", 2)]
        [TestCase("kind:write reg:6", 1)]
        [TestCase("kind:write register:drive-head", 1)]
        [TestCase("drive:1", 0)]
        [TestCase("who:slave", 0)]
        [TestCase("kind:data dir:in", 256)]
        [TestCase("kind:data dir:out", 0)]
        [TestCase("kind:command value:20", 1)]
        public void TheFieldsPickTheSameEventsForWhatIsShown(string filter, int expected)
        {
            AtaBusActivitySource trace = (AtaBusActivitySource)_bus.GetBusTrace("IDE", null);
            trace.SetTracing(true);
            ReadSector5();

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
        /// channel's own test does not know (dir:) limits it too.
        /// </summary>
        /// <param name="filter">
        /// The recording filter.
        /// </param>
        /// <param name="fewer">
        /// How many events fewer a one-sector read leaves than with no filter; -1 when only <paramref name="left"/> counts.
        /// </param>
        /// <param name="left">
        /// How many events are left; -1 when only <paramref name="fewer"/> counts.
        /// </param>
        [TestCase("-kind:data", 256, -1)]
        [TestCase("-reg:count,lba-low", 2, -1)]
        [TestCase("-kind:command -kind:data", 257, -1)]
        [TestCase("kind:data -dir:in", -1, 0)]
        [TestCase("kind:data,command dir:out", -1, 1)]
        public void ATermWithMinus_TakesThoseEventsAwayFromWhatIsRecorded(string filter, int fewer, int left)
        {
            AtaBusActivitySource trace = (AtaBusActivitySource)_bus.GetBusTrace("IDE", null);
            trace.SetTracing(true);
            ReadSector5();
            int all = trace.Recorder.Count;
            trace.Recorder.Clear();

            Assert.That(trace.TrySetFilter(filter, out string error), Is.True, error);
            ReadSector5();

            Assert.That(trace.Recorder.Count, Is.EqualTo(left >= 0 ? left : all - fewer));
        }

        /// <summary>
        /// Terms the channel does not know are refused in plain words.
        /// </summary>
        /// <param name="filter">
        /// The filter.
        /// </param>
        /// <param name="expected">
        /// Words the error must contain.
        /// </param>
        [TestCase("port:1F0", "has no 'port:'. It knows: kind:, reg:, drive:, dir:, value:")]
        [TestCase("-reg:9", "is not a value for reg:")]
        [TestCase("reg:9", "is not an ATA register")]
        [TestCase("kind:irq", "is not a kind the IDE channel records")]
        [TestCase("drive:2", "is not a drive")]
        public void BadFiltersAreRefused(string filter, string expected)
        {
            AtaBusActivitySource trace = (AtaBusActivitySource)_bus.GetBusTrace("IDE", null);
            Assert.That(trace.TrySetFilter(filter, out string error), Is.False);
            Assert.That(error, Does.Contain(expected));
        }

        /// <summary>
        /// A window watching joins the event too; when the trace goes off the window keeps it,
        /// and when the window closes as well it is left.
        /// </summary>
        [Test]
        public void TheWindowAndTheTraceShareOneHook()
        {
            AtaBusActivitySource trace = (AtaBusActivitySource)_bus.GetBusTrace("IDE", null);
            trace.Attach(new BusActivityMap(8));
            trace.SetTracing(true);
            trace.SetTracing(false);
            Assert.That(trace.IsHooked, Is.True, "the window still watches");

            ReadSector5();
            Assert.That(trace.Pump(null), Is.EqualTo(6 + 256), "the window saw the read");
            Assert.That(trace.Recorder.Count, Is.EqualTo(0), "the trace was off");

            trace.Detach();
            Assert.That(trace.IsHooked, Is.False);
        }

        // READ SECTORS of sector 5 on the master, as a driver does it; returns the 256 words.
        /// <summary>
        /// The control block register (ATA-3, X3T13/2008D revision 7b, CS(1:0)=1h DA(2:0)=6h) is
        /// traced too: a software reset as a BIOS does it (Device Control 04h, then 00h) reads as
        /// its bits (5.2.7: bit 2 SRST, bit 1 nIEN, an interrupt enabled when nIEN is zero), and an
        /// Alternate Status read (5.2.1: the Status bits, no interrupt acknowledge) as that
        /// register. reg:control keeps only them.
        /// </summary>
        [Test]
        public void TheDeviceControlRegister_AndAlternateStatus_AreTraced()
        {
            AtaBusActivitySource trace = (AtaBusActivitySource)_bus.GetBusTrace("IDE", null);
            Assert.That(trace.TrySetFilter("reg:control", out string error), Is.True, error);
            trace.SetTracing(true);

            _bus.WriteDeviceControl(0x04);
            _bus.WriteDeviceControl(0x00);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            byte alt = _bus.ReadAltStatus();
            _bus.WriteDeviceControl(0x02);
            ReadSector5();   // task-file traffic, left out by the filter

            BusTraceRecorder r = trace.Recorder;
            Assert.That(r.Count, Is.EqualTo(4), "three Device Control writes and one Alternate Status read");
            Assert.That(trace.DescribeRecord(r.Get(0)), Is.EqualTo("master: write Device Control = 04h (SRST, software reset held; interrupt enabled)"));
            Assert.That(trace.DescribeRecord(r.Get(1)), Is.EqualTo("master: write Device Control = 00h (interrupt enabled)"));
            Assert.That(trace.DescribeRecord(r.Get(2)), Is.EqualTo("master: read  Alternate Status = " + alt.ToString("X2") + "h"));
            Assert.That(trace.DescribeRecord(r.Get(3)), Is.EqualTo("master: write Device Control = 02h (nIEN, interrupt disabled)"));
        }

        private ushort[] ReadSector5()
        {
            _bus.WriteRegister(AtaRegister.SectorCount, 1);
            _bus.WriteRegister(AtaRegister.LbaLow, 5);
            _bus.WriteRegister(AtaRegister.LbaMid, 0);
            _bus.WriteRegister(AtaRegister.LbaHigh, 0);
            _bus.WriteRegister(AtaRegister.DriveHead, 0x40);
            _bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.ReadSectors);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            ushort[] words = new ushort[256];
            for (int i = 0; i < 256; i++)
            {
                words[i] = _bus.ReadData();
            }
            return words;
        }
    }
}
