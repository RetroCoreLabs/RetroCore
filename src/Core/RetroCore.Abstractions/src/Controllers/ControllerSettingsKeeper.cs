//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// Raised when saved controller settings could not be applied to a port that came later.
    /// </summary>
    /// <param name="problem">
    /// What could not be done, in plain words.
    /// </param>
    public delegate void ControllerSettingsProblemHandler(string problem);

    /// <summary>
    /// Keeps the controller ports of a running machine set up from its saved controller settings:
    /// every port the machine has when it starts, and every port that comes later (a game port
    /// card fitted while it runs).
    /// </summary>
    /// <remarks>
    /// <para>The keeper listens to <see cref="ControllerPortList.PortsChanged"/> and gives each new
    /// port its saved settings (<see cref="ControllerPortSettings.ApplyToNewPorts"/>). A port
    /// already set up keeps what it has, so a <c>machine.controller.setup</c> line typed at run
    /// time stays.</para>
    /// <para>Front-end neutral: any host keeps one, attaches each machine it starts and detaches it
    /// when it stops. <see cref="Attach"/> and <see cref="Detach"/> run on the machine's thread (or
    /// with it paused); <see cref="Problem"/> is raised on the machine's thread.</para>
    /// </remarks>
    public sealed class ControllerSettingsKeeper
    {
        // ── Fields ──

        private ControllerPortList? _list;
        private IControllerPortMachine? _machine;
        private IReadOnlyList<ControllerPortSettings> _saved = new List<ControllerPortSettings>();

        // ── Events ──

        /// <summary>
        /// Raised when a saved setting could not be applied to a port that came later.
        /// </summary>
        public event ControllerSettingsProblemHandler? Problem;

        // ── Properties ──

        /// <summary>
        /// Gets the machine the keeper looks after, or null.
        /// </summary>
        public IControllerPortMachine? Machine => _machine;

        // ── Public methods ──

        /// <summary>
        /// Looks after a machine that just started: its ports get the saved settings now, every
        /// port that comes later gets them when it comes, and its keyboard joystick switch is set.
        /// The machine looked after before is let go first (<see cref="Detach"/>).
        /// </summary>
        /// <param name="machine">
        /// The machine; one without controller ports is only let go of.
        /// </param>
        /// <param name="saved">
        /// The machine's saved controller settings, or null when none were saved (the ports keep
        /// their default mapping).
        /// </param>
        /// <param name="keyboardJoystick">
        /// The saved keyboard joystick switch, or null to leave it as the machine has it.
        /// </param>
        /// <param name="problems">
        /// Gets what could not be applied now, in plain words.
        /// </param>
        public void Attach(object machine, IReadOnlyList<ControllerPortSettings>? saved, bool? keyboardJoystick, List<string> problems)
        {
            Detach();
            if (machine is not IControllerPortMachine ports)
            {
                return;
            }
            _machine = ports;
            // A list saved before a port was renamed reaches the port by its new id.
            _saved = ports.ControllerPorts.WithCurrentIds(saved) ?? new List<ControllerPortSettings>();
            ControllerPortSettings.ApplyToNewPorts(ports, _saved, problems);
            _list = ports.ControllerPorts;
            if (keyboardJoystick.HasValue)
            {
                _list.KeyboardJoystick = keyboardJoystick.Value;
            }
            _list.PortsChanged += OnPortsChanged;
        }

        /// <summary>
        /// Lets the machine go: no more listening, and every port reads let go.
        /// </summary>
        public void Detach()
        {
            if (_list != null)
            {
                _list.PortsChanged -= OnPortsChanged;
                IReadOnlyList<ControllerPort> ports = _list.Ports;
                for (int i = 0; i < ports.Count; i++)
                {
                    ports[i].Release();
                }
                _list = null;
            }
            _machine = null;
            _saved = new List<ControllerPortSettings>();
        }

        /// <summary>
        /// Takes new saved settings while the machine runs (the user changed them in a window):
        /// every port the machine has now that the list names is set up again at once, a port
        /// that comes later gets them when it comes, and the keyboard joystick switch is set.
        /// </summary>
        /// <param name="saved">
        /// The new saved settings, which may also name ports the machine does not have now.
        /// </param>
        /// <param name="keyboardJoystick">
        /// The keyboard joystick switch, or null to leave it as it is.
        /// </param>
        /// <param name="problems">
        /// Gets what could not be applied, in plain words.
        /// </param>
        public void Update(IReadOnlyList<ControllerPortSettings> saved, bool? keyboardJoystick, List<string> problems)
        {
            if (_list == null)
            {
                return;
            }
            // A list saved before a port was renamed reaches the port by its new id.
            saved = _list.WithCurrentIds(saved)!;
            _saved = saved;
            IReadOnlyList<ControllerPort> ports = _list.Ports;
            for (int i = 0; i < ports.Count; i++)
            {
                for (int j = 0; j < saved.Count; j++)
                {
                    if (string.Equals(saved[j].Port, ports[i].Id, System.StringComparison.OrdinalIgnoreCase))
                    {
                        if (!saved[j].ApplyTo(ports[i], out string problem))
                        {
                            problems.Add(problem);
                        }
                        break;
                    }
                }
            }
            if (keyboardJoystick.HasValue)
            {
                _list.KeyboardJoystick = keyboardJoystick.Value;
            }
        }

        // ── Private methods ──

        // The machine's port list changed: a port that came gets its saved settings.
        private void OnPortsChanged()
        {
            if (_machine == null)
            {
                return;
            }
            List<string> problems = new List<string>();
            ControllerPortSettings.ApplyToNewPorts(_machine, _saved, problems);
            for (int i = 0; i < problems.Count; i++)
            {
                Problem?.Invoke(problems[i]);
            }
        }
    }
}
