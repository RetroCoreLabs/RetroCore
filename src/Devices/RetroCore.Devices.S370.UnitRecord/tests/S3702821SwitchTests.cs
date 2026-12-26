//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.UnitRecord.Tests
{
    /// <summary>
    /// The 2821 two-channel switch (GA24-3312-9 pages 65-69, A24-3312-7 page 70) through two real
    /// channel subsystems: machine A reaches printer 1, the reader and the punch at X'008'-X'00A'
    /// on its channel 0, machine B at X'108'-X'10A' on its channel 1.
    /// </summary>
    [TestFixture]
    public sealed class S3702821SwitchTests
    {
        private const ushort PrinterA = 0x008;
        private const ushort ReaderA = 0x009;
        private const ushort PrinterB = 0x108;
        private const ushort ReaderB = 0x109;
        private const ushort PunchB = 0x10A;
        private const byte Nop = 0x03;
        private const byte ControlUnitBusy = 0x50;
        private const byte ControlUnitEnd = 0x20;
        private const byte Busy = 0x10;
        private const byte CeDe = 0x0C;

        private Side _a = null!;
        private Side _b = null!;
        private S370Printer1403 _printer = null!;
        private S370CardReader2540 _reader = null!;
        private S370CardPunch2540 _punch = null!;
        private S3702821Switch _switch = null!;
        private S370DevicePath _printerB = null!;
        private long _now;

        /// <summary>Builds the two machines and the 2821.</summary>
        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _a = new Side(0);
            _b = new Side(1);
            _a.Owner = this;
            _b.Owner = this;
            _printer = new S370Printer1403(S370Printer1403Model.ModelN1, Clock);
            _reader = new S370CardReader2540(Clock);
            _punch = new S370CardPunch2540(Clock);
            _switch = new S3702821Switch(Clock);
            _switch.Attach(_printer, 0);
            _switch.Attach(_reader, 1);
            _switch.Attach(_punch, 2);
            _a.Channels.Attach(PrinterA, _printer);
            _a.Channels.Attach(ReaderA, _reader);
            _a.Channels.Attach(0x00A, _punch);
            _printerB = _b.Channels.Attach(PrinterB, _printer, 1);
            _b.Channels.Attach(ReaderB, _reader, 1);
            _b.Channels.Attach(PunchB, _punch, 1);

            // The printer comes up not ready; START makes it ready, and its device end goes to
            // both channels (taken here).
            _printer.PressStart();
            _a.TryTake(out _, out _);
            _b.TryTake(out _, out _);
        }

        /// <summary>Closes the printer and punch output.</summary>
        [TearDown]
        public void TearDown()
        {
            _printer.Dispose();
            _punch.Dispose();
        }

        /// <summary>
        /// X'54' (reserve 2821, release device) from A, first of its chain, does a sense and
        /// reserves the 2821: B gets control-unit busy (Figure 22, combination 1). X'D4' (release
        /// 2821) from A frees it, and B gets control unit end alone at the printer 1 address
        /// (combination 3) whatever unit it addressed.
        /// </summary>
        [Test]
        public void Reserve2821_ControlUnitBusyToB_ReleaseGivesControlUnitEndAtPrinter1()
        {
            Assert.That(_a.Immediate(PrinterA, 0x54), Is.EqualTo(CeDe), "the special sense runs as a sense");
            Assert.That(_switch.ReservedTo, Is.EqualTo(0));

            Assert.That(_b.Immediate(ReaderB, Nop), Is.EqualTo(ControlUnitBusy));
            Assert.That(_b.TryTake(out _, out _), Is.False);

            Assert.That(_a.Immediate(PrinterA, 0xD4), Is.EqualTo(CeDe));
            Assert.That(_switch.ReservedTo, Is.EqualTo(-1));
            Assert.That(_b.TryTake(out ushort at, out byte status), Is.True);
            Assert.That(at, Is.EqualTo(PrinterB));
            Assert.That(status, Is.EqualTo(ControlUnitEnd));
            Assert.That(_b.Immediate(ReaderB, Nop), Is.EqualTo(CeDe), "B selects normally now");
        }

        /// <summary>
        /// The manual names only the printer 1 address for the control unit end; with no printer 1
        /// it goes to the lowest unit address attached (chosen).
        /// </summary>
        [Test]
        public void ControlUnitEnd_WithoutPrinter1_GoesToTheLowestUnit()
        {
            var a = new Side(0) { Owner = this };
            var b = new Side(1) { Owner = this };
            _a = a;
            _b = b;
            var reader = new S370CardReader2540(Clock);
            var sw = new S3702821Switch(Clock);
            sw.Attach(reader, 1);
            a.Channels.Attach(ReaderA, reader);
            b.Channels.Attach(ReaderB, reader, 1);
            Assert.That(a.Immediate(ReaderA, 0x54), Is.EqualTo(CeDe));
            Assert.That(b.Immediate(ReaderB, Nop), Is.EqualTo(ControlUnitBusy));
            Assert.That(a.Immediate(ReaderA, 0xD4), Is.EqualTo(CeDe));
            Assert.That(b.TryTake(out ushort at, out byte status), Is.True);
            Assert.That(at, Is.EqualTo(ReaderB));
            Assert.That(status, Is.EqualTo(ControlUnitEnd));
        }

        /// <summary>
        /// Page 69: during a 1400 compatibility read the 2821 stays connected to the channel until
        /// the device end after the automatic feed is accepted.
        /// </summary>
        [Test]
        public void CompatibilityRead_HoldsThe2821_UntilItsDeviceEndIsTaken()
        {
            _reader.LoadDeck(S370CardDeck.FromText("ONE\nTWO\nTHREE\nFOUR\n", S370CodePage.Default));
            _reader.PressStart();
            _a.TakeWait(this, out _);
            _b.TryTake(out _, out _);
            _a.Ccw(0x100, 0xD2, 0x2000, 0, 80);
            Assert.That(_a.Start(ReaderA, 0x100), Is.EqualTo(0));
            Assert.That(_a.TakeWait(this, out _), Is.EqualTo(CeDe));
            Assert.That(_b.Immediate(PunchB, Nop), Is.EqualTo(ControlUnitBusy));
            Assert.That(_a.TakeWait(this, out _), Is.EqualTo(0x04), "device end of the automatic feed");
            Assert.That(_b.TryTake(out _, out byte status), Is.True);
            Assert.That(status, Is.EqualTo(ControlUnitEnd));
            Assert.That(_b.Immediate(PunchB, Nop), Is.EqualTo(CeDe));
        }

        /// <summary>
        /// X'74' reserves 2821 and the reader to A; X'D4' then releases only the 2821. B can use
        /// the punch, and the reserved reader answers busy alone (combination 4a, page 68).
        /// </summary>
        [Test]
        public void ReservedDevice_BusyAloneToB_OtherUnitsWork()
        {
            Assert.That(_a.Immediate(ReaderA, 0x74), Is.EqualTo(CeDe));
            Assert.That(_reader.ReservedTo, Is.EqualTo(0));
            Assert.That(_a.Immediate(ReaderA, 0xD4), Is.EqualTo(CeDe));
            _b.TryTake(out _, out _);

            Assert.That(_b.Immediate(ReaderB, Nop), Is.EqualTo(Busy));
            Assert.That(_b.Immediate(PunchB, Nop), Is.EqualTo(CeDe));

            // X'94' (device release) from A frees the reader.
            Assert.That(_a.Immediate(ReaderA, 0x94), Is.EqualTo(CeDe));
            Assert.That(_reader.ReservedTo, Is.EqualTo(-1));
            Assert.That(_b.Immediate(ReaderB, Nop), Is.EqualTo(CeDe));
        }

        /// <summary>
        /// A space-immediate from A: channel end at selection, device end after the carriage
        /// motion. B addressing the printer meanwhile gets busy alone (combination 4b), and after
        /// A's device end the 2821 sends B an unsolicited device end (combination 6, page 69).
        /// </summary>
        [Test]
        public void DeviceBusyWithA_BusyAloneToB_ThenUnsolicitedDeviceEnd()
        {
            Assert.That(_a.Immediate(PrinterA, S370Printer1403.CommandSpace1Immediate), Is.EqualTo(0x08));
            Assert.That(_printer.Busy, Is.True);
            Assert.That(_printerB.Busy, Is.False, "B's channel sees no busy before selection");
            Assert.That(_b.Immediate(PrinterB, Nop), Is.EqualTo(Busy));

            bool deviceEndA = false;
            bool deviceEndB = false;
            for (int i = 0; i < 2_000_000 && !(deviceEndA && deviceEndB); i++)
            {
                Tick(10_000);
                if (_a.TryTake(out ushort at, out byte status) && at == PrinterA && status == 0x04) deviceEndA = true;
                if (_b.TryTake(out at, out status))
                {
                    Assert.That(at, Is.EqualTo(PrinterB));
                    Assert.That(status, Is.EqualTo(0x04));
                    deviceEndB = true;
                }
            }

            Assert.That(deviceEndA && deviceEndB, Is.True);
            Assert.That(_b.Immediate(PrinterB, Nop), Is.EqualTo(CeDe));
        }

        /// <summary>
        /// A special sense that is not the first command of its chain is rejected (page 67); the
        /// unit check holds a contingent connection to A (page 68) until A sends a command other
        /// than Test I/O or No-op, and only then does B get its control unit end.
        /// </summary>
        [Test]
        public void SpecialSense_Chained_Rejected_ContingentConnection()
        {
            _a.Ccw(0x800, Nop, 0, 0x40, 1);
            _a.Ccw(0x808, 0x54, 0x900, 0x20, 1);
            Assert.That(_a.Start(PrinterA, 0x800), Is.EqualTo(0), "the No-op chains on");
            Assert.That(_a.TakeWait(this, out _) & 0x02, Is.EqualTo(0x02), "unit check");
            Assert.That(_switch.ReservedTo, Is.EqualTo(-1));

            Assert.That(_b.Immediate(ReaderB, Nop), Is.EqualTo(ControlUnitBusy));
            Assert.That(_a.Immediate(PrinterA, Nop), Is.EqualTo(CeDe));
            Assert.That(_b.TryTake(out _, out _), Is.False, "a No-op does not end the contingent connection");

            _a.Ccw(0x800, 0x04, 0x900, 0x20, 1);
            Assert.That(_a.Start(PrinterA, 0x800), Is.EqualTo(0));
            Assert.That(_a.TakeWait(this, out ushort at), Is.EqualTo(CeDe));
            Assert.That(at, Is.EqualTo(PrinterA));
            Assert.That(_a.Memory[0x900] & S370Printer1403.SenseCommandReject, Is.EqualTo(S370Printer1403.SenseCommandReject));
            Assert.That(_b.TryTake(out at, out byte status), Is.True);
            Assert.That(at, Is.EqualTo(PrinterB));
            Assert.That(status, Is.EqualTo(ControlUnitEnd));
        }

        /// <summary>
        /// A not-ready-to-ready device end goes to both channels, and "As soon as this device-end
        /// is accepted by either channel, the status to both channels is cleared at the 2821"
        /// (page 69). The channels leave it in the 2821 until their CPU accepts it (GA22-7000-4
        /// page 226), so B never sees it once A's CPU has taken it.
        /// </summary>
        [Test]
        public void ReadyDeviceEnd_GoesToBothChannels_TakenOnOneClearsTheOther()
        {
            _printer.PressStop();
            _printer.PressStart();
            Assert.That(_a.Channels.TestChannel(0), Is.EqualTo(1), "pending on A");
            Assert.That(_b.Channels.TestChannel(1), Is.EqualTo(1), "pending on B");
            Assert.That(_a.TryTake(out ushort at, out byte status), Is.True);
            Assert.That(at, Is.EqualTo(PrinterA));
            Assert.That(status, Is.EqualTo(0x04));
            Assert.That(_b.Channels.TestChannel(1), Is.EqualTo(0), "cleared for B when A took it");
            Assert.That(_b.TryTake(out _, out _), Is.False);

            // The other way round: B's CPU takes it first.
            _printer.PressStop();
            _printer.PressStart();
            Assert.That(_b.TryTake(out at, out status), Is.True);
            Assert.That(at, Is.EqualTo(PrinterB));
            Assert.That(status, Is.EqualTo(0x04));
            Assert.That(_a.TryTake(out _, out _), Is.False);
        }

        /// <summary>
        /// A general reset from A while the printer runs an operation for B (A24-3312-7 page 70,
        /// Figure 23): B's operation goes on, both channels get control-unit busy for 250 ms, then
        /// control unit end to each channel that got it.
        /// </summary>
        [Test]
        public void GeneralResetDuringOperation_ControlUnitBusyToBoth_ThenControlUnitEnd()
        {
            Assert.That(_b.Immediate(PrinterB, S370Printer1403.CommandSpace1Immediate), Is.EqualTo(0x08));
            _a.Channels.IoSystemReset();
            Assert.That(_printerB.Busy, Is.True, "the other channel's operation is not reset");
            Assert.That(_a.Immediate(ReaderA, Nop), Is.EqualTo(ControlUnitBusy));
            Assert.That(_b.Immediate(ReaderB, Nop), Is.EqualTo(ControlUnitBusy));

            Tick(S3702821Switch.ResetBusyNanoseconds - 20_000_000);
            Assert.That(_a.TryTake(out _, out _), Is.False);
            bool cueA = false;
            bool cueB = false;
            for (int i = 0; i < 5000 && !(cueA && cueB); i++)
            {
                Tick(10_000);
                if (_a.TryTake(out ushort at, out byte status) && status == ControlUnitEnd) cueA = at == PrinterA;
                while (_b.TryTake(out at, out status))
                {
                    if ((status & ControlUnitEnd) != 0) cueB = at == PrinterB;
                }
            }

            Assert.That(cueA && cueB, Is.True);
            Assert.That(_now, Is.GreaterThanOrEqualTo(S3702821Switch.ResetBusyNanoseconds));
        }

        /// <summary>
        /// Figure 22 combination 2 (page 68): the control unit end the 2821 starts for B after A
        /// released it is "not ... accepted by channel-B before channel-B addresses one of the units",
        /// so B gets status modifier, control unit end and busy (X'70') "and must reissue a
        /// command". Reachable because machine B's CPU has not taken the interruption: the status
        /// stays in the 2821 meanwhile (GA22-7000-4 page 226).
        /// </summary>
        [Test]
        public void ControlUnitEndNotTaken_Combination2_ThenReissue()
        {
            Assert.That(_a.Immediate(PrinterA, 0x54), Is.EqualTo(CeDe), "reserve the 2821 to A");
            Assert.That(_b.Immediate(ReaderB, Nop), Is.EqualTo(ControlUnitBusy), "combination 1");
            Assert.That(_a.Immediate(PrinterA, 0xD4), Is.EqualTo(CeDe), "release the 2821");
            Assert.That(_b.Channels.TestChannel(1), Is.EqualTo(1), "control unit end held for B, not taken");
            Assert.That(_b.Immediate(ReaderB, Nop), Is.EqualTo(0x70), "combination 2");
            Assert.That(_b.TryTake(out _, out _), Is.False, "the control unit end went with that answer");
            Assert.That(_b.Immediate(ReaderB, Nop), Is.EqualTo(CeDe), "the reissued command runs");
        }

        /// <summary>
        /// Combination 2 at the printer 1 address itself, which holds the control unit end: the
        /// 2821 still answers X'70' (page 68: "addresses one of the units attached to the 2821").
        /// </summary>
        [Test]
        public void ControlUnitEndNotTaken_Combination2_AtPrinter1()
        {
            Assert.That(_a.Immediate(ReaderA, 0x54), Is.EqualTo(CeDe));
            Assert.That(_b.Immediate(PrinterB, Nop), Is.EqualTo(ControlUnitBusy));
            Assert.That(_a.Immediate(ReaderA, 0xD4), Is.EqualTo(CeDe));
            Assert.That(_b.Immediate(PrinterB, Nop), Is.EqualTo(0x70));
            Assert.That(_b.TryTake(out _, out _), Is.False);
            Assert.That(_b.Immediate(PrinterB, Nop), Is.EqualTo(CeDe));
        }

        /// <summary>
        /// Partitioning switches (page 66): put to inactive while A has a carriage operation
        /// running, the 2821 is partitioned from A only when the operation has ended and A's
        /// processing unit is in the wait or stopped state; then A gets not operational (condition
        /// code 3) and A's reservation ends (page 69, 1a). Active again, A works at once.
        /// </summary>
        [Test]
        public void PartitioningSwitch_TakesEffectAfterOperationAndWaitState()
        {
            bool waiting = false;
            _switch.ConnectProcessingUnit(0, () => waiting);
            Assert.That(_a.Immediate(ReaderA, 0x74), Is.EqualTo(CeDe), "reserve 2821 and reader to A");
            Assert.That(_a.Immediate(PrinterA, S370Printer1403.CommandSpace1Immediate), Is.EqualTo(0x08));

            _switch.SetPartitioningSwitch(0, active: false);
            Assert.That(_switch.IsPartitioned(0), Is.False, "operation in progress (step 1)");
            for (int i = 0; i < 100_000 && _printer.Busy; i++)
            {
                Tick(10_000);
            }

            Tick(10_000);
            Assert.That(_switch.IsPartitioned(0), Is.False, "processing unit running (step 2)");
            waiting = true;
            Tick(10_000);
            Assert.That(_switch.IsPartitioned(0), Is.True);
            Assert.That(_switch.ReservedTo, Is.EqualTo(-1), "reservation to A ends (page 69, 1a)");
            Assert.That(_reader.ReservedTo, Is.EqualTo(-1));

            Assert.That(_a.Start(ReaderA, 0x800), Is.EqualTo(3), "not operational on A");
            Assert.That(_a.Channels.TestIo(ReaderA, false), Is.EqualTo(3));
            Assert.That(_b.Immediate(ReaderB, Nop), Is.EqualTo(CeDe), "B works");

            _switch.SetPartitioningSwitch(0, active: true);
            Assert.That(_switch.IsPartitioned(0), Is.False);
            Assert.That(_a.Immediate(ReaderA, Nop), Is.EqualTo(CeDe), "A works again at once");
        }

        /// <summary>Partitioning inactive with no way to see the processing unit's state is refused, not guessed.</summary>
        [Test]
        public void PartitioningSwitch_WithoutProcessingUnitState_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => _switch.SetPartitioningSwitch(1, active: false));
        }

        /// <summary>
        /// Remote configuration console (page 66): partitioning is worked from the 2167, the 2821's
        /// own toggles do not control it, except after a customer engineer's diagnostic change.
        /// </summary>
        [Test]
        public void RemoteConfigurationConsole_ControlsPartitioning()
        {
            Assert.Throws<InvalidOperationException>(() => _switch.SetRemotePartitioning(0, active: false), "no 2167 on this 2821");

            S3702821Switch remote = new S3702821Switch(Clock, remoteConfigurationConsole: true);
            remote.ConnectProcessingUnit(0, () => true);
            remote.ConnectProcessingUnit(1, () => true);
            remote.SetPartitioningSwitch(0, active: false);
            Assert.That(remote.PartitioningSwitch(0), Is.False);
            Assert.That(remote.IsPartitioned(0), Is.False, "the toggle does not control partitioning");
            remote.SetRemotePartitioning(1, active: false);
            Assert.That(remote.IsPartitioned(1), Is.True, "the 2167 does");
            remote.CustomerEngineerDiagnosticMode = true;
            Assert.That(remote.IsPartitioned(0), Is.True, "diagnostic change: the toggles count again");
            Assert.That(remote.IsPartitioned(1), Is.False);
        }

        /// <summary>Attach rules: fixed unit addresses (page 66); a second path needs a switch.</summary>
        [Test]
        public void Attach_FixedUnitAddresses()
        {
            S3702821Switch other = new S3702821Switch(Clock);
            using S370Printer1403 printer = new S370Printer1403(S370Printer1403Model.ModelN1, Clock);
            Assert.Throws<ArgumentException>(() => other.Attach(printer, 1));
            Assert.Throws<ArgumentException>(() => other.Attach(new S370CardReader2540(Clock), 0));
            Assert.That(printer.PathCount, Is.EqualTo(1), "one path without the switch");
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new S370DevicePath(printer, 1));
            other.Attach(printer, 3);
            Assert.That(printer.PathCount, Is.EqualTo(2));
            Assert.That(new S370DevicePath(printer, 1).DeviceType, Is.EqualTo((ushort)0x1403));
        }

        private long Clock() => _now;

        private void Tick(long ns)
        {
            _now += ns;
            SchedulerTick tick = new SchedulerTick(_now, 0);
            _printer.Clock(tick);
            _reader.Clock(tick);
            _punch.Clock(tick);
            _a.Channels.Clock(tick);
            _b.Channels.Clock(tick);
        }

        /// <summary>One machine: storage, CPU and channel subsystem with one channel.</summary>
        private sealed class Side
        {
            public Side(int channel)
            {
                Memory = new byte[64 * 1024];
                SystemBusType bus = new MachineBuilder().Memory().Ram(0, (uint)Memory.Length - 1, Memory, "main storage").Build();
                Channels = new S370ChannelSubsystem(bus, new S370Cpu(bus, S370Model.System370, (uint)Memory.Length));
                Channels.InstallChannel(channel);
            }

            public byte[] Memory { get; }

            public S370ChannelSubsystem Channels { get; }

            public S3702821SwitchTests? Owner { get; set; }

            public void Ccw(uint at, byte command, uint data, byte flags, ushort count)
            {
                Put32(at, ((uint)command << 24) | (data & 0xFFFFFF));
                Put32(at + 4, ((uint)flags << 24) | count);
            }

            public int Start(ushort address, uint program)
            {
                Put32(72, program);
                return Channels.StartIo(address, false);
            }

            /// <summary>One command with no data transfer that ends at selection: its CSW unit status.</summary>
            public byte Immediate(ushort address, byte command)
            {
                Ccw(0x800, command, 0x900, 0x20, 1);
                int cc = Start(address, 0x800);
                if (cc == 0)
                {
                    // A sense-type command: data transfer, then the interruption.
                    return TakeWait(Owner!, out _);
                }

                if (cc != 1) throw new InvalidOperationException("START I/O condition code " + cc);
                return Status();
            }

            public byte Status() => Memory[68];

            public bool TryTake(out ushort at, out byte status)
            {
                bool got = Channels.TryTakeInterruption(0xFFFFFFFFu, out at, out ulong csw);
                status = (byte)(csw >> 24);
                return got;
            }

            public byte TakeWait(S3702821SwitchTests owner, out ushort at)
            {
                for (int i = 0; i < 100_000; i++)
                {
                    if (TryTake(out at, out byte status)) return status;
                    owner.Tick(10_000);
                }

                throw new TimeoutException("no interruption");
            }

            private void Put32(uint a, uint v)
            {
                Memory[a] = (byte)(v >> 24);
                Memory[a + 1] = (byte)(v >> 16);
                Memory[a + 2] = (byte)(v >> 8);
                Memory[a + 3] = (byte)v;
            }
        }
    }
}
