//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;

namespace RetroCore.Devices.S370.Ctc
{
    /// <summary>
    /// Which side of the adapter this machine is. GA22-6983-0 page 5: "The channel X designation
    /// is applied to the channel of the system in which the adapter is physically located and
    /// powered." Here the X side holds the adapter's state; the Y side asks it over the link.
    /// </summary>
    public enum CtcSide
    {
        /// <summary>Channel X: the adapter is in this machine.</summary>
        X = 0,

        /// <summary>Channel Y: the other machine's channel.</summary>
        Y = 1,
    }

    /// <summary>
    /// Settings of one side of a channel-to-channel adapter carried over TCP between two emulators
    /// (<see cref="S370CtcAdapter"/>). One side listens, the other connects; which one listens does
    /// not depend on which is X.
    /// </summary>
    public sealed class CtcSettings
    {
        /// <summary>Gets or sets which side of the adapter this machine is. Default X.</summary>
        public CtcSide Side { get; set; } = CtcSide.X;

        /// <summary>Gets or sets the address to listen on. Default 127.0.0.1.</summary>
        public string ListenAddress { get; set; } = "127.0.0.1";

        /// <summary>
        /// Gets or sets the TCP port to listen on for the other machine; -1 (the default) does not
        /// listen. 0 takes any free port (see <see cref="S370CtcAdapter.ListenPort"/>).
        /// </summary>
        public int ListenPort { get; set; } = -1;

        /// <summary>Gets or sets the host to connect to, or null to not connect.</summary>
        public string? ConnectHost { get; set; }

        /// <summary>Gets or sets the TCP port to connect to.</summary>
        public int ConnectPort { get; set; }

        /// <summary>
        /// Gets or sets how long the Y side waits for the X side to answer a command, in
        /// milliseconds; no answer in that time drops the link. Default 5000, a chosen value.
        /// </summary>
        public int RequestTimeoutMilliseconds { get; set; } = 5000;

        /// <summary>Gets or sets how long the connecting side waits between attempts, in milliseconds. Default 1000, a chosen value.</summary>
        public int ConnectRetryMilliseconds { get; set; } = 1000;

        /// <summary>
        /// Gets or sets a value indicating whether the adapter is plugwired for high-speed data
        /// mode (GA22-6983-0 page 6): the adapter then takes two bytes from the writing channel
        /// before the reading channel can stop the transfer (page 13 note), so the writer gives two
        /// bytes more than the reader takes when the reader stops first (page 10, page 13 row 5).
        /// Default false (normal mode). X side only: the plugwiring is in the adapter, which is in
        /// the X system (page 5).
        /// </summary>
        /// <remarks>
        /// Page 6: the mode may be used only when channels X and Y are both block multiplexer
        /// channels ("Otherwise, the high-speed data mode cannot be used"). The adapter cannot
        /// check that: the channel package does not tell a device what kind of channel it is on.
        /// Setting it on other channels is a configuration error the adapter cannot see.
        /// </remarks>
        public bool HighSpeedDataMode { get; set; }

        /// <summary>
        /// Gets or sets the position of the I/O interface switch when the adapter starts
        /// (GA22-6983-0 page 11, Figure 2): true is ENBL (the default), false is DSBL. It is an
        /// operator control and can be moved later with <see cref="S370CtcAdapter.SetInterfaceSwitch"/>.
        /// X side only: the switch is on the operator's console (page 11), taken as the console of
        /// the X system, where the adapter is (page 5).
        /// </summary>
        public bool InterfaceSwitchEnabled { get; set; } = true;

        /// <summary>Check the settings.</summary>
        /// <exception cref="ArgumentException">Not exactly one of listen and connect, a value out of range, or an X-side-only setting on the Y side.</exception>
        public void Validate()
        {
            if (Side == CtcSide.Y && (HighSpeedDataMode || !InterfaceSwitchEnabled))
            {
                throw new ArgumentException("High-speed data mode and the I/O interface switch belong to the adapter, which is in the X system (GA22-6983-0 pages 5, 6, 11); set them on the X side.");
            }

            bool listen = ListenPort >= 0;
            bool connect = !string.IsNullOrEmpty(ConnectHost);
            if (listen == connect)
            {
                throw new ArgumentException("A channel-to-channel adapter either listens (ListenPort 0 to 65535) or connects (ConnectHost and ConnectPort), not both and not neither.");
            }

            if (ListenPort > 65535)
            {
                throw new ArgumentException("ListenPort " + ListenPort + " is not a TCP port.");
            }

            if (listen && !IPAddress.TryParse(ListenAddress, out _))
            {
                throw new ArgumentException("The listen address '" + ListenAddress + "' is not an IP address.");
            }

            if (connect && (ConnectPort < 1 || ConnectPort > 65535))
            {
                throw new ArgumentException("ConnectPort " + ConnectPort + " is not a TCP port.");
            }

            if (RequestTimeoutMilliseconds < 1 || ConnectRetryMilliseconds < 1)
            {
                throw new ArgumentException("The request timeout and the connect retry time must be at least 1 ms.");
            }
        }
    }
}
