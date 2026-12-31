//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   IBM, Game Control Adapter (Options and Adapters Technical Reference), I/O address 201h, as cited in PcGamePort.cs; not read again for this list
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.Isa.GamePort
{
    /// <summary>
    /// The one register of the PC game port.
    /// </summary>
    public enum PcGamePortRegister
    {
        /// <summary>
        /// Buttons and one-shots.
        /// </summary>
        [Description("Buttons and one-shots (read) / Start all four one-shots (write, any value)")]
        [ChipRegisterBits(typeof(PcGamePortBits), Access = RegisterAccess.ReadWrite)]
        Joysticks = 0,
    }

    /// <summary>
    /// The game port as read. A one-shot stays 1 for a time that grows with the stick's resistance.
    /// </summary>
    [Flags]
    public enum PcGamePortBits : byte
    {
        /// <summary>
        /// Joystick A, X one-shot still running.
        /// </summary>
        [Description("Joystick A, X one-shot still running")]
        JoystickAX = 1 << 0,

        /// <summary>
        /// Joystick A, Y one-shot still running.
        /// </summary>
        [Description("Joystick A, Y one-shot still running")]
        JoystickAY = 1 << 1,

        /// <summary>
        /// Joystick B, X one-shot still running.
        /// </summary>
        [Description("Joystick B, X one-shot still running")]
        JoystickBX = 1 << 2,

        /// <summary>
        /// Joystick B, Y one-shot still running.
        /// </summary>
        [Description("Joystick B, Y one-shot still running")]
        JoystickBY = 1 << 3,

        /// <summary>
        /// Joystick A, button 1.
        /// </summary>
        [Description("Joystick A, button 1: 0 = pressed")]
        JoystickAButton1 = 1 << 4,

        /// <summary>
        /// Joystick A, button 2.
        /// </summary>
        [Description("Joystick A, button 2: 0 = pressed")]
        JoystickAButton2 = 1 << 5,

        /// <summary>
        /// Joystick B, button 1.
        /// </summary>
        [Description("Joystick B, button 1: 0 = pressed")]
        JoystickBButton1 = 1 << 6,

        /// <summary>
        /// Joystick B, button 2.
        /// </summary>
        [Description("Joystick B, button 2: 0 = pressed")]
        JoystickBButton2 = 1 << 7,
    }
}
