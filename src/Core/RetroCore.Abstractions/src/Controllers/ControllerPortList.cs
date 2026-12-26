//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// Adds the controller ports a machine has now to a list, in the machine's fixed order.
    /// </summary>
    /// <param name="into">
    /// The list the ports are added to; it is empty when the call starts.
    /// </param>
    public delegate void ControllerPortCollector(List<ControllerPort> into);

    /// <summary>
    /// Tells a window or the host that a machine's controller ports came or went.
    /// </summary>
    public delegate void ControllerPortsChangedHandler();

    /// <summary>
    /// Tells a window or the host that a machine's keyboard joystick switch was turned on or off.
    /// </summary>
    /// <param name="on">
    /// True when the switch is on now.
    /// </param>
    public delegate void KeyboardJoystickChangedHandler(bool on);

    /// <summary>
    /// The controller ports a machine hands out as its <see cref="IControllerPortMachine"/>, the
    /// event that says they changed, and the machine's keyboard joystick switch.
    /// </summary>
    /// <remarks>
    /// <para>Every machine keeps one of these (the shared machine class does it for all of them),
    /// so no machine builds its own list. A machine whose ports never change builds it from the
    /// ports; a machine whose ports come and go (a card with a game port) builds it from a
    /// <see cref="ControllerPortCollector"/> and calls <see cref="Changed"/> when they may have
    /// changed. A machine without a controller port has an empty list.</para>
    /// <para><b>The keyboard joystick switch</b> belongs to the machine, so each machine remembers
    /// its own. While it is on, the keys of every port whose source is the keyboard drive that
    /// port and do not reach the machine's keyboard; while it is off, every key reaches the
    /// keyboard.</para>
    /// <para>The list changes on the machine's thread; hosts read it. The switch may be set from
    /// any thread.</para>
    /// </remarks>
    public sealed class ControllerPortList
    {
        // ── Fields ──

        private readonly ControllerPortCollector? _collect;
        private ControllerPort[]? _ports;
        private volatile bool _keyboardJoystick;

        // ── Events ──

        /// <summary>
        /// Raised after <see cref="Changed"/>, so the host and an open window read the list again.
        /// </summary>
        public event ControllerPortsChangedHandler? PortsChanged;

        /// <summary>
        /// Raised when <see cref="KeyboardJoystick"/> changes, on the thread that changed it.
        /// </summary>
        public event KeyboardJoystickChangedHandler? KeyboardJoystickChanged;

        // ── Constructors ──

        /// <summary>
        /// Builds a list that never changes: the ports a machine always has.
        /// </summary>
        /// <param name="ports">
        /// The ports, in the order they are listed; none for a machine without one.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="ports"/> or one of its ports is null.
        /// </exception>
        public ControllerPortList(params ControllerPort[] ports)
        {
            if (ports == null) throw new ArgumentNullException(nameof(ports));
            ControllerPort[] copy = new ControllerPort[ports.Length];
            for (int i = 0; i < ports.Length; i++)
            {
                copy[i] = ports[i] ?? throw new ArgumentNullException(nameof(ports));
            }
            _ports = copy;
        }

        /// <summary>
        /// Builds a list read from the machine: the collector is asked for the ports the first time
        /// they are read, and again after each <see cref="Changed"/>.
        /// </summary>
        /// <param name="collect">
        /// Adds the ports the machine has now.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="collect"/> is null.
        /// </exception>
        public ControllerPortList(ControllerPortCollector collect)
        {
            _collect = collect ?? throw new ArgumentNullException(nameof(collect));
        }

        // ── Properties ──

        /// <summary>
        /// Gets the controller ports the machine has now, in its fixed order.
        /// </summary>
        public IReadOnlyList<ControllerPort> Ports
        {
            get
            {
                ControllerPort[]? ports = _ports;
                if (ports != null)
                {
                    return ports;
                }
                List<ControllerPort> list = new List<ControllerPort>();
                _collect!(list);
                ports = list.ToArray();
                _ports = ports;
                return ports;
            }
        }

        /// <summary>
        /// Gets or sets the machine's keyboard joystick switch: while on, the keys of every port
        /// whose source is the keyboard drive that port only.
        /// </summary>
        public bool KeyboardJoystick
        {
            get => _keyboardJoystick;
            set
            {
                if (_keyboardJoystick == value)
                {
                    return;
                }
                _keyboardJoystick = value;
                KeyboardJoystickChanged?.Invoke(value);
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Finds a port by its id, or by an id it had before (<see cref="ControllerPortInfo.FormerIds"/>)
        /// when no port has that id now.
        /// </summary>
        /// <param name="id">
        /// The port's id (upper or lower case).
        /// </param>
        /// <returns>
        /// The port, or null when the machine has none with that id now.
        /// </returns>
        /// <remarks>
        /// A port's id always wins over another port's former id: the BBC Micro's ports were
        /// <c>joystick0</c> and <c>joystick1</c> and are <c>joystick1</c> and <c>joystick2</c> now,
        /// so <c>joystick1</c> alone is the first stick. A whole saved list is read with
        /// <see cref="WithCurrentIds"/>, which can tell an old list from a new one.
        /// </remarks>
        public ControllerPort? Find(string id)
        {
            ControllerPort? port = FindCurrent(id);
            return port ?? FindFormer(id);
        }

        /// <summary>
        /// Gives a saved settings list the ids the ports have now: each entry that names a port by
        /// an id it had before gets the port's id, so old settings reach the right port and are
        /// written with the new id.
        /// </summary>
        /// <param name="saved">
        /// The saved settings, or null.
        /// </param>
        /// <returns>
        /// A new list of copies, or null when <paramref name="saved"/> is null.
        /// </returns>
        /// <remarks>
        /// <para>An old id may be another port's id now (the BBC Micro's <c>joystick1</c> was the
        /// second stick and is the first now), so the list is read as a whole. It is an old list
        /// when it names an id that only an old list can have (a former id that is no port's id
        /// now, <c>joystick0</c>) and none that only a new list can have (a port's id that is no
        /// port's former id, <c>joystick2</c>); then every entry with a former id gets that port's
        /// id. Any other list keeps its ids, except an entry whose id is no port's id now but a
        /// former one, which gets the port's id when no other entry already names that port.</para>
        /// <para>A list naming only <c>joystick1</c> cannot be told apart and is read as new. The
        /// settings window always saves every port, so a list it saved before the rename names
        /// <c>joystick0</c> too; only a hand-written list can be read wrong.</para>
        /// <para>Only the ports the machine has now are known, so a port that comes later (a card's
        /// game port) is matched by its current id only.</para>
        /// </remarks>
        public List<ControllerPortSettings>? WithCurrentIds(IReadOnlyList<ControllerPortSettings>? saved)
        {
            if (saved == null)
            {
                return null;
            }
            bool onlyOld = false;
            bool onlyNew = false;
            for (int i = 0; i < saved.Count; i++)
            {
                string id = saved[i].Port;
                ControllerPort? current = FindCurrent(id);
                ControllerPort? former = FindFormer(id);
                if (current == null && former != null)
                {
                    onlyOld = true;
                }
                else if (current != null && former == null)
                {
                    onlyNew = true;
                }
            }
            bool oldList = onlyOld && !onlyNew;
            List<ControllerPortSettings> list = new List<ControllerPortSettings>(saved.Count);
            for (int i = 0; i < saved.Count; i++)
            {
                ControllerPortSettings copy = saved[i].Copy();
                ControllerPort? former = FindFormer(copy.Port);
                if (former != null)
                {
                    if (oldList)
                    {
                        copy.Port = former.Id;
                    }
                    else if (FindCurrent(copy.Port) == null && !Names(saved, former.Id))
                    {
                        copy.Port = former.Id;
                    }
                }
                list.Add(copy);
            }
            return list;
        }

        /// <summary>
        /// Says the ports may have changed: the list is read again from the collector next time,
        /// and <see cref="PortsChanged"/> is raised.
        /// </summary>
        public void Changed()
        {
            if (_collect != null)
            {
                _ports = null;
            }
            PortsChanged?.Invoke();
        }

        /// <summary>
        /// Finds a port by the id it has now only, never by a former id.
        /// </summary>
        /// <param name="id">
        /// The port's id (upper or lower case).
        /// </param>
        /// <returns>
        /// The port, or null when no port has that id now.
        /// </returns>
        public ControllerPort? FindCurrent(string id)
        {
            IReadOnlyList<ControllerPort> ports = Ports;
            for (int i = 0; i < ports.Count; i++)
            {
                if (string.Equals(ports[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return ports[i];
                }
            }
            return null;
        }

        // ── Private methods ──

        // The port that had this id before (ControllerPortInfo.FormerIds), or null.
        private ControllerPort? FindFormer(string id)
        {
            IReadOnlyList<ControllerPort> ports = Ports;
            for (int i = 0; i < ports.Count; i++)
            {
                if (ports[i].Info.HadId(id))
                {
                    return ports[i];
                }
            }
            return null;
        }

        // Whether a settings list has an entry for this id.
        private static bool Names(IReadOnlyList<ControllerPortSettings> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Port, id, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
