//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RetroCore.Abstractions.CommandLine
{
    /// <summary>
    /// A program's command-line options, each declared once (<see cref="OptionSpec"/>). Reads a
    /// command line and builds the help text from the same declarations, so the two never differ.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every option with a value can be written <c>--opt value</c> or <c>--opt=value</c>. A wrong
    /// or missing value, a switch given a value, or an option given without one it needs is a
    /// problem in <see cref="OptionResult.Problems"/>, one plain sentence naming the option and
    /// what it accepts. Arguments that are not options are not problems: they are kept in
    /// <see cref="OptionResult.Others"/> for the program to hand on.
    /// </para>
    /// <para>
    /// No RetroCore knowledge, no Avalonia and no machine types: any program can use it (it could
    /// move into RetroFrame for the other Retro apps). A machine package can add its own small
    /// table of options to a program's table (<see cref="Add(OptionSpec[])"/>).
    /// </para>
    /// </remarks>
    public sealed class OptionTable
    {
        /// <summary>Where the help text starts each option's description.</summary>
        private const int HelpColumn = 32;

        /// <summary>The width the help text is wrapped at.</summary>
        private const int HelpWidth = 100;

        /// <summary>The options, in the order the help lists them.</summary>
        private readonly List<OptionSpec> _specs = new List<OptionSpec>();

        /// <summary>Gets the options, in the order the help lists them.</summary>
        public IReadOnlyList<OptionSpec> Specs
        {
            get { return _specs; }
        }

        /// <summary>
        /// Adds options.
        /// </summary>
        /// <param name="specs">The options.</param>
        /// <returns>This table.</returns>
        /// <exception cref="ArgumentException">Thrown when a name is already in the table.</exception>
        public OptionTable Add(params OptionSpec[] specs)
        {
            for (int i = 0; i < specs.Length; i++)
            {
                OptionSpec spec = specs[i];
                if (Find(spec.Name) != null) throw new ArgumentException("The option " + spec.Name + " is declared twice.", nameof(specs));
                _specs.Add(spec);
            }
            return this;
        }

        /// <summary>
        /// Finds an option by its name or one of its other names.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The option, or null.</returns>
        public OptionSpec? Find(string name)
        {
            for (int i = 0; i < _specs.Count; i++)
            {
                if (_specs[i].IsNamed(name)) return _specs[i];
            }
            return null;
        }

        /// <summary>
        /// Reads a command line.
        /// </summary>
        /// <param name="args">The command line, as <c>Main</c> receives it.</param>
        /// <returns>The options given, the other arguments and the problems.</returns>
        public OptionResult Parse(string[]? args)
        {
            OptionResult result = new OptionResult();
            if (args == null) return result;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                OptionSpec? spec = Find(arg);
                string? inline = null;
                if (spec == null)
                {
                    int eq = arg.IndexOf('=');
                    if (eq > 0)
                    {
                        spec = Find(arg.Substring(0, eq));
                        inline = arg.Substring(eq + 1);
                    }
                }
                if (spec == null)
                {
                    result.AddOther(arg);
                    continue;
                }

                if (spec.Kind == OptionKind.Flag)
                {
                    if (inline != null) result.AddProblem(spec.Name + " takes no value; write it alone.");
                    else result.Set(spec.Name, null);
                    continue;
                }
                if (spec.Kind == OptionKind.FlagOrPort)
                {
                    // '--mcp 46123' means the same as '--mcp=46123': a number right after the option is
                    // its port. It used to be read as the flag alone, so the number was left over unused
                    // and the default port was taken, which can be another program's (2026-12-10).
                    if (inline == null && i + 1 < args.Length && IsAllDigits(args[i + 1]))
                    {
                        inline = args[++i];
                    }
                    if (inline == null)
                    {
                        result.Set(spec.Name, null);
                    }
                    else if (OptionValues.TryPort(inline, out int port, out string? portError))
                    {
                        result.Set(spec.Name, port.ToString(CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        result.AddProblem(spec.Name + "=" + inline + ": " + portError);
                    }
                    continue;
                }

                string? value = inline;
                string shown = spec.Name + "=" + inline;
                if (value == null)
                {
                    if (i + 1 < args.Length && (spec.ValueMayStartWithDashes || !args[i + 1].StartsWith("--", StringComparison.Ordinal)))
                    {
                        value = args[i + 1];
                        i++;
                    }
                    shown = spec.Name + " " + value;
                }
                if (string.IsNullOrWhiteSpace(value))
                {
                    result.AddProblem(spec.Name + " needs a value: " + (spec.ValueWhat ?? WhatOf(spec)) + ".");
                    continue;
                }

                string? error = Read(spec, value!, out string stored);
                if (error != null)
                {
                    result.AddProblem(shown + ": " + error);

                    // A path that names no file is still the path that was asked for (the program
                    // stops on the problem anyway): kept, so a caller can show or log it. Every
                    // other wrong value is left out.
                    if (spec.Kind == OptionKind.ExistingFile) result.Set(spec.Name, stored);
                    continue;
                }
                result.Set(spec.Name, stored);
            }

            // Options that need another one.
            for (int s = 0; s < _specs.Count; s++)
            {
                OptionSpec spec = _specs[s];
                if (spec.Requires != null && result.Has(spec.Name) && !result.Has(spec.Requires))
                {
                    result.AddProblem(spec.Name + " needs " + (spec.RequiresText ?? spec.Requires)
                        + (spec.RequiresWhy == null ? "." : ": " + spec.RequiresWhy + "."));
                }
            }
            return result;
        }

        /// <summary>
        /// Builds the help text of one program from the declarations: each option with what it
        /// does, its .ini line, and the program's own note or what it means when the program
        /// ignores it.
        /// </summary>
        /// <param name="firstLine">The first line, for example <c>retrocore-cli [options]</c>.</param>
        /// <param name="host">The program's name as the options' <see cref="OptionSpec.Hosts"/> give it.</param>
        /// <param name="hostLabel">How the program is named in the notes, for example <c>retrocore-cli</c>.</param>
        /// <returns>The text, lines ended by new-line characters.</returns>
        public string HelpText(string firstLine, string host, string hostLabel)
        {
            StringBuilder sb = new StringBuilder(8192);
            sb.Append(firstLine).Append('\n');
            for (int i = 0; i < _specs.Count; i++)
            {
                OptionSpec spec = _specs[i];
                string text = spec.Help;
                if (spec.IniLine != null)
                {
                    text += " In a .ini or .cli script, or live in the console: '" + spec.IniLine + "'.";
                }
                if (!spec.IsUsedBy(host))
                {
                    text += " " + hostLabel + ": " + (spec.IgnoredNote ?? "accepted and has no effect.");
                }
                else if (spec.HostNotes != null && spec.HostNotes.TryGetValue(host, out string? note))
                {
                    text += " " + hostLabel + ": " + note;
                }
                AppendWrapped(sb, "  " + spec.Usage, text);
            }
            return sb.ToString();
        }

        /// <summary>Says what an option's value is, from its kind, for the missing-value message.</summary>
        private static string WhatOf(OptionSpec spec)
        {
            switch (spec.Kind)
            {
                case OptionKind.Integer: return "a whole number from " + spec.Min.ToString(CultureInfo.InvariantCulture) + " to " + spec.Max.ToString(CultureInfo.InvariantCulture);
                case OptionKind.Percent: return "a percentage such as 50 or 200 (" + spec.Min.ToString(CultureInfo.InvariantCulture) + "-" + spec.Max.ToString(CultureInfo.InvariantCulture) + ")";
                case OptionKind.Choice: return "one of " + string.Join(", ", spec.Choices);
                case OptionKind.ExistingFile: return "the path of a file that exists";
                case OptionKind.Port: return "a TCP port number (1-65535)";
                default: return spec.ValueHint;
            }
        }

        /// <summary>Reads and checks a value by the option's kind, giving the text to keep.</summary>
        private static string? Read(OptionSpec spec, string value, out string stored)
        {
            stored = value;
            string? error = null;
            switch (spec.Kind)
            {
                case OptionKind.Integer:
                    if (OptionValues.TryInteger(value, spec.Min, spec.Max, out int n, out error)) stored = n.ToString(CultureInfo.InvariantCulture);
                    break;
                case OptionKind.Percent:
                    if (OptionValues.TryPercent(value, spec.Min, spec.Max, out int p, out error)) stored = p.ToString(CultureInfo.InvariantCulture);
                    break;
                case OptionKind.Port:
                    if (OptionValues.TryPort(value, out int port, out error)) stored = port.ToString(CultureInfo.InvariantCulture);
                    break;
                case OptionKind.Choice:
                    if (OptionValues.TryChoice(value, spec.Choices, out string word, out error)) stored = word;
                    break;
                case OptionKind.ExistingFile:
                    OptionValues.TryExistingFile(value, out error);
                    break;
            }
            if (error == null && spec.Check != null) error = spec.Check(stored);
            return error;
        }

        /// <summary>Writes one option and its text into the help, the text wrapped at the width.</summary>
        private static void AppendWrapped(StringBuilder sb, string usage, string text)
        {
            sb.Append(usage);
            int lineLength = usage.Length;
            if (lineLength >= HelpColumn - 1)
            {
                sb.Append('\n');
                lineLength = 0;
            }
            sb.Append(' ', HelpColumn - lineLength);
            lineLength = HelpColumn;

            string[] words = text.Split(' ');
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                if (w.Length == 0) continue;
                if (lineLength > HelpColumn && lineLength + 1 + w.Length > HelpWidth)
                {
                    sb.Append('\n').Append(' ', HelpColumn);
                    lineLength = HelpColumn;
                }
                else if (lineLength > HelpColumn)
                {
                    sb.Append(' ');
                    lineLength++;
                }
                sb.Append(w);
                lineLength += w.Length;
            }
            sb.Append('\n');
        }

        // True for a word made only of the digits 0-9: a port number written after a FlagOrPort option.
        private static bool IsAllDigits(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            for (int i = 0; i < word.Length; i++)
            {
                if (word[i] < '0' || word[i] > '9') return false;
            }
            return true;
        }
    }
}
