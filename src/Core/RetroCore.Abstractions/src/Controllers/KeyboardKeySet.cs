//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// The keys a keyboard joystick uses. There are several so two keyboard ports can be used at
    /// the same time.
    /// </summary>
    /// <remarks>
    /// The keys of each set are listed by <see cref="KeyboardJoystickKeys"/>. The values are saved
    /// in settings files. Never renumber a member.
    /// </remarks>
    public enum KeyboardKeySet
    {
        /// <summary>
        /// The numeric keypad: 8 4 6 2 for the directions, 7 9 1 3 for the corners, 0 fire 1,
        /// 5 fire 2, Enter fire 3.
        /// </summary>
        Numpad = 0,

        /// <summary>
        /// The arrow keys for the directions, right Ctrl fire 1, right Shift fire 2, End fire 3.
        /// </summary>
        ArrowsAndRightCtrl = 1,

        /// <summary>
        /// W A S D for the directions, Space fire 1, left Shift fire 2, left Ctrl fire 3.
        /// </summary>
        WasdAndSpace = 2,

        /// <summary>
        /// Keys picked one by one (<see cref="ControllerPortSettings.CustomKeys"/>).
        /// </summary>
        Custom = 3,
    }
}
