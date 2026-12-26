//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// The controller ports every machine has: a machine declares its ports
    /// (<see cref="AddControllerPort"/>) and reads them when told they changed; everything else
    /// (the pads, the keyboard joystick, the mapping, the settings) is shared code.
    /// </summary>
    /// <remarks>
    /// The host's <see cref="ControllerRouter"/> gives each port its signal on the machine's
    /// thread, once per frame, and only a port whose state changed calls the machine. A machine
    /// whose ports come and go with cards overrides <see cref="CollectControllerPorts"/> and calls
    /// <see cref="ControllerPortList.Changed"/> on <see cref="ControllerPorts"/> when its cards
    /// change. See <c>src/docs/architecture/controller-input-design.md</c>.
    /// </remarks>
    public abstract partial class MachineBase
    {
        // ── Fields ──

        private readonly List<ControllerPort> _declaredControllerPorts = new List<ControllerPort>();
        private ControllerPortList? _controllerPorts;

        // ── Properties ──

        /// <summary>
        /// Gets the machine's controller ports and its keyboard joystick switch; empty for a
        /// machine without a controller port.
        /// </summary>
        public ControllerPortList ControllerPorts
        {
            get
            {
                if (_controllerPorts == null)
                {
                    _controllerPorts = new ControllerPortList(CollectControllerPorts);
                }
                return _controllerPorts;
            }
        }

        // ── Protected methods ──

        /// <summary>
        /// Declares a controller port of the machine. Call from the constructor, in the order the
        /// ports are listed (the default mapping gives the first port pad 1, the second pad 2).
        /// </summary>
        /// <param name="info">
        /// What the port is.
        /// </param>
        /// <param name="changed">
        /// Called on the machine's thread when what the port sees changes; read
        /// <see cref="ControllerPort.State"/> there and drive the hardware lines.
        /// </param>
        /// <returns>
        /// The port.
        /// </returns>
        protected ControllerPort AddControllerPort(ControllerPortInfo info, ControllerPortChangedHandler changed)
        {
            ControllerPort port = new ControllerPort(info, _declaredControllerPorts.Count, changed);
            _declaredControllerPorts.Add(port);
            _controllerPorts?.Changed();
            return port;
        }

        /// <summary>
        /// Adds the controller ports the machine has now, in its fixed order. The default adds the
        /// ports declared with <see cref="AddControllerPort"/>; a machine whose cards bring ports
        /// adds theirs too.
        /// </summary>
        /// <param name="into">
        /// The list the ports are added to.
        /// </param>
        protected virtual void CollectControllerPorts(List<ControllerPort> into)
        {
            for (int i = 0; i < _declaredControllerPorts.Count; i++)
            {
                into.Add(_declaredControllerPorts[i]);
            }
        }
    }
}
