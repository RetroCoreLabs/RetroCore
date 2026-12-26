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
    /// The option for how a machine with more than one screen shows them: as tabs in the main
    /// window, or each extra screen in a window of its own.
    /// </summary>
    /// <remarks>
    /// <para>The option is declared once, on <see cref="IMultiDisplayMachine"/>, so every machine
    /// that drives more than one screen has it (the C128)
    /// without declaring it itself, and a single-screen machine never shows it. The value is
    /// kept in <see cref="MachineBase.ScreenLayoutName"/> by
    /// <see cref="MachineBase.ApplyHostDisplayOptions"/>; the host reads it there.</para>
    /// <para>In tabs mode a tab can still be dragged out of the main window into a window of its
    /// own, and docked back.</para>
    /// </remarks>
    public static class ScreenLayoutOption
    {
        /// <summary>
        /// Option name, as the user types it and as the config file records it.
        /// </summary>
        public const string OptionName = "screens";

        /// <summary>
        /// Every screen is a tab in the main window; a tab can be dragged out into a window.
        /// </summary>
        public const string Tabs = "tabs";

        /// <summary>
        /// The first screen is in the main window, each other screen opens in a window of its own.
        /// </summary>
        public const string Windows = "windows";

        /// <summary>
        /// Reads the option out of a command-line argument list.
        /// </summary>
        /// <param name="args">
        /// The <c>--name=value</c> arguments.
        /// </param>
        /// <param name="fallback">The value when none is given.</param>
        /// <returns>
        /// <see cref="Tabs"/> or <see cref="Windows"/>; <paramref name="fallback"/> when the option is
        /// absent or its value is not one of the two.
        /// </returns>
        public static string Parse(string[] args, string fallback = Tabs)
        {
            string result = fallback;
            if (args == null) return result;

            const string Prefix = "--" + OptionName + "=";
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == null) continue;
                if (!a.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;

                // Last one wins; an unknown value leaves the previous one, as display-scaling does.
                string value = a.Substring(Prefix.Length).Trim();
                if (string.Equals(value, Tabs, StringComparison.OrdinalIgnoreCase)) result = Tabs;
                else if (string.Equals(value, Windows, StringComparison.OrdinalIgnoreCase)) result = Windows;
            }
            return result;
        }
    }
}
