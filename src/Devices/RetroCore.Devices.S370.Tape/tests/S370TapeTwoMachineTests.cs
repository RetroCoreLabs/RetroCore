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

namespace RetroCore.Devices.S370.Tape.Tests
{
    /// <summary>
    /// A 3803 with the two-channel switch shared by two machines: interface A is machine A's
    /// channel 4 (the unit at X'480', path 0), interface B is machine B's channel 1 (the same unit
    /// at X'180', path 1), each through its own real <see cref="S370ChannelSubsystem"/>
    /// (GA32-0021-1 pages 23-24, 37-38, 40; 3803-2/3420 MLM volume 4 sections 58-011, 58-012;
    /// GA22-7000-4 page 226).
    /// </summary>
    [TestFixture]
    public sealed class S370TapeTwoMachineTests
    {
        private const ushort AddressB = 0x180;
        private const byte ShortBusy = 0x50;
        private const byte ControlUnitEnd = 0x20;
        private const byte DeviceEnd = 0x04;
        private const byte Nop = 0x03;
        private const uint StorageB = 64 * 1024;

        private readonly byte[] _memB = new byte[StorageB];
        private TapeTestRig _a = null!;
        private S370ChannelSubsystem _b = null!;

        [SetUp]
        public void SetUp()
        {
            _a = new TapeTestRig(S370TapeProfile.Ibm3420Model8(), new S370TapeControl(sevenTrackFeature: false, twoChannelSwitch: true));
            Array.Clear(_memB);
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, StorageB - 1, _memB, "machine B storage").Build();
            _b = new S370ChannelSubsystem(bus, new S370Cpu(bus, S370Model.System370, StorageB));
            _b.InstallChannel(1);
            _b.Attach(AddressB, _a.Drive, 1);
        }

        [TearDown]
        public void TearDown() => _a.Dispose();

        /// <summary>
        /// Sense Reserve from machine A: machine B gets the short busy, and after A's Sense Release
        /// a Control Unit End alone at the unit it addressed (MLM 58-011; GA32-0021-1 pages 23-24).
        /// </summary>
        [Test]
        public void Reserve_OnMachineA_ShortBusyToMachineB_ReleaseGivesControlUnitEnd()
        {
            _a.Ccw(0x7D00, S370TapeCommand.SenseReserve, 0x7000, 0, (ushort)S370TapeDrive.SenseLength);
            Assert.That(TapeTestRig.UnitStatus(_a.Run(0x7D00)), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(_a.Drive.Control.ReservedTo, Is.EqualTo(0));

            Assert.That(StartNopB(), Is.EqualTo(1));
            Assert.That(_memB[68], Is.EqualTo(ShortBusy));

            _a.Ccw(0x7D00, S370TapeCommand.SenseRelease, 0x7000, 0, (ushort)S370TapeDrive.SenseLength);
            Assert.That(TapeTestRig.UnitStatus(_a.Run(0x7D00)), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(TakeB(out ushort at), Is.EqualTo(ControlUnitEnd));
            Assert.That(at, Is.EqualTo(AddressB));
            Assert.That(StartNopB(), Is.EqualTo(1));
            Assert.That(_memB[68], Is.EqualTo(TapeTestRig.CeDe), "machine B can use the control now");
        }

        /// <summary>
        /// Status stacked for interface A keeps the switch with A until A's channel takes it (MLM
        /// 58-011: "If the channel stacks status ... the tape control will remain connected to that
        /// interface until status is accepted"; GA32-0021-1 page 37, Busy item 2). Machine A's CPU
        /// is disabled, so the device end of its Backspace Block stays in the unit (GA22-7000-4
        /// page 226) and machine B keeps getting the short busy; once A takes it, B gets its
        /// Control Unit End.
        /// </summary>
        [Test]
        public void StatusStackedForA_HoldsTheSwitch_UntilMachineATakesIt()
        {
            _a.Bytes(0x10000, TapeTestRig.Fill(1, 4000));
            _a.Ccw(0x7D00, S370TapeCommand.Write, 0x10000, 0, 4000);
            Assert.That(TapeTestRig.UnitStatus(_a.Run(0x7D00)), Is.EqualTo(TapeTestRig.CeDe));

            _a.Ccw(0x7D10, S370TapeCommand.BackspaceBlock, 0, TapeTestRig.SLI, 1);
            Assert.That(_a.StartAt(TapeTestRig.Address, 0x7D10), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(_a.ReadCsw()), Is.EqualTo(TapeTestRig.ChannelEnd));
            Assert.That(StartNopB(), Is.EqualTo(1));
            Assert.That(_memB[68], Is.EqualTo(ShortBusy));

            for (int i = 0; i < 100_000 && _a.Drive.PendingStatus == S370UnitStatus.None; i++)
            {
                Tick();
            }

            Assert.That((byte)_a.Drive.PendingStatus & DeviceEnd, Is.EqualTo(DeviceEnd), "device end stacked for A");
            Assert.That(_a.Channels.TestChannel(4), Is.EqualTo(1), "an interruption is pending on machine A");
            Assert.That(StartNopB(), Is.EqualTo(1));
            Assert.That(_memB[68], Is.EqualTo(ShortBusy), "still held by A while its status is stacked");
            Assert.That(_b.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False, "no Control Unit End yet");

            Assert.That(_a.Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort atA, out ulong cswA), Is.True);
            Assert.That(atA, Is.EqualTo(TapeTestRig.Address));
            Assert.That(TapeTestRig.UnitStatus(cswA) & DeviceEnd, Is.EqualTo(DeviceEnd));
            Assert.That(TakeB(out ushort at), Is.EqualTo(ControlUnitEnd));
            Assert.That(at, Is.EqualTo(AddressB));
        }

        /// <summary>
        /// A rewind started by machine A: machine B selecting the rewinding unit gets busy (page 37,
        /// Busy item 1) and, when the rewind ends, a device end (page 38, Device End item 6; page 40
        /// footnote **). Machine A refused by its own channel while the unit rewinds gets the one
        /// device end of the rewind.
        /// </summary>
        [Test]
        public void BusyWhileRewinding_DeviceEndWhenFree_OnBothMachines()
        {
            _a.Bytes(0x10000, TapeTestRig.Fill(1, 4000));
            _a.Ccw(0x7D00, S370TapeCommand.Write, 0x10000, 0, 4000);
            Assert.That(TapeTestRig.UnitStatus(_a.Run(0x7D00)), Is.EqualTo(TapeTestRig.CeDe));

            _a.Ccw(0x7D10, S370TapeCommand.Rewind, 0, TapeTestRig.SLI, 1);
            Assert.That(_a.StartAt(TapeTestRig.Address, 0x7D10), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(_a.ReadCsw()), Is.EqualTo(TapeTestRig.ChannelEnd));

            Assert.That(StartNopB(), Is.EqualTo(1));
            Assert.That(_memB[68], Is.EqualTo(TapeTestRig.Busy), "rewinding: busy alone");
            _a.Ccw(0x7D20, Nop, 0, TapeTestRig.SLI, 1);
            Assert.That(_a.StartAt(TapeTestRig.Address, 0x7D20), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(_a.ReadCsw()), Is.EqualTo(TapeTestRig.Busy), "A's own channel: busy");

            int deviceEndsA = 0;
            int deviceEndsB = 0;
            for (int i = 0; i < 2_000_000 && (deviceEndsA == 0 || deviceEndsB == 0); i++)
            {
                Tick();
                while (_a.Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out ulong csw))
                {
                    if ((TapeTestRig.UnitStatus(csw) & DeviceEnd) != 0) deviceEndsA++;
                }

                while (_b.TryTakeInterruption(0xFFFFFFFFu, out _, out ulong csw))
                {
                    if ((TapeTestRig.UnitStatus(csw) & DeviceEnd) != 0) deviceEndsB++;
                }
            }

            for (int i = 0; i < 100; i++)
            {
                Tick();
                if (_a.Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _)) deviceEndsA++;
                if (_b.TryTakeInterruption(0xFFFFFFFFu, out _, out _)) deviceEndsB++;
            }

            Assert.That(_a.Drive.AtLoadPoint, Is.True);
            Assert.That(deviceEndsA, Is.EqualTo(1), "one device end on A");
            Assert.That(deviceEndsB, Is.EqualTo(1), "device end on B when the unit became not busy");
        }

        private int StartNopB()
        {
            Put32B(0x800, ((uint)Nop << 24) | 0x900);
            Put32B(0x804, ((uint)TapeTestRig.SLI << 24) | 1);
            Put32B(72, 0x800);
            return _b.StartIo(AddressB, false);
        }

        private byte TakeB(out ushort at)
        {
            for (int i = 0; i < 1_000_000; i++)
            {
                if (_b.TryTakeInterruption(0xFFFFFFFFu, out at, out ulong csw)) return (byte)(csw >> 24);
                Tick();
            }

            throw new TimeoutException("no interruption on machine B");
        }

        private void Tick()
        {
            _a.Tick(10_000);
            _b.Clock(new SchedulerTick(_a.Now, 0));
        }

        private void Put32B(uint a, uint v)
        {
            _memB[a] = (byte)(v >> 24);
            _memB[a + 1] = (byte)(v >> 16);
            _memB[a + 2] = (byte)(v >> 8);
            _memB[a + 3] = (byte)v;
        }
    }
}
