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
    /// What a machine says about one of its controller ports: its id and name, what kind of
    /// controller it reads, how many fire buttons, and for an analog port the range it reads.
    /// </summary>
    /// <remarks>
    /// <para>The configuration window, the <c>machine.controller.setup</c> command and the default
    /// mapping work from this description only, so a new machine gets all of them by describing
    /// its ports.</para>
    /// <para>Immutable.</para>
    /// </remarks>
    public sealed class ControllerPortInfo
    {
        // ── Fields ──

        private readonly ControllerPortSettings? _defaults;
        private readonly string[] _formerIds;

        // ── Constructors ──

        /// <summary>
        /// Describes a controller port.
        /// </summary>
        /// <param name="id">
        /// The port's id, short and without spaces, as the <c>.ini</c> line names it (for example
        /// <c>control2</c>).
        /// </param>
        /// <param name="name">
        /// The port's name as the machine's manual gives it (for example <c>Control port 2</c>).
        /// </param>
        /// <param name="kind">
        /// What the port reads.
        /// </param>
        /// <param name="fireButtons">
        /// How many fire buttons the port reads, 0 to 8.
        /// </param>
        /// <param name="directions">
        /// The direction switches the port has (a port of on/off switches; others read the axes).
        /// </param>
        /// <param name="axisMinimum">
        /// For an analog port: the lowest value the machine reads (stick full left or up).
        /// </param>
        /// <param name="axisMaximum">
        /// For an analog port: the highest value the machine reads (stick full right or down).
        /// </param>
        /// <param name="defaults">
        /// The machine's own default mapping for this port, or null for the default of the kind
        /// (<see cref="ControllerPortSettings.DefaultFor"/>).
        /// </param>
        /// <param name="formerIds">
        /// The ids the port had in earlier versions, or null for none: saved settings and
        /// <c>.ini</c> lines that name an old id still reach this port
        /// (<see cref="ControllerPortList.Find"/>, <see cref="ControllerPortList.WithCurrentIds"/>),
        /// and they are written with the new id.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="id"/> or one of <paramref name="formerIds"/> is empty or has
        /// a space, or <paramref name="fireButtons"/> is out of range.
        /// </exception>
        public ControllerPortInfo(string id, string name, ControllerPortKind kind, int fireButtons,
            ControllerDirections directions = ControllerDirections.All, int axisMinimum = 0, int axisMaximum = 0,
            ControllerPortSettings? defaults = null, string[]? formerIds = null)
        {
            if (string.IsNullOrEmpty(id) || id.IndexOf(' ') >= 0)
            {
                throw new ArgumentException("A controller port id must be one word.", nameof(id));
            }
            string[] former = formerIds == null ? Array.Empty<string>() : (string[])formerIds.Clone();
            for (int i = 0; i < former.Length; i++)
            {
                if (string.IsNullOrEmpty(former[i]) || former[i].IndexOf(' ') >= 0)
                {
                    throw new ArgumentException("A former controller port id must be one word.", nameof(formerIds));
                }
            }
            _formerIds = former;
            if (fireButtons < 0 || fireButtons > ControllerPortSettings.MaxFireButtons)
            {
                throw new ArgumentException("A controller port has 0 to " + ControllerPortSettings.MaxFireButtons + " fire buttons.", nameof(fireButtons));
            }
            Id = id;
            Name = string.IsNullOrEmpty(name) ? id : name;
            Kind = kind;
            FireButtons = fireButtons;
            Directions = directions;
            AxisMinimum = axisMinimum;
            AxisMaximum = axisMaximum;
            _defaults = defaults?.Copy();
        }

        // ── Properties ──

        /// <summary>
        /// Gets the port's id, as the <c>.ini</c> line names it.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets the ids the port had in earlier versions; empty when it never had another.
        /// </summary>
        public IReadOnlyList<string> FormerIds => _formerIds;

        /// <summary>
        /// Gets whether an id is one of the port's former ids (upper or lower case).
        /// </summary>
        /// <param name="id">
        /// The id.
        /// </param>
        /// <returns>
        /// True when it is.
        /// </returns>
        public bool HadId(string id)
        {
            for (int i = 0; i < _formerIds.Length; i++)
            {
                if (string.Equals(_formerIds[i], id, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Gets the port's name, as the machine's manual gives it.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets what the port reads.
        /// </summary>
        public ControllerPortKind Kind { get; }

        /// <summary>
        /// Gets how many fire buttons the port reads.
        /// </summary>
        public int FireButtons { get; }

        /// <summary>
        /// Gets the direction switches the port has.
        /// </summary>
        public ControllerDirections Directions { get; }

        /// <summary>
        /// Gets the lowest value an analog port reads; 0 for a port of switches.
        /// </summary>
        public int AxisMinimum { get; }

        /// <summary>
        /// Gets the highest value an analog port reads; 0 for a port of switches.
        /// </summary>
        public int AxisMaximum { get; }

        /// <summary>
        /// Gets the machine's own default mapping, or null when the port uses the default of its
        /// kind.
        /// </summary>
        public ControllerPortSettings? Defaults => _defaults?.Copy();

        /// <summary>
        /// Gets the kind in plain words, for windows and command output.
        /// </summary>
        public string KindText
        {
            get
            {
                switch (Kind)
                {
                    case ControllerPortKind.AnalogStick:
                        return "analog stick";
                    case ControllerPortKind.Paddle:
                        return "paddle";
                    default:
                        return "on/off switches";
                }
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Describes a port of on/off switches that takes the pad and the key set of another place in
        /// the default order than its own place in the machine's list. A machine whose games read the
        /// second port gives that one the first pad this way.
        /// </summary>
        /// <param name="id">
        /// The port's id.
        /// </param>
        /// <param name="name">
        /// The port's name as the machine's manual gives it.
        /// </param>
        /// <param name="fireButtons">
        /// How many fire buttons the port reads, 0 to 8.
        /// </param>
        /// <param name="padIndex">
        /// The place in the default order, counted from 0: 0 is pad 1 and the numeric keypad, 1 is pad
        /// 2 and the arrow keys (<see cref="ControllerPortSettings.DefaultFor"/>).
        /// </param>
        /// <returns>
        /// The description.
        /// </returns>
        public static ControllerPortInfo SwitchPort(string id, string name, int fireButtons, int padIndex)
        {
            ControllerPortInfo plain = new ControllerPortInfo(id, name, ControllerPortKind.Switches, fireButtons);
            return new ControllerPortInfo(id, name, ControllerPortKind.Switches, fireButtons,
                defaults: ControllerPortSettings.DefaultFor(plain, padIndex));
        }

        /// <summary>
        /// Turns an axis value of the shared convention into the range this port reads.
        /// </summary>
        /// <param name="value">
        /// The axis, -32768 to +32767.
        /// </param>
        /// <returns>
        /// <see cref="AxisMinimum"/> for -32768, <see cref="AxisMaximum"/> for +32767, and in
        /// between in a straight line (<see cref="AnalogInput.Scale"/>).
        /// </returns>
        public int ScaleAxis(short value)
        {
            return (int)AnalogInput.Scale(value, AxisMinimum, AxisMaximum);
        }
    }
}
