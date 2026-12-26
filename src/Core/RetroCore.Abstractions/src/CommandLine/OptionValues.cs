//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;

namespace RetroCore.Abstractions.CommandLine
{
    /// <summary>
    /// Reads one value of a known kind (a whole number in a range, a percentage, a TCP port, one of
    /// a list of words, a file that must exist), the same way everywhere: start options, console
    /// commands and settings files. Each method gives the value or a plain sentence that says what
    /// is wrong and what is accepted.
    /// </summary>
    /// <remarks>
    /// No RetroCore knowledge: any program can use it. The error text never names the option (the
    /// caller puts the option's name in front), so the same sentence works for <c>--speed</c> and
    /// for <c>settings.speed</c>.
    /// </remarks>
    public static class OptionValues
    {
        /// <summary>The lowest TCP port number.</summary>
        public const int MinPort = 1;

        /// <summary>The highest TCP port number.</summary>
        public const int MaxPort = 65535;

        /// <summary>
        /// Reads a whole number between <paramref name="min"/> and <paramref name="max"/>.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="min">The lowest value accepted.</param>
        /// <param name="max">The highest value accepted.</param>
        /// <param name="value">The number.</param>
        /// <param name="error">What is wrong, or null.</param>
        /// <returns>True when the text is such a number.</returns>
        public static bool TryInteger(string? text, int min, int max, out int value, out string? error)
        {
            string t = (text ?? string.Empty).Trim();
            if (int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value) && value >= min && value <= max)
            {
                error = null;
                return true;
            }
            error = "'" + t + "' is not a whole number from " + min.ToString(CultureInfo.InvariantCulture)
                + " to " + max.ToString(CultureInfo.InvariantCulture) + ".";
            value = 0;
            return false;
        }

        /// <summary>
        /// Reads a percentage, with or without a <c>%</c> sign. Any whole number above 0 is taken
        /// and held between <paramref name="min"/> and <paramref name="max"/> (5000 becomes the
        /// highest), because a speed asked for too high is still a clear wish.
        /// </summary>
        /// <param name="text">The text, for example <c>150</c> or <c>50%</c>.</param>
        /// <param name="min">The lowest value used.</param>
        /// <param name="max">The highest value used.</param>
        /// <param name="value">The percentage, held to the range.</param>
        /// <param name="error">What is wrong, or null.</param>
        /// <returns>True when the text is a percentage.</returns>
        public static bool TryPercent(string? text, int min, int max, out int value, out string? error)
        {
            string t = (text ?? string.Empty).Trim();
            if (int.TryParse(t.TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out int raw) && raw > 0)
            {
                value = raw < min ? min : (raw > max ? max : raw);
                error = null;
                return true;
            }
            value = 0;
            error = "'" + t + "' is not a percentage such as 50 or 200 (" + min.ToString(CultureInfo.InvariantCulture)
                + "-" + max.ToString(CultureInfo.InvariantCulture) + ").";
            return false;
        }

        /// <summary>
        /// Reads a TCP port number (1-65535).
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="value">The port.</param>
        /// <param name="error">What is wrong, or null.</param>
        /// <returns>True when the text is a port number.</returns>
        public static bool TryPort(string? text, out int value, out string? error)
        {
            string t = (text ?? string.Empty).Trim();
            if (int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= MinPort && value <= MaxPort)
            {
                error = null;
                return true;
            }
            value = 0;
            error = "'" + t + "' is not a TCP port number (1-65535).";
            return false;
        }

        /// <summary>
        /// Reads one of a list of words, without regard to case.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="choices">The words accepted.</param>
        /// <param name="value">The word as the list spells it.</param>
        /// <param name="error">What is wrong, or null.</param>
        /// <returns>True when the text is one of the words.</returns>
        public static bool TryChoice(string? text, string[] choices, out string value, out string? error)
        {
            string t = (text ?? string.Empty).Trim();
            for (int i = 0; i < choices.Length; i++)
            {
                if (string.Equals(choices[i], t, StringComparison.OrdinalIgnoreCase))
                {
                    value = choices[i];
                    error = null;
                    return true;
                }
            }
            value = string.Empty;
            error = "'" + t + "' is not one of " + string.Join(", ", choices) + ".";
            return false;
        }

        /// <summary>
        /// Checks that a file exists (a relative path is taken from the current folder).
        /// </summary>
        /// <param name="text">The path.</param>
        /// <param name="error">What is wrong, or null.</param>
        /// <returns>True when the file exists.</returns>
        public static bool TryExistingFile(string? text, out string? error)
        {
            string t = (text ?? string.Empty).Trim();
            if (t.Length > 0 && File.Exists(t))
            {
                error = null;
                return true;
            }
            error = "there is no such file '" + t + "'" + (t.Length > 0 ? " (looked in " + Path.GetFullPath(t) + ")." : ".");
            return false;
        }

        /// <summary>
        /// Reads <c>True</c> or <c>False</c> as settings files write them (any case), or on/off, yes/no, 1/0.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="value">The value.</param>
        /// <returns>True when the text is one of those words.</returns>
        public static bool TryBoolean(string? text, out bool value)
        {
            string t = (text ?? string.Empty).Trim();
            if (t.Equals("true", StringComparison.OrdinalIgnoreCase) || t.Equals("on", StringComparison.OrdinalIgnoreCase)
                || t.Equals("yes", StringComparison.OrdinalIgnoreCase) || t == "1")
            {
                value = true;
                return true;
            }
            value = false;
            return t.Equals("false", StringComparison.OrdinalIgnoreCase) || t.Equals("off", StringComparison.OrdinalIgnoreCase)
                || t.Equals("no", StringComparison.OrdinalIgnoreCase) || t == "0";
        }
    }
}
