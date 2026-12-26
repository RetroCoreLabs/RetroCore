//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Net;
using RetroCore.Devices.S370.Ctc;
using RetroCore.Devices.S370.Display3270;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The 3287 printer type of the device list: one <see cref="Ibm3287Printer"/> on the local
    /// 3274, ticked by the machine's scheduler, printing to a host text file and, when shared,
    /// offered to TN3270 printer clients through the machine's shared serial server.
    /// </summary>
    /// <remarks>
    /// Entry text <c>3287:ADDRESS[:FILE[:CONNECTION[:GROUP[:TN3270E[:PARTNER]]]]]</c>: FILE is the
    /// host text file each printout is added to, or <c>*</c> for none (the printer is then ready
    /// only while a client is attached); CONNECTION is <c>shared</c> (the default, as
    /// <see cref="Ibm3287Settings.UseSharedServer"/>) or <c>none</c>; GROUP is 1-8 letters and
    /// digits or <c>-</c>; TN3270E is <c>on</c> or <c>off</c> (default off, RFC 2355 offered to the
    /// client); PARTNER is the address of the display station this printer is the partner of (a
    /// TN3270E client asking ASSOCIATE with it gets this printer) or <c>-</c> for none.
    /// </remarks>
    public sealed class S370Printer3287DeviceType : IS370DeviceType, IS370DeviceTypeValueCounts
    {
        /// <summary>Type name.</summary>
        public const string TypeName = "3287";

        /// <summary>Connection value: offered through the shared serial server.</summary>
        public const string Shared = "shared";

        /// <summary>Connection value: the output file only.</summary>
        public const string NotShared = "none";

        /// <summary>The values a 3287 entry takes.</summary>
        public const string Declaration = "address:Device address (3 hex digits, such as 0C7):text"
            + ";file:Output file the printouts are added to (* for none):text"
            + ";connection:Shared serial server (shared, or none for the output file only):text"
            + ";group:Group on the shared server (1-8 letters and digits, - for none):text"
            + ";tn3270e:TN3270E for the printer client (on or off):text"
            + ";partner:Address of the partner display station (3 hex digits, - for none):text";

        /// <summary>How file fields become full paths.</summary>
        private readonly S370HostFiles _files;

        /// <summary>Make the type.</summary>
        /// <param name="files">How file fields become full paths.</param>
        public S370Printer3287DeviceType(S370HostFiles files)
        {
            ArgumentNullException.ThrowIfNull(files);
            _files = files;
        }

        /// <inheritdoc/>
        public string Name => TypeName;

        /// <inheritdoc/>
        public string Description => "IBM 3287 printer on a locally attached 3274 control unit (host text file, TN3270 printer client)";

        /// <inheritdoc/>
        public string ParameterDeclaration => Declaration;

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count >= 1 && count <= 6;

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            string connection = entry.ValueOr(2, Shared);
            if (!string.Equals(connection, Shared, StringComparison.OrdinalIgnoreCase) && !string.Equals(connection, NotShared, StringComparison.OrdinalIgnoreCase))
            {
                error = "the connection must be shared or none, not '" + connection + "'.";
                return false;
            }

            if (!Ibm3270Settings.IsGroupName(S370Tn3270Values.Group(entry.ValueOr(3, S370Tn3270Values.None))))
            {
                error = "the group must be 1 to 8 letters and digits, or - for none, not '" + entry.ValueOr(3, S370Tn3270Values.None) + "'.";
                return false;
            }

            if (!S370Tn3270Values.CheckOnOff(entry.ValueOr(4, S370Tn3270Values.Off), out error)) return false;

            string partner = entry.ValueOr(5, S370Tn3270Values.None);
            if (partner != S370Tn3270Values.None)
            {
                try
                {
                    S370DeviceEntry.ParseAddress(partner.ToUpperInvariant());
                }
                catch (ArgumentException)
                {
                    error = "the partner display must be a device address of 3 hex digits, or - for none, not '" + partner + "'.";
                    return false;
                }
            }

            return _files.CheckOutput(entry.ValueOr(1, S370HostFiles.NoFile), out error);
        }

        /// <inheritdoc/>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            string file = entry.ValueOr(1, S370HostFiles.NoFile);
            string partner = entry.ValueOr(5, S370Tn3270Values.None);
            Ibm3287Settings settings = new Ibm3287Settings
            {
                OutputFile = S370HostFiles.IsNone(file) ? null : _files.Resolve(file),
                UseSharedServer = string.Equals(entry.ValueOr(2, Shared), Shared, StringComparison.OrdinalIgnoreCase),
                Group = S370Tn3270Values.Group(entry.ValueOr(3, S370Tn3270Values.None)),
                Tn3270E = S370Tn3270Values.IsOn(entry.ValueOr(4, S370Tn3270Values.Off)),
                PartnerDisplay = partner == S370Tn3270Values.None ? string.Empty : partner.ToUpperInvariant(),
            };
            Ibm3287Printer printer = new Ibm3287Printer(settings);
            Tn3270SharedEndpoint? endpoint = settings.UseSharedServer ? new Tn3270SharedEndpoint(printer, settings, entry.AddressText) : null;
            return new S370InstalledDevice(entry, printer, null, printer, null, endpoint);
        }
    }

    /// <summary>Values shared by the 3270 and 3287 entries.</summary>
    internal static class S370Tn3270Values
    {
        /// <summary>The value of a field that means none (a field cannot be empty).</summary>
        public const string None = "-";

        /// <summary>On.</summary>
        public const string On = "on";

        /// <summary>Off.</summary>
        public const string Off = "off";

        /// <summary>A group value with <see cref="None"/> read as empty.</summary>
        /// <param name="text">The value.</param>
        /// <returns>The group, upper case, or empty.</returns>
        public static string Group(string text) => text == None ? string.Empty : text.ToUpperInvariant();

        /// <summary>True for <see cref="On"/>.</summary>
        /// <param name="text">The value.</param>
        /// <returns>True when on.</returns>
        public static bool IsOn(string text) => string.Equals(text, On, StringComparison.OrdinalIgnoreCase);

        /// <summary>Check an on/off value.</summary>
        /// <param name="text">The value.</param>
        /// <param name="error">What is wrong, in plain words.</param>
        /// <returns>True when on or off.</returns>
        public static bool CheckOnOff(string text, out string error)
        {
            if (IsOn(text) || string.Equals(text, Off, StringComparison.OrdinalIgnoreCase))
            {
                error = string.Empty;
                return true;
            }

            error = "TN3270E must be on or off, not '" + text + "'.";
            return false;
        }
    }

    /// <summary>
    /// The channel-to-channel adapter type of the device list (type <c>3088</c>): one side of an
    /// <see cref="S370CtcAdapter"/>, joined to the other machine over TCP, ticked by the machine's
    /// scheduler.
    /// </summary>
    /// <remarks>
    /// Entry text <c>3088:ADDRESS:SIDE:MODE:HOST:PORT[:SPEED]</c>: SIDE is X (the side that holds
    /// the adapter, GA22-6983-0 page 5) or Y; MODE is <c>listen</c> (HOST is the address listened on,
    /// PORT 0-65535, 0 = any free one) or <c>connect</c> (HOST and PORT of the other machine, port
    /// 1-65535); SPEED is <c>normal</c> (the default) or <c>high</c>, high-speed data mode, X side
    /// only (page 6). Which side listens is separate from which side it is. The link starts the
    /// first time the machine runs and stops when the machine is disposed; a port that cannot be
    /// listened on is reported in the machine's <c>Problems</c>.
    /// </remarks>
    public sealed class S370CtcDeviceType : IS370DeviceType, IS370DeviceTypeValueCounts
    {
        /// <summary>Type name: the number configuration lists use for a channel-to-channel device.</summary>
        public const string TypeName = "3088";

        /// <summary>Mode value: listen for the other machine.</summary>
        public const string Listen = "listen";

        /// <summary>Mode value: connect to the other machine.</summary>
        public const string Connect = "connect";

        /// <summary>Speed value: normal data mode.</summary>
        public const string Normal = "normal";

        /// <summary>Speed value: high-speed data mode.</summary>
        public const string High = "high";

        /// <summary>The values a CTC entry takes.</summary>
        public const string Declaration = "address:Device address (3 hex digits, such as 610):text"
            + ";side:Side (X holds the adapter, or Y):text"
            + ";mode:Link (listen, or connect to the other machine):text"
            + ";host:Listen address, or the other machine's host name:text"
            + ";port:TCP port (0 listens on any free port):int:0:65535"
            + ";speed:Data mode (normal, or high on the X side):text";

        /// <inheritdoc/>
        public string Name => TypeName;

        /// <inheritdoc/>
        public string Description => "IBM System/370 channel-to-channel adapter, one side, linked to another machine over TCP";

        /// <inheritdoc/>
        public string ParameterDeclaration => Declaration;

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count == 5 || count == 6;

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            try
            {
                Settings(entry).Validate();
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <inheritdoc/>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            S370CtcAdapter adapter = new S370CtcAdapter(Settings(entry));
            return new S370InstalledDevice(entry, adapter, null, adapter, new S370CtcLinkService(adapter, "Channel-to-channel link for " + entry.AddressText));
        }

        /// <summary>Read the entry into adapter settings.</summary>
        /// <param name="entry">The entry.</param>
        /// <returns>The settings, not yet validated.</returns>
        /// <exception cref="ArgumentException">A side, mode or speed that is not one of the values.</exception>
        private static CtcSettings Settings(S370DeviceEntry entry)
        {
            CtcSettings s = new CtcSettings();
            string side = entry.ValueOr(1, string.Empty);
            if (string.Equals(side, "X", StringComparison.OrdinalIgnoreCase)) s.Side = CtcSide.X;
            else if (string.Equals(side, "Y", StringComparison.OrdinalIgnoreCase)) s.Side = CtcSide.Y;
            else throw new ArgumentException("the side must be X or Y, not '" + side + "'.");

            string mode = entry.ValueOr(2, string.Empty);
            string host = entry.ValueOr(3, string.Empty);
            int port = int.Parse(entry.ValueOr(4, "0"), NumberStyles.None, CultureInfo.InvariantCulture);
            if (string.Equals(mode, Listen, StringComparison.OrdinalIgnoreCase))
            {
                if (!IPAddress.TryParse(host, out _)) throw new ArgumentException("the listen address must be an IP address such as 127.0.0.1, not '" + host + "'.");
                s.ListenAddress = host;
                s.ListenPort = port;
            }
            else if (string.Equals(mode, Connect, StringComparison.OrdinalIgnoreCase))
            {
                s.ConnectHost = host;
                s.ConnectPort = port;
            }
            else
            {
                throw new ArgumentException("the link must be listen or connect, not '" + mode + "'.");
            }

            string speed = entry.ValueOr(5, Normal);
            if (string.Equals(speed, High, StringComparison.OrdinalIgnoreCase)) s.HighSpeedDataMode = true;
            else if (!string.Equals(speed, Normal, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("the data mode must be normal or high, not '" + speed + "'.");
            return s;
        }
    }

    /// <summary>A CTC adapter's TCP link as a host service: starts with the machine's first run, closes with the machine.</summary>
    public sealed class S370CtcLinkService : IS370HostService, IS370ProblemSource
    {
        /// <summary>The adapter.</summary>
        private readonly S370CtcAdapter _adapter;

        /// <summary>Wrap an adapter.</summary>
        /// <param name="adapter">The adapter, not started.</param>
        /// <param name="name">Name for messages.</param>
        public S370CtcLinkService(S370CtcAdapter adapter, string name)
        {
            ArgumentNullException.ThrowIfNull(adapter);
            _adapter = adapter;
            Name = name;

            // Raised on the link's thread (or the machine thread); passed on with the service's name.
            _adapter.Problem += OnProblem;
        }

        /// <inheritdoc/>
        public event S370ProblemReported? ProblemReported;

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>Gets the adapter.</summary>
        public S370CtcAdapter Adapter => _adapter;

        /// <inheritdoc/>
        public void Start() => _adapter.Start();

        /// <inheritdoc/>
        public void Dispose() => _adapter.Dispose();

        /// <summary>The adapter or its link met a problem: report it with this service's name.</summary>
        /// <param name="message">What, in plain words.</param>
        private void OnProblem(string message) => ProblemReported?.Invoke(Name + ": " + message);
    }
}
