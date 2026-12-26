//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Controllers;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The two joystick control ports of the Commodore 64 and Commodore 128, wired to CIA #1:
    /// the port descriptions both machines declare, and the lines a joystick pulls low.
    /// </summary>
    /// <remarks>
    /// <para><b>What the manuals say.</b></para>
    /// Sources:
    ///  - Commodore 64 Programmer's Reference Guide (1982), "The Game Ports", pages 343 and 344:
    ///    "Port 2 data appears at location 56320 (DC00) and Port 1 data is found at location
    ///    56321 ($DC01)". The five switches are up (switch 0), down (1), left (2), right (3) and
    ///    fire (4); "these switches correspond to the lower 5 bits of the data in location 56320
    ///    or 56321. Normally the bit is set to a one if a direction is NOT chosen or the fire
    ///    button is NOT pressed".
    ///  - the same guide's memory map, page 328: $DC01 is "Data Port B (Keyboard, Joystick,
    ///    Paddles): Game Port 1".
    ///  - Commodore 128 Programmer's Reference Guide (1986), "Input from the Controller Ports",
    ///    pages 390 and 391: the same five switches on the lower 5 bits of 56320 or 56321, a 1
    ///    when not chosen; and its memory map ("The Commodore 128 and Commodore 64 Memory Maps",
    ///    page 552): $DC01 is "Data Port B (Keyboard, Joystick, Paddles): Game Port 1".
    /// <para><b>A conflict in the C128 guide.</b> Its CIA #1 register table (in the same
    /// appendix) labels $DC00 "JOY #1" and $DC01 "JOY #2", and the note on page 391 says "For the
    /// first joystick, set JV = PEEK (56320)". That disagrees with its own memory map and with the
    /// C64 guide. This code follows the memory maps of both guides (port 1 on $DC01, port 2 on
    /// $DC00); the conflict is recorded in Nuget/BUGS.md.</para>
    /// <para><b>How the lines are driven.</b> A closed switch grounds its line, so the joystick is
    /// fed to the CIA as an external pull-down mask (<see cref="MOS6526.SetPortAInputMask"/>,
    /// <see cref="MOS6526.SetPortBInputMask"/>): the line reads 0 even while the KERNAL drives
    /// port A as a keyboard column output, which is the real keyboard and joystick clash.</para>
    /// </remarks>
    public static class CommodoreControlPorts
    {
        // ── Constants ──

        /// <summary>
        /// The id of control port 1.
        /// </summary>
        public const string Port1Id = "control1";

        /// <summary>
        /// The id of control port 2.
        /// </summary>
        public const string Port2Id = "control2";

        // ── Properties ──

        /// <summary>
        /// Gets control port 1 (CIA #1 port B, $DC01). By default it takes pad 2 and the arrow
        /// keys, because most games read control port 2.
        /// </summary>
        public static ControllerPortInfo Port1 { get; } = Describe(Port1Id, "Control port 1", padIndex: 1);

        /// <summary>
        /// Gets control port 2 (CIA #1 port A, $DC00). By default it takes pad 1 and the numeric
        /// keypad, because most games read this port.
        /// </summary>
        public static ControllerPortInfo Port2 { get; } = Describe(Port2Id, "Control port 2", padIndex: 0);

        // ── Public methods ──

        /// <summary>
        /// Gets the lines of one control port as the CIA reads them: bits 0 to 4 are up, down,
        /// left, right and fire, 0 while the switch is closed; bits 5 to 7 stay 1.
        /// </summary>
        /// <param name="state">
        /// What the port sees.
        /// </param>
        /// <returns>
        /// The active-low line mask.
        /// </returns>
        public static byte LineMask(in ControllerPortState state)
        {
            return (byte)~state.ToSwitchBits(0x01, 0x02, 0x04, 0x08, 0x10);
        }

        /// <summary>
        /// Drives both control ports into CIA #1: port 2 onto port A, port 1 onto port B.
        /// </summary>
        /// <param name="cia1">
        /// CIA #1.
        /// </param>
        /// <param name="port1">
        /// What control port 1 sees.
        /// </param>
        /// <param name="port2">
        /// What control port 2 sees.
        /// </param>
        public static void Drive(MOS6526 cia1, in ControllerPortState port1, in ControllerPortState port2)
        {
            cia1.SetPortAInputMask(LineMask(port2));
            cia1.SetPortBInputMask(LineMask(port1));
        }

        // ── Private methods ──

        // One control port: on/off switches, one fire button, with the pad and key set of a
        // given place in the default order.
        private static ControllerPortInfo Describe(string id, string name, int padIndex)
        {
            ControllerPortInfo plain = new ControllerPortInfo(id, name, ControllerPortKind.Switches, fireButtons: 1);
            ControllerPortSettings defaults = ControllerPortSettings.DefaultFor(plain, padIndex);
            return new ControllerPortInfo(id, name, ControllerPortKind.Switches, fireButtons: 1, defaults: defaults);
        }
    }
}
