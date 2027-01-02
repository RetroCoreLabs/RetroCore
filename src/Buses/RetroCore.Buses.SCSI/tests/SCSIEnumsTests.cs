//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// Spot-check the byte values of the SCSI enum constants ported into
    /// Buses.SCSI to make sure nothing shifted during the verbatim copy.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class SCSIEnumsTests
    {
        [Test]
        public void SCSIStatus_Values_MatchSCSI2()
        {
            Assert.That((byte)SCSIStatus.Good, Is.EqualTo(0x00));
            Assert.That((byte)SCSIStatus.CheckCondition, Is.EqualTo(0x02));
            Assert.That((byte)SCSIStatus.ConditionMet, Is.EqualTo(0x04));
            Assert.That((byte)SCSIStatus.Busy, Is.EqualTo(0x08));
            Assert.That((byte)SCSIStatus.ReservationConflict, Is.EqualTo(0x18));
            Assert.That((byte)SCSIStatus.CommandTerminated, Is.EqualTo(0x22));
            Assert.That((byte)SCSIStatus.QueueFull, Is.EqualTo(0x28));
        }

        [Test]
        public void SCSISenseKeys_Values_MatchSCSI2()
        {
            Assert.That((byte)SCSISenseKeys.NoSense, Is.EqualTo(0x00));
            Assert.That((byte)SCSISenseKeys.NotReady, Is.EqualTo(0x02));
            Assert.That((byte)SCSISenseKeys.HardwareError, Is.EqualTo(0x04));
            Assert.That((byte)SCSISenseKeys.IllegalRequest, Is.EqualTo(0x05));
            Assert.That((byte)SCSISenseKeys.UnitAttention, Is.EqualTo(0x06));
            Assert.That((byte)SCSISenseKeys.VolumeOverflow, Is.EqualTo(0x0d));
        }

        [Test]
        public void SCSICommands_InquiryAndModeSense_HaveExpectedOpcodes()
        {
            Assert.That((byte)SCSICommands.TestUnitReady, Is.EqualTo(0x00));
            Assert.That((byte)SCSICommands.RequestSense, Is.EqualTo(0x03));
            Assert.That((byte)SCSICommands.Inquiry, Is.EqualTo(0x12));
            Assert.That((byte)SCSICommands.ModeSense6, Is.EqualTo(0x1a));
            Assert.That((byte)SCSICommands.Read6, Is.EqualTo(0x08));
            Assert.That((byte)SCSICommands.Write6, Is.EqualTo(0x0a));
            Assert.That((byte)SCSICommands.Read10, Is.EqualTo(0x28));
            Assert.That((byte)SCSICommands.Write10, Is.EqualTo(0x2a));
            Assert.That((byte)SCSICommands.ReadCapacity, Is.EqualTo(0x25));
        }

        [Test]
        public void SCSIControl_PhaseDecode_MatchesProtocol()
        {
            // DATA OUT: ¬MSG ¬CD ¬IO = 0
            Assert.That((uint)SCSIControl.PhaseDataOut, Is.EqualTo(0u));
            // DATA IN: ¬MSG ¬CD IO
            Assert.That((uint)SCSIControl.PhaseDataIn, Is.EqualTo((uint)SCSIControl.Input));
            // COMMAND: ¬MSG CD ¬IO
            Assert.That((uint)SCSIControl.PhaseCommand, Is.EqualTo((uint)SCSIControl.Control));
            // STATUS: ¬MSG CD IO
            Assert.That((uint)SCSIControl.PhaseStatus,
                Is.EqualTo((uint)(SCSIControl.Control | SCSIControl.Input)));
            // MSG OUT: MSG CD ¬IO
            Assert.That((uint)SCSIControl.PhaseMessageOut,
                Is.EqualTo((uint)(SCSIControl.Message | SCSIControl.Control)));
            // MSG IN: MSG CD IO
            Assert.That((uint)SCSIControl.PhaseMessageIn,
                Is.EqualTo((uint)(SCSIControl.Message | SCSIControl.Control | SCSIControl.Input)));
            // Phase mask
            Assert.That((uint)SCSIControl.PhaseMask,
                Is.EqualTo((uint)(SCSIControl.Message | SCSIControl.Control | SCSIControl.Input)));
        }

        [Test]
        public void SCSIControl_SignalBits_AreNonOverlapping()
        {
            // The nine wired-OR signals must each occupy a distinct bit position.
            uint allOred = (uint)SCSIControl.Input
                         | (uint)SCSIControl.Control
                         | (uint)SCSIControl.Message
                         | (uint)SCSIControl.Busy
                         | (uint)SCSIControl.Select
                         | (uint)SCSIControl.Request
                         | (uint)SCSIControl.Acknowledge
                         | (uint)SCSIControl.Attention
                         | (uint)SCSIControl.Reset;
            Assert.That(allOred, Is.EqualTo((uint)SCSIControl.All));
        }

        [Test]
        public void SCSIMessages_CommandCompleteIsZero()
        {
            Assert.That((byte)SCSIMessages.CommandComplete, Is.EqualTo(0x00));
            Assert.That((byte)SCSIMessages.Disconnect, Is.EqualTo(0x04));
            Assert.That((byte)SCSIMessages.Abort, Is.EqualTo(0x06));
            Assert.That((byte)SCSIMessages.BusDeviceReset, Is.EqualTo(0x0c));
        }

        [Test]
        public void SBUF_Values_MatchLegacy()
        {
            Assert.That((int)TargetStore.Main, Is.EqualTo(0));
            Assert.That((int)TargetStore.Sense, Is.EqualTo(1));
            Assert.That((int)TargetStore.DiskData, Is.EqualTo(2));
            // Tape uses overlapping ids — deliberate per legacy
            Assert.That((int)TargetStore.TapeData, Is.EqualTo(2));
            Assert.That((int)TargetStore.TapeParameterList, Is.EqualTo(3));
        }
    }
}
