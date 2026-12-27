//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Reflection;
using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests;

/// <summary>
/// The three parts the Norsk Data SCSI disc card and its Tandberg tape drive need from the target
/// state machine: ending a data phase early, the call a target gets on a bus reset, and the trace
/// switch.
/// </summary>
[TestFixture]
[Category("SCSI")]
public class EndDataPhaseAndBusResetTests
{
    [Test]
    public void EndDataPhase_InDataIn_GoesToNextQueuedPhase_AndKeepsTheByteHandshake()
    {
        SCSIBus bus = new();
        SCSIFullDevice dev = new(bus, scsi_id: 0);
        dev.regs.scsi_state = SCSIFullDevice.STATE.TARGET_WAIT_DATA_IN_BYTE | SCSIFullDevice.STATE.SEND_BYTE_T_WAIT_ACK_1;

        dev.scsi_end_data_phase();

        Assert.That(dev.regs.scsi_state,
            Is.EqualTo(SCSIFullDevice.STATE.TARGET_NEXT_CONTROL | SCSIFullDevice.STATE.SEND_BYTE_T_WAIT_ACK_1));
    }

    [Test]
    public void EndDataPhase_InDataOut_GoesToNextQueuedPhase_AndKeepsTheByteHandshake()
    {
        SCSIBus bus = new();
        SCSIFullDevice dev = new(bus, scsi_id: 0);
        dev.regs.scsi_state = SCSIFullDevice.STATE.TARGET_WAIT_DATA_OUT_BYTE | SCSIFullDevice.STATE.RECV_BYTE_T_WAIT_ACK_0;

        dev.scsi_end_data_phase();

        Assert.That(dev.regs.scsi_state,
            Is.EqualTo(SCSIFullDevice.STATE.TARGET_NEXT_CONTROL | SCSIFullDevice.STATE.RECV_BYTE_T_WAIT_ACK_0));
    }

    [Test]
    public void EndDataPhase_OutsideADataPhase_ChangesNothing()
    {
        SCSIBus bus = new();
        SCSIFullDevice dev = new(bus, scsi_id: 0);
        dev.regs.scsi_state = SCSIFullDevice.STATE.TARGET_WAIT_CMD_BYTE | SCSIFullDevice.STATE.RECV_BYTE_T_WAIT_ACK_1;

        dev.scsi_end_data_phase();

        Assert.That(dev.regs.scsi_state,
            Is.EqualTo(SCSIFullDevice.STATE.TARGET_WAIT_CMD_BYTE | SCSIFullDevice.STATE.RECV_BYTE_T_WAIT_ACK_1));
    }

    [Test]
    public void BusReset_CallsTheTargetsHookOnce_AndADeviceResetAloneDoesNot()
    {
        SCSIBus bus = new();
        CountingTarget target = new(bus, 0);
        ResetDriver driver = new(bus, 7);

        // What a target's constructor does: no bus reset, so no hook.
        target.DeviceReset();
        Assert.That(target.BusResetCalls, Is.EqualTo(0), "a device reset alone is not a bus reset");

        driver.Drive(SCSIControl.S_RST, SCSIControl.S_RST);

        Assert.That(target.BusResetCalls, Is.EqualTo(1), "RST on the bus calls the hook");
        Assert.That(target.DeviceResetCallsWhenHookRan, Is.GreaterThanOrEqualTo(2),
            "the base state is reset before the hook runs");
    }

    [Test]
    public void TraceSwitch_StartsOn_AsInTheCodeItCameFrom_AndCanBeSwitched()
    {
        bool before = SCSIDevice.ScsiTrace;
        try
        {
            Assert.That(before, Is.True);
            SCSIDevice.ScsiTrace = false;
            Assert.That(SCSIDevice.ScsiTrace, Is.False);
        }
        finally
        {
            SCSIDevice.ScsiTrace = before;
        }
    }

    private sealed class CountingTarget : SCSIFullDevice
    {
        public int BusResetCalls;
        public int DeviceResetCalls;
        public int DeviceResetCallsWhenHookRan;

        public CountingTarget(SCSIBus bus, byte scsi_id) : base(bus, scsi_id)
        {
        }

        public override void DeviceReset()
        {
            DeviceResetCalls++;
            base.DeviceReset();
        }

        internal override void scsi_bus_reset()
        {
            BusResetCalls++;
            DeviceResetCallsWhenHookRan = DeviceResetCalls;
        }
    }

    private sealed class ResetDriver : SCSIDevice
    {
        public ResetDriver(SCSIBus bus, byte scsi_id) : base(bus, scsi_id)
        {
            device_name = "DRIVER";
        }

        public override void DeviceStart() { }
        public override void DeviceReset() { }
        public override void scsi_ctrl_changed() { }

        public void Drive(SCSIControl lines, SCSIControl mask)
        {
            typeof(SCSIBus)
                .GetMethod("ControlWrite", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(scsi_bus!, new object[] { scsi_refid, lines, mask });
        }
    }
}
