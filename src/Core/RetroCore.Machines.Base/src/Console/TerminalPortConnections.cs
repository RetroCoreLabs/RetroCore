//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// The connection setting of a machine's plain serial ports, the ones that take a terminal or
    /// the shared serial server (<see cref="SerialConnectionSetting.TerminalOrSharedValues"/>).
    /// A machine supplies only its port names; this marks a port set to <c>shared</c> in the
    /// machine's device list, which is all the shared serial server needs to offer it
    /// (serial-port-shared-server-design.md).
    /// </summary>
    /// <remarks>
    /// <para>The machine declares one <c>MachineOption</c> per port (name = the port's name,
    /// values <see cref="SerialConnectionSetting.TerminalOrSharedValues"/>, description ending in
    /// <see cref="SerialConnectionSetting.TerminalOrSharedHelp"/>) and passes each configuration argument to
    /// <see cref="TryConfigure"/>, so <c>--serial0=shared</c> in a machine's .ini sets it.</para>
    /// <para>A machine that models carrier on the port follows the client from
    /// <see cref="CharacterDeviceManager.OnTransportAttached"/> and
    /// <see cref="CharacterDeviceManager.OnTransportDetached"/>, as the PC does; nothing here
    /// changes the port's signals.</para>
    /// <para>Runs on the machine's thread, as the configuration does.</para>
    /// </remarks>
    public sealed class TerminalPortConnections
    {
        private readonly CharacterDeviceManager _devices;
        private readonly string[] _names;
        private readonly string[] _settings;

        /// <summary>
        /// Builds the setting for the given ports, each set to a terminal.
        /// </summary>
        /// <param name="devices">The machine's device list (<c>MachineBase.CharacterDevices</c>).</param>
        /// <param name="portNames">The ports' names, as their consoles are named.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="devices"/>, <paramref name="portNames"/> or one of the names is <see langword="null"/>.
        /// </exception>
        public TerminalPortConnections(CharacterDeviceManager devices, params string[] portNames)
        {
            _devices = devices ?? throw new ArgumentNullException(nameof(devices));
            if (portNames == null) throw new ArgumentNullException(nameof(portNames));
            _names = new string[portNames.Length];
            _settings = new string[portNames.Length];
            for (int i = 0; i < portNames.Length; i++)
            {
                _names[i] = portNames[i] ?? throw new ArgumentNullException(nameof(portNames));
                _settings[i] = SerialConnectionSetting.Terminal;
            }
        }

        /// <summary>
        /// Gets the setting of a port as last applied, in lower case.
        /// </summary>
        /// <param name="portName">The port's name.</param>
        /// <returns><c>terminal</c> or <c>shared</c>.</returns>
        /// <exception cref="ArgumentException">Thrown when no port has that name.</exception>
        public string SettingOf(string portName)
        {
            return _settings[IndexOf(portName)];
        }

        /// <summary>
        /// Applies one configuration argument when it is <c>--NAME=VALUE</c> for one of the ports.
        /// </summary>
        /// <param name="argument">One argument, for example <c>--serial0=shared</c>.</param>
        /// <returns>True when the argument was for one of the ports and has been applied; false
        /// when it is for something else.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when the argument names a port but its value is not <c>terminal</c> or <c>shared</c>.
        /// </exception>
        public bool TryConfigure(string argument)
        {
            if (argument == null || !argument.StartsWith("--", StringComparison.Ordinal)) return false;
            int equals = argument.IndexOf('=');
            if (equals < 3) return false;
            string name = argument.Substring(2, equals - 2);
            for (int i = 0; i < _names.Length; i++)
            {
                if (string.Equals(_names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    SetConnection(i, argument.Substring(equals + 1));
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Sets what a port is connected to: <c>terminal</c> or <c>shared</c>.
        /// </summary>
        /// <param name="portName">The port's name.</param>
        /// <param name="text">The setting.</param>
        /// <exception cref="ArgumentException">
        /// Thrown when no port has that name, or the setting is not <c>terminal</c> or <c>shared</c>.
        /// </exception>
        public void SetConnection(string portName, string text)
        {
            SetConnection(IndexOf(portName), text);
        }

        private void SetConnection(int index, string text)
        {
            if (!SerialConnectionSetting.TryParseTerminalOrShared(text, out SerialConnectionSetting? setting, out string? error) || setting == null)
            {
                throw new ArgumentException(_names[index] + ": " + error, nameof(text));
            }
            _settings[index] = setting.Text;
            // "shared" marks the port for the shared serial server; terminal clears it (its spec
            // is empty: no host transport).
            _devices.SetConnection(_names[index], setting.TransportSpec);
        }

        private int IndexOf(string portName)
        {
            for (int i = 0; i < _names.Length; i++)
            {
                if (string.Equals(_names[i], portName, StringComparison.OrdinalIgnoreCase)) return i;
            }
            throw new ArgumentException("No serial port named '" + portName + "'.", nameof(portName));
        }
    }
}