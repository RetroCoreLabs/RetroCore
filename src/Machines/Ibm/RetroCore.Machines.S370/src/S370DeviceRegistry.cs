//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RetroCore.Devices.S370.Console;
using RetroCore.Devices.S370.Display3270;
using RetroCore.Abstractions.Network;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The device types a machine's device list can name, looked up by name.
    /// </summary>
    /// <remarks>
    /// <para>Each device kind registers one <see cref="IS370DeviceType"/>; the machine builds every
    /// list entry by looking up its type here (s370-channels-devices-plan.md, "Pluggable device
    /// handlers looked up by type name"). <see cref="CreateStandard"/> holds the types of the
    /// device packages this machine package references; more can be added with
    /// <see cref="Register"/> before the device list is applied.</para>
    /// <para>The machine setting's dropdown (<see cref="S370DeviceOptions.Values"/>) is a fixed
    /// list in an attribute, so a type added at run time can be used in an argument or .ini line
    /// but does not appear in the dropdown.</para>
    /// </remarks>
    public sealed class S370DeviceRegistry
    {
        /// <summary>The types by name, without regard to case.</summary>
        private readonly Dictionary<string, IS370DeviceType> _types = new Dictionary<string, IS370DeviceType>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The names in the order they were registered.</summary>
        private readonly List<string> _names = new List<string>();

        /// <summary>Gets the registered names in order.</summary>
        public IReadOnlyList<string> Names => _names;

        /// <summary>Gets the registered names joined by commas, for messages.</summary>
        public string NamesText
        {
            get
            {
                StringBuilder text = new StringBuilder();
                for (int i = 0; i < _names.Count; i++)
                {
                    if (i > 0) text.Append(", ");
                    text.Append(_names[i]);
                }

                return text.ToString();
            }
        }

        /// <summary>
        /// A registry with the console printer-keyboards (3215, 3210, 1052) and the 3270
        /// display station. The disk types need the machine's clock and media folder, so the
        /// machine adds them itself (<see cref="S370DasdDeviceType.RegisterAll"/>).
        /// </summary>
        /// <returns>The registry.</returns>
        public static S370DeviceRegistry CreateStandard()
        {
            S370DeviceRegistry registry = new S370DeviceRegistry();
            registry.Register(new S370ConsoleDeviceType(S370ConsoleDeviceType.Name3215, S370ConsoleModel.Ibm3215,
                "IBM 3215 console printer-keyboard (System/370 operator console)"));
            registry.Register(new S370ConsoleDeviceType(S370ConsoleDeviceType.Name3210, S370ConsoleModel.Ibm3210,
                "IBM 3210 Model 1 console printer-keyboard"));
            registry.Register(new S370ConsoleDeviceType(S370ConsoleDeviceType.Name1052, S370ConsoleModel.Ibm1052,
                "IBM 1052 Model 7 printer-keyboard (System/360 operator console)"));
            registry.Register(new S370Display3270DeviceType());
            return registry;
        }

        /// <summary>Add a device type.</summary>
        /// <param name="type">The type.</param>
        /// <exception cref="ArgumentException">When a type of that name is already registered.</exception>
        public void Register(IS370DeviceType type)
        {
            ArgumentNullException.ThrowIfNull(type);
            if (string.Equals(type.Name, S370DeviceEntry.NoneText, StringComparison.OrdinalIgnoreCase) || type.Name.IndexOf(':') >= 0)
            {
                throw new ArgumentException("'" + type.Name + "' cannot be a device type name.", nameof(type));
            }

            if (_types.ContainsKey(type.Name))
            {
                throw new ArgumentException("Device type '" + type.Name + "' is already registered.", nameof(type));
            }

            _types.Add(type.Name, type);
            _names.Add(type.Name);
        }

        /// <summary>
        /// Tell every type that keeps something across the entries of a list
        /// (<see cref="IS370DeviceListBuild"/>) that a new device list is about to be built.
        /// </summary>
        public void BeginDeviceList()
        {
            for (int i = 0; i < _names.Count; i++)
            {
                if (_types[_names[i]] is IS370DeviceListBuild build) build.BeginDeviceList();
            }
        }

        /// <summary>Look a type up by name, without regard to case.</summary>
        /// <param name="name">The name.</param>
        /// <param name="type">The type, when found.</param>
        /// <returns>True when found.</returns>
        public bool TryFind(string name, out IS370DeviceType? type) => _types.TryGetValue(name ?? string.Empty, out type);
    }

    /// <summary>
    /// The machine settings that make up the device list: the dropdown values, labels and
    /// per-type fields of the <c>deviceN</c> settings and the choices of the <c>channelN</c>
    /// settings. Constants, so the machine's <see cref="RetroCore.Abstractions.Machines.MachineOptionAttribute"/>s can use them.
    /// </summary>
    public static class S370DeviceOptions
    {
        /// <summary>Number of device list positions (<c>device0</c> to <c>device127</c>). A chosen number (turnkey 5 has 71 devices); raise it if a configuration needs more. The settings window shows the first 16.</summary>
        public const int Positions = 128;

        /// <summary>Setting name prefix of a device list position: <c>device0</c> ... <c>device127</c>.</summary>
        public const string DevicePrefix = "device";

        /// <summary>Setting name prefix of a channel's type: <c>channel0</c> ... <c>channel15</c>.</summary>
        public const string ChannelPrefix = "channel";

        /// <summary>The choices of a device list position.</summary>
        public const string Values = "none|" + S370ConsoleDeviceType.Name3215 + "|" + S370ConsoleDeviceType.Name3210 + "|"
            + S370ConsoleDeviceType.Name1052 + "|" + S370Display3270DeviceType.TypeName
            + "|" + S370DasdDeviceType.Name3330 + "|" + S370DasdDeviceType.Name3350 + "|" + S370DasdDeviceType.Name3380 + "|" + S370DasdDeviceType.Name3390
            + "|" + S370DasdDeviceType.Name3330Model11 + "|" + S370DasdDeviceType.Name3340Model35 + "|" + S370DasdDeviceType.Name3340Model70
            + "|" + S370DasdDeviceType.Name3375 + "|" + S370DasdDeviceType.Name2314 + "|" + S370DasdDeviceType.Name2311
            + "|" + S370DasdDeviceType.Name3350On3830
            + "|" + S370TapeDeviceType.TypeName + "|" + S370Tape2401DeviceType.TypeName
            + "|" + S370CardReaderDeviceType.Name2540R + "|" + S370CardPunchDeviceType.Name2540P
            + "|" + S370CardReaderDeviceType.Name3505 + "|" + S370CardPunchDeviceType.Name3525
            + "|" + S370PrinterDeviceType.Name1403 + "|" + S370PrinterDeviceType.Name3211
            + "|" + S370Printer3287DeviceType.TypeName + "|" + S370CtcDeviceType.TypeName + "|" + S370Comm3705DeviceType.TypeName
            + "|" + S370Tcu2703DeviceType.TypeName;

        /// <summary>Plain-words names of the choices, for the dropdown.</summary>
        public const string Labels = "none=No device"
            + "|3215=3215 console printer-keyboard"
            + "|3210=3210 console printer-keyboard"
            + "|1052=1052 printer-keyboard"
            + "|3270=3270 display station (TN3270 client, shared server or own port)"
            + "|3330=3330 disk drive (CKD image)"
            + "|3350=3350 disk drive (CKD image)"
            + "|3380=3380 disk drive (CKD image)"
            + "|3390=3390 disk drive (CKD image)"
            + "|3330-11=3330 Model 11 disk drive (CKD image)"
            + "|3340-35=3340 disk drive, 35 MB module (CKD image)"
            + "|3340-70=3340 disk drive, 70 MB module (CKD image)"
            + "|3375=3375 disk drive (CKD image)"
            + "|2314=2314 disk drive (CKD image)"
            + "|2311=2311 disk drive (CKD image)"
            + "|3350-3830=3350 disk drive on a 3830 Model 2 control unit (CKD image)"
            + "|3420=3420 tape unit (AWS or HET image)"
            + "|2401=2401 tape unit on a 2803/2804 control (AWS or HET image)"
            + "|2540R=2540 card reader (deck file)"
            + "|2540P=2540 card punch (output file)"
            + "|3505=3505 card reader (deck file or TCP port)"
            + "|3525=3525 card punch (output file)"
            + "|1403=1403 printer (output file)"
            + "|3211=3211 printer (output file)"
            + "|3287=3287 printer (output file, shared serial server)"
            + "|3088=Channel-to-channel adapter (TCP link to another machine)"
            + "|3705=3705 communications controller (needs its ROM file to load, or mode ncp-hle: a high-level emulation of NCP)"
            + "|2703=2703 transmission control (Teletype or 2741 lines on telnet terminals, binary synchronous lines over TCP)";

        /// <summary>The fields each choice needs.</summary>
        public const string Parameters =
            S370ConsoleDeviceType.Name3215 + "=" + S370ConsoleDeviceType.Declaration
            + "|" + S370ConsoleDeviceType.Name3210 + "=" + S370ConsoleDeviceType.Declaration
            + "|" + S370ConsoleDeviceType.Name1052 + "=" + S370ConsoleDeviceType.Declaration
            + "|" + S370Display3270DeviceType.TypeName + "=" + S370Display3270DeviceType.Declaration
            + "|" + S370DasdDeviceType.Name3330 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370DasdDeviceType.Name3350 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370DasdDeviceType.Name3380 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370DasdDeviceType.Name3390 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370DasdDeviceType.Name3330Model11 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370DasdDeviceType.Name3340Model35 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370DasdDeviceType.Name3340Model70 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370DasdDeviceType.Name3375 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370DasdDeviceType.Name2314 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370DasdDeviceType.Name2311 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370DasdDeviceType.Name3350On3830 + "=" + S370DasdDeviceType.Declaration
            + "|" + S370TapeDeviceType.TypeName + "=" + S370TapeDeviceType.Declaration
            + "|" + S370Tape2401DeviceType.TypeName + "=" + S370Tape2401DeviceType.Declaration
            + "|" + S370CardReaderDeviceType.Name2540R + "=" + S370CardReaderDeviceType.Declaration2540R
            + "|" + S370CardPunchDeviceType.Name2540P + "=" + S370CardPunchDeviceType.Declaration2540P
            + "|" + S370CardReaderDeviceType.Name3505 + "=" + S370CardReaderDeviceType.Declaration3505
            + "|" + S370CardPunchDeviceType.Name3525 + "=" + S370CardPunchDeviceType.Declaration3525
            + "|" + S370PrinterDeviceType.Name1403 + "=" + S370PrinterDeviceType.Declaration1403
            + "|" + S370PrinterDeviceType.Name3211 + "=" + S370PrinterDeviceType.Declaration3211
            + "|" + S370Printer3287DeviceType.TypeName + "=" + S370Printer3287DeviceType.Declaration
            + "|" + S370CtcDeviceType.TypeName + "=" + S370CtcDeviceType.Declaration
            + "|" + S370Comm3705DeviceType.TypeName + "=" + S370Comm3705DeviceType.Declaration
            + "|" + S370Tcu2703DeviceType.TypeName + "=" + S370Tcu2703DeviceType.Declaration;

        /// <summary>Help text shared by every device list position.</summary>
        public const string Description = "One device of the device list: a type (3215, 3210 or 1052 console printer-keyboard, 3270 display station, disk, tape, card reader or punch, printer, channel-to-channel adapter, communications controller) "
            + "and its device address as three hex digits (channel, then device: 009 is device 09 on channel 0), then the type's own values. "
            + "Text form TYPE:ADDRESS[:VALUES], for example 3215:009. "
            + "A 3270 takes address, connection, model 2-5, listen address and group: 3270:0C0 alone is a model 2 on the machine's shared serial server (console.mux), "
            + "3270:0C0:shared:2:127.0.0.1:TSO the same in group TSO (a client asks for it as IBM-3278-2@TSO; - is no group), "
            + "3270:0C0:3270:2:all a TN3270 server of its own on port 3270 of every network card (the fourth value counts only for an own port: all, the default; local, this computer only; a network card's name such as Ethernet, its IPv4 addresses; or an IPv4 address). "
            + "A disk (2311, 2314, 3330, 3330-11, 3340-35, 3340-70, 3350, 3375, 3380, 3390, and 3350-3830 = a 3350 on a 3830 Model 2 control unit) takes address, image file and optionally ro: 3350:190:mvsres.350 or 3390:1A0:tk5res.390:ro; "
            + "the image must be made for the same drive type; ro is refused for drives other than 3330, 3330-11, 3350 and 3350-3830 (no write inhibit switch modeled); "
            + "a relative path is taken from the machine's media folder (Machines/S370/Media), %MACHINE_MEDIA% and the other .ini names may be used, a missing file is refused. "
            + "A 3270 may add TN3270E on or off as a sixth value (3270:0C0:shared:2:127.0.0.1:-:on; off by default). "
            + "A tape (3420) takes address, image (* for no tape), rw or ro, model 3-8, and a control name: 3420:480 or 3420:480:work.aws:ro:8; "
            + "units with the same control name (3420:480:*:rw:8:A and 3420:481:*:rw:8:A) share one 3803 control, up to eight on one channel; - is a control of its own. "
            + "A 2401 tape takes address, image, rw or ro, model (1-6, 4D-6D dual density, 1S-3S seven-track), control name, control model (2803-1, 2803-2, 2804-1, 2804-2) "
            + "and control features (none, 7track, 7track+conv): 2401:180 or 2401:180:old.aws:ro:3:-:2803-1; a Model 1 control takes Models 1-3 only. "
            + "Card readers (2540R, 3505) take address, deck file (* for none), text or binary; a 3505 also a deck TCP port (none or 0-65535), listen address and model B1/B2: 3505:00C:*:text:3505. "
            + "Card punches (2540P, 3525) take address, output file (* for none), text or binary, and for a 3525 the model P1-P3: 3525:00D:pch00d.txt. "
            + "Printers take address and output file (* for none), a 1403 also the model 2, 3, N1 or 7: 1403:00E:prt00e.txt, 3211:002:prt002.txt. "
            + "A 3287 printer takes address, output file, shared or none, group (- for none), TN3270E on/off, partner display address (- for none): 3287:0C7:prt0c7.txt. "
            + "A channel-to-channel adapter (3088) takes address, side X or Y, listen or connect, host, port, and normal or high data mode: 3088:610:X:listen:127.0.0.1:17610. "
            + "A 3705 communications controller takes address, model I, II or II-J, storage in K and its read-only storage file of 512 bytes, a relative path taken from the ROMs folder of the machine (* for none; it then stops while loading and does not answer): 3705:660:II:128:* or, with IBM's image for the type 2 channel adapter, 3705:660:II:128:3705-ROS-CA23/3705-ros-ca23.bin. "
            + "After the ROM file and the lines file (* for none) come the mode, real (the default, the 3705 processor runs the program the host loads) or ncp-hle, a high-level emulation of NCP (allowed for NCP only, 2026-12-03): no 3705 program runs and the controller answers VTAM and TCAM as the NCP the host names would. "
            + "With ncp-hle follow the local NCP's name, the remote NCP's name, their subareas, the terminal number (IDNUM, hex) of the switched 3274 that dials in, its displays (1-32) and MAXSUBA (default 31): "
            + "3705:660:II:128:*:*:ncp-hle:N07:N08:7:8:00017:4. A TN3270 client reaches those displays through the shared 3270 server as type IBM-3278-2@NCP660. "
            + "A 2703 transmission control takes the address of its first line (one device address per line), terminals tty, 2741c, 2741e or bsc (binary synchronous), lines 1-8 (1-4 for bsc), "
            + "the telnet port of the first line (the next lines on the ports after it, - for none), listen address, speed in bits a second (0 for 110, 134.5 or 2400), switched or leased, "
            + "and for bsc listen (the default) or call - the line ends call the far end at the listen address (a host name or address) and port, again every second while it is not there: "
            + "2703:020:tty:8:33320 gives eight Teletype lines 020-027 on telnet ports 33320-33327; "
            + "2703:670:bsc:4:37670:127.0.0.1:2400:leased gives four binary synchronous leased lines 670-673 whose far ends connect over TCP to ports 37670-37673 (the line's bits as records: type, two length bytes, then hello, request to send or bits; the connection is the call); "
            + "on a second machine 2703:670:bsc:4:37670:127.0.0.1:2400:leased:call links its four lines to them. "
            + "Output files are made or emptied when the device list is applied; their folder must exist. "
            + "A channel is installed for every channel a device uses. 'none' leaves the position empty.";

        /// <summary>Choice of a channel's type: byte multiplexer.</summary>
        public const string ByteMultiplexer = "byte-multiplexer";

        /// <summary>Choice of a channel's type: block multiplexer (System/370 only).</summary>
        public const string BlockMultiplexer = "block-multiplexer";

        /// <summary>The choices of a channel setting. Selector channels are not modeled yet in the channel package, so they are not offered.</summary>
        public const string ChannelValues = ByteMultiplexer + "|" + BlockMultiplexer;

        /// <summary>Help text shared by every channel setting.</summary>
        public const string ChannelDescription = "Type of this channel, used when a device of the device list is on it (GA22-7000-4 page 206). "
            + "byte-multiplexer is a chosen default. Selector channels are not modeled yet.";
    }

    /// <summary>
    /// The console printer-keyboard device types (3215, 3210, 1052): one
    /// <see cref="S370ConsolePrinterKeyboard"/> with its host-side console.
    /// </summary>
    internal sealed class S370ConsoleDeviceType : IS370DeviceType
    {
        /// <summary>Type name of the 3215.</summary>
        public const string Name3215 = "3215";

        /// <summary>Type name of the 3210.</summary>
        public const string Name3210 = "3210";

        /// <summary>Type name of the 1052.</summary>
        public const string Name1052 = "1052";

        /// <summary>The values a console entry needs: the address only.</summary>
        public const string Declaration = "address:Device address (3 hex digits, such as 009):text";

        /// <summary>The model built.</summary>
        private readonly S370ConsoleModel _model;

        /// <summary>Make the type.</summary>
        /// <param name="name">Its name.</param>
        /// <param name="model">The console model it builds.</param>
        /// <param name="description">Plain-words description.</param>
        public S370ConsoleDeviceType(string name, S370ConsoleModel model, string description)
        {
            Name = name;
            _model = model;
            Description = description;
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public string Description { get; }

        /// <inheritdoc/>
        public string ParameterDeclaration => Declaration;

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            error = string.Empty;
            return true;
        }

        /// <inheritdoc/>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            // The host console is named after the type and address, such as "3215-009", so two
            // consoles on one machine get different names in console.list and the terminal tabs.
            S370ConsolePrinterKeyboard console = new S370ConsolePrinterKeyboard(_model, Name + "-" + entry.AddressText);
            return new S370InstalledDevice(entry, console, console.Console, console, null);
        }
    }

    /// <summary>
    /// The 3270 display station type: one <see cref="Ibm3270Display"/>, ticked by the machine's
    /// scheduler, reached through the machine's shared serial server (the default) or through a
    /// <see cref="Tn3270Server"/> of its own started with the machine.
    /// </summary>
    /// <remarks>
    /// <para>Values: address, connection, model, listen address, group. Connection is
    /// <see cref="SharedConnection"/> or a TCP port (0-65535, 0 picks a free one) for a server of
    /// its own. The entry may stop after the address (<c>3270:0C0</c>: shared, model 2, no group,
    /// chosen defaults), after the listen address (the form from before 2026-12-02, which stays
    /// valid as it was) or after the group; TN3270E (on/off, default off) is the sixth value.
    /// Two or three values are refused, so an entry cut short by mistake is not
    /// read as something else.</para>
    /// <para>Shared became the default 2026-12-02 (Ronny: 3270 terminals share the machine's one
    /// shared-server port); the own port stays available.</para>
    /// </remarks>
    internal sealed class S370Display3270DeviceType : IS370DeviceType, IS370DeviceTypeValueCounts
    {
        /// <summary>Type name.</summary>
        public const string TypeName = "3270";

        /// <summary>The connection value that puts the station on the machine's shared serial server.</summary>
        public const string SharedConnection = "shared";

        /// <summary>The group value that means no group (a field of the setting cannot be empty).</summary>
        public const string NoGroup = "-";

        /// <summary>The model when the entry stops after the address: 2 (24 x 80). A chosen default.</summary>
        public const string DefaultModel = "2";

        /// <summary>Where an own server listens when the entry does not say: every network card (Ronny, 2026-12-10).</summary>
        public const string DefaultListen = HostListenAddresses.All;

        /// <summary>The values a 3270 entry takes.</summary>
        public const string Declaration = "address:Device address (3 hex digits, such as 0C0):text"
            + ";port:Connection (shared for the machine's shared serial server, or a TCP port 0-65535 for a server of its own):text"
            + ";model:Display model (2 to 5, screen size):int:" + "2" + ":" + "5"
            + ";listen:Where its own server listens (all = every network card, local = this computer only, a network card's name such as Ethernet, or an IPv4 address):listen"
            + ";group:Group on the shared server (1-8 letters and digits, - for none):text"
            + ";tn3270e:TN3270E for the client (on or off):text";

        /// <inheritdoc/>
        public string Name => TypeName;

        /// <inheritdoc/>
        public string Description => "IBM 3278 display station on a locally attached 3274 control unit, reached with a TN3270 client";

        /// <inheritdoc/>
        public string ParameterDeclaration => Declaration;

        /// <inheritdoc/>
        public bool AcceptsValueCount(int count) => count == 1 || count == 4 || count == 5;

        /// <inheritdoc/>
        public bool Check(S370DeviceEntry entry, out string error)
        {
            string connection = Value(entry, 1, SharedConnection);
            if (!string.Equals(connection, SharedConnection, StringComparison.OrdinalIgnoreCase)
                && (!int.TryParse(connection, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port > 65535))
            {
                error = "the connection must be 'shared' or a TCP port from 0 to 65535, not '" + connection + "'.";
                return false;
            }

            // The listen value is read from the right in the setting's text, so it cannot hold a
            // ':' (an IPv6 address); all, local, a card's name (its IPv4 addresses) or IPv4.
            string listen = Value(entry, 3, DefaultListen);
            if (!HostListenAddresses.TryResolve(listen, out _, out string listenError))
            {
                error = listenError;
                return false;
            }

            string group = Group(entry);
            if (!Ibm3270Settings.IsGroupName(group))
            {
                error = "the group must be 1 to 8 letters and digits, or - for none, not '" + Value(entry, 4, NoGroup) + "'.";
                return false;
            }

            return S370Tn3270Values.CheckOnOff(Value(entry, 5, S370Tn3270Values.Off), out error);
        }

        /// <inheritdoc/>
        public S370InstalledDevice Create(S370DeviceEntry entry)
        {
            string connection = Value(entry, 1, SharedConnection);
            bool shared = string.Equals(connection, SharedConnection, StringComparison.OrdinalIgnoreCase);
            Ibm3270Settings settings = new Ibm3270Settings
            {
                UseSharedServer = shared,
                Port = shared ? 0 : int.Parse(connection, NumberStyles.None, CultureInfo.InvariantCulture),
                Model = int.Parse(Value(entry, 2, DefaultModel), NumberStyles.None, CultureInfo.InvariantCulture),
                ListenAddress = Value(entry, 3, DefaultListen),
                Group = Group(entry),
                Tn3270E = S370Tn3270Values.IsOn(Value(entry, 5, S370Tn3270Values.Off)),

                // The name a TN3270E client is given on the station's own server (RFC 2355
                // section 7.1.4): its device address, as the settings class says is normal. Through
                // the shared server the endpoint's address is used and this is not read.
                DeviceName = entry.AddressText,
            };
            Ibm3270Display display = new Ibm3270Display(settings);
            if (shared)
            {
                // Offered through the machine's one shared serial server: no listener of its own.
                Tn3270SharedEndpoint endpoint = new Tn3270SharedEndpoint(display, settings, entry.AddressText);
                return new S370InstalledDevice(entry, display, null, display, null, endpoint);
            }

            Tn3270Service service = new Tn3270Service(new Tn3270Server(display, settings), "TN3270 server for " + entry.AddressText);
            return new S370InstalledDevice(entry, display, null, display, service);
        }

        /// <summary>A value of the entry, or its default when the entry stops before it.</summary>
        /// <param name="entry">The entry.</param>
        /// <param name="index">The value's position (0 is the address).</param>
        /// <param name="fallback">The default.</param>
        /// <returns>The value.</returns>
        private static string Value(S370DeviceEntry entry, int index, string fallback) =>
            index < entry.Parameters.Length ? entry.Parameters[index] : fallback;

        /// <summary>The group, with <see cref="NoGroup"/> read as none (an empty string).</summary>
        /// <param name="entry">The entry.</param>
        /// <returns>The group, or empty.</returns>
        private static string Group(S370DeviceEntry entry)
        {
            string group = Value(entry, 4, NoGroup);
            return group == NoGroup ? string.Empty : group.ToUpperInvariant();
        }
    }

    /// <summary>A <see cref="Tn3270Server"/> as a host service of the machine.</summary>
    public sealed class Tn3270Service : IS370HostService
    {
        /// <summary>The server.</summary>
        private readonly Tn3270Server _server;

        /// <summary>Wrap a server.</summary>
        /// <param name="server">The server, not started.</param>
        /// <param name="name">Name for messages.</param>
        public Tn3270Service(Tn3270Server server, string name)
        {
            ArgumentNullException.ThrowIfNull(server);
            _server = server;
            Name = name;
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>Gets the server.</summary>
        public Tn3270Server Server => _server;

        /// <inheritdoc/>
        public void Start() => _server.Start();

        /// <inheritdoc/>
        public void Dispose() => _server.Dispose();
    }
}
