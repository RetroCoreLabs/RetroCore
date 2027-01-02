//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// High-level protocol monitor the SCSI bus feeds every control-signal edge.
    /// </summary>
    /// <remarks>
    /// A concrete monitor reconstructs the information-transfer phases and the CDB / data / status /
    /// message bytes from the REQ/ACK handshake. The SCSI analogue of the IEC <c>IIecBusMonitor</c> — an
    /// opt-in diagnostic hook the bus calls only when one is attached.
    /// </remarks>
    public interface IScsiBusMonitor
    {
        /// <summary>
        /// Called by the bus on every control-signal edge.
        /// </summary>
        /// <param name="previous">
        /// The wired-OR control state before this change.
        /// </param>
        /// <param name="current">
        /// The wired-OR control state after this change.
        /// </param>
        /// <param name="data">
        /// The data byte currently on the bus.
        /// </param>
        void OnBusEdge(SCSIControl previous, SCSIControl current, byte data);
    }
}
