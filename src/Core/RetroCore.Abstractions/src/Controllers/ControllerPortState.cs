//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// What a machine's controller port sees at one moment, after the host's pad or keys have been
    /// mapped onto it: the directions, the fire buttons, and the stick position.
    /// </summary>
    /// <remarks>
    /// <para>Every field is always filled, whatever the port's kind, so a machine reads the part it
    /// has wires for: a port of on/off switches reads <see cref="Directions"/>, an analog port reads
    /// <see cref="X"/> and <see cref="Y"/>. A d-pad press or a key gives the stick's end position
    /// (-32768 or +32767); the left stick gives its own position and, past a dead zone, a
    /// direction.</para>
    /// <para>The axes follow the sign convention of <see cref="GamepadState"/>: negative X is left,
    /// negative Y is up.</para>
    /// </remarks>
    public readonly struct ControllerPortState : IEquatable<ControllerPortState>
    {
        // ── Fields ──

        /// <summary>
        /// The directions that are on.
        /// </summary>
        public readonly ControllerDirections Directions;

        /// <summary>
        /// The fire buttons that are down: bit 0 is fire button 1, bit 1 fire button 2, and so on.
        /// </summary>
        public readonly int Fire;

        /// <summary>
        /// The stick across: -32768 full left, 0 middle, +32767 full right.
        /// </summary>
        public readonly short X;

        /// <summary>
        /// The stick up and down: -32768 full up, 0 middle, +32767 full down.
        /// </summary>
        public readonly short Y;

        // ── Constants ──

        /// <summary>
        /// A controller left alone: centred, no direction, no button down.
        /// </summary>
        public static readonly ControllerPortState Idle = new ControllerPortState(ControllerDirections.None, 0, 0, 0);

        // ── Constructors ──

        /// <summary>
        /// Builds a port state.
        /// </summary>
        /// <param name="directions">
        /// The directions that are on.
        /// </param>
        /// <param name="fire">
        /// The fire buttons that are down, bit 0 for fire button 1.
        /// </param>
        /// <param name="x">
        /// The stick across, negative is left.
        /// </param>
        /// <param name="y">
        /// The stick up and down, negative is up.
        /// </param>
        public ControllerPortState(ControllerDirections directions, int fire, short x, short y)
        {
            Directions = directions;
            Fire = fire;
            X = x;
            Y = y;
        }

        // ── Public methods ──

        /// <summary>
        /// Tells whether two states are the same.
        /// </summary>
        /// <param name="left">
        /// The first state.
        /// </param>
        /// <param name="right">
        /// The second state.
        /// </param>
        /// <returns>
        /// True when every field is the same.
        /// </returns>
        public static bool operator ==(ControllerPortState left, ControllerPortState right)
        {
            return left.Equals(right);
        }

        /// <summary>
        /// Tells whether two states differ.
        /// </summary>
        /// <param name="left">
        /// The first state.
        /// </param>
        /// <param name="right">
        /// The second state.
        /// </param>
        /// <returns>
        /// True when a field differs.
        /// </returns>
        public static bool operator !=(ControllerPortState left, ControllerPortState right)
        {
            return !left.Equals(right);
        }

        /// <summary>
        /// Tells whether a fire button is down.
        /// </summary>
        /// <param name="button">
        /// The fire button, counted from 1.
        /// </param>
        /// <returns>
        /// True when the button is down.
        /// </returns>
        public bool IsFireDown(int button)
        {
            return button >= 1 && button <= 31 && (Fire & (1 << (button - 1))) != 0;
        }

        /// <summary>
        /// Tells whether a direction is on.
        /// </summary>
        /// <param name="direction">
        /// The direction.
        /// </param>
        /// <returns>
        /// True when every bit of <paramref name="direction"/> is on.
        /// </returns>
        public bool Has(ControllerDirections direction)
        {
            return (Directions & direction) == direction && direction != ControllerDirections.None;
        }

        /// <summary>
        /// Builds a byte with one bit set for each switch that is closed, for a machine that reads
        /// the switches as bits of a port. The bits are active high; a machine whose lines read 0
        /// when closed inverts the result.
        /// </summary>
        /// <param name="upBit">
        /// The bit (a mask, such as <c>0x01</c>) for up.
        /// </param>
        /// <param name="downBit">
        /// The bit for down.
        /// </param>
        /// <param name="leftBit">
        /// The bit for left.
        /// </param>
        /// <param name="rightBit">
        /// The bit for right.
        /// </param>
        /// <param name="fire1Bit">
        /// The bit for fire button 1.
        /// </param>
        /// <returns>
        /// The bits of the closed switches.
        /// </returns>
        public byte ToSwitchBits(byte upBit, byte downBit, byte leftBit, byte rightBit, byte fire1Bit)
        {
            int bits = 0;
            if ((Directions & ControllerDirections.Up) != 0) bits |= upBit;
            if ((Directions & ControllerDirections.Down) != 0) bits |= downBit;
            if ((Directions & ControllerDirections.Left) != 0) bits |= leftBit;
            if ((Directions & ControllerDirections.Right) != 0) bits |= rightBit;
            if ((Fire & 1) != 0) bits |= fire1Bit;
            return (byte)bits;
        }

        /// <inheritdoc/>
        public bool Equals(ControllerPortState other)
        {
            return Directions == other.Directions && Fire == other.Fire && X == other.X && Y == other.Y;
        }

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            return obj is ControllerPortState other && Equals(other);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            return HashCode.Combine((int)Directions, Fire, X, Y);
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return "directions=" + Directions + " fire=" + Fire + " x=" + X + " y=" + Y;
        }
    }
}
