//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Buses.SCSI;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// The computer's end of the SCSI bus for a test: it selects a target, gives a command block and
    /// follows the phases the target asks for, byte by byte with REQ and ACK, as a host adapter does.
    /// </summary>
    internal sealed class TestInitiator : SCSIDevice
    {
        // More bus clocks than any delay of a target here takes. Reaching it means the target hangs.
        private const int MaxClocksForAnAnswer = 10_000_000;

        private readonly SCSIBus _bus;

        /// <summary>
        /// Puts the initiator on the bus as SCSI ID 7.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        public TestInitiator(SCSIBus bus)
            : base(bus, 7)
        {
            _bus = bus;
        }

        /// <summary>
        /// The bytes the target sent in the last command's DATA IN phase.
        /// </summary>
        public byte[] DataIn { get; private set; } = Array.Empty<byte>();

        /// <summary>
        /// How many bytes the target took in the last command's DATA OUT phases.
        /// </summary>
        public int DataOutTaken { get; private set; }

        /// <inheritdoc/>
        public override void DeviceStart()
        {
        }

        /// <inheritdoc/>
        public override void DeviceReset()
        {
        }

        /// <inheritdoc/>
        public override void ControlLinesChanged()
        {
        }

        /// <summary>
        /// Runs one whole command, from selection to bus free.
        /// </summary>
        /// <param name="target">
        /// The target's SCSI ID.
        /// </param>
        /// <param name="cdb">
        /// The command block.
        /// </param>
        /// <param name="dataOut">
        /// What to send if the target asks for data; null for none.
        /// </param>
        /// <returns>
        /// The status byte.
        /// </returns>
        public SCSIStatus Command(byte target, byte[] cdb, byte[]? dataOut = null)
        {
            byte status = 0xFF;
            int cdbAt = 0;
            DataOutTaken = 0;
            using MemoryStream dataIn = new MemoryStream();

            _bus.DataWrite(BusSlot, (byte)((1 << target) | (1 << ScsiId)));
            _bus.ControlWrite(BusSlot, SCSIControl.Select, SCSIControl.Select);
            WaitFor(SCSIControl.Busy, SCSIControl.Busy);
            _bus.DataWrite(BusSlot, 0);
            _bus.ControlWrite(BusSlot, 0, SCSIControl.Select);

            while (WaitForRequestOrBusFree())
            {
                SCSIControl phase = (SCSIControl)_bus.ControlRead() & SCSIControl.PhaseMask;
                if (phase == SCSIControl.PhaseCommand)
                {
                    Give(cdb[cdbAt++]);
                }
                else if (phase == SCSIControl.PhaseDataOut)
                {
                    if (dataOut == null || DataOutTaken >= dataOut.Length)
                        throw new InvalidOperationException($"The target asks for data byte {DataOutTaken}, there is none.");
                    Give(dataOut[DataOutTaken++]);
                }
                else if (phase == SCSIControl.PhaseDataIn)
                {
                    dataIn.WriteByte(Take());
                }
                else if (phase == SCSIControl.PhaseStatus)
                {
                    status = Take();
                }
                else if (phase == SCSIControl.PhaseMessageIn)
                {
                    Take();
                }
                else
                {
                    throw new InvalidOperationException($"Phase {phase} is not one this test's commands have.");
                }
            }

            DataIn = dataIn.ToArray();
            return (SCSIStatus)status;
        }

        private void Give(byte value)
        {
            _bus.DataWrite(BusSlot, value);
            Acknowledge();
            _bus.DataWrite(BusSlot, 0);
        }

        private byte Take()
        {
            byte value = _bus.DataRead();
            Acknowledge();
            return value;
        }

        private void Acknowledge()
        {
            _bus.ControlWrite(BusSlot, SCSIControl.Acknowledge, SCSIControl.Acknowledge);
            WaitFor(0, SCSIControl.Request);
            _bus.ControlWrite(BusSlot, 0, SCSIControl.Acknowledge);
        }

        private bool WaitForRequestOrBusFree()
        {
            for (int i = 0; i < MaxClocksForAnAnswer; i++)
            {
                SCSIControl now = (SCSIControl)_bus.ControlRead();
                if ((now & SCSIControl.Request) != 0) return true;
                if ((now & SCSIControl.Busy) == 0) return false;
                _bus.Clock();
            }
            throw new InvalidOperationException("The target neither asks for a byte nor frees the bus.");
        }

        private void WaitFor(SCSIControl lines, SCSIControl mask)
        {
            for (int i = 0; i < MaxClocksForAnAnswer; i++)
            {
                if (((SCSIControl)_bus.ControlRead() & mask) == lines) return;
                _bus.Clock();
            }
            throw new InvalidOperationException($"The bus lines {mask} never became {lines}.");
        }
    }
}
