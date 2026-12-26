//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using SDL3;

namespace RetroCore.Hosting.Gamepads
{
    /// <summary>
    /// The pure parts of reading SDL3 game pads: which SDL button is which
    /// <see cref="GamepadButtons"/> bit, when a trigger counts as pressed, and which pads came and
    /// went between two polls. Kept apart from the SDL calls so it can be tested without a pad.
    /// </summary>
    /// <remarks>
    /// <para><b>Sign convention.</b> SDL3 gives the stick axes from -32768 to 32767 with Y
    /// positive DOWN, which is the convention of <see cref="GamepadState"/>, so the axes are passed
    /// on as they are. SDL3 gives the triggers from 0 to 32767.</para>
    /// <para><b>Buttons.</b> SDL3 names the face buttons by place (south, east, west, north), not
    /// by the letter printed on them, so <see cref="GamepadButtons.South"/> is the bottom button on
    /// every make of pad.</para>
    /// </remarks>
    internal static class SdlGamepadMapping
    {
        // ── Constants ──

        /// <summary>
        /// How far a trigger must be pulled to count as pressed: half way. Our own choice; SDL3
        /// gives the triggers as axes only. The rule itself is <see cref="GamepadState.TriggerPressed"/>,
        /// shared with the virtual pads, so a real pad and a virtual one agree.
        /// </summary>
        internal const short TriggerPressed = GamepadState.TriggerPressed;

        /// <summary>
        /// The SDL3 buttons read, in the same order as <see cref="Bits"/>.
        /// </summary>
        internal static readonly SDL.GamepadButton[] Buttons =
        {
            SDL.GamepadButton.South, SDL.GamepadButton.East, SDL.GamepadButton.West, SDL.GamepadButton.North,
            SDL.GamepadButton.LeftShoulder, SDL.GamepadButton.RightShoulder,
            SDL.GamepadButton.Back, SDL.GamepadButton.Start, SDL.GamepadButton.Guide,
            SDL.GamepadButton.LeftStick, SDL.GamepadButton.RightStick,
            SDL.GamepadButton.DPadUp, SDL.GamepadButton.DPadDown, SDL.GamepadButton.DPadLeft, SDL.GamepadButton.DPadRight,
        };

        /// <summary>
        /// The <see cref="GamepadButtons"/> bit of each entry of <see cref="Buttons"/>.
        /// </summary>
        internal static readonly GamepadButtons[] Bits =
        {
            GamepadButtons.South, GamepadButtons.East, GamepadButtons.West, GamepadButtons.North,
            GamepadButtons.LeftShoulder, GamepadButtons.RightShoulder,
            GamepadButtons.Back, GamepadButtons.Start, GamepadButtons.Guide,
            GamepadButtons.LeftStick, GamepadButtons.RightStick,
            GamepadButtons.DPadUp, GamepadButtons.DPadDown, GamepadButtons.DPadLeft, GamepadButtons.DPadRight,
        };

        // ── Internal methods ──

        /// <summary>
        /// Builds a pad state from what SDL3 reported.
        /// </summary>
        /// <param name="pressed">
        /// One flag per entry of <see cref="Buttons"/>.
        /// </param>
        /// <param name="leftX">
        /// The left stick across.
        /// </param>
        /// <param name="leftY">
        /// The left stick up and down, positive down.
        /// </param>
        /// <param name="rightX">
        /// The right stick across.
        /// </param>
        /// <param name="rightY">
        /// The right stick up and down, positive down.
        /// </param>
        /// <param name="leftTrigger">
        /// The left trigger, 0 to 32767.
        /// </param>
        /// <param name="rightTrigger">
        /// The right trigger, 0 to 32767.
        /// </param>
        /// <returns>
        /// The state; a trigger pulled at least <see cref="TriggerPressed"/> also sets its button bit.
        /// </returns>
        internal static GamepadState ToState(bool[] pressed, short leftX, short leftY, short rightX, short rightY, short leftTrigger, short rightTrigger)
        {
            GamepadButtons buttons = GamepadButtons.None;
            for (int i = 0; i < Bits.Length && i < pressed.Length; i++)
            {
                if (pressed[i])
                {
                    buttons |= Bits[i];
                }
            }
            if (leftTrigger >= TriggerPressed) buttons |= GamepadButtons.LeftTrigger;
            if (rightTrigger >= TriggerPressed) buttons |= GamepadButtons.RightTrigger;
            return new GamepadState(buttons, leftX, leftY, rightX, rightY, leftTrigger, rightTrigger);
        }

        /// <summary>
        /// Compares the pads open now with the pads SDL3 lists, by instance id: an instance id is
        /// never reused for another pad, so a pad pulled out and plugged in again is a new pad.
        /// </summary>
        /// <param name="listed">
        /// The instance ids SDL3 lists now.
        /// </param>
        /// <param name="listedCount">
        /// How many entries of <paramref name="listed"/> are valid.
        /// </param>
        /// <param name="open">
        /// The instance ids open now.
        /// </param>
        /// <param name="added">
        /// Gets the listed ids that are not open.
        /// </param>
        /// <param name="removed">
        /// Gets the open ids that are not listed.
        /// </param>
        internal static void Compare(uint[]? listed, int listedCount, List<uint> open, List<uint> added, List<uint> removed)
        {
            added.Clear();
            removed.Clear();
            int count = listed == null ? 0 : listedCount;
            if (listed != null && count > listed.Length) count = listed.Length;
            for (int i = 0; i < count; i++)
            {
                if (open.IndexOf(listed![i]) < 0)
                {
                    added.Add(listed[i]);
                }
            }
            for (int i = 0; i < open.Count; i++)
            {
                if (!Contains(listed, count, open[i]))
                {
                    removed.Add(open[i]);
                }
            }
        }

        // ── Private methods ──

        // True when one of the first count ids is the id.
        private static bool Contains(uint[]? ids, int count, uint id)
        {
            for (int i = 0; i < count; i++)
            {
                if (ids![i] == id) return true;
            }
            return false;
        }
    }
}
