//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>
    /// The option for what the window app's toolbar shows of a machine's operator panel.
    /// </summary>
    /// <remarks>
    /// Declared once, on <see cref="IOperatorPanelMachine"/>, so every machine with a panel has it
    /// and no other machine shows it. retrocore-cli has no toolbar: it takes the option and shows
    /// nothing for it.
    /// </remarks>
    public static class ToolbarPanelOption
    {
        /// <summary>Option name, as the user types it and as the config file records it.</summary>
        public const string OptionName = "toolbar-panel";

        /// <summary>The usual set, but nothing when the drawn panel is the Display tab (the default).</summary>
        public const string Auto = "auto";

        /// <summary>Nothing on the toolbar.</summary>
        public const string None = "none";

        /// <summary>The usual keys and lamps, also when the drawn panel is the Display tab.</summary>
        public const string Usual = "usual";

        /// <summary>Reads the option out of a command-line argument list.</summary>
        /// <param name="args">The <c>--name=value</c> arguments.</param>
        /// <param name="fallback">The value when none is given.</param>
        /// <returns>The last known value given, or <paramref name="fallback"/>.</returns>
        public static string Parse(string[] args, string fallback = Auto)
        {
            string result = fallback;
            if (args == null) return result;

            const string Prefix = "--" + OptionName + "=";
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == null || !a.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;

                // Last one wins; an unknown value leaves the previous one, as display-scaling does.
                string value = a.Substring(Prefix.Length).Trim();
                if (string.Equals(value, Auto, StringComparison.OrdinalIgnoreCase)) result = Auto;
                else if (string.Equals(value, None, StringComparison.OrdinalIgnoreCase)) result = None;
                else if (string.Equals(value, Usual, StringComparison.OrdinalIgnoreCase)) result = Usual;
            }

            return result;
        }
    }
}
