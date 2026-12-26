//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// The station side of a 3270-family channel device (a display station or a printer): what a
    /// TN3270 session tells it. Every method may be called from any thread; the device only queues
    /// the event and handles it on the machine thread.
    /// </summary>
    public interface IStationDevice
    {
        /// <summary>A TN3270 client has finished its negotiation and is in 3270 mode.</summary>
        /// <param name="link">The way to the client.</param>
        void StationConnected(IDisplayStationLink link);

        /// <summary>The client sent one inbound record (TN3270 framing already removed).</summary>
        /// <param name="record">The record; copied.</param>
        void StationRecord(ReadOnlySpan<byte> record);

        /// <summary>The client has gone.</summary>
        /// <param name="link">The link that went.</param>
        void StationDisconnected(IDisplayStationLink link);

        /// <summary>
        /// A TN3270E client answered a record with a RESPONSE message (RFC 2355 section 10.4.1).
        /// "A non-SNA server should ... reflect a NEGATIVE-RESPONSE from the client by setting the
        /// Unit Check Status Bit on, and setting either the Command Reject, Intervention Required,
        /// or Operation Check Sense bit on".
        /// </summary>
        /// <param name="positive">True for POSITIVE-RESPONSE.</param>
        /// <param name="status">The status byte: 0 Command Reject, 1 Intervention Required, 2 Operation Check, 3 Component Disconnected.</param>
        void StationResponse(bool positive, byte status);

        /// <summary>
        /// A TN3270E client sent ERR-COND-CLEARED: the error it reported is over (RFC 2355 section
        /// 10.4.1: "A non-SNA server should set the corresponding bits in the Ending Status and
        /// Sense Condition bytes").
        /// </summary>
        void StationErrorCleared();
    }
}
