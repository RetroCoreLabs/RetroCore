//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Adapters.Console.Zilog
{
    /// <summary>
    /// The two serial ports of a Macintosh on its SCC: the modem port (channel A, port name
    /// <c>modem-port</c>) and the printer port (channel B, <c>printer-port</c>), each taking a
    /// terminal or a serial printer.
    /// </summary>
    /// <remarks>
    /// <para>Guide to the Macintosh Family Hardware, 2nd edition (1990), chapter 10: port A is the
    /// modem port and port B the printer port, both on the Z8530 SCC, and apart from port A's
    /// higher interrupt priority (and, from the SE on, synchronous clocking) the two are the same
    /// (page 362). So both can take a printer; the printer port is the one the printer is on.</para>
    /// <para>The printer's handshake: HSKi (pin 2) is received at the SCC's CTS and is meant for
    /// the external device's DTR (page 362), so a printer on the line holds CTS active. GPi (pin 7)
    /// reaches DCD only from the SE on; on the Macintosh Plus and earlier pin 7 is not connected
    /// and the SCC's DCD inputs are the mouse (pages 360 and 362). Whether a printer cable drives
    /// GPi on the later machines depends on the cable, which no document on disk describes, so
    /// the printer drives CTS only on every Macintosh and DCD stays with the machine
    /// (<see cref="Z8530PrinterHandshake.Cts"/>; BUGS.md "Macintosh printer cable GPi").</para>
    /// <para>The machine keeps one of these, hands <see cref="Consoles"/> out through its
    /// <see cref="IConsoleHost"/>, the printer lists through its <see cref="IPrinterMachine"/> and
    /// <see cref="IPrinterPortMachine"/>, and passes each configuration argument to
    /// <see cref="TryConfigure"/>. Everything runs on the machine's thread except the host side of
    /// the consoles, as <see cref="Z8530ChannelConsole"/> describes.</para>
    /// </remarks>
    public sealed class MacSccSerialPorts
    {
        /// <summary>The modem port's name and option name (SCC channel A).</summary>
        public const string ModemPortName = "modem-port";

        /// <summary>The printer port's name and option name (SCC channel B).</summary>
        public const string PrinterPortName = "printer-port";

        private readonly Z8530ChannelConsole _modemPort;
        private readonly Z8530ChannelConsole _printerPort;
        private readonly IMachineConsole[] _consoles;
        private readonly Z8530PrinterPorts _printers;

        /// <summary>
        /// Builds the two ports on the machine's SCC, each set to a terminal.
        /// </summary>
        /// <param name="scc">The machine's SCC.</param>
        /// <param name="devices">
        /// The machine's device list, which a port set to <c>shared</c> is marked in, so the
        /// machine's shared serial server offers it; <see langword="null"/> where there is none (a
        /// port can then not be shared).
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="scc"/> is <see langword="null"/>.
        /// </exception>
        /// <param name="modemCable">
        /// The machine's modem cable, so a port can also be set to <c>modem</c>; <see langword="null"/> for none.
        /// </param>
        public MacSccSerialPorts(Z8530SCC scc, CharacterDeviceManager? devices = null, Z8530ModemCable? modemCable = null)
        {
            if (scc == null) throw new ArgumentNullException(nameof(scc));
            _modemPort = new Z8530ChannelConsole(scc, channelA: true, ModemPortName, ConsoleKind.Serial,
                printerHandshake: Z8530PrinterHandshake.Cts);
            _printerPort = new Z8530ChannelConsole(scc, channelA: false, PrinterPortName, ConsoleKind.Serial,
                printerHandshake: Z8530PrinterHandshake.Cts);
            _consoles = new IMachineConsole[] { _modemPort, _printerPort };
            // A terminal on a shared port is seen on CTS only: the other end's DTR reaches CTS
            // (HSKi), and DCD is not used by Macintosh computers (Inside Macintosh: Devices, Serial
            // Driver, pages 7-4 to 7-7); on the Plus and earlier DCD is the mouse.
            _printers = new Z8530PrinterPorts(devices, Z8530PrinterHandshake.Cts, modemCable, _modemPort, _printerPort);
        }

        /// <summary>
        /// Raised when a printer comes onto a port or leaves it.
        /// </summary>
        public event PrinterListChangedHandler? PrintersChanged
        {
            add => _printers.PrintersChanged += value;
            remove => _printers.PrintersChanged -= value;
        }

        /// <summary>Gets the modem port (SCC channel A).</summary>
        public Z8530ChannelConsole ModemPort => _modemPort;

        /// <summary>Gets the printer port (SCC channel B).</summary>
        public Z8530ChannelConsole PrinterPort => _printerPort;

        /// <summary>Gets both ports, modem port first, for the machine's console list.</summary>
        public IReadOnlyList<IMachineConsole> Consoles => _consoles;

        /// <summary>Gets the printers on the line now, in port order.</summary>
        public IReadOnlyList<PortPrinter> PrinterPorts => _printers.PrinterPorts;

        /// <summary>Gets the same printers as <see cref="PrinterPorts"/>, as printer devices.</summary>
        public IReadOnlyList<IPrinterDevice> Printers => _printers.Printers;

        /// <summary>
        /// Applies one configuration argument when it is <c>--modem-port=VALUE</c> or
        /// <c>--printer-port=VALUE</c>.
        /// </summary>
        /// <param name="argument">One argument, for example <c>--printer-port=printer</c>.</param>
        /// <returns>True when the argument was for one of the ports and has been applied.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when the argument names a port but its value is not <c>terminal</c> or <c>printer</c>.
        /// </exception>
        public bool TryConfigure(string argument)
        {
            return _printers.TryConfigure(argument);
        }

        /// <summary>
        /// Closes the modems' telephone lines (the machine is being released).
        /// </summary>
        public void ClosePhoneLines()
        {
            _printers.ClosePhoneLines();
        }

        /// <summary>
        /// Gets the setting of a port as last applied.
        /// </summary>
        /// <param name="portName"><see cref="ModemPortName"/> or <see cref="PrinterPortName"/>.</param>
        /// <returns><c>terminal</c> or <c>printer</c>.</returns>
        public string SettingOf(string portName)
        {
            return _printers.SettingOf(portName);
        }
    }
}
