//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// The two standard pointer options every <see cref="IAbsolutePointerMachine"/> declares, and
    /// the one place they are parsed.
    /// </summary>
    /// <remarks>
    /// <para><b>Why the parsing is shared</b></para>
    /// Each machine declares its own <c>[MachineOption]</c> entries, because each has its own
    /// sensible default — a Macintosh draws its own arrow and a Commodore LCD does not, so they
    /// cannot share a default. What they MUST share is the spelling of the options and the way a
    /// value is read, or the same checkbox would mean subtly different things on two machines and
    /// a host could not rely on either.
    ///
    /// <para>So the names and the parsing live here and the defaults stay with the machine. A new
    /// machine joining the scheme declares two attributes using <see cref="AbsoluteMouse"/> and
    /// <see cref="HostCursor"/> as the names, then calls these two methods from its
    /// <c>ConfigureFromArgs</c>.</para>
    /// </remarks>
    public static class AbsolutePointerOptions
    {
        /// <summary>
        /// Option name for absolute pointer delivery.
        /// </summary>
        public const string AbsoluteMouse = "absolute-mouse";

        /// <summary>
        /// Option name for host-cursor visibility over the machine's display.
        /// </summary>
        public const string HostCursor = "host-cursor";

        /// <summary>
        /// Reads the <c>absolute-mouse</c> option out of a command-line argument list.
        /// </summary>
        /// <param name="args">
        /// Arguments as handed to <see cref="IConfigurableMachine.ConfigureFromArgs"/>.
        /// </param>
        /// <param name="fallback">
        /// The machine's own default, used when the option is absent.
        /// </param>
        /// <returns>
        /// Whether absolute pointer delivery should be on.
        /// </returns>
        public static bool ParseAbsoluteMouse(string[] args, bool fallback)
        {
            return ParseBool(args, "--" + AbsoluteMouse + "=", fallback);
        }

        /// <summary>
        /// Reads the <c>host-cursor</c> option out of a command-line argument list.
        /// </summary>
        /// <param name="args">
        /// Arguments as handed to <see cref="IConfigurableMachine.ConfigureFromArgs"/>.
        /// </param>
        /// <param name="fallback">
        /// The machine's own default, used when the option is absent.
        /// </param>
        /// <returns>
        /// Whether the host should keep its cursor visible over the display.
        /// </returns>
        public static bool ParseHostCursor(string[] args, bool fallback)
        {
            return ParseBool(args, "--" + HostCursor + "=", fallback);
        }

        /// <summary>
        /// Reads one boolean option, keeping the last occurrence.
        /// </summary>
        /// <param name="args">
        /// Argument list; a null entry or a null list is ignored.
        /// </param>
        /// <param name="prefix">
        /// The full option prefix including the trailing equals sign.
        /// </param>
        /// <param name="fallback">
        /// Value used when the option does not appear.
        /// </param>
        /// <returns>
        /// The parsed value, or <paramref name="fallback"/>.
        /// </returns>
        private static bool ParseBool(string[] args, string prefix, bool fallback)
        {
            if (args == null) return fallback;

            bool result = fallback;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == null) continue;
                if (!a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

                // Last one wins, matching how the rest of the machines read repeated options.
                string value = a.Substring(prefix.Length).Trim();
                if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)) result = true;
                else if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)) result = false;

                // Anything else leaves the value alone rather than guessing. A typo in a config
                // file should not silently flip a mode the user cannot see.
            }
            return result;
        }
    }
}
