//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.NDBus.OldFramework.Machine
{
    /// <summary>
    /// Fired when a character device produces output (device → transport).
    /// </summary>
    /// <param name="deviceId">Unique device identifier (e.g., IdentCode)</param>
    /// <param name="outputChar">Character produced by the device</param>
    public delegate void CharacterOutputHandler(int deviceId, char outputChar);

    /// <summary>
    /// Abstraction for terminal-like character devices.
    /// Allows ConnectionManager to route I/O without depending on NDBus types.
    /// </summary>
    public interface ICharacterDevice
    {
        /// <summary>
        /// Unique device identifier (e.g., IdentCode for NDBus terminals).
        /// </summary>
        int DeviceId { get; }

        /// <summary>
        /// Human-readable device name (e.g., "CONSOLE TERMINAL" or "TERMINAL 5/ TET12").
        /// </summary>
        string DeviceName { get; }

        /// <summary>
        /// Whether this device has an active connection (TCP client, console, etc.).
        /// </summary>
        bool IsConnected { get; }

        /// <summary>
        /// Deliver string input to the device (keyboard/telnet input).
        /// Transport → device direction.
        /// </summary>
        /// <param name="data">Input string (may contain multiple characters)</param>
        void ReceiveInput(string data);

        /// <summary>
        /// Deliver a single key press/release to the device.
        /// Transport → device direction.
        /// </summary>
        /// <param name="keycode">Key code value</param>
        /// <param name="keyDown">True for key press, false for key release</param>
        void ReceiveKeyPress(int keycode, bool keyDown);

        /// <summary>
        /// Set the carrier detect state for this device.
        /// True = carrier present (connected), false = no carrier (disconnected).
        /// </summary>
        /// <param name="carrier">Carrier state</param>
        void SetCarrierState(bool carrier);

        /// <summary>
        /// Fired when the device produces character output (device → transport).
        /// ConnectionManager subscribes to this to route output to console/TCP.
        /// </summary>
        event CharacterOutputHandler OnCharacterOutput;
    }
}
