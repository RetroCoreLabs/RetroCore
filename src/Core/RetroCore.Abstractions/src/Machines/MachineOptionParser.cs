//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Shared reflection helper that turns a machine type's
    /// <see cref="MachineOptionAttribute"/> declarations into resolved
    /// <see cref="MachineOptionDescriptor"/>s, validates a chosen value map
    /// against them, and emits the canonical <c>--name=value</c> argument array
    /// that <c>IConfigurableMachine.ConfigureFromArgs</c> consumes.
    /// </summary>
    /// <remarks>
    /// This is the single bridge between the declarative attribute and the
    /// imperative apply path, so the generic config UI, the <c>machine.info</c>
    /// command, and the machines themselves all agree on names, value sets, and
    /// token format. Canonical token form is <c>--&lt;name&gt;=&lt;value&gt;</c>
    /// (the form the existing <c>ConfigureFromArgs</c> parsers already accept,
    /// e.g. AtariST's <c>--rom=tos</c>). Repeatable options emit one token per
    /// value; in the chosen-value map a repeatable option's values are joined
    /// with newlines.
    /// </remarks>
    public static class MachineOptionParser
    {
        // ── Constants ──

        /// <summary>Separator used inside a single chosen-value string to carry the multiple values of a repeatable option.</summary>
        public const char RepeatableSeparator = '\n';

        // ── Public methods ──

        /// <summary>
        /// Returns <c>true</c> when <paramref name="machineType"/> declares at least
        /// one <see cref="MachineOptionAttribute"/>.
        /// </summary>
        /// <param name="machineType">The machine class to inspect.</param>
        /// <returns><c>true</c> if any option is declared; otherwise <c>false</c>.</returns>
        public static bool HasOptions(Type machineType)
        {
            if (machineType == null) return false;
            return GetOptionAttributes(machineType).Count > 0;
        }

        /// <summary>
        /// Collects every <see cref="MachineOptionAttribute"/> that applies to a machine type: the
        /// ones on the class and its base classes, then the ones on each interface it implements.
        /// </summary>
        /// <param name="machineType">
        /// The machine class to inspect.
        /// </param>
        /// <returns>
        /// The attributes, class declarations first; empty when there are none.
        /// </returns>
        /// <remarks>
        /// The class and its base classes are walked from the most derived up, and the FIRST
        /// declaration of a name wins: a variant can narrow or re-describe an option its base
        /// class declares (the Macintosh 128K offers <c>floppy=chip</c> only, where the base class
        /// offers <c>chip|patched-rom</c>). Interfaces are walked after the classes, since
        /// <c>Type.GetCustomAttributes</c> never walks them; when a class and an interface declare
        /// the same name, the class declaration wins and the interface one is dropped, so a machine
        /// can still give a capability option its own default or description.
        /// </remarks>
        public static IReadOnlyList<MachineOptionAttribute> GetOptionAttributes(Type machineType)
        {
            List<MachineOptionAttribute> result = new List<MachineOptionAttribute>();
            if (machineType == null) return result;

            for (Type? type = machineType; type != null; type = type.BaseType)
            {
                object[] own = type.GetCustomAttributes(typeof(MachineOptionAttribute), inherit: false);
                for (int i = 0; i < own.Length; i++)
                {
                    MachineOptionAttribute opt = (MachineOptionAttribute)own[i];
                    if (!ContainsName(result, opt.Name))
                    {
                        result.Add(opt);
                    }
                }
            }

            Type[] interfaces = machineType.GetInterfaces();
            for (int i = 0; i < interfaces.Length; i++)
            {
                object[] declared = interfaces[i].GetCustomAttributes(typeof(MachineOptionAttribute), inherit: false);
                for (int j = 0; j < declared.Length; j++)
                {
                    MachineOptionAttribute opt = (MachineOptionAttribute)declared[j];
                    if (!ContainsName(result, opt.Name))
                    {
                        result.Add(opt);
                    }
                }
            }

            // Only now: until here the entry kept the base class's declaration of the name out.
            for (int i = result.Count - 1; i >= 0; i--)
            {
                if (result[i].NotOnThisModel) result.RemoveAt(i);
            }
            return result;
        }

        /// <summary>
        /// Finds the saved names that are no option of a machine, as when an option has gone since
        /// the setup was saved.
        /// </summary>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <param name="values">
        /// The saved values by option name.
        /// </param>
        /// <returns>
        /// The names; empty when the machine has them all.
        /// </returns>
        public static IReadOnlyList<string> UnknownNames(Type machineType, IReadOnlyDictionary<string, string> values)
        {
            List<string> unknown = new List<string>();
            IReadOnlyList<MachineOptionAttribute> options = GetOptionAttributes(machineType);
            using IEnumerator<KeyValuePair<string, string>> saved = values.GetEnumerator();
            while (saved.MoveNext())
            {
                if (!ContainsName(options, saved.Current.Key)) unknown.Add(saved.Current.Key);
            }
            return unknown;
        }

        /// <summary>
        /// Reflects every <see cref="MachineOptionAttribute"/> on
        /// <paramref name="machineType"/> and returns them as resolved
        /// descriptors (with <see cref="MachineOptionKind.Auto"/> turned into a
        /// concrete kind and the pipe-list split).
        /// </summary>
        /// <param name="machineType">The machine class to inspect.</param>
        /// <returns>The resolved descriptors, in declaration order; empty when none are declared.</returns>
        public static IReadOnlyList<MachineOptionDescriptor> GetOptions(Type machineType)
        {
            List<MachineOptionDescriptor> result = new List<MachineOptionDescriptor>();
            if (machineType == null) return result;

            IReadOnlyList<MachineOptionAttribute> attrs = GetOptionAttributes(machineType);
            for (int i = 0; i < attrs.Count; i++)
            {
                MachineOptionAttribute opt = attrs[i];

                string[] split = SplitValues(opt.Values);
                MachineOptionKind kind = ResolveKind(opt, split);

                // A DynamicValues key folds the host's live values (e.g. real network
                // adapters) into the option's choices AS SUGGESTIONS: an editable dropdown
                // with lenient validation (the list can change between show and apply).
                bool suggestions = false;
                if (!string.IsNullOrEmpty(opt.DynamicValues))
                {
                    string[] dynamic = ResolveDynamic(opt.DynamicValues, split);
                    if (dynamic.Length > 0)
                    {
                        split = dynamic;
                    }
                    suggestions = true;
                    // Suggestions are free-form, so use Text validation (not strict Enum)
                    // unless the option explicitly asked for a typed control.
                    if (opt.Kind == MachineOptionKind.Auto)
                    {
                        kind = MachineOptionKind.Text;
                    }
                }

                // A RomVariants slot: the choices are the versions of that ROM on disk now (the
                // usual file plus every other version found), named in plain words. The list can
                // change before it is used, so the value is checked by the machine, not here: Text
                // validation, shown as a plain dropdown (ValuesAreSuggestions).
                if (!string.IsNullOrEmpty(opt.RomVariants))
                {
                    IReadOnlyList<RomVariantChoice> present = RomVariantCatalogue.FindPresent(machineType, opt.RomVariants);
                    string[] ids = new string[present.Count];
                    string[] labels = new string[present.Count];
                    string[] texts = new string[present.Count];
                    for (int p = 0; p < present.Count; p++)
                    {
                        ids[p] = present[p].Id;
                        labels[p] = present[p].Label;
                        texts[p] = present[p].Description;
                    }
                    result.Add(new MachineOptionDescriptor(
                        opt.Name ?? "",
                        opt.Description ?? "",
                        string.IsNullOrEmpty(opt.Default) ? RomVariantCatalogue.DefaultChoice : opt.Default,
                        ids,
                        false,
                        opt.Kind == MachineOptionKind.Auto ? MachineOptionKind.Text : opt.Kind,
                        opt.Min,
                        opt.Max,
                        opt.RequiresReset,
                        true,
                        texts,
                        labels,
                        null,
                        opt.Tab));
                    continue;
                }

                result.Add(new MachineOptionDescriptor(
                    opt.Name ?? "",
                    opt.Description ?? "",
                    opt.Default ?? "",
                    split,
                    opt.Repeatable,
                    kind,
                    opt.Min,
                    opt.Max,
                    opt.RequiresReset,
                    suggestions,
                    MatchValueDescriptions(opt.ValueDescriptions, split),
                    MatchValueDescriptions(opt.ValueLabels, split),
                    MatchValueParameters(opt.ValueParameters, split),
                    opt.Tab)
                {
                    ValueCheck = CreateValueCheck(opt),
                });
            }
            return result;
        }

        /// <summary>
        /// Lines up the <c>value=text</c> pairs of <see cref="MachineOptionAttribute.ValueDescriptions"/>
        /// with the option's values.
        /// </summary>
        /// <param name="pairs">
        /// The pipe-separated <c>value=text</c> pairs; may be empty.
        /// </param>
        /// <param name="values">
        /// The option's values, already split.
        /// </param>
        /// <returns>
        /// One description per entry of <paramref name="values"/>, empty where none was given.
        /// </returns>
        private static string[] MatchValueDescriptions(string? pairs, string[] values)
        {
            string[] result = new string[values.Length];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = "";
            }
            if (string.IsNullOrEmpty(pairs)) return result;

            string[] raw = pairs.Split('|');
            for (int p = 0; p < raw.Length; p++)
            {
                string pair = raw[p];
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;

                string value = pair.Substring(0, eq).Trim();
                string text = pair.Substring(eq + 1).Trim();
                for (int v = 0; v < values.Length; v++)
                {
                    if (string.Equals(values[v], value, StringComparison.OrdinalIgnoreCase))
                    {
                        result[v] = text;
                        break;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Lines up the <c>value=parameters</c> pairs of <see cref="MachineOptionAttribute.ValueParameters"/>
        /// with the option's values.
        /// </summary>
        /// <param name="pairs">
        /// The pipe-separated <c>value=parameters</c> pairs; may be empty.
        /// </param>
        /// <param name="values">
        /// The option's values, already split.
        /// </param>
        /// <returns>
        /// The parameters of each entry of <paramref name="values"/>, empty where none were given.
        /// </returns>
        /// <exception cref="FormatException">A parameter is not declared as <see cref="MachineOptionParameter"/> describes.</exception>
        private static IReadOnlyList<MachineOptionParameter>[] MatchValueParameters(string? pairs, string[] values)
        {
            IReadOnlyList<MachineOptionParameter>[] result = new IReadOnlyList<MachineOptionParameter>[values.Length];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = Array.Empty<MachineOptionParameter>();
            }
            if (string.IsNullOrEmpty(pairs)) return result;

            string[] raw = pairs.Split('|');
            for (int p = 0; p < raw.Length; p++)
            {
                string pair = raw[p];
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;

                string value = pair.Substring(0, eq).Trim();
                for (int v = 0; v < values.Length; v++)
                {
                    if (string.Equals(values[v], value, StringComparison.OrdinalIgnoreCase))
                    {
                        result[v] = MachineOptionParameter.ParseList(pair.Substring(eq + 1));
                        break;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Validates the chosen <paramref name="values"/> (keyed by option name)
        /// against the options declared on <paramref name="machineType"/> and
        /// builds the canonical <c>--name=value</c> argument array for
        /// <c>ConfigureFromArgs</c>.
        /// </summary>
        /// <remarks>
        /// Empty / whitespace chosen values are skipped (the machine keeps its own
        /// default). Unknown option names and illegal values are collected in
        /// <paramref name="errors"/>; the offending value is omitted from the
        /// returned array so a partially-valid set still applies the valid part.
        /// </remarks>
        /// <param name="machineType">The machine class whose options gate validation.</param>
        /// <param name="values">The chosen name→value map. A repeatable option carries its values newline-joined.</param>
        /// <param name="errors">Receives one human-readable message per rejected name/value.</param>
        /// <returns>The validated argument tokens, ready to hand to <c>ConfigureFromArgs</c>.</returns>
        public static string[] BuildArgs(
            Type machineType,
            IReadOnlyDictionary<string, string> values,
            out IReadOnlyList<string> errors)
        {
            List<string> args = new List<string>();
            List<string> errorList = new List<string>();
            errors = errorList;

            if (machineType == null || values == null) return args.ToArray();

            IReadOnlyList<MachineOptionDescriptor> options = GetOptions(machineType);

            // Walk the DECLARED options (indexable — no foreach) and pull each
            // chosen value out of the map. The UI builds its map from these same
            // descriptors, so a key with no matching option cannot occur in
            // practice; iterating the declarations is both rule-compliant and the
            // natural validation order.
            for (int o = 0; o < options.Count; o++)
            {
                MachineOptionDescriptor desc = options[o];

                string? raw;
                if (!values.TryGetValue(desc.Name, out raw)) continue; // not set = keep machine default
                if (raw == null) continue;

                if (desc.Repeatable)
                {
                    string[] parts = raw.Split(RepeatableSeparator);
                    int added = 0;
                    for (int p = 0; p < parts.Length; p++)
                    {
                        string one = parts[p].Trim();
                        if (one.Length == 0) continue;
                        added++;
                        if (ValidateValue(desc, one, errorList))
                        {
                            args.Add("--" + desc.Name + "=" + one);
                        }
                    }
                    if (added == 0 && desc.Kind == MachineOptionKind.PhoneBook)
                    {
                        // An empty phone book is a setting of its own: "--NAME=" with nothing
                        // after it tells the machine the book is now empty, so removing the last
                        // entry in the settings window takes effect without a restart.
                        args.Add("--" + desc.Name + "=");
                    }
                }
                else
                {
                    string one = raw.Trim();
                    if (one.Length == 0) continue; // empty = keep machine default
                    if (ValidateValue(desc, one, errorList))
                    {
                        args.Add("--" + desc.Name + "=" + one);
                    }
                }
            }

            return args.ToArray();
        }

        /// <summary>
        /// Reads the declared options out of an argument list, the other way round from
        /// <see cref="BuildArgs"/>: what a configuration window shows for a machine that was
        /// started with switches on the command line.
        /// </summary>
        /// <param name="machineType">The machine class whose options are looked for.</param>
        /// <param name="args">The arguments; tokens that are not an option of the machine are left out.</param>
        /// <returns>
        /// The option values by name. A later argument wins over an earlier one; the values of a
        /// repeatable option are joined with <see cref="RepeatableSeparator"/>.
        /// </returns>
        public static Dictionary<string, string> ReadArgs(Type machineType, string[]? args)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (machineType == null || args == null || args.Length == 0) return values;

            IReadOnlyList<MachineOptionDescriptor> options = GetOptions(machineType);
            for (int o = 0; o < options.Count; o++)
            {
                MachineOptionDescriptor option = options[o];
                string prefix = "--" + option.Name + "=";
                for (int a = 0; a < args.Length; a++)
                {
                    if (args[a] == null || !args[a].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    string value = args[a].Substring(prefix.Length).Trim();
                    values[option.Name] = option.Repeatable && values.TryGetValue(option.Name, out string? before)
                        ? before + RepeatableSeparator + value
                        : value;
                }
            }
            return values;
        }

        // ── Private methods ──

        /// <summary>Splits a pipe-separated value list into a trimmed, non-empty array.</summary>
        private static string[] SplitValues(string? values)
        {
            if (string.IsNullOrEmpty(values)) return Array.Empty<string>();

            string[] raw = values.Split('|');
            List<string> cleaned = new List<string>(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                string v = raw[i].Trim();
                if (v.Length > 0) cleaned.Add(v);
            }
            return cleaned.ToArray();
        }

        /// <summary>
        /// Resolves a dynamic value source to its current values, prepended with any static
        /// <paramref name="staticValues"/> (deduplicated, case-insensitive). Best-effort —
        /// an unregistered / failing provider yields just the static values.
        /// </summary>
        private static string[] ResolveDynamic(string dynamicKey, string[] staticValues)
        {
            IReadOnlyList<string> live = MachineOptionValueProviders.GetValues(dynamicKey);

            List<string> merged = new List<string>(staticValues.Length + live.Count);
            for (int i = 0; i < staticValues.Length; i++)
            {
                AddUnique(merged, staticValues[i]);
            }
            for (int i = 0; i < live.Count; i++)
            {
                AddUnique(merged, live[i]);
            }
            return merged.ToArray();
        }

        /// <summary>Appends a trimmed, non-empty value to the list if not already present (case-insensitive).</summary>
        private static void AddUnique(List<string> list, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            string v = value.Trim();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], v, StringComparison.OrdinalIgnoreCase)) return;
            }
            list.Add(v);
        }

        /// <summary>
        /// Whether an option of this name is already in the list (case-insensitive, as option
        /// names are matched everywhere else).
        /// </summary>
        /// <param name="list">
        /// The options collected so far.
        /// </param>
        /// <param name="name">
        /// The option name to look for.
        /// </param>
        /// <returns>
        /// <c>true</c> when the name is already there.
        /// </returns>
        private static bool ContainsName(IReadOnlyList<MachineOptionAttribute> list, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>Turns a <see cref="MachineOptionKind.Auto"/> hint into a concrete kind from the other fields.</summary>
        private static MachineOptionKind ResolveKind(MachineOptionAttribute opt, string[] splitValues)
        {
            if (opt.Kind != MachineOptionKind.Auto) return opt.Kind;
            if (!string.IsNullOrEmpty(opt.ValueParameters) && splitValues.Length > 0) return MachineOptionKind.Choice;

            // Auto inference: a value set => a dropdown; otherwise free text.
            // (Repeatable is orthogonal and handled by the descriptor flag.)
            if (splitValues.Length > 0) return MachineOptionKind.Enum;
            return MachineOptionKind.Text;
        }

        /// <summary>
        /// Validates a single concrete value against a descriptor. Adds a message to
        /// <paramref name="errorList"/> and returns <c>false</c> on rejection.
        /// </summary>
        private static bool ValidateValue(MachineOptionDescriptor desc, string value, List<string> errorList)
        {
            switch (desc.Kind)
            {
                case MachineOptionKind.Enum:
                case MachineOptionKind.Bool:
                    if (desc.Values.Count == 0) return true; // nothing declared to check against
                    for (int i = 0; i < desc.Values.Count; i++)
                    {
                        if (string.Equals(desc.Values[i], value, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    errorList.Add("Option '" + desc.Name + "': '" + value + "' is not one of " + JoinValues(desc.Values) + ".");
                    return false;

                case MachineOptionKind.Int:
                    long parsed;
                    if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    {
                        errorList.Add("Option '" + desc.Name + "': '" + value + "' is not a whole number.");
                        return false;
                    }
                    if (parsed < desc.Min || parsed > desc.Max)
                    {
                        errorList.Add("Option '" + desc.Name + "': " + value + " is out of range [" + desc.Min + ".." + desc.Max + "].");
                        return false;
                    }
                    return true;

                case MachineOptionKind.Choice:
                    if (!MachineOptionChoiceText.TryDecompose(desc, value, out _, out _, out string choiceError))
                    {
                        errorList.Add(choiceError);
                        return false;
                    }
                    return true;

                case MachineOptionKind.PortForwards:
                case MachineOptionKind.PhoneBook:
                    // The rule reader is the NAT's, which this package cannot reference: the
                    // option names its check (MachineOptionAttribute.ValueCheck). Without one the
                    // value is refused, never let through unchecked.
                    if (desc.ValueCheck == null)
                    {
                        errorList.Add("Option '" + desc.Name + "': a table option (port forwards, phone book) needs a ValueCheck to read it; this option declares none.");
                        return false;
                    }
                    if (!desc.ValueCheck.Check(value, out string ruleError))
                    {
                        errorList.Add("Option '" + desc.Name + "': " + ruleError);
                        return false;
                    }
                    return true;

                default:
                    // Text / File / Auto-resolved-to-Text: free-form, anything goes,
                    // unless the option names a check of its own.
                    if (desc.ValueCheck != null && !desc.ValueCheck.Check(value, out string textError))
                    {
                        errorList.Add("Option '" + desc.Name + "': " + textError);
                        return false;
                    }
                    return true;
            }
        }

        /// <summary>
        /// Makes the check an option names in <see cref="MachineOptionAttribute.ValueCheck"/>, or
        /// gives null when it names none.
        /// </summary>
        /// <exception cref="InvalidOperationException">The named type is not an <see cref="IMachineOptionValueCheck"/> with a public constructor taking nothing.</exception>
        private static IMachineOptionValueCheck? CreateValueCheck(MachineOptionAttribute opt)
        {
            if (opt.ValueCheck == null)
            {
                return null;
            }
            if (!typeof(IMachineOptionValueCheck).IsAssignableFrom(opt.ValueCheck) || opt.ValueCheck.GetConstructor(Type.EmptyTypes) == null)
            {
                throw new InvalidOperationException("Option '" + opt.Name + "': ValueCheck " + opt.ValueCheck.FullName
                    + " must implement IMachineOptionValueCheck and have a public constructor taking nothing.");
            }
            return (IMachineOptionValueCheck)Activator.CreateInstance(opt.ValueCheck)!;
        }

        /// <summary>Joins a value set as <c>a|b|c</c> for an error message.</summary>
        private static string JoinValues(IReadOnlyList<string> values)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append('|');
                sb.Append(values[i]);
            }
            return sb.ToString();
        }
    }
}
