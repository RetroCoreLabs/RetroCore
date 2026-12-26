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
    /// The standard option for how a machine's picture fills its window.
    /// </summary>
    /// <remarks>
    /// Spelled and parsed in one place so the same choice means the same thing on every machine,
    /// exactly like <see cref="AbsolutePointerOptions"/>. Every machine offers it: the option is
    /// declared once on <see cref="MachineBase"/> and applied by
    /// <see cref="MachineBase.ApplyHostDisplayOptions"/>, so it shows in each machine's
    /// Configure dialog and is saved with that machine's other options.
    /// </remarks>
    public static class DisplayScalingOption
    {
        /// <summary>Option name, as the user types it and as the config file records it.</summary>
        public const string OptionName = "display-scaling";

        /// <summary>Whole pixel multiples: sharp, but can leave space unused.</summary>
        public const string Integer = "integer";

        /// <summary>Fills the space at the right shape: no gaps, slightly soft.</summary>
        public const string Fill = "fill";

        /// <summary>
        /// Uses every pixel of the window, each axis scaled on its own, so the machine's shape is
        /// not kept.
        /// </summary>
        public const string Stretch = "stretch";

        /// <summary>
        /// No choice of the machine's own: the host draws it the way its global display setting
        /// says (Preferences, Display tab, in the Avalonia host).
        /// </summary>
        /// <remarks>
        /// Added when the host gained one scaling setting for every machine. Before that the
        /// machines that offered this option defaulted to <see cref="Integer"/>, so the global
        /// setting could never reach them. A machine whose option is left at this value follows
        /// the host; one set to <see cref="Integer"/> or <see cref="Fill"/> keeps its own choice.
        /// </remarks>
        public const string HostDefault = "default";

        /// <summary>
        /// Reads the option out of a command-line argument list.
        /// </summary>
        /// <param name="args">Arguments as handed to <see cref="IConfigurableMachine.ConfigureFromArgs"/>.</param>
        /// <param name="fallback">The machine's own default, used when the option is absent.</param>
        /// <returns><see cref="Integer"/>, <see cref="Fill"/>, <see cref="Stretch"/> or <see cref="HostDefault"/>.</returns>
        public static string Parse(string[] args, string fallback)
        {
            string result = Normalise(fallback);
            if (args == null) return result;

            const string Prefix = "--" + OptionName + "=";
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == null) continue;
                if (!a.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;

                // Last one wins, and anything unrecognised leaves the value alone rather than
                // guessing — a typo in a config file should not silently change how the screen
                // is drawn.
                string value = Normalise(a.Substring(Prefix.Length));
                if (value.Length > 0) result = value;
            }
            return result;
        }

        /// <summary>Maps a written value onto one of the four known ones.</summary>
        /// <param name="value">Value as written by the user.</param>
        /// <returns>The matching constant, or an empty string when it matches none.</returns>
        private static string Normalise(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            string trimmed = value.Trim();
            if (string.Equals(trimmed, Fill, StringComparison.OrdinalIgnoreCase)) return Fill;
            if (string.Equals(trimmed, Integer, StringComparison.OrdinalIgnoreCase)) return Integer;
            if (string.Equals(trimmed, Stretch, StringComparison.OrdinalIgnoreCase)) return Stretch;
            if (string.Equals(trimmed, HostDefault, StringComparison.OrdinalIgnoreCase)) return HostDefault;
            return string.Empty;
        }
    }
}
