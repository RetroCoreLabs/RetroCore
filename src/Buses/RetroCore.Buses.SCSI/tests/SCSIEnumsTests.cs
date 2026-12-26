//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests;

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
        Assert.That((byte)SCSIStatus.SS_GOOD, Is.EqualTo(0x00));
        Assert.That((byte)SCSIStatus.SS_CHECK_CONDITION, Is.EqualTo(0x02));
        Assert.That((byte)SCSIStatus.SS_CONDITION_MET, Is.EqualTo(0x04));
        Assert.That((byte)SCSIStatus.SS_BUSY, Is.EqualTo(0x08));
        Assert.That((byte)SCSIStatus.SS_RESV_CONFLICT, Is.EqualTo(0x18));
        Assert.That((byte)SCSIStatus.SS_TERMINATED, Is.EqualTo(0x22));
        Assert.That((byte)SCSIStatus.SS_QUEUE_FULL, Is.EqualTo(0x28));
    }

    [Test]
    public void SCSISenseKeys_Values_MatchSCSI2()
    {
        Assert.That((byte)SCSISenseKeys.SK_NO_SENSE, Is.EqualTo(0x00));
        Assert.That((byte)SCSISenseKeys.SK_NOT_READY, Is.EqualTo(0x02));
        Assert.That((byte)SCSISenseKeys.SK_HARDWARE_ERROR, Is.EqualTo(0x04));
        Assert.That((byte)SCSISenseKeys.SK_ILLEGAL_REQUEST, Is.EqualTo(0x05));
        Assert.That((byte)SCSISenseKeys.SK_UNIT_ATTENTION, Is.EqualTo(0x06));
        Assert.That((byte)SCSISenseKeys.SK_VOLUME_OVERFLOW, Is.EqualTo(0x0d));
        Assert.That((byte)SCSISenseKeys.SK_COMPLETED, Is.EqualTo(0x0f));
    }

    [Test]
    public void SCSICommands_InquiryAndModeSense_HaveExpectedOpcodes()
    {
        Assert.That((byte)SCSICommands.SC_TEST_UNIT_READY, Is.EqualTo(0x00));
        Assert.That((byte)SCSICommands.SC_REQUEST_SENSE, Is.EqualTo(0x03));
        Assert.That((byte)SCSICommands.SC_INQUIRY, Is.EqualTo(0x12));
        Assert.That((byte)SCSICommands.SC_MODE_SENSE_6, Is.EqualTo(0x1a));
        Assert.That((byte)SCSICommands.SC_READ_6, Is.EqualTo(0x08));
        Assert.That((byte)SCSICommands.SC_WRITE_6, Is.EqualTo(0x0a));
        Assert.That((byte)SCSICommands.SC_READ_10, Is.EqualTo(0x28));
        Assert.That((byte)SCSICommands.SC_WRITE_10, Is.EqualTo(0x2a));
        Assert.That((byte)SCSICommands.SC_READ_CAPACITY, Is.EqualTo(0x25));
    }

    [Test]
    public void SCSIControl_PhaseDecode_MatchesProtocol()
    {
        // DATA OUT: ¬MSG ¬CD ¬IO = 0
        Assert.That((uint)SCSIControl.S_PHASE_DATA_OUT, Is.EqualTo(0u));
        // DATA IN: ¬MSG ¬CD IO
        Assert.That((uint)SCSIControl.S_PHASE_DATA_IN, Is.EqualTo((uint)SCSIControl.S_INP));
        // COMMAND: ¬MSG CD ¬IO
        Assert.That((uint)SCSIControl.S_PHASE_COMMAND, Is.EqualTo((uint)SCSIControl.S_CTL));
        // STATUS: ¬MSG CD IO
        Assert.That((uint)SCSIControl.S_PHASE_STATUS,
            Is.EqualTo((uint)(SCSIControl.S_CTL | SCSIControl.S_INP)));
        // MSG OUT: MSG CD ¬IO
        Assert.That((uint)SCSIControl.S_PHASE_MSG_OUT,
            Is.EqualTo((uint)(SCSIControl.S_MSG | SCSIControl.S_CTL)));
        // MSG IN: MSG CD IO
        Assert.That((uint)SCSIControl.S_PHASE_MSG_IN,
            Is.EqualTo((uint)(SCSIControl.S_MSG | SCSIControl.S_CTL | SCSIControl.S_INP)));
        // Phase mask
        Assert.That((uint)SCSIControl.S_PHASE_MASK,
            Is.EqualTo((uint)(SCSIControl.S_MSG | SCSIControl.S_CTL | SCSIControl.S_INP)));
    }

    [Test]
    public void SCSIControl_SignalBits_AreNonOverlapping()
    {
        // The nine wired-OR signals must each occupy a distinct bit position.
        uint allOred = (uint)SCSIControl.S_INP
                     | (uint)SCSIControl.S_CTL
                     | (uint)SCSIControl.S_MSG
                     | (uint)SCSIControl.S_BSY
                     | (uint)SCSIControl.S_SEL
                     | (uint)SCSIControl.S_REQ
                     | (uint)SCSIControl.S_ACK
                     | (uint)SCSIControl.S_ATN
                     | (uint)SCSIControl.S_RST;
        Assert.That(allOred, Is.EqualTo((uint)SCSIControl.S_ALL));
    }

    [Test]
    public void SCSIMessages_CommandCompleteIsZero()
    {
        Assert.That((byte)SCSIMessages.SM_COMMAND_COMPLETE, Is.EqualTo(0x00));
        Assert.That((byte)SCSIMessages.SM_DISCONNECT, Is.EqualTo(0x04));
        Assert.That((byte)SCSIMessages.SM_ABORT, Is.EqualTo(0x06));
        Assert.That((byte)SCSIMessages.SM_BUS_DEVICE_RESET, Is.EqualTo(0x0c));
    }

    [Test]
    public void SBUF_Values_MatchLegacy()
    {
        Assert.That((int)SBUF.SBUF_MAIN, Is.EqualTo(0));
        Assert.That((int)SBUF.SBUF_SENSE, Is.EqualTo(1));
        Assert.That((int)SBUF.SBUF_DATA, Is.EqualTo(2));
        // Tape uses overlapping ids — deliberate per legacy
        Assert.That((int)SBUF.TAPE_RW_BUF_ID, Is.EqualTo(2));
        Assert.That((int)SBUF.TAPE_PL_BUF_ID, Is.EqualTo(3));
    }
}
