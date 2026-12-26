//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Builds a machine's "About this machine" page.
    /// </summary>
    /// <remarks>
    /// <para><b>Half written, half generated, and deliberately so</b></para>
    /// The prose — history, keyboard quirks, gotchas — is a markdown document embedded in the
    /// machine's own package, because nothing can derive it. Everything else is GENERATED from
    /// what the machine already declares: its options, its media folders and its key map. Writing
    /// those by hand as well would only create two versions of the same fact, and the one in the
    /// document would be the one that went stale.
    ///
    /// <para>The output is plain text rather than rendered markdown. A help page has to read
    /// correctly in a window, in the console and in a log, and plain text is the only form that
    /// does all three without a renderer.</para>
    /// </remarks>
    public static class MachineAboutPage
    {
        /// <summary>
        /// Builds the page for a machine.
        /// </summary>
        /// <param name="machine">
        /// The machine to describe.
        /// </param>
        /// <returns>
        /// The finished page.
        /// </returns>
        public static string Build(MachineBase machine)
        {
            if (machine == null)
            {
                return string.Empty;
            }

            Type type = machine.GetType();
            StringBuilder page = new StringBuilder();

            AppendHeader(page, type);
            AppendProse(page, type);
            AppendKeyboard(page, machine);
            AppendOptions(page, type);
            AppendMedia(page, type);

            return page.ToString();
        }

        /// <summary>
        /// Writes the machine's name and one-line description.
        /// </summary>
        /// <param name="page">Page being built.</param>
        /// <param name="type">The machine type.</param>
        private static void AppendHeader(StringBuilder page, Type type)
        {
            MachineAttribute? meta = type.GetCustomAttribute<MachineAttribute>(inherit: true);
            if (meta == null)
            {
                page.Append(type.Name).Append(Environment.NewLine);
                return;
            }

            string title = string.IsNullOrWhiteSpace(meta.DisplayName) ? type.Name : meta.DisplayName;
            page.Append(title).Append(Environment.NewLine);

            if (!string.IsNullOrWhiteSpace(meta.Vendor))
            {
                page.Append(meta.Vendor);
                if (!string.IsNullOrWhiteSpace(meta.Family))
                {
                    page.Append("   ").Append(meta.Family);
                }

                page.Append(Environment.NewLine);
            }

            if (!string.IsNullOrWhiteSpace(meta.Description))
            {
                page.Append(Environment.NewLine).Append(meta.Description).Append(Environment.NewLine);
            }
        }

        /// <summary>
        /// Writes the machine's own embedded prose, when it ships any.
        /// </summary>
        /// <param name="page">Page being built.</param>
        /// <param name="type">The machine type.</param>
        private static void AppendProse(StringBuilder page, Type type)
        {
            string? prose = MachineHelpText.TryRead(type);
            if (prose == null)
            {
                return;
            }

            page.Append(Environment.NewLine).Append(prose.TrimEnd()).Append(Environment.NewLine);
        }

        /// <summary>
        /// Writes the machine's special keys, taken from its own keyboard layout.
        /// </summary>
        /// <param name="page">Page being built.</param>
        /// <param name="machine">The machine.</param>
        /// <remarks>
        /// Only the keys a person would not guess: everything that carries a LABEL rather than a
        /// character, which is where a machine's own vocabulary lives — RUN/STOP, C=, the soft
        /// keys. Listing the letters and digits as well would bury those in noise.
        /// </remarks>
        private static void AppendKeyboard(StringBuilder page, MachineBase machine)
        {
            IVirtualKeyboardMachine? keyboardMachine = machine as IVirtualKeyboardMachine;
            if (keyboardMachine == null)
            {
                return;
            }

            KeyboardLayout? layout;
            try
            {
                layout = keyboardMachine.GetKeyboardLayout();
            }
            catch
            {
                return;
            }

            if (layout == null || layout.Sections == null)
            {
                return;
            }

            StringBuilder keys = new StringBuilder();
            int listed = 0;

            for (int s = 0; s < layout.Sections.Count; s++)
            {
                KeyboardSection section = layout.Sections[s];
                if (section?.Keys == null) continue;

                for (int k = 0; k < section.Keys.Count; k++)
                {
                    KeyDefinition key = section.Keys[k];
                    if (key == null || key.Legends == null || key.Legends.Count == 0) continue;

                    string label = key.Legends[0].Text ?? string.Empty;

                    // A single character is its own explanation; a word is a named key - RUN/STOP,
                    // C=, RESTORE - and those are the ones worth writing down.
                    if (label.Length < 2) continue;

                    HostKey host = HostKey.None;
                    if (key.Outputs != null)
                    {
                        for (int o = 0; o < key.Outputs.Count; o++)
                        {
                            if (key.Outputs[o] == null) continue;
                            if (key.Outputs[o].Key == HostKey.None) continue;
                            host = key.Outputs[o].Key;
                            break;
                        }
                    }

                    if (host == HostKey.None) continue;

                    keys.Append("  ").Append(label.PadRight(12))
                        .Append(host.ToString()).Append(Environment.NewLine);
                    listed++;
                }
            }

            if (listed == 0)
            {
                return;
            }

            page.Append(Environment.NewLine)
                .Append("Named keys on this machine, and the host key each one is on")
                .Append(Environment.NewLine).Append(keys.ToString());
        }

        /// <summary>
        /// Writes the machine's runtime options, taken from its own declarations.
        /// </summary>
        /// <param name="page">Page being built.</param>
        /// <param name="type">The machine type.</param>
        private static void AppendOptions(StringBuilder page, Type type)
        {
            // Through the parser, so the options a machine gets from an interface it implements
            // are listed as well as the ones on its own class.
            IReadOnlyList<MachineOptionAttribute> attrs = MachineOptionParser.GetOptionAttributes(type);
            if (attrs.Count == 0)
            {
                return;
            }

            page.Append(Environment.NewLine).Append("Options").Append(Environment.NewLine);

            for (int i = 0; i < attrs.Count; i++)
            {
                MachineOptionAttribute option = attrs[i];
                page.Append("  ").Append(option.Name);

                if (!string.IsNullOrWhiteSpace(option.Values))
                {
                    page.Append(" = ").Append(option.Values);
                }

                if (!string.IsNullOrWhiteSpace(option.Default))
                {
                    page.Append("   (default ").Append(option.Default).Append(')');
                }

                page.Append(Environment.NewLine);

                if (!string.IsNullOrWhiteSpace(option.Description))
                {
                    page.Append("      ").Append(option.Description).Append(Environment.NewLine);
                }
            }
        }

        /// <summary>
        /// Writes where the machine expects its files, taken from its own declarations.
        /// </summary>
        /// <param name="page">Page being built.</param>
        /// <param name="type">The machine type.</param>
        private static void AppendMedia(StringBuilder page, Type type)
        {
            MediaDirectoryAttribute[] attrs = MediaDirectoryAttribute.ForMachine(type);
            if (attrs.Length == 0)
            {
                return;
            }

            page.Append(Environment.NewLine).Append("Where this machine keeps its files")
                .Append(Environment.NewLine);

            for (int i = 0; i < attrs.Length; i++)
            {
                MediaDirectoryAttribute media = attrs[i];
                page.Append("  ").Append((media.SubPath ?? string.Empty).PadRight(14));

                if (!string.IsNullOrWhiteSpace(media.Description))
                {
                    page.Append(media.Description);
                }

                page.Append(Environment.NewLine);
            }
        }
    }
}
