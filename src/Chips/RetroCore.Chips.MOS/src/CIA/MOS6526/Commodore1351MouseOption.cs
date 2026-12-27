//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The <c>mouse</c> setting of the Commodore 64 and 128: which control port the
    /// <see cref="Commodore1351Mouse"/> is plugged into. One place for the texts and the reading
    /// of the value, so both machines declare and read the setting the same way.
    /// </summary>
    /// <remarks>
    /// A machine puts these constants in its <c>[MachineOption]</c>, picks its own default, and
    /// hands each command-line switch to <see cref="TryReadArg"/>.
    /// </remarks>
    public static class Commodore1351MouseOption
    {
        // ── Constants ──

        /// <summary>The name of the setting.</summary>
        public const string Name = "mouse";

        /// <summary>The start of the setting's command-line switch.</summary>
        public const string ArgPrefix = "--mouse=";

        /// <summary>The value for no mouse.</summary>
        public const string None = "none";

        /// <summary>The value for a mouse in control port 1.</summary>
        public const string Port1 = "port1";

        /// <summary>The value for a mouse in control port 2.</summary>
        public const string Port2 = "port2";

        /// <summary>The setting's choices.</summary>
        public const string Values = None + "|" + Port1 + "|" + Port2;

        /// <summary>The plain-words name of each choice, for the dropdown.</summary>
        public const string Labels =
            None + "=No mouse|" + Port1 + "=1351 mouse in control port 1|" + Port2 + "=1351 mouse in control port 2";

        /// <summary>What each choice does, under its name in the dropdown.</summary>
        public const string Descriptions =
            None + "=No mouse is plugged in; both control ports are free for joysticks." +
            "|" + Port1 + "=A Commodore 1351 mouse, moved by this computer's mouse, is plugged into control port 1. GEOS reads its mouse there. Control port 1 shares its lines with the keyboard, so a held mouse button also looks like keys being pressed, as on the real machine." +
            "|" + Port2 + "=The same mouse plugged into control port 2, the port most games read with a joystick.";

        /// <summary>The help text of the setting.</summary>
        public const string Help =
            "The mouse: none, port1 or port2 (a Commodore 1351 mouse in that control port, moved by this computer's mouse). " +
            "GEOS reads the mouse in control port 1. Takes effect at once.";

        // ── Public methods ──

        /// <summary>The control port a value of the setting stands for.</summary>
        /// <param name="value">none, port1 or port2; letter case does not matter.</param>
        /// <returns>0 for no mouse, 1 or 2 for the control port: the number <see cref="Commodore1351Mouse.Port"/> takes.</returns>
        /// <exception cref="ArgumentException">Thrown for any other text; the message names the three values.</exception>
        public static int PortOf(string value)
        {
            if (string.Equals(value, None, StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(value, Port1, StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(value, Port2, StringComparison.OrdinalIgnoreCase)) return 2;
            throw new ArgumentException("mouse must be none, port1 or port2, not '" + value + "'.", "args");
        }

        /// <summary>The value of the setting for a control port.</summary>
        /// <param name="port">0 for no mouse, 1 or 2.</param>
        /// <returns>none, port1 or port2.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for any other number.</exception>
        public static string ValueOf(int port)
        {
            switch (port)
            {
                case 0: return None;
                case 1: return Port1;
                case 2: return Port2;
                default: throw new ArgumentOutOfRangeException(nameof(port), port, "The mouse is in control port 1 or 2, or 0 for not plugged in.");
            }
        }

        /// <summary>Reads one command-line switch when it is the mouse setting (<c>--mouse=port1</c>).</summary>
        /// <param name="arg">The switch as the host handed it over.</param>
        /// <param name="port">The control port it asks for (0 for none) when the switch is the mouse setting.</param>
        /// <returns>True when the switch was the mouse setting.</returns>
        /// <exception cref="ArgumentException">Thrown when the switch is the mouse setting with an unknown value.</exception>
        public static bool TryReadArg(string arg, out int port)
        {
            port = 0;
            if (arg == null || !arg.StartsWith(ArgPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            port = PortOf(arg.Substring(ArgPrefix.Length).Trim());
            return true;
        }
    }
}
