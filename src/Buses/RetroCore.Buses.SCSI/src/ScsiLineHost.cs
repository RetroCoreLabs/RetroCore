//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Tells a line-level host that another device changed a control line of the SCSI bus.
    /// </summary>
    /// <param name="control">The control lines as they are now, the wired-OR of every device.</param>
    /// <param name="data">The data lines as they are now.</param>
    public delegate void ScsiLinesChanged(SCSIControl control, byte data);

    /// <summary>
    /// A seat on a <see cref="SCSIBus"/> for a host that has no SCSI controller chip: its own
    /// program moves every line by hand through plain port pins.
    /// </summary>
    /// <remarks>
    /// The line access of <see cref="SCSIBus"/> is internal to this assembly; the controller
    /// chips reach it as friend assemblies. A board that wires port pins straight to the SCSI
    /// connector (the CMD HD drive: two port chips, firmware does selection and every REQ/ACK
    /// by hand) uses this class instead, so it needs no friend entry and no copy of the bus
    /// plumbing.
    /// What is here is only the seat: read the lines, pull or let go of the host's own lines,
    /// and hear about a change another device made. Which port bit is which line, and any
    /// flip-flop between them, belongs to the board that uses it.
    /// Lines are logical: a set bit means the signal is active (pulled low on the cable).
    /// </remarks>
    public sealed class ScsiLineHost : SCSIDevice
    {
        // ── Events ──

        /// <summary>
        /// Raised when another device changes a control line. Not raised for the host's own
        /// writes (the bus tells every device but the one that wrote).
        /// </summary>
        public event ScsiLinesChanged? OnLinesChanged;

        // ── Constructors ──

        /// <summary>Seats the host on a bus.</summary>
        /// <param name="bus">The bus.</param>
        /// <param name="scsiId">The host's own SCSI ID, 0-7.</param>
        /// <param name="name">Name for logs.</param>
        public ScsiLineHost(SCSIBus bus, byte scsiId, string name)
            : base(bus, scsiId)
        {
            device_name = name;

            // Hear about every control line: the board decides which ones matter to it.
            bus.ControlWait(scsi_refid, SCSIControl.S_ALL, SCSIControl.S_ALL);
        }

        // ── Properties ──

        /// <summary>The control lines of the bus now: the wired-OR of every device.</summary>
        public SCSIControl Control => scsi_bus == null ? 0 : (SCSIControl)scsi_bus.ControlRead();

        /// <summary>The data lines of the bus now: the wired-OR of every device.</summary>
        public byte Data => scsi_bus == null ? (byte)0 : scsi_bus.DataRead();

        // ── Public methods ──

        /// <summary>Pulls or lets go of some of the host's own control lines.</summary>
        /// <param name="lines">The new state of the lines named in <paramref name="mask"/>.</param>
        /// <param name="mask">The lines to change; the host's other lines stay as they are.</param>
        public void SetControl(SCSIControl lines, SCSIControl mask)
        {
            scsi_bus?.ControlWrite(scsi_refid, lines, mask);
        }

        /// <summary>
        /// Puts a byte on the data lines from the host's side. 0 lets go of them, which a host
        /// must do while a target sends.
        /// </summary>
        /// <param name="data">The byte the host drives.</param>
        public void SetData(byte data)
        {
            scsi_bus?.DataWrite(scsi_refid, data);
        }

        /// <summary>Lets go of every line the host holds.</summary>
        public void ReleaseAll()
        {
            SetData(0);
            SetControl(0, SCSIControl.S_ALL);
        }

        /// <inheritdoc/>
        public override void DeviceStart()
        {
        }

        /// <inheritdoc/>
        public override void DeviceReset()
        {
            ReleaseAll();
        }

        /// <inheritdoc/>
        public override void scsi_ctrl_changed()
        {
            OnLinesChanged?.Invoke(Control, Data);
        }
    }
}
