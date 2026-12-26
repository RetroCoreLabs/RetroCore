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
    /// The buttons of a host game pad, one bit each, named by their place on the pad.
    /// </summary>
    /// <remarks>
    /// <para>The four face buttons are named by compass point, so the name does not depend on the
    /// make of pad: South is A on an Xbox-style pad and the cross on a PlayStation pad, East is B
    /// (circle), West is X (square), North is Y (triangle).</para>
    /// <para>The two triggers are analog on most pads; the pad reader sets their bit while the
    /// trigger is pressed past half way, so a trigger can be picked as a fire button.</para>
    /// <para>The values are saved in settings files. Never renumber a member.</para>
    /// </remarks>
    [Flags]
    public enum GamepadButtons : uint
    {
        /// <summary>
        /// No button.
        /// </summary>
        None = 0,

        /// <summary>
        /// The bottom face button (A on an Xbox-style pad, cross on a PlayStation pad).
        /// </summary>
        South = 1u << 0,

        /// <summary>
        /// The right face button (B on an Xbox-style pad, circle on a PlayStation pad).
        /// </summary>
        East = 1u << 1,

        /// <summary>
        /// The left face button (X on an Xbox-style pad, square on a PlayStation pad).
        /// </summary>
        West = 1u << 2,

        /// <summary>
        /// The top face button (Y on an Xbox-style pad, triangle on a PlayStation pad).
        /// </summary>
        North = 1u << 3,

        /// <summary>
        /// The left shoulder button (LB, L1).
        /// </summary>
        LeftShoulder = 1u << 4,

        /// <summary>
        /// The right shoulder button (RB, R1).
        /// </summary>
        RightShoulder = 1u << 5,

        /// <summary>
        /// The left trigger (LT, L2), pressed past half way.
        /// </summary>
        LeftTrigger = 1u << 6,

        /// <summary>
        /// The right trigger (RT, R2), pressed past half way.
        /// </summary>
        RightTrigger = 1u << 7,

        /// <summary>
        /// The Back / View / Select / Share button.
        /// </summary>
        Back = 1u << 8,

        /// <summary>
        /// The Start / Menu / Options button.
        /// </summary>
        Start = 1u << 9,

        /// <summary>
        /// The centre button (Xbox, PS, Home); the operating system often takes it first.
        /// </summary>
        Guide = 1u << 10,

        /// <summary>
        /// The left stick pressed in (LS, L3).
        /// </summary>
        LeftStick = 1u << 11,

        /// <summary>
        /// The right stick pressed in (RS, R3).
        /// </summary>
        RightStick = 1u << 12,

        /// <summary>
        /// D-pad up.
        /// </summary>
        DPadUp = 1u << 13,

        /// <summary>
        /// D-pad down.
        /// </summary>
        DPadDown = 1u << 14,

        /// <summary>
        /// D-pad left.
        /// </summary>
        DPadLeft = 1u << 15,

        /// <summary>
        /// D-pad right.
        /// </summary>
        DPadRight = 1u << 16,

        /// <summary>
        /// Any of the four face buttons (South, East, West, North).
        /// </summary>
        FaceButtons = South | East | West | North,

        /// <summary>
        /// Any of the four d-pad directions.
        /// </summary>
        DPad = DPadUp | DPadDown | DPadLeft | DPadRight,
    }
}
