//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;
using RetroCore.Abstractions.Network;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// The settings of one 3270 display station. The machine that attaches the device fills
    /// these from its own machine settings (.ini line and help text); nothing here is read from
    /// an environment variable.
    /// </summary>
    public sealed class Ibm3270Settings
    {
        /// <summary>The lowest model number this device takes (3278 model 2).</summary>
        public const int MinModel = 2;

        /// <summary>The highest model number this device takes (3278 model 5).</summary>
        public const int MaxModel = 5;

        /// <summary>
        /// Gets or sets the TCP port the TN3270 server listens on. 0 lets the operating system
        /// pick a free port (used by the tests). The default 3270 is a choice, not a standard.
        /// </summary>
        public int Port { get; set; } = 3270;

        /// <summary>
        /// Gets or sets where the TN3270 server listens: <c>all</c> (every network card, the
        /// default, Ronny 2026-12-10), <c>local</c> (this computer only), a network card's name
        /// (its IPv4 addresses) or an IPv4 address (<see cref="HostListenAddresses"/>).
        /// </summary>
        public string ListenAddress { get; set; } = HostListenAddresses.All;

        /// <summary>
        /// Gets or sets the display model, 2 to 5. It fixes the alternate screen size
        /// (RFC 1576 section 4: model 2 is 24x80, 3 is 32x80, 4 is 43x80, 5 is 27x132; the
        /// default size is always 24x80), and a TN3270 client must name the same model in its
        /// terminal type (IBM-3278-n or IBM-3279-n).
        /// </summary>
        public int Model { get; set; } = 2;

        /// <summary>
        /// Gets or sets how long, in machine nanoseconds, a data command (Write, Erase/Write,
        /// Read Buffer, Read Modified, Sense, Sense ID) takes before its ending status. No 3274
        /// timing figure is used: the default 0 (ending status at the next scheduler tick) is a
        /// chosen value.
        /// </summary>
        public long CommandNanoseconds { get; set; }

        /// <summary>
        /// Gets or sets how long, in machine nanoseconds, an immediate command that sends
        /// Channel End first (Erase All Unprotected, Select) keeps the device busy before its
        /// Device End (GA23-0061-2 page 3-6). The default 0 (Device End at the next scheduler
        /// tick) is a chosen value.
        /// </summary>
        public long ImmediateCommandNanoseconds { get; set; }

        /// <summary>
        /// Gets or sets how long, in machine nanoseconds, the control-unit-to-device buffer
        /// transfer of a Write, Erase/Write, Erase/Write Alternate or Write Structured Field takes
        /// after its Channel End; the device is busy that long and then presents Device End
        /// (GA23-0061-2 page 3-7: "Normal ending status for a Write ... is Channel End alone. When
        /// the control-unit-to-device buffer transfer is completed ... Device End status is sent
        /// to the channel as asynchronous status"). The default 0 (Device End at the next
        /// scheduler tick) is a chosen value.
        /// </summary>
        public long TransferNanoseconds { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the display station is reached through the
        /// machine's shared serial server (one TCP port for all its terminals) instead of a TN3270
        /// server of its own on <see cref="Port"/> and <see cref="ListenAddress"/>. Default false
        /// here, so a device made on its own keeps its own server; the System/370 machine makes its
        /// 3270s shared unless its device list gives a port.
        /// </summary>
        public bool UseSharedServer { get; set; }

        /// <summary>
        /// Gets or sets the group the station belongs to on the shared serial server, or an empty
        /// string for none (the default). A station in a group is given only to a client asking for
        /// that group (terminal type <c>IBM-3278-2@GROUP</c>). 1 to 8 letters and digits.
        /// </summary>
        public string Group { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether TN3270E (RFC 2355) is offered to the client after
        /// its terminal type; a client that refuses it goes on in plain TN3270. Default false.
        /// </summary>
        public bool Tn3270E { get; set; }

        /// <summary>
        /// Gets or sets the device name a TN3270E client is given (<c>DEVICE-TYPE IS ... CONNECT</c>,
        /// RFC 2355 section 7.1.4) when the station has a TN3270 server of its own: normally its device
        /// address, such as <c>0C0</c>. Through the shared server the endpoint's address is used and
        /// this is not read. 1 to 8 letters and digits; required with <see cref="Tn3270E"/> and an own
        /// server.
        /// </summary>
        public string DeviceName { get; set; } = string.Empty;

        /// <summary>Gets the default screen size in rows (24 for every model, RFC 1576 section 4).</summary>
        public int DefaultRows => 24;

        /// <summary>Gets the default screen size in columns.</summary>
        public int DefaultColumns => 80;

        /// <summary>Gets the alternate screen size in rows for <see cref="Model"/>.</summary>
        public int AlternateRows => AlternateRowsOf(Model);

        /// <summary>Gets the alternate screen size in columns for <see cref="Model"/>.</summary>
        public int AlternateColumns => AlternateColumnsOf(Model);

        /// <summary>The alternate screen size in rows of a 3278 model (RFC 1576 section 4).</summary>
        /// <param name="model">The model, 2 to 5.</param>
        /// <returns>24, 32, 43 or 27.</returns>
        /// <exception cref="InvalidOperationException">The model is not 2 to 5.</exception>
        public static int AlternateRowsOf(int model) => model switch
        {
            2 => 24,
            3 => 32,
            4 => 43,
            5 => 27,
            _ => throw new InvalidOperationException("3270 model " + model + " is not 2 to 5."),
        };

        /// <summary>The alternate screen size in columns of a 3278 model: 132 for model 5, else 80.</summary>
        /// <param name="model">The model, 2 to 5.</param>
        /// <returns>80 or 132.</returns>
        public static int AlternateColumnsOf(int model) => model == 5 ? 132 : 80;

        /// <summary>Check every value; throws on the first wrong one.</summary>
        /// <exception cref="ArgumentOutOfRangeException">A value is outside its range.</exception>
        /// <exception cref="FormatException">The listen address is not an IP address.</exception>
        public void Validate()
        {
            if (Port < 0 || Port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(Port), Port, "The TN3270 port must be 0 to 65535.");
            }

            if (Model < MinModel || Model > MaxModel)
            {
                throw new ArgumentOutOfRangeException(nameof(Model), Model, "The 3270 model must be 2 to 5.");
            }

            if (CommandNanoseconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(CommandNanoseconds), CommandNanoseconds, "Must not be negative.");
            }

            if (ImmediateCommandNanoseconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(ImmediateCommandNanoseconds), ImmediateCommandNanoseconds, "Must not be negative.");
            }

            if (TransferNanoseconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(TransferNanoseconds), TransferNanoseconds, "Must not be negative.");
            }

            if (!HostListenAddresses.TryResolve(ListenAddress, out _, out string listenError))
            {
                throw new FormatException("The TN3270 listen address: " + listenError);
            }

            if (!IsGroupName(Group))
            {
                throw new FormatException("The 3270 group '" + Group + "' must be empty or 1 to 8 letters and digits.");
            }

            if (!IsGroupName(DeviceName))
            {
                throw new FormatException("The 3270 device name '" + DeviceName + "' must be empty or 1 to 8 letters and digits.");
            }

            if (Tn3270E && !UseSharedServer && DeviceName.Length == 0)
            {
                throw new FormatException("TN3270E on the station's own server needs a device name (RFC 2355 section 7.1.4).");
            }
        }

        /// <summary>
        /// True when a text can be a group name: empty (no group), or 1 to 8 letters and digits, so
        /// it can follow <c>@</c> in a terminal type. The length is a chosen limit.
        /// </summary>
        /// <param name="group">The text.</param>
        /// <returns>True when it can be a group name.</returns>
        public static bool IsGroupName(string? group)
        {
            if (group == null) return false;
            if (group.Length > 8) return false;
            for (int i = 0; i < group.Length; i++)
            {
                char c = group[i];
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))) return false;
            }

            return true;
        }
    }
}
