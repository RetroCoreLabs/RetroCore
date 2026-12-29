//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus.Telnet;

namespace RetroCore.Buses.NDBus.OldFramework.Machine
{
    /// <summary>
    /// Fired when a stream device transmits data (device → modem/network).
    /// Used by ConnectionManager for statistics and trace.
    /// </summary>
    public delegate void StreamDataTransmittedHandler(int deviceId, byte[] data, int length);

    /// <summary>
    /// Abstraction for HDLC and binary stream devices.
    /// The ConnectionManager creates and manages the IModem instance,
    /// injecting it into the device via AttachModem.
    /// </summary>
    public interface IStreamDevice
    {
        /// <summary>
        /// Unique device identifier (e.g., IdentCode for NDBus HDLC).
        /// </summary>
        int DeviceId { get; }

        /// <summary>
        /// Human-readable device name (e.g., "HDLC DMA 1").
        /// </summary>
        string DeviceName { get; }

        /// <summary>
        /// Attach a modem to this stream device for network communication.
        /// The ConnectionManager owns the modem lifecycle.
        /// </summary>
        /// <param name="modem">Modem instance to attach</param>
        void AttachModem(IModem modem);

        /// <summary>
        /// Detach and return the currently attached modem.
        /// Returns null if no modem is attached.
        /// </summary>
        /// <returns>Previously attached modem, or null</returns>
        IModem DetachModem();

        /// <summary>
        /// Fired when this device transmits data to the modem/network.
        /// ConnectionManager subscribes to this for statistics and trace.
        /// </summary>
        event StreamDataTransmittedHandler OnStreamDataTransmitted;
    }
}
