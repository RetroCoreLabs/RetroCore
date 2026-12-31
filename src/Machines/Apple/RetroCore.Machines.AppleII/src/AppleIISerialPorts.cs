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
using RetroCore.Machines.Base.Console;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The serial lines of the Super Serial Cards in slot 1 and slot 2, and the lists of consoles and printers a host
    /// shows. A line without a card is in no list.
    /// </summary>
    public sealed class AppleIISerialPorts
    {
        /// <summary>The settings of the two lines, and their names.</summary>
        internal const string Line1 = "serial1";
        internal const string Line2 = "serial2";

        internal const string Values = SerialConnectionSetting.TerminalPrinterOrSharedValues + "|modem";
        internal const string Labels = SerialConnectionSetting.TerminalPrinterOrSharedLabels + "|modem=Modem";
        internal const string ValueDescriptions = SerialConnectionSetting.TerminalPrinterOrSharedDescriptions
            + "|modem=A Hayes Smartmodem 2400: the program dials out over TCP with AT commands (ATDT host:port, or a number in the modems' phone book); a TCP connection to the port for incoming calls rings it (0: no incoming calls).";
        internal const string Parameters = SerialConnectionSetting.TerminalPrinterSharedOrModemParameters;
        internal const string Description = "What the Super Serial Card in this slot is connected to. The switches of the card are set for it as the "
            + "card's manual says. In an .ini script: machine.start appleiiplus --args \"--slot1=ssc --serial1=printer\".";

        private readonly CharacterDeviceManager _devices;
        private readonly Action _consolesChanged;
        private readonly AppleIISerialLine[] _lines =
        {
            new AppleIISerialLine(Line1, 1, SerialConnectionSetting.Printer),
            new AppleIISerialLine(Line2, 2, SerialConnectionSetting.Terminal),
        };
        private readonly PrinterPortList _printers;
        private IMachineConsole[] _consoles = Array.Empty<IMachineConsole>();

        /// <summary>Makes the two lines.</summary>
        /// <param name="devices">The machine's list of character devices.</param>
        /// <param name="consolesChanged">Called when <see cref="Consoles"/> is another list.</param>
        internal AppleIISerialPorts(CharacterDeviceManager devices, Action consolesChanged)
        {
            _devices = devices;
            _consolesChanged = consolesChanged;
            _printers = new PrinterPortList(CollectPrinters);
            for (int i = 0; i < _lines.Length; i++) _lines[i].PhoneBook = devices.ModemPhoneBook;
            devices.OnTransportAttached += (device, _) => SetSharedClient(device, true);
            devices.OnTransportDetached += (device, _) => SetSharedClient(device, devices.IsBusy(device.Name));
        }

        /// <summary>The terminal of slot 1.</summary>
        public IMachineConsole PrimaryConsole => _lines[0].Console;

        /// <summary>The terminals of the lines that have a card.</summary>
        public IReadOnlyList<IMachineConsole> Consoles => _consoles;

        /// <summary>The printers.</summary>
        public PrinterPortList Printers => _printers;

        /// <summary>The line of a slot.</summary>
        /// <param name="slot">1 or 2.</param>
        /// <returns>The line.</returns>
        public AppleIISerialLine LineOf(int slot) => _lines[slot - 1];

        /// <summary>A card went in or out: makes the lists again.</summary>
        internal void CardsChanged()
        {
            List<IMachineConsole> consoles = new List<IMachineConsole>();
            for (int i = 0; i < _lines.Length; i++)
            {
                if (_lines[i].HasCard) consoles.Add(_lines[i].Console);
            }
            _consoles = consoles.ToArray();
            _consolesChanged();
            _printers.Changed();
        }

        /// <summary>Takes <c>--serial1=</c> or <c>--serial2=</c>.</summary>
        /// <param name="argument">The argument.</param>
        /// <returns>True when it was one of them.</returns>
        /// <exception cref="ArgumentException">The line cannot be connected to that.</exception>
        internal bool TryConfigure(string argument)
        {
            for (int i = 0; i < _lines.Length; i++)
            {
                string name = _lines[i].Console.Name;
                string prefix = "--" + name + "=";
                if (!argument.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

                string text = argument.Substring(prefix.Length);
                if (!SerialConnectionSetting.TryParseTerminalPrinterSharedOrModem(text, out SerialConnectionSetting? setting, out string? error)
                    || setting == null || setting.IsIsp)
                {
                    throw new ArgumentException(name + ": " + (error ?? "'" + text + "' is not a choice for this port.") );
                }
                _lines[i].SetConnection(setting);
                _devices.SetConnection(name, setting.TransportSpec);
                _printers.Changed();
                return true;
            }
            return false;
        }

        /// <summary>Ends the calls of the modems and closes their ports.</summary>
        internal void Close()
        {
            for (int i = 0; i < _lines.Length; i++) _lines[i].Dispose();
        }

        private void CollectPrinters(List<PortPrinter> into)
        {
            for (int i = 0; i < _lines.Length; i++)
            {
                if (_lines[i].HasCard && _lines[i].HasPrinter) into.Add(_lines[i].Printer);
            }
        }

        private void SetSharedClient(IMachineConsole device, bool on)
        {
            for (int i = 0; i < _lines.Length; i++)
            {
                if (!string.Equals(_lines[i].Console.Name, device.Name, StringComparison.OrdinalIgnoreCase)) continue;
                _lines[i].SharedClient = on;
                _lines[i].SyncSignals();
            }
        }
    }
}
