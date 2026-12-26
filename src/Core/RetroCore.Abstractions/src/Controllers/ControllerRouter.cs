//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// Gives every controller port of the running machine its signal: each frame it reads the
    /// host's game pads and the keyboard joystick keys and maps them onto the ports by their
    /// settings.
    /// </summary>
    /// <remarks>
    /// <para><b>One per host.</b> Every front end keeps one router and one
    /// <see cref="GamepadInbox"/>. The pad reader fills the inbox (on its own thread in the window
    /// program, in the frame loop of the console program); the router is attached to each machine
    /// the host starts and is updated on the machine's thread, once per frame.</para>
    /// <para><b>Keys.</b> A host key reaches the router only while the machine's keyboard joystick
    /// switch is on and the key belongs to a port whose source is the keyboard
    /// (<see cref="ClaimsKey"/>, which the window asks on its own thread). Such a key goes to
    /// <see cref="KeyDown"/> / <see cref="KeyUp"/> on the machine's thread instead of to the
    /// machine's keyboard, so it drives the joystick only.</para>
    /// <para><b>Threads.</b> <see cref="Attach"/>, <see cref="Detach"/>, <see cref="Update"/>,
    /// <see cref="KeyDown"/> and <see cref="KeyUp"/> run on the machine's thread (or with it
    /// stopped); a lock keeps an attach from another thread safe. <see cref="ClaimsKey"/> may be
    /// asked from any thread: it reads a key table that is replaced whole, never changed in
    /// place.</para>
    /// </remarks>
    public sealed class ControllerRouter
    {
        // ── Fields ──

        private readonly object _gate = new object();
        private readonly GamepadInbox _pads;
        private readonly bool[] _held = new bool[KeySlots];
        private readonly List<List<KeyboardJoystickBinding>> _bindings = new List<List<KeyboardJoystickBinding>>();

        private volatile ControllerPortList? _list;
        private volatile bool[] _claimed = new bool[KeySlots];

        // What the bindings and the key table were built from, so they are built again only when
        // the ports or a port's settings change (settings are replaced, never changed in place).
        private IReadOnlyList<ControllerPort>? _builtPorts;
        private ControllerPortSettings[] _builtSettings = System.Array.Empty<ControllerPortSettings>();

        // ── Constants ──

        // The highest HostKey value is 208; every key has a slot.
        private const int KeySlots = 256;

        // ── Constructors ──

        /// <summary>
        /// Builds a router reading the pads of an inbox.
        /// </summary>
        /// <param name="pads">
        /// The inbox the host's pad reader fills.
        /// </param>
        public ControllerRouter(GamepadInbox pads)
        {
            _pads = pads ?? throw new System.ArgumentNullException(nameof(pads));
        }

        // ── Properties ──

        /// <summary>
        /// Gets the inbox the router reads the pads from.
        /// </summary>
        public GamepadInbox Pads => _pads;

        /// <summary>
        /// Gets the controller ports of the machine the router is attached to, or null.
        /// </summary>
        public ControllerPortList? Ports => _list;

        // ── Public methods ──

        /// <summary>
        /// Attaches the router to a machine: from now on its ports get the signals. The machine
        /// attached before is let go first (<see cref="Detach"/>).
        /// </summary>
        /// <param name="machine">
        /// The machine; one that is not an <see cref="IControllerPortMachine"/> is only let go of.
        /// </param>
        public void Attach(object? machine)
        {
            lock (_gate)
            {
                DetachLocked();
                if (machine is IControllerPortMachine ports)
                {
                    _list = ports.ControllerPorts;
                }
            }
        }

        /// <summary>
        /// Lets the machine go: every port reads let go, and every held key is forgotten.
        /// </summary>
        public void Detach()
        {
            lock (_gate)
            {
                DetachLocked();
            }
        }

        /// <summary>
        /// Maps the pads and the held keys onto every port. Call once per frame on the machine's
        /// thread.
        /// </summary>
        public void Update()
        {
            lock (_gate)
            {
                ControllerPortList? list = _list;
                if (list == null)
                {
                    return;
                }
                IReadOnlyList<ControllerPort> ports = list.Ports;
                Rebuild(ports);
                bool keyboardOn = list.KeyboardJoystick;
                for (int i = 0; i < ports.Count; i++)
                {
                    ControllerPort port = ports[i];
                    ControllerPortSettings settings = port.Settings;
                    switch (settings.Source)
                    {
                        case ControllerSource.Pad:
                            if (_pads.TryRead(settings.Pad - 1, out GamepadState pad))
                            {
                                port.Set(ControllerMapper.FromPad(port.Info, settings, pad));
                            }
                            else
                            {
                                port.Release();
                            }
                            break;
                        case ControllerSource.Keyboard:
                            if (keyboardOn)
                            {
                                port.Set(ControllerMapper.FromKeys(port.Info, _bindings[i], _held));
                            }
                            else
                            {
                                port.Release();
                            }
                            break;
                        default:
                            port.Release();
                            break;
                    }
                }
            }
        }

        /// <summary>
        /// Tells whether a host key belongs to the keyboard joystick now: the machine's switch is
        /// on and a port whose source is the keyboard uses the key. Safe on any thread.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        /// <returns>
        /// True when the key must go to <see cref="KeyDown"/> / <see cref="KeyUp"/> and not to the
        /// machine's keyboard.
        /// </returns>
        public bool ClaimsKey(HostKey key)
        {
            ControllerPortList? list = _list;
            if (list == null || !list.KeyboardJoystick)
            {
                return false;
            }
            int slot = (int)key;
            bool[] claimed = _claimed;
            return (uint)slot < (uint)claimed.Length && claimed[slot];
        }

        /// <summary>
        /// Records that a keyboard joystick key went down. Runs on the machine's thread.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        public void KeyDown(HostKey key)
        {
            SetHeld(key, true);
        }

        /// <summary>
        /// Records that a keyboard joystick key came up. Runs on the machine's thread.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        public void KeyUp(HostKey key)
        {
            SetHeld(key, false);
        }

        // ── Private methods ──

        // Lets every port go and forgets the machine. Called under the lock.
        private void DetachLocked()
        {
            ControllerPortList? list = _list;
            if (list != null)
            {
                IReadOnlyList<ControllerPort> ports = list.Ports;
                for (int i = 0; i < ports.Count; i++)
                {
                    ports[i].Release();
                }
            }
            _list = null;
            System.Array.Clear(_held);
            _builtPorts = null;
            _builtSettings = System.Array.Empty<ControllerPortSettings>();
            _bindings.Clear();
            _claimed = new bool[KeySlots];
        }

        // Builds every port's key list and the key table again when the ports or their settings
        // changed since the last build. Called under the lock.
        private void Rebuild(IReadOnlyList<ControllerPort> ports)
        {
            if (ReferenceEquals(ports, _builtPorts) && SameSettings(ports))
            {
                return;
            }
            bool[] claimed = new bool[KeySlots];
            ControllerPortSettings[] built = new ControllerPortSettings[ports.Count];
            _bindings.Clear();
            for (int i = 0; i < ports.Count; i++)
            {
                ControllerPortSettings settings = ports[i].Settings;
                built[i] = settings;
                List<KeyboardJoystickBinding> keys = new List<KeyboardJoystickBinding>();
                if (settings.Source == ControllerSource.Keyboard)
                {
                    KeyboardJoystickKeys.Collect(settings.Keys, settings.CustomKeys, ports[i].Info.FireButtons, keys);
                    for (int k = 0; k < keys.Count; k++)
                    {
                        int slot = (int)keys[k].Key;
                        if ((uint)slot < KeySlots)
                        {
                            claimed[slot] = true;
                        }
                    }
                }
                _bindings.Add(keys);
            }
            _builtPorts = ports;
            _builtSettings = built;
            _claimed = claimed;
        }

        // True when every port still has the settings object the last build used.
        private bool SameSettings(IReadOnlyList<ControllerPort> ports)
        {
            if (ports.Count != _builtSettings.Length)
            {
                return false;
            }
            for (int i = 0; i < ports.Count; i++)
            {
                if (!ReferenceEquals(ports[i].Settings, _builtSettings[i]))
                {
                    return false;
                }
            }
            return true;
        }

        // Records a key held or let go.
        private void SetHeld(HostKey key, bool down)
        {
            int slot = (int)key;
            if ((uint)slot < KeySlots)
            {
                _held[slot] = down;
            }
        }
    }
}
