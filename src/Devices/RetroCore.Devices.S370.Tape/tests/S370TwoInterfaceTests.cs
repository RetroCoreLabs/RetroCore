//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Devices.S370.Tape.Tests
{
    /// <summary>
    /// A tape control on two channels, through the real channel subsystem: the 3803 two-channel
    /// switch (GA32-0021-1 pages 16, 23-24, 37, 39; 3803-2/3420 MLM volume 4 sections 58-011 and
    /// 58-012) and the 2804 simultaneous control (A22-6866-4 page 28). Interface A is channel 4
    /// (unit at X'480'), interface B is channel 5 (the same unit at X'580').
    /// </summary>
    [TestFixture]
    public sealed class S370TwoInterfaceTests
    {
        private const ushort AddressB = 0x580;
        private const byte ShortBusy = 0x50;
        private const byte ControlUnitEnd = 0x20;
        private const byte DeviceEnd = 0x04;
        private const byte Nop = 0x03;

        /// <summary>
        /// Sense Reserve as the first command of a chain reserves the 3803 to interface A (sense
        /// byte 9 bit 7, page 45); B then gets the short busy and, after A's Sense Release, a
        /// Control Unit End alone (MLM 58-011).
        /// </summary>
        [Test]
        public void SenseReserve_ShortBusyToOtherInterface_ReleaseGivesControlUnitEnd()
        {
            using TapeTestRig rig = SwitchRig();
            rig.Ccw(0x7D00, S370TapeCommand.SenseReserve, 0x7000, 0, (ushort)S370TapeDrive.SenseLength);
            ulong csw = rig.Run(0x7D00);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(rig.Slice(0x7000, 24)[9] & 0x01, Is.EqualTo(0x01), "sense byte 9 bit 7: tape control reserved");
            Assert.That(rig.Slice(0x7000, 24)[17] & 0x80, Is.EqualTo(0x80), "sense byte 17 bit 0: two-channel switch");
            Assert.That(rig.Drive.Control.ReservedTo, Is.EqualTo(0));

            rig.Ccw(0x7E00, Nop, 0, 0, 1);
            Assert.That(rig.StartAt(AddressB, 0x7E00), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(ShortBusy));

            rig.Ccw(0x7D00, S370TapeCommand.SenseRelease, 0x7000, 0, (ushort)S370TapeDrive.SenseLength);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x7D00)), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(rig.Drive.Control.ReservedTo, Is.EqualTo(-1));
            ushort at = rig.WaitAny(out csw);
            Assert.That(at, Is.EqualTo(AddressB));
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(ControlUnitEnd));
            Assert.That(rig.StartAt(AddressB, 0x7E00), Is.EqualTo(1), "an immediate NOP ends at selection");
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(TapeTestRig.CeDe), "B can select the control now");
        }

        /// <summary>
        /// Sense Reserve that is not the first command of a chain gets command reject (page 39,
        /// item 4b); the unit check makes a contingent connection to A, so B gets the short busy
        /// until A sends a command other than NOP (MLM 58-012), then a Control Unit End.
        /// </summary>
        [Test]
        public void SenseReserve_Chained_RejectAndContingentConnection()
        {
            using TapeTestRig rig = SwitchRig();
            rig.Ccw(0x7D00, Nop, 0, TapeTestRig.CC, 1);
            rig.Ccw(0x7D08, S370TapeCommand.SenseReserve, 0x7000, 0, 24);
            ulong csw = rig.Run(0x7D00);
            Assert.That(TapeTestRig.UnitStatus(csw) & TapeTestRig.UnitCheck, Is.EqualTo(TapeTestRig.UnitCheck));
            Assert.That(rig.Drive.Control.ReservedTo, Is.EqualTo(-1));

            rig.Ccw(0x7E00, Nop, 0, 0, 1);
            Assert.That(rig.StartAt(AddressB, 0x7E00), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(ShortBusy), "contingent connection held for A");

            // Another unit on the same interface gets the short busy too, the connection kept.
            rig.AddDrive(0x481, S370TapeProfile.Ibm3420Model8());
            rig.Ccw(0x7F00, S370TapeCommand.Read, 0x7000, TapeTestRig.SLI, 4);
            Assert.That(rig.StartAt(0x481, 0x7F00), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(ShortBusy), "MLM 58-012, MAP 13-240");

            byte[] sense = rig.Sense();
            Assert.That(sense[0] & 0x80, Is.EqualTo(0x80), "command reject");
            ushort at = rig.WaitAny(out csw);
            Assert.That(at, Is.EqualTo(AddressB));
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(ControlUnitEnd));
        }

        /// <summary>
        /// Backspace Block on A holds the 3803 until its device end is taken (page 24): B gets
        /// the short busy, then the Control Unit End after A's device end.
        /// </summary>
        [Test]
        public void ControlOperationOnA_ShortBusyToB_ThenControlUnitEndAfterDeviceEnd()
        {
            using TapeTestRig rig = SwitchRig();
            rig.Bytes(0x10000, TapeTestRig.Fill(1, 4000));
            rig.Ccw(0x7D00, S370TapeCommand.Write, 0x10000, 0, 4000);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x7D00)), Is.EqualTo(TapeTestRig.CeDe));

            rig.Ccw(0x7D10, S370TapeCommand.BackspaceBlock, 0, TapeTestRig.SLI, 1);
            Assert.That(rig.StartAt(TapeTestRig.Address, 0x7D10), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(TapeTestRig.ChannelEnd));
            rig.Ccw(0x7E00, Nop, 0, 0, 1);
            Assert.That(rig.StartAt(AddressB, 0x7E00), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(ShortBusy));
            rig.Tick(10_000);
            Assert.That(rig.Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False, "nothing before the backspace ends");

            // The channel takes A's device end into its subchannel before the control frees the
            // switch, so both are queued at the same time; the channel picks the order it presents them.
            bool deviceEndOnA = false;
            bool controlUnitEndOnB = false;
            for (int i = 0; i < 4; i++)
            {
                ushort at = rig.WaitAny(out ulong csw);
                byte status = TapeTestRig.UnitStatus(csw);
                if (at == TapeTestRig.Address && (status & DeviceEnd) != 0) deviceEndOnA = true;
                if (at == AddressB)
                {
                    Assert.That(status, Is.EqualTo(ControlUnitEnd));
                    controlUnitEndOnB = true;
                }

                if (deviceEndOnA && controlUnitEndOnB) return;
            }

            Assert.Fail("A's device end and B's Control Unit End: " + deviceEndOnA + ", " + controlUnitEndOnB);
        }

        /// <summary>
        /// Device end goes to the interface that started the operation (MLM 58-012): a Rewind
        /// from B ends at X'580'; A addressing the rewinding unit gets plain busy (page 37).
        /// </summary>
        [Test]
        public void RewindFromB_DeviceEndOnB_AGetsBusy()
        {
            using TapeTestRig rig = SwitchRig();
            rig.Bytes(0x10000, TapeTestRig.Fill(1, 30000));
            for (int i = 0; i < 4; i++)
            {
                rig.Ccw(0x7D00, S370TapeCommand.Write, 0x10000, 0, 30000);
                Assert.That(TapeTestRig.UnitStatus(rig.Run(0x7D00)), Is.EqualTo(TapeTestRig.CeDe));
            }

            rig.Ccw(0x7E00, S370TapeCommand.Rewind, 0, TapeTestRig.SLI, 1);
            Assert.That(rig.StartAt(AddressB, 0x7E00), Is.EqualTo(1));
            ulong csw = rig.ReadCsw();
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.ChannelEnd));
            ushort at;
            Assert.That(rig.Drive.Busy, Is.False, "A's channel sees no busy before selection");

            rig.Ccw(0x7D00, Nop, 0, 0, 1);
            Assert.That(rig.StartAt(TapeTestRig.Address, 0x7D00), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(TapeTestRig.Busy));

            bool sawDeviceEnd = (TapeTestRig.UnitStatus(csw) & DeviceEnd) != 0;
            while (!sawDeviceEnd)
            {
                at = rig.WaitAny(out csw);
                Assert.That(at, Is.EqualTo(AddressB), "device end goes to interface B");
                sawDeviceEnd = (TapeTestRig.UnitStatus(csw) & DeviceEnd) != 0;
            }

            Assert.That(rig.Drive.Position, Is.EqualTo(0));
        }

        /// <summary>Sense Reserve without the two-channel switch is command reject (page 24).</summary>
        [Test]
        public void SenseReserve_WithoutSwitch_Reject_AndNoSecondPath()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm3420Model8());
            rig.Ccw(0x7D00, S370TapeCommand.SenseReserve, 0x7000, 0, 24);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x7D00)) & TapeTestRig.UnitCheck, Is.EqualTo(TapeTestRig.UnitCheck));
            Assert.That(rig.Drive.PathCount, Is.EqualTo(1), "one channel interface without the switch");
            Assert.Throws<System.ArgumentOutOfRangeException>(() => rig.Channels.Attach(AddressB, rig.Drive, 1));
            Assert.Throws<System.ArgumentException>(() => _ = new S370TapeControl(S370TapeControlModel.Ibm2803Model2, false, false, twoChannelSwitch: true));
        }

        /// <summary>
        /// 2804 (A22-6866-4 page 28): Write Tape Mark from A on unit 0 occupies the write section;
        /// B gets control unit busy for a write-type command on unit 1 (command interference) and
        /// for any command on unit 0 (address interference), a read-section command on unit 1
        /// runs, and B gets a Control Unit End alone when A goes idle.
        /// </summary>
        [Test]
        public void Simultaneous2804_Interference_AndControlUnitEnd()
        {
            S370TapeControl control = new S370TapeControl(S370TapeControlModel.Ibm2804Model2, false, false);
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(5), control);
            rig.Channels.InstallChannel(5);
            S370TapeDrive second = rig.AddDrive(0x481, S370TapeProfile.Ibm2401(5));
            rig.Channels.Attach(AddressB, rig.Drive, 1);
            rig.Channels.Attach(0x581, second, 1);

            rig.Ccw(0x7D00, S370TapeCommand.WriteTapeMark, 0, TapeTestRig.SLI, 1);
            Assert.That(rig.StartAt(TapeTestRig.Address, 0x7D00), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(TapeTestRig.ChannelEnd));

            rig.Ccw(0x7E00, S370TapeCommand.WriteTapeMark, 0, TapeTestRig.SLI, 1);
            Assert.That(rig.StartAt(0x581, 0x7E00), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(ShortBusy), "command interference");

            rig.Ccw(0x7E10, Nop, 0, 0, 1);
            Assert.That(rig.StartAt(AddressB, 0x7E10), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(ShortBusy), "address interference");

            rig.Ccw(0x7E20, 0xCB, 0, 0, 1);
            Assert.That(rig.StartAt(0x581, 0x7E20), Is.LessThan(2), "mode set is taken");
            Assert.That(control.NineTrackMode, Is.EqualTo(S370TapeDensity.PhaseEncoded1600), "B's mode set does not change A's (page 28)");
            rig.Tick(10_000);
            Assert.That(rig.Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False, "nothing before the tape mark is written");

            // The channel takes A's device end into its subchannel before the control frees the
            // switch, so both are queued at the same time; the channel picks the order it presents them.
            bool deviceEndOnA = false;
            bool controlUnitEndOnB = false;
            for (int i = 0; i < 6; i++)
            {
                ushort at = rig.WaitAny(out ulong csw);
                byte status = TapeTestRig.UnitStatus(csw);
                if (at == TapeTestRig.Address && (status & DeviceEnd) != 0) deviceEndOnA = true;
                if (at == AddressB || at == 0x581)
                {
                    Assert.That(status, Is.EqualTo(ControlUnitEnd));
                    controlUnitEndOnB = true;
                }

                if (deviceEndOnA && controlUnitEndOnB) return;
            }

            Assert.Fail("A's device end and B's Control Unit End: " + deviceEndOnA + ", " + controlUnitEndOnB);
        }

        private static TapeTestRig SwitchRig()
        {
            TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm3420Model8(), new S370TapeControl(sevenTrackFeature: false, twoChannelSwitch: true));
            rig.Channels.InstallChannel(5);
            rig.Channels.Attach(AddressB, rig.Drive, 1);
            return rig;
        }
    }
}
