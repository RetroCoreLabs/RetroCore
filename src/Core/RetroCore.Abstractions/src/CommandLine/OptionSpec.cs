//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.CommandLine
{
    /// <summary>
    /// Checks a value beyond its kind (a list of log destinations, a machine model name), giving
    /// what is wrong or null when the value is good.
    /// </summary>
    /// <param name="value">The value as given.</param>
    /// <returns>A plain sentence saying what is wrong and what is accepted, or null.</returns>
    public delegate string? OptionValueCheck(string value);

    /// <summary>
    /// What kind of value an option takes; the parser reads and checks it with <see cref="OptionValues"/>.
    /// </summary>
    public enum OptionKind
    {
        /// <summary>No value: present or not (<c>--full-speed</c>).</summary>
        Flag,

        /// <summary>Any text (<c>--machine c64</c>).</summary>
        Text,

        /// <summary>A whole number from <see cref="OptionSpec.Min"/> to <see cref="OptionSpec.Max"/>.</summary>
        Integer,

        /// <summary>A percentage, held to <see cref="OptionSpec.Min"/>-<see cref="OptionSpec.Max"/> (<c>--speed 150</c>).</summary>
        Percent,

        /// <summary>One of the words in <see cref="OptionSpec.Choices"/>.</summary>
        Choice,

        /// <summary>The path of a file that must exist (<c>--script run.cli</c>).</summary>
        ExistingFile,

        /// <summary>A TCP port number, 1-65535.</summary>
        Port,

        /// <summary>A switch that may carry a port: <c>--dap</c> or <c>--dap=4712</c>.</summary>
        FlagOrPort,
    }

    /// <summary>
    /// One command-line option, declared once: its names, the kind of value it takes, its help
    /// line, its .ini line, which programs use it and what it means where it is ignored. An
    /// <see cref="OptionTable"/> reads a command line and builds the help text from these.
    /// </summary>
    /// <remarks>
    /// No RetroCore knowledge: any program can declare its options this way. Set the properties
    /// with an object initialiser.
    /// </remarks>
    public sealed class OptionSpec
    {
        /// <summary>Gets the option's name, for example <c>--speed</c>.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Gets other names for the option, for example <c>-h</c> and <c>/?</c> for <c>--help</c>.</summary>
        public string[] Aliases { get; init; } = System.Array.Empty<string>();

        /// <summary>Gets the kind of value.</summary>
        public OptionKind Kind { get; init; } = OptionKind.Flag;

        /// <summary>Gets the value's placeholder in the help, for example <c>&lt;percent&gt;</c>.</summary>
        public string ValueHint { get; init; } = "<value>";

        /// <summary>Gets what the value is, for the message when it is missing; null to say it from the kind.</summary>
        public string? ValueWhat { get; init; }

        /// <summary>Gets the lowest value (<see cref="OptionKind.Integer"/>, <see cref="OptionKind.Percent"/>).</summary>
        public int Min { get; init; } = int.MinValue;

        /// <summary>Gets the highest value (<see cref="OptionKind.Integer"/>, <see cref="OptionKind.Percent"/>).</summary>
        public int Max { get; init; } = int.MaxValue;

        /// <summary>Gets the words accepted (<see cref="OptionKind.Choice"/>).</summary>
        public string[] Choices { get; init; } = System.Array.Empty<string>();

        /// <summary>Gets a further check of the value, or null.</summary>
        public OptionValueCheck? Check { get; init; }

        /// <summary>Gets a value indicating whether the option may be given more than once (all values are kept).</summary>
        public bool Repeatable { get; init; }

        /// <summary>
        /// Gets a value indicating whether the value may itself start with <c>--</c> (a list of
        /// switches for something else). Otherwise <c>--machine --dap</c> is a missing value.
        /// </summary>
        public bool ValueMayStartWithDashes { get; init; }

        /// <summary>Gets another option this one needs, for example <c>--machine</c>, or null.</summary>
        public string? Requires { get; init; }

        /// <summary>Gets how the message names what is needed, for example <c>--machine macIIci</c>; null for <see cref="Requires"/>.</summary>
        public string? RequiresText { get; init; }

        /// <summary>Gets why it is needed, for the message, or null.</summary>
        public string? RequiresWhy { get; init; }

        /// <summary>Gets what the option does, for the help.</summary>
        public string Help { get; init; } = string.Empty;

        /// <summary>
        /// Gets the line that does the same in a .ini or .cli script (a console command such as
        /// <c>machine.speed 150</c>), or null when there is none; shown in the help.
        /// </summary>
        public string? IniLine { get; init; }

        /// <summary>Gets the programs that use the option, by the names the caller gives them; null for all.</summary>
        public string[]? Hosts { get; init; }

        /// <summary>Gets what the option means in a program that is not in <see cref="Hosts"/> (it is still accepted there).</summary>
        public string? IgnoredNote { get; init; }

        /// <summary>Gets a note for one program only, keyed by its name, or null.</summary>
        public IReadOnlyDictionary<string, string>? HostNotes { get; init; }

        /// <summary>
        /// Gets how the option is written in the help, for example <c>--speed &lt;percent&gt;</c>.
        /// </summary>
        public string Usage
        {
            get
            {
                string usage = Name;
                if (Kind == OptionKind.FlagOrPort) usage += "[=<port>]";
                else if (Kind != OptionKind.Flag) usage += " " + ValueHint;
                for (int i = 0; i < Aliases.Length; i++) usage += ", " + Aliases[i];
                return usage;
            }
        }

        /// <summary>
        /// Gets a value indicating whether a program uses the option.
        /// </summary>
        /// <param name="host">The program's name.</param>
        /// <returns>True when it does.</returns>
        public bool IsUsedBy(string host)
        {
            if (Hosts == null) return true;
            for (int i = 0; i < Hosts.Length; i++)
            {
                if (Hosts[i] == host) return true;
            }
            return false;
        }

        /// <summary>
        /// Gets a value indicating whether an argument is this option written alone.
        /// </summary>
        /// <param name="arg">The argument.</param>
        /// <returns>True when it is the name or an alias.</returns>
        public bool IsNamed(string arg)
        {
            if (arg == Name) return true;
            for (int i = 0; i < Aliases.Length; i++)
            {
                if (arg == Aliases[i]) return true;
            }
            return false;
        }
    }
}
