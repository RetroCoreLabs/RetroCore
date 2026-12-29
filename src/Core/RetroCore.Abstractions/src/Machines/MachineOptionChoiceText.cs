//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// The text form of a <see cref="MachineOptionKind.Choice"/> option's value: the choice and its
    /// parameters joined by <c>:</c>, such as <c>tcp-client:example.org:23</c>.
    /// </summary>
    /// <remarks>
    /// <para>A configuration window shows a dropdown for the choice and one field per parameter;
    /// this class builds the text the machine reads (the saved setting, the ini key, the
    /// <c>--name=value</c> flag) from those fields, and splits the text back into them, so a value
    /// saved and loaded again comes back the same.</para>
    /// <para>The parameters after the first are read from the right, so the first one may itself
    /// hold a <c>:</c> (a host name written with one).</para>
    /// <para>A value left out of the text takes the parameter's default
    /// (<see cref="MachineOptionParameter.Default"/>): <c>listen</c> reads as <c>listen:3094</c>.</para>
    /// </remarks>
    public static class MachineOptionChoiceText
    {
        /// <summary>
        /// Builds the text for a choice and its parameter values.
        /// </summary>
        /// <param name="option">The option.</param>
        /// <param name="choiceIndex">The choice, as an index into <see cref="MachineOptionDescriptor.Values"/>.</param>
        /// <param name="parameterValues">One value per parameter of the choice, in order.</param>
        /// <returns>The text, such as <c>tcp-server:2323</c>.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="choiceIndex"/> is not a choice of the option.</exception>
        /// <exception cref="ArgumentException">The number of values is not the number of parameters the choice has.</exception>
        public static string Compose(MachineOptionDescriptor option, int choiceIndex, IReadOnlyList<string> parameterValues)
        {
            if (choiceIndex < 0 || choiceIndex >= option.Values.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(choiceIndex));
            }
            IReadOnlyList<MachineOptionParameter> parameters = option.ValueParameters[choiceIndex];
            if (parameterValues.Count != parameters.Count)
            {
                throw new ArgumentException(
                    "'" + option.Values[choiceIndex] + "' takes " + parameters.Count + " values, not " + parameterValues.Count + ".",
                    nameof(parameterValues));
            }

            StringBuilder text = new StringBuilder(option.Values[choiceIndex]);
            for (int i = 0; i < parameterValues.Count; i++)
            {
                text.Append(':').Append(parameterValues[i] ?? string.Empty);
            }
            return text.ToString();
        }

        /// <summary>
        /// Splits a value's text into its choice and parameter values, and checks every parameter.
        /// </summary>
        /// <param name="option">The option.</param>
        /// <param name="text">The text, such as <c>tcp-server:2323</c>.</param>
        /// <param name="choiceIndex">The choice, as an index into <see cref="MachineOptionDescriptor.Values"/>; -1 when the text names none.</param>
        /// <param name="parameterValues">The parameter values, one per parameter of the choice; empty when the text does not read.</param>
        /// <param name="error">What is wrong, in plain words, when the text does not read.</param>
        /// <returns>True when the text names a choice and every parameter is valid.</returns>
        public static bool TryDecompose(
            MachineOptionDescriptor option,
            string? text,
            out int choiceIndex,
            out string[] parameterValues,
            out string error)
        {
            string value = (text ?? string.Empty).Trim();
            parameterValues = Array.Empty<string>();
            choiceIndex = -1;

            // The choice is the text up to the first ':' (all of it when there is none).
            int colon = value.IndexOf(':');
            string choice = colon < 0 ? value : value.Substring(0, colon);
            for (int i = 0; i < option.Values.Count; i++)
            {
                if (string.Equals(option.Values[i], choice, StringComparison.OrdinalIgnoreCase))
                {
                    choiceIndex = i;
                    break;
                }
            }
            if (choiceIndex < 0)
            {
                error = "Option '" + option.Name + "': '" + value + "' is not one of " + Join(option.Values) + ".";
                return false;
            }

            IReadOnlyList<MachineOptionParameter> parameters = option.ValueParameters[choiceIndex];
            if (parameters.Count == 0)
            {
                if (colon >= 0)
                {
                    error = "Option '" + option.Name + "': '" + option.Values[choiceIndex] + "' takes no values.";
                    return false;
                }
                error = string.Empty;
                return true;
            }
            string[] values = new string[parameters.Count];
            if (colon < 0)
            {
                for (int p = 0; p < parameters.Count; p++)
                {
                    values[p] = parameters[p].Default;
                    if (values[p].Length == 0)
                    {
                        error = "Option '" + option.Name + "': '" + option.Values[choiceIndex] + "' needs " + Labels(parameters) + ".";
                        return false;
                    }
                }
                parameterValues = values;
                error = string.Empty;
                return true;
            }

            // The parameters after the first are read from the right; the first takes the rest.
            string rest = value.Substring(colon + 1);
            for (int p = parameters.Count - 1; p > 0; p--)
            {
                int split = rest.LastIndexOf(':');
                if (split < 0 && parameters[p].Default.Length > 0)
                {
                    // One value for two fields. It is the number when the first can be left out too
                    // ("udp:4000" names the port), else the first ("tcp:gateway" names the host).
                    if (p == 1 && parameters[0].Default.Length > 0 && parameters[p].IsNumber && parameters[p].Validate(rest, out _))
                    {
                        values[p] = rest;
                        rest = parameters[0].Default;
                    }
                    else
                    {
                        values[p] = parameters[p].Default;
                    }
                    continue;
                }
                if (split < 0)
                {
                    error = "Option '" + option.Name + "': '" + option.Values[choiceIndex] + "' needs " + Labels(parameters) + ".";
                    return false;
                }
                values[p] = rest.Substring(split + 1);
                rest = rest.Substring(0, split);
            }
            values[0] = rest;

            for (int p = 0; p < parameters.Count; p++)
            {
                if (!parameters[p].Validate(values[p], out string why))
                {
                    error = "Option '" + option.Name + "': " + why;
                    return false;
                }
            }

            parameterValues = values;
            error = string.Empty;
            return true;
        }

        // "Host name and Port number" for an error message.
        private static string Labels(IReadOnlyList<MachineOptionParameter> parameters)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < parameters.Count; i++)
            {
                if (i > 0)
                {
                    text.Append(i == parameters.Count - 1 ? " and " : ", ");
                }
                text.Append(parameters[i].Label);
            }
            return text.ToString();
        }

        // "a|b|c" for an error message.
        private static string Join(IReadOnlyList<string> values)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                {
                    text.Append('|');
                }
                text.Append(values[i]);
            }
            return text.ToString();
        }
    }
}
