//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// What a machine's serial port is connected to, as the user writes it in a machine setting
    /// (<c>tty0=tcp-server:2323</c>).
    /// </summary>
    /// <remarks>
    /// The values:
    ///  - <c>terminal</c>: a terminal on the line, shown as the port's terminal tab in the window.
    ///  - <c>tcp-server:PORT</c>: a telnet server answering on TCP port PORT; whoever connects is
    ///    the terminal on the line (the terminal tab shows the same session).
    ///  - <c>tcp-client:HOST:PORT</c>: the line is a telnet connection out to HOST:PORT.
    ///  - <c>shared</c>: the port is offered by the machine's shared serial server (one telnet
    ///    server for all of the machine's shared ports, started with <c>console.mux</c>). Nothing
    ///    is on the line until a client of that server picks the port: then the modem inputs go
    ///    active, as for a terminal, and when the client leaves they drop, so the guest sees
    ///    carrier lost (<see cref="IsShared"/>; <see cref="Connected"/> is false until then).
    ///  - <c>modem</c> or <c>modem:PORT</c>: a Hayes V-series Smartmodem 2400 on the line
    ///    (<see cref="HayesSmartmodem2400"/>), whose telephone line is TCP
    ///    (<see cref="TcpPhoneLine"/>): the guest dials out with AT commands, and with a PORT other
    ///    than 0 a TCP connection to that port on this computer rings the modem. The modem drives
    ///    the port's modem inputs itself (<see cref="Connected"/> is false).
    ///  - <c>mouse</c>: a two-button Microsoft serial mouse on the line, moved by the host's
    ///    mouse (<see cref="MicrosoftSerialMouse"/>). It drives none of the modem inputs: it only
    ///    sends data, and takes its power from the port's RTS output.
    ///  - <c>printer</c>: a serial printer on the line. What the guest sends goes to the printer
    ///    model and outputs the machine's printer settings give the port (the configuration
    ///    window's Printers section, or <c>machine.print.setup</c>). The printer is never busy
    ///    and sends nothing back; through its cable it holds the port's CTS, DSR and DCD active,
    ///    as a terminal does (<see cref="Connected"/> and <see cref="Carrier"/> are true).
    ///  - <c>none</c>: nothing connected (every modem input inactive).
    /// <see cref="TransportSpec"/> is the host transport spec the host builds for the value (see
    /// <see cref="CharacterDeviceManager.SetConnection"/>; <see cref="CharacterDeviceManager.SharedSpec"/>
    /// for <c>shared</c>, which makes no transport by itself); empty for <c>terminal</c>,
    /// <c>modem</c>, <c>mouse</c>, <c>printer</c> and <c>none</c>, which need no host transport
    /// (the modem, the mouse and the printer are devices on the line).
    /// </remarks>
    public sealed class SerialConnectionSetting
    {
        /// <summary>The value for a terminal on the line.</summary>
        public const string Terminal = "terminal";

        /// <summary>The value for nothing connected.</summary>
        public const string None = "none";

        /// <summary>
        /// The value for a Hayes modem that takes no incoming calls (read as <c>modem:0</c>).
        /// </summary>
        public const string Modem = "modem";

        /// <summary>
        /// The prefix of a Hayes modem setting with a port for incoming calls.
        /// </summary>
        public const string ModemPrefix = "modem:";

        /// <summary>
        /// The value for a Hayes modem whose telephone line reaches the emulated ISP: any number
        /// connects, a text login comes first, then SLIP (Nuget/TODO.md item 18).
        /// </summary>
        public const string Isp = "isp";

        /// <summary>
        /// The value for a Hayes modem on the emulated ISP's line with no text login: SLIP at once.
        /// </summary>
        public const string IspSlip = "isp-slip";

        /// <summary>The value for a Microsoft serial mouse.</summary>
        public const string Mouse = "mouse";

        /// <summary>The value for a serial printer.</summary>
        public const string Printer = "printer";

        /// <summary>The prefix of a telnet server setting.</summary>
        public const string TcpServerPrefix = "tcp-server:";

        /// <summary>The prefix of a telnet client setting.</summary>
        public const string TcpClientPrefix = "tcp-client:";

        /// <summary>The value for a port offered by the machine's shared serial server.</summary>
        public const string Shared = "shared";

        /// <summary>
        /// The choices, for <see cref="RetroCore.Abstractions.Machines.MachineOptionAttribute.Values"/>
        /// of a machine's serial-port option.
        /// </summary>
        /// <remarks>
        /// With <see cref="OptionValueLabels"/>, <see cref="OptionValueDescriptions"/> and
        /// <see cref="OptionValueParameters"/>, a configuration window shows a dropdown and one field
        /// per value the choice needs, and builds the text this class reads
        /// (<see cref="RetroCore.Abstractions.Machines.MachineOptionChoiceText"/>).
        /// </remarks>
        public const string OptionValues = "terminal|tcp-server|tcp-client|shared|modem|isp|isp-slip|mouse|printer|none";

        /// <summary>The plain-words name of each choice, for the dropdown.</summary>
        public const string OptionValueLabels =
            "terminal=Terminal|tcp-server=Telnet server|tcp-client=Telnet client|shared=Shared serial server|modem=Modem|isp=Modem to the emulated ISP|isp-slip=Modem to the emulated ISP, no login|mouse=Serial mouse|printer=Serial printer|none=Nothing";

        /// <summary>What each choice is, in plain words, under its name in the dropdown.</summary>
        public const string OptionValueDescriptions =
            "terminal=A terminal tab in the window is on the line." +
            "|tcp-server=A telnet server: whoever connects to this TCP port on this computer is on the line." +
            "|tcp-client=The line is a telnet connection out to another computer." +
            "|shared=Offered by the machine's one shared server (console.mux): a telnet or SSH client picks this port from its list. The guest sees carrier while someone is connected." +
            "|modem=A Hayes Smartmodem 2400: the guest dials out over TCP with AT commands (ATDT host:port, or ATDT and a port number on this computer); a TCP connection to the port for incoming calls rings it (0: no incoming calls)." +
            "|isp=A Hayes Smartmodem 2400 whose every number reaches the emulated ISP: a text login (any name and password), then SLIP to the internet through the built-in NAT (address 10.0.2.15, gateway 10.0.2.2, name server 10.0.2.3)." +
            "|isp-slip=The same modem and ISP with no text login: SLIP starts as soon as the call connects." +
            "|mouse=A two-button Microsoft serial mouse, moved by this computer's mouse." +
            "|printer=A serial printer: what the guest sends is printed by the printer model chosen in the Printers section (save first, then the port shows there)." +
            "|none=Nothing is connected.";

        /// <summary>
        /// The values the telnet and modem choices need: one field each in a configuration window.
        /// </summary>
        public const string OptionValueParameters =
            "tcp-server=port:Port number:int:1:65535" +
            "|tcp-client=host:Host name:text;port:Port number:int:1:65535" +
            "|modem=port:Port for incoming calls (0 for none):int:0:65535";

        /// <summary>The help text naming every value, for option descriptions and errors.</summary>
        public const string ValuesHelp =
            "terminal (a terminal tab in the window), tcp-server:PORT (a telnet server on TCP port PORT), " +
            "tcp-client:HOST:PORT (a telnet connection to HOST:PORT), shared (offered by the machine's shared serial server, console.mux), modem:PORT (a Hayes Smartmodem 2400 that dials over TCP and rings when a TCP connection reaches PORT; 0 or no PORT takes no calls), " +
            "isp (a Hayes Smartmodem 2400 whose every number reaches the emulated ISP: a text login, then SLIP through the built-in NAT), isp-slip (the same with no login: SLIP at once), " +
            "mouse (a Microsoft serial mouse moved by the host's mouse), printer (a serial printer; its model and output are set with machine.print.setup) or none (nothing connected)";

        /// <summary>
        /// The choices of a serial port that takes a terminal, the machine's shared serial server
        /// or a serial printer (the Sun machines' ttyb, the Macintosh modem and printer ports), for
        /// <see cref="RetroCore.Abstractions.Machines.MachineOptionAttribute.Values"/>.
        /// "shared" was added 2026-11-18; up to then this list was terminal or printer only.
        /// </summary>
        /// <remarks>
        /// The same values, names and descriptions as the full list, so a saved <c>terminal</c> or
        /// <c>printer</c> means the same on every machine. Read with
        /// <see cref="TryParseTerminalPrinterOrShared"/>. The shared choice's description leaves out
        /// the full list's sentence about carrier: on these SCC ports only the inputs the machine's
        /// terminal cable reaches follow the client, which differs per machine (see
        /// <c>Z8530PrinterPorts</c>).
        /// </remarks>
        public const string TerminalPrinterOrSharedValues = "terminal|shared|printer";

        /// <summary>The plain-words name of each choice of <see cref="TerminalPrinterOrSharedValues"/>, for the dropdown.</summary>
        public const string TerminalPrinterOrSharedLabels = "terminal=Terminal|shared=Shared serial server|printer=Serial printer";

        /// <summary>What each choice of <see cref="TerminalPrinterOrSharedValues"/> is, in plain words, under its name in the dropdown.</summary>
        public const string TerminalPrinterOrSharedDescriptions =
            "terminal=A terminal tab in the window is on the line." +
            "|shared=Offered by the machine's one shared server (console.mux): a telnet or SSH client picks this port from its list." +
            "|printer=A serial printer: what the guest sends is printed by the printer model chosen in the Printers section (save first, then the port shows there).";

        /// <summary>The help text naming the values of <see cref="TerminalPrinterOrSharedValues"/>, for option descriptions and errors.</summary>
        public const string TerminalPrinterOrSharedHelp =
            "terminal (a terminal tab in the window), shared (offered by the machine's shared serial server, console.mux) or printer (a serial printer; its model and output are set with machine.print.setup)";

        /// <summary>
        /// The choices of an SCC serial port that can also take a Hayes modem (the Sun-3 and Sun-4m
        /// ttyb, the Macintosh modem and printer ports; Nuget/TODO.md item 18, 2026-11-23): the
        /// terminal, shared or printer choices, <c>modem</c> / <c>modem:PORT</c>, and since the same day
        /// the modem to the emulated ISP, <c>isp</c> and <c>isp-slip</c> (all SCC ports, the Sun-2 and
        /// Sun-4c and the Mac IIci too). The same names,
        /// descriptions and port field as the full list, so a saved <c>modem:2323</c> means the
        /// same as on the PC's serial ports. Read with <see cref="TryParseTerminalPrinterSharedOrModem"/>.
        /// </summary>
        public const string TerminalPrinterSharedOrModemValues = "terminal|shared|printer|modem|isp|isp-slip";

        /// <summary>The plain-words name of each choice of <see cref="TerminalPrinterSharedOrModemValues"/>, for the dropdown.</summary>
        public const string TerminalPrinterSharedOrModemLabels = TerminalPrinterOrSharedLabels + "|modem=Modem|isp=Modem to the emulated ISP|isp-slip=Modem to the emulated ISP, no login";

        /// <summary>What each choice of <see cref="TerminalPrinterSharedOrModemValues"/> is, in plain words, under its name in the dropdown.</summary>
        public const string TerminalPrinterSharedOrModemDescriptions =
            TerminalPrinterOrSharedDescriptions +
            "|modem=A Hayes Smartmodem 2400: the guest dials out over TCP with AT commands (ATDT host:port, ATDT and a port number on this computer, or a number in the modems' phone book); a TCP connection to the port for incoming calls rings it (0: no incoming calls)." +
            "|isp=A Hayes Smartmodem 2400 whose every number reaches the emulated ISP: a text login (any name and password), then SLIP to the internet through the built-in NAT (address 10.0.2.15, gateway 10.0.2.2, name server 10.0.2.3)." +
            "|isp-slip=The same modem and ISP with no text login: SLIP starts as soon as the call connects.";

        /// <summary>The port field of the modem choice of <see cref="TerminalPrinterSharedOrModemValues"/>, one field in a configuration window.</summary>
        public const string TerminalPrinterSharedOrModemParameters = "modem=port:Port for incoming calls (0 for none):int:0:65535";

        /// <summary>The help text naming the values of <see cref="TerminalPrinterSharedOrModemValues"/>, for option descriptions and errors.</summary>
        public const string TerminalPrinterSharedOrModemHelp =
            "terminal (a terminal tab in the window), shared (offered by the machine's shared serial server, console.mux), printer (a serial printer; its model and output are set with machine.print.setup) " +
            "modem:PORT (a Hayes Smartmodem 2400 that dials over TCP, numbers in the modems' phone book included, and rings when a TCP connection reaches PORT; 0 or no PORT takes no calls), " +
            "isp (a Hayes Smartmodem 2400 whose every number reaches the emulated ISP: a text login, then SLIP through the built-in NAT) or isp-slip (the same with no login: SLIP at once)";

        /// <summary>
        /// Reads the setting of an SCC port that can also take a Hayes modem
        /// (<see cref="TerminalPrinterSharedOrModemValues"/>).
        /// </summary>
        /// <param name="text">The setting as written.</param>
        /// <param name="setting">The setting, when it reads: <see cref="IsPrinter"/>, <see cref="IsShared"/> and <see cref="IsModem"/> say which.</param>
        /// <param name="error">Why it does not read, when it does not.</param>
        /// <returns>True when the text is <c>terminal</c>, <c>shared</c>, <c>printer</c>, <c>modem</c>, <c>modem:PORT</c>, <c>isp</c> or <c>isp-slip</c>.</returns>
        public static bool TryParseTerminalPrinterSharedOrModem(string? text, out SerialConnectionSetting? setting, out string? error)
        {
            string lower = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (lower == Terminal || lower == Printer || lower == Shared || lower == Modem || lower.StartsWith(ModemPrefix, StringComparison.Ordinal) || lower == Isp || lower == IspSlip)
            {
                return TryParse(lower, out setting, out error);
            }
            setting = null;
            error = "'" + text + "' is not a choice for this port; it takes " + TerminalPrinterSharedOrModemHelp + ".";
            return false;
        }

        /// <summary>
        /// The choices of a port that takes a terminal or the shared serial server only (the
        /// console port of a CP/M or 68000 board, the RISC-V UART, the TDV-2215 and Tiki 100 SIO
        /// ports): <c>terminal</c> or <c>shared</c>. Read with <see cref="TryParseTerminalOrShared"/>.
        /// </summary>
        public const string TerminalOrSharedValues = "terminal|shared";

        /// <summary>The plain-words name of each choice of <see cref="TerminalOrSharedValues"/>, for the dropdown.</summary>
        public const string TerminalOrSharedLabels = "terminal=Terminal|shared=Shared serial server";

        /// <summary>What each choice of <see cref="TerminalOrSharedValues"/> is, in plain words, under its name in the dropdown.</summary>
        public const string TerminalOrSharedDescriptions =
            "terminal=A terminal tab in the window is on the line." +
            "|shared=Offered by the machine's one shared server (console.mux): a telnet or SSH client picks this port from its list.";

        /// <summary>The help text naming the values of <see cref="TerminalOrSharedValues"/>, for option descriptions and errors.</summary>
        public const string TerminalOrSharedHelp =
            "terminal (a terminal tab in the window) or shared (offered by the machine's shared serial server, console.mux)";

        /// <summary>
        /// Reads the setting of a port that takes a terminal or the shared serial server
        /// (<see cref="TerminalOrSharedValues"/>).
        /// </summary>
        /// <param name="text">The setting as written.</param>
        /// <param name="setting">The setting, when it reads: <see cref="IsShared"/> says which.</param>
        /// <param name="error">Why it does not read, when it does not.</param>
        /// <returns>True when the text is <c>terminal</c> or <c>shared</c>.</returns>
        public static bool TryParseTerminalOrShared(string? text, out SerialConnectionSetting? setting, out string? error)
        {
            string lower = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (lower == Terminal || lower == Shared)
            {
                return TryParse(lower, out setting, out error);
            }
            setting = null;
            error = "'" + text + "' is not a choice for this port; it takes " + TerminalOrSharedHelp + ".";
            return false;
        }

        private SerialConnectionSetting(string text, string transportSpec, bool connected, bool carrier, bool isMouse = false, bool isModem = false, int modemPort = 0,
            bool isPrinter = false, bool isShared = false, bool isIsp = false, bool ispLoginPrompt = false)
        {
            IsIsp = isIsp;
            IspLoginPrompt = ispLoginPrompt;
            IsPrinter = isPrinter;
            IsShared = isShared;
            Text = text;
            TransportSpec = transportSpec;
            Connected = connected;
            Carrier = carrier;
            IsMouse = isMouse;
            IsModem = isModem;
            ModemPort = modemPort;
        }

        /// <summary>Gets the setting as written, in lower case.</summary>
        public string Text { get; }

        /// <summary>Gets the host transport spec, or an empty string when no transport is needed.</summary>
        public string TransportSpec { get; }

        /// <summary>Gets whether anything is on the other end of the line.</summary>
        public bool Connected { get; }

        /// <summary>
        /// Gets whether the other end drives carrier (DCD). A terminal or a telnet session does; a
        /// modem does only during a call, which it signals itself.
        /// </summary>
        public bool Carrier { get; }

        /// <summary>
        /// Gets whether the line has a Microsoft serial mouse on it instead of a terminal or a
        /// connection. A mouse drives no modem inputs (<see cref="Connected"/> is false).
        /// </summary>
        public bool IsMouse { get; }

        /// <summary>
        /// Gets whether the line has a Hayes modem on it. The modem drives the modem inputs itself
        /// (<see cref="Connected"/> is false).
        /// </summary>
        public bool IsModem { get; }

        /// <summary>
        /// Gets whether the line has a serial printer on it: what the guest sends goes to the
        /// port's printer, and nothing comes back.
        /// </summary>
        public bool IsPrinter { get; }

        /// <summary>
        /// Gets whether the port is offered by the machine's shared serial server. Its modem inputs
        /// follow the server's client: inactive until one picks the port (<see cref="Connected"/>
        /// and <see cref="Carrier"/> are false here), active while it is on, inactive again when it
        /// leaves.
        /// </summary>
        public bool IsShared { get; }

        /// <summary>
        /// Gets the TCP port whose connections ring the modem, or 0 when it takes no incoming calls.
        /// </summary>
        public int ModemPort { get; }

        /// <summary>
        /// Gets whether the modem's telephone line reaches the emulated ISP instead of TCP
        /// (<see cref="IsModem"/> is true as well; <see cref="ModemPort"/> is 0).
        /// </summary>
        public bool IsIsp { get; }

        /// <summary>Gets whether the ISP gives a text login before SLIP starts.</summary>
        public bool IspLoginPrompt { get; }

        /// <summary>
        /// Reads the setting of a port that takes a terminal, the shared serial server or a serial
        /// printer (<see cref="TerminalPrinterOrSharedValues"/>).
        /// </summary>
        /// <param name="text">The setting as written.</param>
        /// <param name="setting">The setting, when it reads: <see cref="IsPrinter"/> and <see cref="IsShared"/> say which.</param>
        /// <param name="error">Why it does not read, when it does not.</param>
        /// <returns>True when the text is <c>terminal</c>, <c>shared</c> or <c>printer</c>.</returns>
        public static bool TryParseTerminalPrinterOrShared(string? text, out SerialConnectionSetting? setting, out string? error)
        {
            string lower = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (lower == Terminal || lower == Printer || lower == Shared)
            {
                return TryParse(lower, out setting, out error);
            }
            setting = null;
            error = "'" + text + "' is not a choice for this port; it takes " + TerminalPrinterOrSharedHelp + ".";
            return false;
        }

        /// <summary>
        /// Reads a setting.
        /// </summary>
        /// <param name="text">The setting as written.</param>
        /// <param name="setting">The setting, when it reads.</param>
        /// <param name="error">Why it does not read, when it does not.</param>
        /// <returns>True when the text is a valid setting.</returns>
        public static bool TryParse(string? text, out SerialConnectionSetting? setting, out string? error)
        {
            setting = null;
            error = null;
            string value = (text ?? string.Empty).Trim();
            string lower = value.ToLowerInvariant();

            if (lower == Terminal)
            {
                setting = new SerialConnectionSetting(Terminal, string.Empty, connected: true, carrier: true);
                return true;
            }
            if (lower == None)
            {
                setting = new SerialConnectionSetting(None, string.Empty, connected: false, carrier: false);
                return true;
            }
            if (lower == Shared)
            {
                setting = new SerialConnectionSetting(Shared, CharacterDeviceManager.SharedSpec, connected: false, carrier: false, isShared: true);
                return true;
            }
            if (lower == Mouse)
            {
                setting = new SerialConnectionSetting(Mouse, string.Empty, connected: false, carrier: false, isMouse: true);
                return true;
            }
            if (lower == Printer)
            {
                setting = new SerialConnectionSetting(Printer, string.Empty, connected: true, carrier: true, isPrinter: true);
                return true;
            }
            if (lower == Isp || lower == IspSlip)
            {
                setting = new SerialConnectionSetting(lower, string.Empty, connected: false, carrier: false, isModem: true,
                    isIsp: true, ispLoginPrompt: lower == Isp);
                return true;
            }
            if (lower == Modem)
            {
                // Written back with its port, as the configuration window's port field needs it.
                setting = new SerialConnectionSetting(ModemPrefix + "0", string.Empty, connected: false, carrier: false, isModem: true);
                return true;
            }
            if (lower.StartsWith(ModemPrefix, StringComparison.Ordinal))
            {
                string portText = value.Substring(ModemPrefix.Length);
                if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port > 65535)
                {
                    error = "'" + value + "': the port for incoming calls must be a number from 0 (none) to 65535.";
                    return false;
                }
                string modemText = ModemPrefix + port.ToString(CultureInfo.InvariantCulture);
                setting = new SerialConnectionSetting(modemText, string.Empty, connected: false, carrier: false, isModem: true, modemPort: port);
                return true;
            }
            if (lower.StartsWith(TcpServerPrefix, StringComparison.Ordinal))
            {
                string portText = value.Substring(TcpServerPrefix.Length);
                if (!TryParsePort(portText, out int port))
                {
                    error = "'" + value + "': the TCP port must be a number from 1 to 65535.";
                    return false;
                }
                string p = port.ToString(CultureInfo.InvariantCulture);
                setting = new SerialConnectionSetting(TcpServerPrefix + p, "tcp:server:" + p, connected: true, carrier: true);
                return true;
            }
            if (lower.StartsWith(TcpClientPrefix, StringComparison.Ordinal))
            {
                string rest = value.Substring(TcpClientPrefix.Length);
                int colon = rest.LastIndexOf(':');
                if (colon <= 0 || !TryParsePort(rest.Substring(colon + 1), out int port))
                {
                    error = "'" + value + "': write tcp-client:HOST:PORT, with PORT a number from 1 to 65535.";
                    return false;
                }
                string host = rest.Substring(0, colon);
                string p = port.ToString(CultureInfo.InvariantCulture);
                setting = new SerialConnectionSetting(TcpClientPrefix + host + ":" + p, "tcp:client:" + host + ":" + p, connected: true, carrier: true);
                return true;
            }

            error = "'" + value + "' is not a serial connection. Use " + ValuesHelp + ".";
            return false;
        }

        private static bool TryParsePort(string text, out int port)
        {
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port >= 1 && port <= 65535;
        }
    }
}
