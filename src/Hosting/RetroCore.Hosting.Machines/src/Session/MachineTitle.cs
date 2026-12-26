//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Hosting.Machines.Session
{
    /// <summary>
    /// The text a host window shows about the machine it runs: the machine's name and the keys
    /// that do something special on that machine.
    /// </summary>
    /// <remarks>
    /// Shared by retrocore-cli and the RetroCore window app, so both say the same thing. Nothing
    /// about a particular machine is written in a host: the name and the key hints come from the
    /// machine's own metadata (<see cref="MachineAttribute"/>), and the hints from the running
    /// machine when it gives them (<see cref="IMachineKeyHints"/>). Before 2026-12-10 the
    /// retrocore-cli title said "F11+A = abort (Sun L1-A)" for every machine.
    /// </remarks>
    public static class MachineTitle
    {
        private const string PartSeparator = " — ";
        private const string HintSeparator = " · ";

        /// <summary>
        /// The key hints of a machine: the running machine's own list when it has one, otherwise
        /// the list in its metadata.
        /// </summary>
        /// <param name="machine">The running machine, or <see langword="null"/> when there is none.</param>
        /// <returns>The hints, most important first; empty when there are none.</returns>
        public static IReadOnlyList<string> KeyHintsOf(object? machine)
        {
            if (machine == null) return Array.Empty<string>();
            if (machine is IMachineKeyHints live) return live.KeyHints ?? Array.Empty<string>();
            MachineAttribute? meta = (MachineAttribute?)Attribute.GetCustomAttribute(machine.GetType(), typeof(MachineAttribute));
            return meta?.KeyHints ?? Array.Empty<string>();
        }

        /// <summary>
        /// The name of a machine as its metadata gives it: the display name, or the window title
        /// when it has no display name.
        /// </summary>
        /// <param name="machine">The running machine, or <see langword="null"/> when there is none.</param>
        /// <returns>The name, or <see langword="null"/> when there is no machine or it has no name.</returns>
        public static string? NameOf(object? machine)
        {
            if (machine == null) return null;
            MachineAttribute? meta = (MachineAttribute?)Attribute.GetCustomAttribute(machine.GetType(), typeof(MachineAttribute));
            if (meta == null) return null;
            if (!string.IsNullOrWhiteSpace(meta.DisplayName)) return meta.DisplayName;
            if (!string.IsNullOrWhiteSpace(meta.WindowTitle)) return meta.WindowTitle;
            return null;
        }

        /// <summary>
        /// Builds a window title: the program's name, the machine's name, then the keys.
        /// </summary>
        /// <remarks>
        /// A title bar is short, so only the machine's first key hint goes into it;
        /// <see cref="KeyHintsOf"/> gives them all.
        /// </remarks>
        /// <param name="program">The program's name, for example <c>RetroCore (retrocore-cli)</c>.</param>
        /// <param name="hostKeys">
        /// The keys the window takes for itself, for example <c>F12 toggles CLI</c>; empty when
        /// the host has none to mention.
        /// </param>
        /// <param name="machine">The running machine, or <see langword="null"/> when there is none.</param>
        /// <returns>
        /// For example <c>RetroCore (retrocore-cli) — Sun-3 — F12 toggles CLI · F11+A = abort (Sun L1-A)</c>,
        /// and <c>RetroCore (retrocore-cli) — F12 toggles CLI</c> with no machine.
        /// </returns>
        public static string Build(string program, string? hostKeys, object? machine)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            StringBuilder title = new StringBuilder(program);

            string? name = NameOf(machine);
            if (name != null) title.Append(PartSeparator).Append(name);

            IReadOnlyList<string> hints = KeyHintsOf(machine);
            string? firstHint = hints.Count > 0 && !string.IsNullOrWhiteSpace(hints[0]) ? hints[0] : null;
            bool hasHostKeys = !string.IsNullOrWhiteSpace(hostKeys);
            if (hasHostKeys || firstHint != null)
            {
                title.Append(PartSeparator);
                if (hasHostKeys) title.Append(hostKeys);
                if (hasHostKeys && firstHint != null) title.Append(HintSeparator);
                if (firstHint != null) title.Append(firstHint);
            }

            return title.ToString();
        }

        /// <summary>
        /// Whether a machine needs a key that the host window would otherwise keep for itself
        /// (<see cref="MachineAttribute.ClaimedHostKeys"/>). When it does, the host passes the key
        /// to the machine and does not act on it.
        /// </summary>
        /// <param name="machine">The running machine, or <see langword="null"/> when there is none.</param>
        /// <param name="key">The key the host is about to take.</param>
        /// <returns><see langword="true"/> when the key belongs to the machine.</returns>
        public static bool ClaimsHostKey(object? machine, RetroCore.Abstractions.Input.HostKey key)
        {
            if (machine == null) return false;
            MachineAttribute? meta = (MachineAttribute?)Attribute.GetCustomAttribute(machine.GetType(), typeof(MachineAttribute));
            if (meta == null || meta.ClaimedHostKeys == null) return false;
            for (int i = 0; i < meta.ClaimedHostKeys.Length; i++)
            {
                if (meta.ClaimedHostKeys[i] == key) return true;
            }
            return false;
        }

        /// <summary>
        /// One line that lists every key hint of a machine, for a host's message area.
        /// </summary>
        /// <param name="machine">The running machine, or <see langword="null"/> when there is none.</param>
        /// <returns>
        /// For example <c>Keys on Sun-3: F11+A = abort (Sun L1-A)</c>, or <see langword="null"/>
        /// when the machine has no key hints.
        /// </returns>
        public static string? KeyHintLine(object? machine)
        {
            IReadOnlyList<string> hints = KeyHintsOf(machine);
            if (hints.Count == 0) return null;
            StringBuilder line = new StringBuilder("Keys on ");
            line.Append(NameOf(machine) ?? "this machine").Append(": ");
            for (int i = 0; i < hints.Count; i++)
            {
                if (i > 0) line.Append(HintSeparator);
                line.Append(hints[i]);
            }
            return line.ToString();
        }
    }
}
