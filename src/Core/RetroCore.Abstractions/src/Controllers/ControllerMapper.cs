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
    /// Maps a host game pad or a set of held keys onto one controller port, by the port's settings.
    /// </summary>
    /// <remarks>
    /// <para>Pure and without state, so every rule is unit tested without a pad attached. The
    /// rules:</para>
    /// Rules:
    ///  - directions from the d-pad, from the left stick pushed past <see cref="DeadZone"/>, or
    ///    from both (<see cref="ControllerPortSettings.Directions"/>);
    ///  - the stick position from the left stick; a d-pad press (or a key) on an axis gives that
    ///    axis its end position instead;
    ///  - fire button N is down while any pad button picked for it is down
    ///    (<see cref="ControllerPortSettings.Fire"/>);
    ///  - only the directions and fire buttons the port has are passed on.
    /// <para>The dead zone is our own choice, not taken from any manual: about a quarter of the
    /// way, so a worn stick that does not sit dead in the middle gives no direction.</para>
    /// </remarks>
    public static class ControllerMapper
    {
        // ── Constants ──

        /// <summary>
        /// How far the left stick must be pushed (of 32767) before it counts as a direction.
        /// </summary>
        public const short DeadZone = 8000;

        // ── Public methods ──

        /// <summary>
        /// Maps a pad's state onto a port.
        /// </summary>
        /// <param name="info">
        /// The port.
        /// </param>
        /// <param name="settings">
        /// The port's mapping.
        /// </param>
        /// <param name="pad">
        /// What the pad is doing.
        /// </param>
        /// <returns>
        /// What the port sees.
        /// </returns>
        public static ControllerPortState FromPad(ControllerPortInfo info, ControllerPortSettings settings, in GamepadState pad)
        {
            bool useStick = settings.Directions != PadDirectionSource.DPad;
            bool useDPad = settings.Directions != PadDirectionSource.Stick;

            ControllerDirections dpad = ControllerDirections.None;
            if (useDPad)
            {
                if (pad.AnyDown(GamepadButtons.DPadUp)) dpad |= ControllerDirections.Up;
                if (pad.AnyDown(GamepadButtons.DPadDown)) dpad |= ControllerDirections.Down;
                if (pad.AnyDown(GamepadButtons.DPadLeft)) dpad |= ControllerDirections.Left;
                if (pad.AnyDown(GamepadButtons.DPadRight)) dpad |= ControllerDirections.Right;
            }

            ControllerDirections stick = ControllerDirections.None;
            short stickX = 0;
            short stickY = 0;
            if (useStick)
            {
                stickX = pad.LeftX;
                stickY = pad.LeftY;
                if (pad.LeftY < -DeadZone) stick |= ControllerDirections.Up;
                if (pad.LeftY > DeadZone) stick |= ControllerDirections.Down;
                if (pad.LeftX < -DeadZone) stick |= ControllerDirections.Left;
                if (pad.LeftX > DeadZone) stick |= ControllerDirections.Right;
            }

            // A d-pad press wins on its axis, for the switches as for the position, so the two
            // never disagree (d-pad up with the stick pushed down reads up, not up and down).
            const ControllerDirections Vertical = ControllerDirections.Up | ControllerDirections.Down;
            const ControllerDirections Horizontal = ControllerDirections.Left | ControllerDirections.Right;
            if ((dpad & Vertical) != 0) stick &= ~Vertical;
            if ((dpad & Horizontal) != 0) stick &= ~Horizontal;

            short x = AxisFrom(dpad, ControllerDirections.Left, ControllerDirections.Right, stickX);
            short y = AxisFrom(dpad, ControllerDirections.Up, ControllerDirections.Down, stickY);

            int fire = 0;
            GamepadButtons[]? picks = settings.Fire;
            if (picks != null)
            {
                for (int i = 0; i < picks.Length && i < info.FireButtons; i++)
                {
                    if (picks[i] != GamepadButtons.None && pad.AnyDown(picks[i]))
                    {
                        fire |= 1 << i;
                    }
                }
            }
            return Finish(info, dpad | stick, fire, x, y);
        }

        /// <summary>
        /// Maps the held keys of a keyboard joystick onto a port.
        /// </summary>
        /// <param name="info">
        /// The port.
        /// </param>
        /// <param name="keys">
        /// The port's keys (<see cref="KeyboardJoystickKeys.Collect"/>).
        /// </param>
        /// <param name="held">
        /// One flag per host key value, set while the key is held.
        /// </param>
        /// <returns>
        /// What the port sees: a held direction key gives that axis its end position.
        /// </returns>
        public static ControllerPortState FromKeys(ControllerPortInfo info, IReadOnlyList<KeyboardJoystickBinding> keys, bool[] held)
        {
            ControllerDirections directions = ControllerDirections.None;
            int fire = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                int slot = (int)keys[i].Key;
                if ((uint)slot < (uint)held.Length && held[slot])
                {
                    directions |= keys[i].Directions;
                    fire |= keys[i].Fire;
                }
            }
            short x = AxisFrom(directions, ControllerDirections.Left, ControllerDirections.Right, 0);
            short y = AxisFrom(directions, ControllerDirections.Up, ControllerDirections.Down, 0);
            return Finish(info, directions, fire, x, y);
        }

        // ── Private methods ──

        // One axis: the end position for a direction that is on (the middle when both ends are),
        // or the stick's own position when neither is.
        private static short AxisFrom(ControllerDirections on, ControllerDirections low, ControllerDirections high, short stick)
        {
            bool isLow = (on & low) != 0;
            bool isHigh = (on & high) != 0;
            if (isLow && isHigh) return 0;
            if (isLow) return short.MinValue;
            if (isHigh) return short.MaxValue;
            return stick;
        }

        // Passes on only the directions and fire buttons the port has.
        private static ControllerPortState Finish(ControllerPortInfo info, ControllerDirections directions, int fire, short x, short y)
        {
            int fireMask = info.FireButtons >= 31 ? -1 : (1 << info.FireButtons) - 1;
            return new ControllerPortState(directions & info.Directions, fire & fireMask, x, y);
        }
    }
}
