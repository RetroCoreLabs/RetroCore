//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Buses.NDBus;
using RetroCore.Machines.Base;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.ND100
{
    /// <summary>
    /// The TCP port of the console and of each terminal: set, changed and taken away while the
    /// machine runs, and saved with the machine's settings.
    /// </summary>
    [MachineOption(Tab = MachineOptionTab.Ports, Name = ConsolePortOption, Default = "0", Kind = MachineOptionKind.Int,
        Min = 0, Max = 65535, RequiresReset = false,
        Description = "The TCP port where a Telnet client reaches the operator's console, next to the terminal window. 0 means none. The command console.serve does the same.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = TerminalOption, Default = "", Repeatable = true, RequiresReset = true,
        ValueCheck = typeof(Nd100TerminalPortCheck),
        Description = "Terminals and their TCP ports, one a line: the terminal's number (2 to 51), a colon and the port, for example 5:9005. A terminal the machine does not have is added. Several terminals can share a port: each caller gets the next free one. The command connection.port does the same.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = ConsoleTerminalOption, Default = TextScreen, Values = TextScreen + "|" + Tdv2200 + "|" + Tdv2215, RequiresReset = false,
        ValueLabels = "text=Text screen|tdv2200=Tandberg TDV 2200|tdv2215=Tandberg TDV 2215",
        Description = "What the operator's console is shown on: the plain text screen, or a complete emulated terminal with its own firmware and keyboard, which needs that terminal's ROM files. The command console.terminal does the same.")]
    public partial class ND100Machine : IConfigurableMachine, IConsoleTerminalChoice
    {
        private const string ConsolePortOption = "console-port";
        private const string TerminalOption = "terminal";
        private const string ConsoleTerminalOption = "console-terminal";
        private const string TextScreen = "text";
        private const string Tdv2200 = "tdv2200";
        private const string Tdv2215 = "tdv2215";

        /// <summary>Why the web page refuses a card its line to the outside.</summary>
        internal const string NoLinesInABrowser = "A web page cannot open network connections or serial ports.";

        /// <summary>The highest terminal number the terminal card takes.</summary>
        internal const int LastTerminalNumber = 51;

        // The terminals of the settings, by number. A CPU that is built again starts without cards,
        // so they are added again then.
        private readonly SortedDictionary<byte, int> _terminalsOfSettings = new SortedDictionary<byte, int>();

        /// <inheritdoc/>
        public string ConsoleTerminal { get; private set; } = string.Empty;

        /// <inheritdoc/>
        public event ConsoleTerminalChanged? OnConsoleTerminalChanged;

        /// <summary>Takes the machine's own settings; words it does not know are left alone.</summary>
        /// <param name="args">The settings, each <c>--name=value</c>.</param>
        /// <exception cref="ArgumentException">A setting has a wrong value, or a port could not be opened.</exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;

            const string consolePrefix = "--" + ConsolePortOption + "=";
            const string terminalPrefix = "--" + TerminalOption + "=";
            const string consoleTerminalPrefix = "--" + ConsoleTerminalOption + "=";
            string problems = string.Empty;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                string problem = string.Empty;
                if (arg.StartsWith(consolePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    string text = arg.Substring(consolePrefix.Length).Trim();
                    if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port > 65535)
                    {
                        problem = ConsolePortOption + " must be a port number from 0 to 65535, not '" + text + "'.";
                    }
                    else
                    {
                        TrySetTerminalPort(1, port, out problem);
                    }
                }
                else if (arg.StartsWith(terminalPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    if (Nd100TerminalPortCheck.TryParse(arg.Substring(terminalPrefix.Length), out byte number, out int port, out problem))
                    {
                        _terminalsOfSettings[number] = port;
                        AddTerminalOfSettings(number, port, out problem);
                    }
                }
                else if (arg.StartsWith(consoleTerminalPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    problem = ChooseConsoleTerminal(arg.Substring(consoleTerminalPrefix.Length).Trim());
                }

                // One wrong setting does not keep the others from being used.
                if (problem.Length > 0) problems += (problems.Length > 0 ? " " : string.Empty) + problem;
            }

            if (problems.Length > 0) throw new ArgumentException(problems, nameof(args));
        }

        // Gives what is wrong with the choice, or an empty text.
        private string ChooseConsoleTerminal(string choice)
        {
            string terminal = choice.ToLowerInvariant();
            if (terminal == TextScreen) terminal = string.Empty;
            else if (terminal != Tdv2200 && terminal != Tdv2215)
                return ConsoleTerminalOption + " must be " + TextScreen + ", " + Tdv2200 + " or " + Tdv2215 + ", not '" + choice + "'.";

            if (terminal == ConsoleTerminal) return string.Empty;
            ConsoleTerminal = terminal;
            OnConsoleTerminalChanged?.Invoke(terminal);
            return string.Empty;
        }

        /// <summary>
        /// Puts a terminal on a TCP port, moves it to another, or takes it off. A port that nothing
        /// serves yet is opened. A caller on the old port is hung up.
        /// </summary>
        /// <param name="number">The terminal's number, as <c>device.add TERM</c> takes it; 1 is the console.</param>
        /// <param name="port">The port, or 0 for none.</param>
        /// <param name="problem">What went wrong, or an empty text.</param>
        /// <returns>True when the terminal is on the port, or on none when that was asked for.</returns>
        public bool TrySetTerminalPort(byte number, int port, out string problem)
        {
            problem = string.Empty;
            NDBusTerminal? terminal = FindTerminal(number);
            if (terminal == null)
            {
                problem = "The machine has no terminal " + number.ToString(CultureInfo.InvariantCulture) + ".";
                return false;
            }

            if (port == 0)
            {
                ConnectionManager.ReleaseTcpPort(terminal);
                return true;
            }

            if (OperatingSystem.IsBrowser())
            {
                problem = NoLinesInABrowser;
                return false;
            }

            // The new port first: when it cannot be opened the terminal stays where it is.
            string portText = port.ToString(CultureInfo.InvariantCulture);
            if (!ConnectionManager.OpenTerminalPort(port))
            {
                problem = "TCP port " + portText + " could not be opened: another program has it.";
                return false;
            }

            bool taken = ReferenceEquals(terminal, mem.DefaultConsoleTerminal)
                ? AttachConsoleToTcp(port)
                : ConnectionManager.RegisterTcpDevice(terminal, port);
            if (!taken) problem = "TCP port " + portText + " has no room for more terminals.";
            return taken;
        }

        /// <summary>Finds a terminal card by its number.</summary>
        /// <param name="number">The number, as <c>device.add TERM</c> takes it.</param>
        /// <returns>The card, or null when the machine has none with that number.</returns>
        private NDBusTerminal? FindTerminal(byte number)
        {
            if (number < 1 || number > LastTerminalNumber) return null;

            // The number is a switch on the card that chooses its address; the card has the table.
            int address = new NDBusTerminal(number).NDBusAddressBase;
            IReadOnlyList<IIODevice16> cards = systemBus.GetIODevices16();
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i] is NDBusTerminal terminal && terminal.NDBusAddressBase == address) return terminal;
            }

            return null;
        }

        /// <summary>Adds the terminals of the settings to a machine whose CPU was built again.</summary>
        private void AddTerminalsOfSettings()
        {
            byte[] numbers = new byte[_terminalsOfSettings.Count];
            _terminalsOfSettings.Keys.CopyTo(numbers, 0);
            for (int i = 0; i < numbers.Length; i++)
            {
                if (!AddTerminalOfSettings(numbers[i], _terminalsOfSettings[numbers[i]], out string problem))
                {
                    Common.Logger.Log("[ND100] " + problem, Common.Logger.LogLevel.Error);
                }
            }
        }

        private bool AddTerminalOfSettings(byte number, int port, out string problem)
        {
            if (FindTerminal(number) == null && CreateAndRegisterDevice("TERM", number) == null)
            {
                problem = LastAddError ?? "Terminal " + number.ToString(CultureInfo.InvariantCulture) + " could not be added.";
                return false;
            }

            return TrySetTerminalPort(number, port, out problem);
        }
    }
}
