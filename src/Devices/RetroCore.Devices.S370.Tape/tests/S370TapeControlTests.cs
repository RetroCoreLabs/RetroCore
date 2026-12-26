//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Devices.S370.Tape.Tests
{
    /// <summary>
    /// One 3803 shared by two tape units, through the real channel subsystem: control unit
    /// busy and Control Unit End (GA32-0021-1 pages 24 and 37).
    /// </summary>
    [TestFixture]
    public sealed class S370TapeControlTests
    {
        private const ushort Second = 0x481;
        private const byte BusyStatusModifier = 0x50;
        private const byte ControlUnitEnd = 0x20;
        private const byte DeviceEnd = 0x04;

        private TapeTestRig _rig = null!;
        private S370TapeDrive _second = null!;

        [SetUp]
        public void SetUp()
        {
            _rig = new TapeTestRig(S370TapeProfile.Ibm3420Model6());
            _second = _rig.AddDrive(Second, S370TapeProfile.Ibm3420Model6());
        }

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void Forward_space_on_one_unit_makes_the_control_busy_for_the_other_and_owes_control_unit_end()
        {
            WriteBlockAndRewind();
            _rig.Ccw(0x100, S370TapeCommand.ForwardSpaceBlock, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.ChannelEnd));
            Assert.That(_rig.Drive.Control.ControlBusy, Is.True);

            // Page 24 / page 37 bit 1: the other unit gets control unit busy.
            _rig.Ccw(0x200, S370TapeCommand.NoOperation, 0, 0, 1);
            Assert.That(_rig.StartAt(Second, 0x200), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(_rig.ReadCsw()), Is.EqualTo(BusyStatusModifier));

            // Page 37 bit 2 item 1: Control Unit End with the device end of the operation.
            ushort from = _rig.WaitAny(out ulong csw);
            Assert.That(from, Is.EqualTo(TapeTestRig.Address));
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(DeviceEnd | ControlUnitEnd));

            // The control is free again.
            Assert.That(_rig.StartAt(Second, 0x200), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(_rig.ReadCsw()), Is.EqualTo(TapeTestRig.CeDe));
        }

        [Test]
        public void Without_a_refused_selection_there_is_no_control_unit_end()
        {
            WriteBlockAndRewind();
            _rig.Ccw(0x100, S370TapeCommand.ForwardSpaceBlock, 0, 0, 1);
            _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(_rig.WaitInterruption()), Is.EqualTo(DeviceEnd));
        }

        [Test]
        public void Forward_space_onto_a_tape_mark_gives_control_unit_end_with_unit_exception()
        {
            _rig.Ccw(0x100, S370TapeCommand.WriteTapeMark, 0, 0, 1);
            _rig.Run(0x100);
            _rig.WaitInterruption();
            Rewind();
            _rig.Ccw(0x100, S370TapeCommand.ForwardSpaceBlock, 0, 0, 1);
            _rig.Run(0x100);

            // Page 37 bit 2 item 2.
            Assert.That(TapeTestRig.UnitStatus(_rig.WaitInterruption()), Is.EqualTo(DeviceEnd | ControlUnitEnd | TapeTestRig.UnitException));
        }

        [Test]
        public void A_ninth_unit_cannot_be_attached()
        {
            S370TapeControl control = new S370TapeControl();
            for (int i = 0; i < S370TapeControl.MaxUnits; i++)
            {
                _ = new S370TapeDrive(S370TapeProfile.Ibm3420Model4(), () => 0, control);
            }

            Assert.Throws<InvalidOperationException>(() => _ = new S370TapeDrive(S370TapeProfile.Ibm3420Model4(), () => 0, control));
        }

        private void WriteBlockAndRewind()
        {
            _rig.Bytes(0x1000, TapeTestRig.Fill(1, 100));
            _rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, TapeTestRig.SLI, 100);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            Rewind();
        }

        private void Rewind()
        {
            _rig.Ccw(0x7E00, S370TapeCommand.Rewind, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x7E00)), Is.EqualTo(TapeTestRig.ChannelEnd));
            Assert.That(TapeTestRig.UnitStatus(_rig.WaitInterruption(tickNs: 100_000)), Is.EqualTo(DeviceEnd));
        }
    }
}
