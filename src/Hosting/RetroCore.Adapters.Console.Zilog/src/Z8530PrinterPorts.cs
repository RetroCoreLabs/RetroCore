//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Printing;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Adapters.Console.Zilog
{
    /// <summary>
    /// The SCC serial ports of a machine that can each take a terminal, the machine's shared
    /// serial server or a serial printer (the Sun machines' ttyb, the Macintosh modem and printer
    /// ports): their setting, read from <c>--NAME=terminal</c>, <c>--NAME=shared</c> or
    /// <c>--NAME=printer</c>, and the list of printers on them for the printer window, the
    /// configuration window and <c>machine.print.setup</c>.
    /// </summary>
    /// <remarks>
    /// <para>A machine keeps one of these and hands its <see cref="Printers"/>,
    /// <see cref="PrinterPorts"/> and <see cref="PrintersChanged"/> out as its
    /// <see cref="IPrinterMachine"/> and <see cref="IPrinterPortMachine"/>, and passes each
    /// configuration argument to <see cref="TryConfigure"/>. The setting's values, names and help
    /// are <see cref="SerialConnectionSetting"/>'s terminal-or-printer list, so a saved
    /// <c>printer</c> means the same as on the PC/AT's serial ports. Each printer is the port's own
    /// (<see cref="Z8530ChannelConsole.Printer"/>), port id the port's name.</para>
    /// <para>A port set to <c>shared</c> is marked so in the machine's device list
    /// (<see cref="CharacterDeviceManager.SetConnection"/> with
    /// <see cref="CharacterDeviceManager.SharedSpec"/>), which is all the shared serial server
    /// needs to offer it, the same as on the PC's serial ports (added 2026-11-18). While shared, the
    /// channel inputs the machine's terminal cable reaches follow the client: active while one is
    /// connected, inactive when none is, as a terminal at the end of the machine's null-modem
    /// cable drives them (added 2026-11-22; the machine names the inputs, see the constructor).</para>
    /// <para>Everything here runs on the machine's thread, as the configuration does.</para>
    /// </remarks>
    public sealed class Z8530PrinterPorts
    {
        /// <summary>
        /// The help line of a <c>ttyb</c> option, for its <c>MachineOption</c> description.
        /// </summary>
        public const string TtybOptionDescription =
            "What serial port B (ttyb) is connected to: " + SerialConnectionSetting.TerminalPrinterOrSharedHelp
            + ". In an .ini script: machine.start ID --args \"--ttyb=printer\", then machine.print.setup ttyb model=fx80 pdf=on.";

        /// <summary>
        /// The help line of a Macintosh <c>modem-port</c> option (SCC channel A), for its
        /// <c>MachineOption</c> description.
        /// </summary>
        public const string MacModemPortOptionDescription =
            "What the modem port (SCC channel A) is connected to: " + SerialConnectionSetting.TerminalPrinterOrSharedHelp
            + ". In an .ini script: machine.start ID --args \"--modem-port=printer\", then machine.print.setup modem-port model=fx80 pdf=on.";

        /// <summary>
        /// The help line of a Macintosh <c>printer-port</c> option (SCC channel B), for its
        /// <c>MachineOption</c> description.
        /// </summary>
        public const string MacPrinterPortOptionDescription =
            "What the printer port (SCC channel B) is connected to: " + SerialConnectionSetting.TerminalPrinterOrSharedHelp
            + ". In an .ini script: machine.start ID --args \"--printer-port=printer\", then machine.print.setup printer-port model=imagewriter2 pdf=on (the Apple ImageWriter II).";

        /// <summary>
        /// The help line of a <c>ttyb</c> option on a machine whose ttyb can also take a Hayes modem.
        /// </summary>
        public const string TtybModemOptionDescription =
            "What serial port B (ttyb) is connected to: " + SerialConnectionSetting.TerminalPrinterSharedOrModemHelp
            + ". In an .ini script: machine.start ID --args \"--ttyb=modem:2323\" (a modem; dialled numbers in the modem-phonebook setting reach the host and port listed for them), or --ttyb=printer, then machine.print.setup ttyb model=fx80 pdf=on.";

        /// <summary>
        /// The help line of a Macintosh <c>modem-port</c> option on a machine whose ports can also take a Hayes modem.
        /// </summary>
        public const string MacModemPortModemOptionDescription =
            "What the modem port (SCC channel A) is connected to: " + SerialConnectionSetting.TerminalPrinterSharedOrModemHelp
            + ". In an .ini script: machine.start ID --args \"--modem-port=modem:2323\" (a modem; dialled numbers in the modem-phonebook setting reach the host and port listed for them), or --modem-port=printer, then machine.print.setup modem-port model=fx80 pdf=on.";

        /// <summary>
        /// The help line of a Macintosh <c>printer-port</c> option on a machine whose ports can also take a Hayes modem.
        /// </summary>
        public const string MacPrinterPortModemOptionDescription =
            "What the printer port (SCC channel B) is connected to: " + SerialConnectionSetting.TerminalPrinterSharedOrModemHelp
            + ". In an .ini script: machine.start ID --args \"--printer-port=printer\", then machine.print.setup printer-port model=imagewriter2 pdf=on (the Apple ImageWriter II), or --printer-port=modem:2323 for a modem.";

        private readonly Z8530ChannelConsole[] _ports;

        // The machine's modem cable: with one, a port can also be set to "modem"; null where the
        // machine has none.
        private readonly Z8530ModemCable? _modemCable;

        // The port whose modem calls the emulated ISP, or -1.
        private int _ispPort = -1;
        private readonly string[] _settings;

        // The machine's device list: a port set to "shared" is marked there. Null where there is
        // none, and then "shared" is refused.
        private readonly CharacterDeviceManager? _devices;

        // The printers on the line now, in port order (the shared list, read again after a change).
        private readonly PrinterPortList _printerList;

        // The inputs a terminal's null-modem cable reaches on these ports (the machine's wiring).
        private readonly Z8530PrinterHandshake _terminalCable;

        /// <summary>
        /// Builds the list for the given ports, each set to a terminal, with no device list: a
        /// port can then be a terminal or a printer, not shared.
        /// </summary>
        /// <param name="ports">The ports that can take a printer, in the order they are listed.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="ports"/> or one of its ports is <see langword="null"/>.
        /// </exception>
        public Z8530PrinterPorts(params Z8530ChannelConsole[] ports)
            : this(null, ports)
        {
        }

        /// <summary>
        /// Builds the list for the given ports, each set to a terminal.
        /// </summary>
        /// <param name="devices">
        /// The machine's device list (<c>MachineBase.CharacterDevices</c>): a port set to
        /// <c>shared</c> is marked in it so the machine's shared serial server offers it.
        /// <see langword="null"/> where there is none; <c>shared</c> is then refused.
        /// </param>
        /// <param name="ports">The ports that can take a printer, in the order they are listed.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="ports"/> or one of its ports is <see langword="null"/>.
        /// </exception>
        public Z8530PrinterPorts(CharacterDeviceManager? devices, params Z8530ChannelConsole[] ports)
            : this(devices, Z8530PrinterHandshake.Cts, ports)
        {
        }

        /// <summary>
        /// Builds the list for the given ports, each set to a terminal, naming which channel inputs
        /// a terminal's cable reaches on these ports.
        /// </summary>
        /// <param name="devices">
        /// The machine's device list (<c>MachineBase.CharacterDevices</c>): a port set to
        /// <c>shared</c> is marked in it so the machine's shared serial server offers it, and its
        /// clients coming and going are followed. <see langword="null"/> where there is none;
        /// <c>shared</c> is then refused.
        /// </param>
        /// <param name="terminalCable">
        /// The channel inputs a terminal at the end of the machine's null-modem cable drives, which
        /// follow a shared client: on the SPARCstation 10 both CTS and DCD (its install manual,
        /// Appendix E: pins 6 and 8 joined to the terminal's pin 20, pin 5 to its pin 4); on the
        /// Sun-3/60 only CTS (Sun-3/60 Installation Manual 800-1987-05, Appendix B, Figure B-1,
        /// cable 530-1056: 4-5 and 6-20 crossed, pin 8 not connected); on the Macintosh only CTS
        /// (Inside Macintosh: Devices, Serial Driver, pages 7-4 to 7-7: the other end's DTR reaches
        /// CTS, and DCD is not used). The other constructor uses CTS, the one input every
        /// documented cable drives.
        /// </param>
        /// <param name="ports">The ports that can take a printer, in the order they are listed.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="ports"/> or one of its ports is <see langword="null"/>.
        /// </exception>
        public Z8530PrinterPorts(CharacterDeviceManager? devices, Z8530PrinterHandshake terminalCable, params Z8530ChannelConsole[] ports)
            : this(devices, terminalCable, null, ports)
        {
        }

        /// <summary>
        /// Builds the list for the given ports, each set to a terminal, with the machine's modem
        /// cable: a port can then also be set to <c>modem</c> or <c>modem:PORT</c>, a Hayes modem
        /// on the line whose dialled numbers are looked up in the machine's phone book
        /// (<see cref="CharacterDeviceManager.ModemPhoneBook"/>) and whose telephone line is TCP.
        /// </summary>
        /// <param name="devices">The machine's device list (see the other constructor); its phone book is the modems'.</param>
        /// <param name="terminalCable">The channel inputs a terminal's null-modem cable reaches (see the other constructor).</param>
        /// <param name="modemCable">The machine's modem cable, or null for ports that take no modem.</param>
        /// <param name="ports">The ports, in the order they are listed.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="ports"/> or one of its ports is <see langword="null"/>.
        /// </exception>
        public Z8530PrinterPorts(CharacterDeviceManager? devices, Z8530PrinterHandshake terminalCable, Z8530ModemCable? modemCable, params Z8530ChannelConsole[] ports)
        {
            _modemCable = modemCable;
            if (ports == null) throw new ArgumentNullException(nameof(ports));
            _devices = devices;
            _terminalCable = terminalCable;
            _ports = new Z8530ChannelConsole[ports.Length];
            _settings = new string[ports.Length];
            for (int i = 0; i < ports.Length; i++)
            {
                _ports[i] = ports[i] ?? throw new ArgumentNullException(nameof(ports));
                _settings[i] = SerialConnectionSetting.Terminal;
            }
            _printerList = new PrinterPortList(CollectPrinters);
            if (_devices != null)
            {
                _devices.OnTransportAttached += OnTransportAttached;
                _devices.OnTransportDetached += OnTransportDetached;
            }
        }

        /// <summary>
        /// Raised when a printer comes onto a port or leaves it, so an open printer window or
        /// configuration window reads <see cref="PrinterPorts"/> again.
        /// </summary>
        public event PrinterListChangedHandler? PrintersChanged
        {
            add => _printerList.PrintersChanged += value;
            remove => _printerList.PrintersChanged -= value;
        }

        /// <summary>
        /// Gets the printers on the line now, in port order: one for each port set to
        /// <c>printer</c>, port id the port's name (<c>ttyb</c>).
        /// </summary>
        public IReadOnlyList<PortPrinter> PrinterPorts => _printerList.PrinterPorts;

        /// <summary>
        /// Gets the same printers as <see cref="PrinterPorts"/>, in the same order, as printer devices.
        /// </summary>
        public IReadOnlyList<IPrinterDevice> Printers => _printerList.Printers;

        /// <summary>
        /// Gets the setting of a port as last applied, in lower case.
        /// </summary>
        /// <param name="portName">The port's name, for example <c>ttyb</c>.</param>
        /// <returns><c>terminal</c> or <c>printer</c>.</returns>
        /// <exception cref="ArgumentException">Thrown when no port has that name.</exception>
        public string SettingOf(string portName)
        {
            return _settings[IndexOf(portName)];
        }

        /// <summary>
        /// Applies one configuration argument when it is <c>--NAME=VALUE</c> for one of the ports.
        /// </summary>
        /// <param name="argument">One argument, for example <c>--ttyb=printer</c>.</param>
        /// <returns>True when the argument was for one of the ports and has been applied; false
        /// when it is for something else.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when the argument names a port but its value is not <c>terminal</c> or <c>printer</c>.
        /// </exception>
        public bool TryConfigure(string argument)
        {
            if (argument == null || !argument.StartsWith("--", StringComparison.Ordinal)) return false;
            int equals = argument.IndexOf('=');
            if (equals < 3) return false;
            string name = argument.Substring(2, equals - 2);
            for (int i = 0; i < _ports.Length; i++)
            {
                if (string.Equals(_ports[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    SetConnection(i, argument.Substring(equals + 1));
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Sets what a port is connected to: <c>terminal</c> or <c>printer</c>.
        /// </summary>
        /// <param name="portName">The port's name, for example <c>ttyb</c>.</param>
        /// <param name="text">The setting.</param>
        /// <exception cref="ArgumentException">
        /// Thrown when no port has that name, the setting is not <c>terminal</c>, <c>shared</c> or
        /// <c>printer</c>, or it is <c>shared</c> and the list was built without a device list.
        /// </exception>
        public void SetConnection(string portName, string text)
        {
            SetConnection(IndexOf(portName), text);
        }

        private void SetConnection(int index, string text)
        {
            Z8530ChannelConsole port = _ports[index];
            SerialConnectionSetting? setting;
            string? error;
            bool read = _modemCable != null
                ? SerialConnectionSetting.TryParseTerminalPrinterSharedOrModem(text, out setting, out error)
                : SerialConnectionSetting.TryParseTerminalPrinterOrShared(text, out setting, out error);
            if (!read || setting == null)
            {
                throw new ArgumentException(port.Name + ": " + error, nameof(text));
            }
            if (setting.IsShared && _devices == null)
            {
                throw new ArgumentException(port.Name + ": this machine has no device list for its shared serial server, so the port cannot be shared.", nameof(text));
            }
            // The same modem setting again keeps the modem and its call (the configuration window
            // applies every setting when one changes); another setting takes the modem off first,
            // so a new one may listen on the same TCP port.
            bool sameModem = setting.IsModem && port.Modem != null && _settings[index] == setting.Text;
            // The modem to the emulated ISP (Nuget/TODO.md item 18): the ISP the host registered,
            // moved along by the machine's network; one port at a time has it, as on the PC.
            // Checked before anything changes, so a refused setting leaves the port as it was.
            IDialUpService? isp = null;
            if (!sameModem && setting.IsIsp)
            {
                if (_modemCable?.Network == null)
                {
                    throw new ArgumentException(port.Name + ": this machine gives its serial ports no network, so the modem to the emulated ISP is not available.", nameof(text));
                }
                if (_ispPort >= 0 && _ispPort != index)
                {
                    throw new ArgumentException(port.Name + ": " + _ports[_ispPort].Name + " already has the modem to the emulated ISP; one port at a time can.", nameof(text));
                }
                if (!DialUpServices.TryCreate(setting.IspLoginPrompt, out isp) || isp == null)
                {
                    throw new ArgumentException(port.Name + ": the emulated ISP is not available in this program.", nameof(text));
                }
            }
            if (!sameModem)
            {
                port.AttachModem(null, null);
                if (_ispPort == index)
                {
                    // This port's modem was calling the ISP; it is gone with the modem.
                    _modemCable!.Network!.SetDialUpService(null);
                    _ispPort = -1;
                }
            }
            _settings[index] = setting.Text;
            // "shared" marks the port for the shared serial server; terminal and printer clear it
            // (their spec is empty: no host transport).
            _devices?.SetConnection(port.Name, setting.TransportSpec);
            // Shared, the terminal cable's inputs follow the client (none yet: inactive, unless one
            // is already on the port); otherwise they go back to where they were.
            port.ShareLine(setting.IsShared, _terminalCable);
            if (setting.IsShared && _devices != null)
            {
                port.SetSharedClient(_devices.IsBusy(port.Name));
            }
            if (port.PrinterAttached != setting.IsPrinter)
            {
                port.AttachPrinter(setting.IsPrinter);
                _printerList.Changed();
            }
            // The modem goes on last, so the inputs it drives are not put back by the printer or
            // the shared server leaving the line.
            if (isp != null)
            {
                _modemCable!.Network!.SetDialUpService(isp);
                _ispPort = index;
                port.AttachModem(new IspPhoneLine(isp), _modemCable);
            }
            else if (!sameModem && setting.IsModem)
            {
                TcpPhoneLine line;
                try
                {
                    line = new TcpPhoneLine(setting.ModemPort, _devices?.ModemPhoneBook);
                }
                catch (System.Net.Sockets.SocketException ex)
                {
                    throw new ArgumentException(port.Name + ": the modem cannot take calls on TCP port " + setting.ModemPort + ": " + ex.Message, nameof(text), ex);
                }
                port.AttachModem(line, _modemCable);
            }
        }

        // A client came onto a device (raised before the manager lists it, as on the PC): on one
        // of these ports, while shared, the terminal cable's inputs go active.
        private void OnTransportAttached(RetroCore.Abstractions.Machines.Console.IMachineConsole device, RetroCore.Abstractions.Machines.Console.IConsoleTransport transport)
        {
            int index = SharedIndex(device);
            if (index >= 0) _ports[index].SetSharedClient(true);
        }

        // A client left a device: while shared, the inputs stay active only if another client is
        // still on the port.
        private void OnTransportDetached(RetroCore.Abstractions.Machines.Console.IMachineConsole device, RetroCore.Abstractions.Machines.Console.IConsoleTransport transport)
        {
            int index = SharedIndex(device);
            if (index >= 0) _ports[index].SetSharedClient(_devices!.IsBusy(_ports[index].Name));
        }

        // The index of the port the device is, when that port is set to shared; else -1.
        private int SharedIndex(RetroCore.Abstractions.Machines.Console.IMachineConsole device)
        {
            if (device == null || _devices == null) return -1;
            for (int i = 0; i < _ports.Length; i++)
            {
                if (string.Equals(_ports[i].Name, device.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return string.Equals(_settings[i], SerialConnectionSetting.Shared, StringComparison.Ordinal) ? i : -1;
                }
            }
            return -1;
        }
        /// <summary>
        /// Closes every modem's telephone line (the machine is being released): its listening port
        /// and every call on it.
        /// </summary>
        public void ClosePhoneLines()
        {
            for (int i = 0; i < _ports.Length; i++)
            {
                _ports[i].ClosePhoneLine();
            }
        }

        // The printers on the line now, in port order.
        private void CollectPrinters(List<PortPrinter> into)
        {
            for (int i = 0; i < _ports.Length; i++)
            {
                if (_ports[i].PrinterAttached)
                {
                    into.Add(_ports[i].Printer);
                }
            }
        }

        private int IndexOf(string portName)
        {
            for (int i = 0; i < _ports.Length; i++)
            {
                if (string.Equals(_ports[i].Name, portName, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            throw new ArgumentException("No serial port named '" + portName + "'.", nameof(portName));
        }
    }
}
