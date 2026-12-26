//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Abstractions.CommandLine
{
    /// <summary>
    /// What an <see cref="OptionTable"/> read out of a command line: the options given and their
    /// checked values, the arguments that are not options, and the problems.
    /// </summary>
    public sealed class OptionResult
    {
        /// <summary>The values of each option given, by the option's name, in order.</summary>
        private readonly Dictionary<string, List<string>> _values = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        /// <summary>The arguments that are not options.</summary>
        private readonly List<string> _others = new List<string>();

        /// <summary>The problems.</summary>
        private readonly List<string> _problems = new List<string>();

        /// <summary>
        /// Gets the arguments that are not options, in order (for a program that hands them on,
        /// for example to a machine).
        /// </summary>
        public IReadOnlyList<string> Others
        {
            get { return _others; }
        }

        /// <summary>
        /// Gets what is wrong with the command line, one plain sentence each naming the option and
        /// what it accepts. Empty when nothing is.
        /// </summary>
        public IReadOnlyList<string> Problems
        {
            get { return _problems; }
        }

        /// <summary>Gets every problem in one text, or null when there is none.</summary>
        public string? Problem
        {
            get { return _problems.Count == 0 ? null : string.Join(" ", _problems); }
        }

        /// <summary>
        /// Gets a value indicating whether an option was given (with a good value, or as a switch).
        /// </summary>
        /// <param name="name">The option's name.</param>
        /// <returns>True when it was.</returns>
        public bool Has(string name)
        {
            return _values.ContainsKey(name);
        }

        /// <summary>
        /// Gets the value of an option (the last one when it was given more than once).
        /// </summary>
        /// <param name="name">The option's name.</param>
        /// <returns>The value; null when the option was not given or is a switch given alone.</returns>
        public string? Value(string name)
        {
            if (!_values.TryGetValue(name, out List<string>? list) || list.Count == 0) return null;
            return list[list.Count - 1];
        }

        /// <summary>
        /// Gets every value of an option given more than once, in order.
        /// </summary>
        /// <param name="name">The option's name.</param>
        /// <returns>The values; empty when the option was not given.</returns>
        public IReadOnlyList<string> Values(string name)
        {
            if (_values.TryGetValue(name, out List<string>? list)) return list;
            return Array.Empty<string>();
        }

        /// <summary>
        /// Gets the value of a number option (a whole number, a percentage held to its range, a port).
        /// </summary>
        /// <param name="name">The option's name.</param>
        /// <returns>The number, or null when the option was not given with one.</returns>
        public int? Integer(string name)
        {
            string? text = Value(name);
            if (text != null && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)) return value;
            return null;
        }

        /// <summary>
        /// Adds a problem found outside the table (a check only the program can make), so the
        /// program stops on it like on the others.
        /// </summary>
        /// <param name="problem">One plain sentence naming the option and what it accepts.</param>
        public void AddProblem(string problem)
        {
            if (!string.IsNullOrWhiteSpace(problem)) _problems.Add(problem);
        }

        /// <summary>Notes an option as given, with a value or none.</summary>
        internal void Set(string name, string? value)
        {
            if (!_values.TryGetValue(name, out List<string>? list))
            {
                list = new List<string>(1);
                _values[name] = list;
            }
            if (value != null) list.Add(value);
        }

        /// <summary>Notes an argument that is not an option.</summary>
        internal void AddOther(string arg)
        {
            _others.Add(arg);
        }
    }
}
