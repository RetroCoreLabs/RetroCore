//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// What a machine's controller port reads from the controller plugged into it.
    /// </summary>
    /// <remarks>
    /// The values are saved in settings files. Never renumber a member.
    /// </remarks>
    public enum ControllerPortKind
    {
        /// <summary>
        /// On/off switches: four direction switches and fire buttons that are either closed or
        /// open (the Atari-style joystick of the Commodore machines, the Atari ST, the Kempston
        /// interface).
        /// </summary>
        Switches = 0,

        /// <summary>
        /// An analog stick: two potentiometers, across and up/down, and fire buttons (Dragon,
        /// CoCo, BBC Micro, Apple II, the PC game port).
        /// </summary>
        AnalogStick = 1,

        /// <summary>
        /// A paddle: one potentiometer (across only) and fire buttons.
        /// </summary>
        Paddle = 2,
    }
}
