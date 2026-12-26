//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// A resolved, ready-to-render view of one <see cref="MachineOptionAttribute"/>.
    /// </summary>
    /// <remarks>
    /// Where the attribute is the raw declaration (pipe-joined values, a
    /// <see cref="MachineOptionKind.Auto"/> hint), the descriptor is the cooked
    /// form a generic configuration UI binds to: the value set is already split,
    /// and <see cref="Kind"/> is fully resolved (never <see cref="MachineOptionKind.Auto"/>).
    /// Build these with <see cref="MachineOptionParser.GetOptions"/>.
    /// </remarks>
    public sealed class MachineOptionDescriptor
    {
        /// <summary>The option name as passed to <c>ConfigureFromArgs</c> (without the leading <c>--</c>).</summary>
        public string Name { get; }

        /// <summary>One-line user-visible description.</summary>
        public string Description { get; }

        /// <summary>The default value the machine uses when the option is not overridden. May be empty.</summary>
        public string Default { get; }

        /// <summary>The legal values for an <see cref="MachineOptionKind.Enum"/> / <see cref="MachineOptionKind.Bool"/> option, already split from the pipe list. Empty for free-form options.</summary>
        public IReadOnlyList<string> Values { get; }

        /// <summary>
        /// A plain-words description for each entry of <see cref="Values"/>, at the same index.
        /// </summary>
        /// <remarks>
        /// Always the same length as <see cref="Values"/>. An entry is empty when the machine gave
        /// that value no description. Taken from <see cref="MachineOptionAttribute.ValueDescriptions"/>.
        /// </remarks>
        public IReadOnlyList<string> ValueDescriptions { get; }

        /// <summary>
        /// A plain-words name for each entry of <see cref="Values"/>, at the same index, to show in
        /// place of the value; an entry is the value itself when the machine gave no name.
        /// </summary>
        /// <remarks>Taken from <see cref="MachineOptionAttribute.ValueLabels"/>.</remarks>
        public IReadOnlyList<string> ValueLabels { get; }

        /// <summary>
        /// The values each entry of <see cref="Values"/> needs, at the same index; an empty list for
        /// a choice that needs none. Only a <see cref="MachineOptionKind.Choice"/> option has any.
        /// </summary>
        /// <remarks>Taken from <see cref="MachineOptionAttribute.ValueParameters"/>.</remarks>
        public IReadOnlyList<IReadOnlyList<MachineOptionParameter>> ValueParameters { get; }

        /// <summary>True when the option may appear more than once (rendered as a list editor; emitted as repeated <c>--name=value</c> tokens).</summary>
        public bool Repeatable { get; }

        /// <summary>The resolved editor kind — <see cref="MachineOptionKind.Auto"/> has already been turned into a concrete kind.</summary>
        public MachineOptionKind Kind { get; }

        /// <summary>Inclusive lower bound for an <see cref="MachineOptionKind.Int"/> option.</summary>
        public long Min { get; }

        /// <summary>Inclusive upper bound for an <see cref="MachineOptionKind.Int"/> option.</summary>
        public long Max { get; }

        /// <summary>True when changing this option requires the machine to be recreated/rebooted.</summary>
        public bool RequiresReset { get; }

        /// <summary>
        /// True when <see cref="Values"/> are SUGGESTIONS (typically host-provided dynamic
        /// values) rather than a strict legal set: the UI offers them as an editable dropdown
        /// and validation accepts any value. False for a strict <see cref="MachineOptionKind.Enum"/>.
        /// </summary>
        public bool ValuesAreSuggestions { get; }

        /// <summary>
        /// The page of the settings window the option is shown on.
        /// </summary>
        /// <remarks>Taken from <see cref="MachineOptionAttribute.Tab"/>.</remarks>
        public MachineOptionTab Tab { get; }

        /// <summary>
        /// The check a value of this option must pass, made from
        /// <see cref="MachineOptionAttribute.ValueCheck"/>; null when the option names none.
        /// </summary>
        public IMachineOptionValueCheck? ValueCheck { get; init; }

        /// <summary>
        /// Initializes a new <see cref="MachineOptionDescriptor"/>.
        /// </summary>
        /// <param name="name">The option name.</param>
        /// <param name="description">The user-visible description.</param>
        /// <param name="defaultValue">The default value (may be empty).</param>
        /// <param name="values">The split legal-value set / suggestions (empty for free-form).</param>
        /// <param name="repeatable">Whether the option may repeat.</param>
        /// <param name="kind">The resolved editor kind (must not be <see cref="MachineOptionKind.Auto"/>).</param>
        /// <param name="min">Inclusive lower bound for integer options.</param>
        /// <param name="max">Inclusive upper bound for integer options.</param>
        /// <param name="requiresReset">Whether a change needs a reboot.</param>
        /// <param name="valuesAreSuggestions">Whether <paramref name="values"/> are suggestions (editable + lenient) rather than a strict set.</param>
        /// <param name="valueDescriptions">
        /// One description per entry of <paramref name="values"/>, at the same index. Null, or a list
        /// of the wrong length, means no value has a description.
        /// </param>
        /// <param name="valueLabels">
        /// One plain-words name per entry of <paramref name="values"/>, at the same index. Null, a list
        /// of the wrong length, or an empty entry means the value is shown as itself.
        /// </param>
        /// <param name="valueParameters">
        /// The values each entry of <paramref name="values"/> needs, at the same index. Null, or a
        /// list of the wrong length, means no choice needs any.
        /// </param>
        /// <param name="tab">
        /// The page of the settings window the option is shown on.
        /// </param>
        public MachineOptionDescriptor(
            string name,
            string description,
            string defaultValue,
            IReadOnlyList<string> values,
            bool repeatable,
            MachineOptionKind kind,
            long min,
            long max,
            bool requiresReset,
            bool valuesAreSuggestions = false,
            IReadOnlyList<string>? valueDescriptions = null,
            IReadOnlyList<string>? valueLabels = null,
            IReadOnlyList<IReadOnlyList<MachineOptionParameter>>? valueParameters = null,
            MachineOptionTab tab = MachineOptionTab.General)
        {
            Tab = tab;
            Name = name;
            Description = description;
            Default = defaultValue;
            Values = values;

            // Keep the two lists the same length, so a UI can index one by the other.
            if (valueDescriptions != null && valueDescriptions.Count == values.Count)
            {
                ValueDescriptions = valueDescriptions;
            }
            else
            {
                string[] empty = new string[values.Count];
                for (int i = 0; i < empty.Length; i++)
                {
                    empty[i] = "";
                }
                ValueDescriptions = empty;
            }

            string[] labels = new string[values.Count];
            IReadOnlyList<MachineOptionParameter>[] parameters = new IReadOnlyList<MachineOptionParameter>[values.Count];
            for (int i = 0; i < values.Count; i++)
            {
                string label = valueLabels != null && valueLabels.Count == values.Count ? valueLabels[i] : "";
                labels[i] = string.IsNullOrEmpty(label) ? values[i] : label;
                parameters[i] = valueParameters != null && valueParameters.Count == values.Count && valueParameters[i] != null
                    ? valueParameters[i]
                    : System.Array.Empty<MachineOptionParameter>();
            }
            ValueLabels = labels;
            ValueParameters = parameters;

            Repeatable = repeatable;
            Kind = kind;
            Min = min;
            Max = max;
            RequiresReset = requiresReset;
            ValuesAreSuggestions = valuesAreSuggestions;
        }
    }
}
