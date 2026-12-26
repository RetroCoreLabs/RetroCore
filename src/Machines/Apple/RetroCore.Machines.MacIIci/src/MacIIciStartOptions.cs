//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.CommandLine;

namespace RetroCore.Machines.MacIIci
{
    /// <summary>
    /// The Mac IIci's start options (<c>--mac-model</c>, <c>--mac-monitor</c>,
    /// <c>--force-diagnostic</c>): a small table a program adds to its own (RetroCore's
    /// <c>StartOptions.Parse(args, MacIIciStartOptions.Options)</c>), so both RetroCore programs,
    /// the window app and retrocore-cli, read, check and apply them the same way. Moved here from
    /// retrocore-cli's Program.cs on 2026-12-04 so the window app takes them too.
    /// </summary>
    public static class MacIIciStartOptions
    {
        /// <summary>The model option's name.</summary>
        public const string ModelOption = "--mac-model";

        /// <summary>The monitor option's name.</summary>
        public const string MonitorOption = "--mac-monitor";

        /// <summary>The diagnostic option's name.</summary>
        public const string DiagnosticOption = "--force-diagnostic";

        /// <summary>The option every Mac option needs.</summary>
        private const string MachineOption = "--machine";

        /// <summary>How the message names what the Mac options need.</summary>
        private const string NeedsMac = "--machine macIIci";

        /// <summary>
        /// The Mac IIci's start options, declared once: the reader checks the values before
        /// anything starts, and the help text lists them.
        /// </summary>
        public static readonly OptionSpec[] Options =
        {
            new OptionSpec
            {
                Name = DiagnosticOption, Kind = OptionKind.Flag,
                Requires = MachineOption, RequiresText = NeedsMac,
                Help = "Mac IIci only: start the ROM's serial diagnostic Test Manager instead of booting.",
            },
            new OptionSpec
            {
                Name = ModelOption, Kind = OptionKind.Text, ValueHint = "<id>",
                ValueWhat = "a Mac model name such as MacIIfx or a hex byte such as 0xC7",
                Check = CheckModel,
                Requires = MachineOption, RequiresText = NeedsMac,
                Help = "Mac IIci only: the CPU model ID to present on VIA1 Port A, a name (MacIIci, MacIIfx, MacIIcx, ...) or a hex byte (0xC7).",
            },
            new OptionSpec
            {
                Name = MonitorOption, Kind = OptionKind.Text, ValueHint = "<id>",
                ValueWhat = "a monitor name such as Rgb13 or a sense byte such as 6",
                Check = CheckMonitor,
                Requires = MachineOption, RequiresText = NeedsMac,
                Help = "Mac IIci only: the monitor to present, a name (Rgb13, Rgb12, Portrait15Mono) or a sense byte (6). The machine's own --monitor= switch does the same.",
            },
        };

        /// <summary>
        /// Gets a value indicating whether the command line holds any Mac IIci option.
        /// </summary>
        /// <param name="options">What the reader found.</param>
        /// <returns>True when it does.</returns>
        public static bool AnyGiven(OptionResult options)
        {
            return options.Has(ModelOption) || options.Has(MonitorOption) || options.Has(DiagnosticOption);
        }

        /// <summary>
        /// Applies the options to a Mac IIci that is made but has not run yet. The values were
        /// checked when they were read.
        /// </summary>
        /// <param name="mac">The machine.</param>
        /// <param name="options">What the reader found.</param>
        /// <returns>What was done, one line each, for the program's output.</returns>
        public static List<string> Apply(MacIIciMachine mac, OptionResult options)
        {
            if (mac == null) throw new ArgumentNullException(nameof(mac));
            if (options == null) throw new ArgumentNullException(nameof(options));
            List<string> notes = new List<string>(3);
            string? model = options.Value(ModelOption);
            if (model != null && TryModel(model, out MacModelId named, out byte strap))
            {
                if (Enum.IsDefined(typeof(MacModelId), named) && string.Equals(named.ToString(), model.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    // --mac-model=<MacModelId name>: present a different CPU model ID on VIA1 Port A before boot.
                    mac.SetModel(named);
                    notes.Add("--mac-model: VIA1 Port A strap set to " + named + " (0x" + ((byte)named).ToString("X2", CultureInfo.InvariantCulture) + ").");
                }
                else
                {
                    mac.SetVia1PortAStrap(strap);
                    notes.Add("--mac-model: VIA1 Port A strap set to raw 0x" + strap.ToString("X2", CultureInfo.InvariantCulture) + ".");
                }
            }
            string? monitor = options.Value(MonitorOption);
            if (monitor != null && TryMonitor(monitor, out MacMonitorType type))
            {
                // --mac-monitor=<MacMonitorType name | sense byte>: select the built-in display before boot.
                mac.SetMonitorType(type);
                notes.Add("--mac-monitor: monitor set to " + type + " (sense 0x" + ((byte)type).ToString("X2", CultureInfo.InvariantCulture) + ").");
            }
            if (options.Has(DiagnosticOption))
            {
                // Grounding VIA1 PA0 before the CPU runs makes the ROM enter its serial diagnostic Test Manager.
                mac.ForceDiagnostic(true);
                notes.Add("--force-diagnostic: VIA1 PA0 grounded; the Mac IIci will enter the serial diagnostic Test Manager.");
            }
            return notes;
        }

        /// <summary>Checks a <c>--mac-model</c> value.</summary>
        private static string? CheckModel(string value)
        {
            return TryModel(value, out _, out _) ? null : "'" + value + "' is not a Mac model name (MacIIci, MacIIfx, MacIIcx, ...) or a hex byte such as 0xC7.";
        }

        /// <summary>Checks a <c>--mac-monitor</c> value.</summary>
        private static string? CheckMonitor(string value)
        {
            return TryMonitor(value, out _) ? null : "'" + value + "' is not a monitor name (Rgb13, Rgb12, Portrait15Mono) or a sense byte such as 6.";
        }

        /// <summary>Reads a model: a <see cref="MacModelId"/> name, else a byte ("0xNN", decimal, then hex).</summary>
        private static bool TryModel(string text, out MacModelId model, out byte strap)
        {
            strap = 0;
            string t = text.Trim();
            if (!IsNumber(t) && Enum.TryParse(t, true, out model))
            {
                strap = (byte)model;
                return true;
            }
            model = default;
            if (TryByte(t, out strap))
            {
                model = (MacModelId)strap;
                return true;
            }
            return false;
        }

        /// <summary>Reads a monitor: a <see cref="MacMonitorType"/> name, else a sense byte.</summary>
        private static bool TryMonitor(string text, out MacMonitorType monitor)
        {
            string t = text.Trim();
            if (!IsNumber(t) && Enum.TryParse(t, true, out monitor)) return true;
            if (TryByte(t, out byte sense))
            {
                monitor = (MacMonitorType)sense;
                return true;
            }
            monitor = default;
            return false;
        }

        /// <summary>True when the text starts like a number, so Enum.TryParse does not take "6" as a value.</summary>
        private static bool IsNumber(string t)
        {
            return t.Length > 0 && t[0] >= '0' && t[0] <= '9';
        }

        /// <summary>Reads a byte: "0xNN" hex, else decimal, else hex (so "D3" works too).</summary>
        private static bool TryByte(string s, out byte value)
        {
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                return byte.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
            }
            if (byte.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return true;
            return byte.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }
    }
}
