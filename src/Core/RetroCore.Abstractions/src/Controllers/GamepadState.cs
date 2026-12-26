//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// What one host game pad is doing at one moment: which buttons are down and where the sticks
    /// and triggers are.
    /// </summary>
    /// <remarks>
    /// <para><b>The one sign convention</b> for every axis in the controller code (pad state, port
    /// state, the keyboard joystick):</para>
    /// Axes:
    ///  - X: -32768 is full left, 0 is the middle, +32767 is full right.
    ///  - Y: -32768 is full UP, 0 is the middle, +32767 is full DOWN (as on a screen, where y
    ///    grows downwards).
    ///  - a trigger: 0 is let go, +32767 is pressed all the way.
    /// <para>A pad reader that gets "up is positive" from its pad turns Y round before it builds
    /// this state, so no machine ever has to know which pad API was used.</para>
    /// </remarks>
    public readonly struct GamepadState
    {
        // ── Fields ──

        /// <summary>
        /// The buttons that are down.
        /// </summary>
        public readonly GamepadButtons Buttons;

        /// <summary>
        /// The left stick, across: negative is left.
        /// </summary>
        public readonly short LeftX;

        /// <summary>
        /// The left stick, up and down: negative is up.
        /// </summary>
        public readonly short LeftY;

        /// <summary>
        /// The right stick, across: negative is left.
        /// </summary>
        public readonly short RightX;

        /// <summary>
        /// The right stick, up and down: negative is up.
        /// </summary>
        public readonly short RightY;

        /// <summary>
        /// The left trigger: 0 let go, 32767 all the way in.
        /// </summary>
        public readonly short LeftTrigger;

        /// <summary>
        /// The right trigger: 0 let go, 32767 all the way in.
        /// </summary>
        public readonly short RightTrigger;

        // ── Constants ──

        /// <summary>
        /// How far a trigger must be pulled to count as pressed: half way (our own choice). A pad
        /// reader sets <see cref="GamepadButtons.LeftTrigger"/> or
        /// <see cref="GamepadButtons.RightTrigger"/> while its trigger is at least this far in;
        /// the SDL3 pad reader and the virtual pads (<see cref="VirtualGamepads"/>) both use it.
        /// </summary>
        public const short TriggerPressed = 16384;

        // ── Constructors ──

        /// <summary>
        /// Builds a pad state.
        /// </summary>
        /// <param name="buttons">
        /// The buttons that are down.
        /// </param>
        /// <param name="leftX">
        /// The left stick across, negative is left.
        /// </param>
        /// <param name="leftY">
        /// The left stick up and down, negative is up.
        /// </param>
        /// <param name="rightX">
        /// The right stick across, negative is left.
        /// </param>
        /// <param name="rightY">
        /// The right stick up and down, negative is up.
        /// </param>
        /// <param name="leftTrigger">
        /// The left trigger, 0 to 32767.
        /// </param>
        /// <param name="rightTrigger">
        /// The right trigger, 0 to 32767.
        /// </param>
        public GamepadState(GamepadButtons buttons, short leftX, short leftY, short rightX, short rightY, short leftTrigger, short rightTrigger)
        {
            Buttons = buttons;
            LeftX = leftX;
            LeftY = leftY;
            RightX = rightX;
            RightY = rightY;
            LeftTrigger = leftTrigger;
            RightTrigger = rightTrigger;
        }

        // ── Public methods ──

        /// <summary>
        /// Tells whether any of some buttons is down.
        /// </summary>
        /// <param name="buttons">
        /// The buttons to look at.
        /// </param>
        /// <returns>
        /// True when at least one of <paramref name="buttons"/> is down.
        /// </returns>
        public bool AnyDown(GamepadButtons buttons)
        {
            return (Buttons & buttons) != 0;
        }
    }
}
