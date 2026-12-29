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
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Help
{
    /// <summary>
    /// Plain-text help renderer. Produces the fallback format used when no
    /// richer UI sink is available — piped stdout, CI logs, automation
    /// scripts, DAP output channels.
    /// </summary>
    /// <remarks>
    /// Rich UIs (Spectre, Terminal.Gui, Avalonia, Blazor) consume
    /// <see cref="HelpIndex"/> directly and render natively instead of using
    /// this renderer.
    /// </remarks>
    public sealed class HelpRenderer
    {
        /// <summary>The longest description in a list; the whole text is in the help of the command itself.</summary>
        public const int NoteWidth = 80;

        // So many commands fit on one screen, with their groups.
        private const int FewCommands = 25;

        private readonly HelpIndex _index;

        /// <summary>Construct a renderer.</summary>
        /// <param name="index">Source of command metadata.</param>
        public HelpRenderer(HelpIndex index)
        {
            _index = index ?? throw new ArgumentNullException(nameof(index));
        }

        /// <summary>
        /// Render the start page of the help: the groups, one line each. A program with few commands gets
        /// them all, since they fit on one screen.
        /// </summary>
        public string RenderOverview()
        {
            List<HelpGroup> groups = _index.Groups();
            int total = 0;
            for (int i = 0; i < groups.Count; i++) total += groups[i].Commands.Count;

            StringBuilder sb = new StringBuilder();
            if (total <= FewCommands)
            {
                sb.AppendLine("Available commands:");
                for (int i = 0; i < groups.Count; i++)
                {
                    sb.AppendLine();
                    AppendGroup(sb, i + 1, groups[i]);
                }

                return sb.ToString();
            }

            sb.Append("Available commands: ").Append(total).AppendLine(", in these groups:");
            sb.AppendLine();
            int width = 0;
            for (int i = 0; i < groups.Count; i++) width = Math.Max(width, groups[i].Title.Length);
            for (int i = 0; i < groups.Count; i++)
            {
                sb.Append(NumberOf(i + 1)).Append(groups[i].Title.PadRight(width + 2)).AppendLine(groups[i].Words);
            }

            sb.AppendLine();
            sb.AppendLine("help 2            the commands of group 2");
            sb.AppendLine("help machine      the commands that start with 'machine'");
            sb.AppendLine("help machine.run  one command");
            return sb.ToString();
        }

        /// <summary>
        /// Render the commands of one group, one line each.
        /// </summary>
        /// <param name="number">The group's number in the overview, counted from 1.</param>
        /// <returns>The list, or <see langword="null"/> when there is no such group.</returns>
        public string? RenderGroup(int number)
        {
            List<HelpGroup> groups = _index.Groups();
            if (number < 1 || number > groups.Count) return null;
            StringBuilder sb = new StringBuilder();
            AppendGroup(sb, number, groups[number - 1]);
            return sb.ToString();
        }

        /// <summary>Render detailed help for a single command descriptor.</summary>
        /// <param name="c">The descriptor to render.</param>
        public string RenderCommand(ICommandDescriptor c) => CommandText(c);

        /// <summary>Gives the detailed help for a single command.</summary>
        /// <param name="c">The command.</param>
        /// <returns>The text.</returns>
        public static string CommandText(ICommandDescriptor c)
        {
            if (c == null) throw new ArgumentNullException(nameof(c));
            StringBuilder sb = new StringBuilder();
            sb.Append("Command: ").AppendLine(c.Path);
            if (!string.IsNullOrEmpty(c.Description))
            {
                sb.AppendLine(c.Description);
            }
            if (c.Aliases.Count > 0)
            {
                sb.Append("Aliases: ");
                for (int i = 0; i < c.Aliases.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(c.Aliases[i]);
                }
                sb.AppendLine();
            }
            sb.Append("Module:  ").AppendLine(c.ModuleName);
            if (!string.IsNullOrEmpty(c.Category))
            {
                sb.Append("Category: ").AppendLine(c.Category);
            }

            sb.AppendLine();
            sb.Append("Usage: ").Append(c.Path);
            for (int i = 0; i < c.Parameters.Count; i++)
            {
                IParameterDescriptor p = c.Parameters[i];
                if (p.Required) sb.Append(" <").Append(p.Name).Append('>');
                else sb.Append(" [").Append(p.Name).Append(']');
            }
            if (c.Options.Count > 0) sb.Append(" [options]");
            sb.AppendLine();

            if (c.Parameters.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Arguments:");
                for (int i = 0; i < c.Parameters.Count; i++)
                {
                    IParameterDescriptor p = c.Parameters[i];
                    sb.Append("  ").Append(p.Name);
                    sb.Append(" (").Append(p.Type.ToString()).Append(")");
                    if (!p.Required) sb.Append(" [optional]");
                    sb.AppendLine();
                    if (!string.IsNullOrEmpty(p.Description))
                    {
                        sb.Append("      ").AppendLine(p.Description);
                    }
                }
            }

            if (c.Options.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Options:");
                for (int i = 0; i < c.Options.Count; i++)
                {
                    IOptionDescriptor o = c.Options[i];
                    sb.Append("  --").Append(o.Name);
                    for (int a = 0; a < o.Aliases.Count; a++)
                    {
                        sb.Append(", -").Append(o.Aliases[a]);
                    }
                    sb.Append(" (").Append(o.Type.ToString()).Append(")");
                    if (o.Required) sb.Append(" [required]");
                    sb.AppendLine();
                    if (!string.IsNullOrEmpty(o.Description))
                    {
                        sb.Append("      ").AppendLine(o.Description);
                    }
                }
            }

            if (!string.IsNullOrEmpty(c.DetailedHelp))
            {
                sb.AppendLine();
                sb.AppendLine(c.DetailedHelp);
            }
            return sb.ToString();
        }

        /// <summary>Render a search-result listing.</summary>
        /// <param name="query">The search query.</param>
        /// <param name="maxResults">Max hits to render.</param>
        public string RenderSearch(string query, int maxResults = 25)
        {
            List<HelpIndex.SearchHit> hits = _index.Search(query, maxResults);
            StringBuilder sb = new StringBuilder();
            if (hits.Count == 0)
            {
                sb.Append("No commands matched '").Append(query).Append("'.");
                return sb.ToString();
            }
            sb.Append("Results for '").Append(query).Append("':");
            sb.AppendLine();
            int width = 0;
            for (int i = 0; i < hits.Count; i++)
            {
                int len = hits[i].Descriptor.Path.Length;
                if (len > width) width = len;
            }
            for (int i = 0; i < hits.Count; i++)
            {
                ICommandDescriptor c = hits[i].Descriptor;
                sb.Append("  ").Append(c.Path.PadRight(width + 2)).AppendLine(HelpText.Short(c.Description, NoteWidth));
            }
            return sb.ToString();
        }

        private static string NumberOf(int number) => number.ToString(CultureInfo.InvariantCulture).PadLeft(4) + "  ";

        private static void AppendGroup(StringBuilder sb, int number, HelpGroup group)
        {
            sb.Append(NumberOf(number)).Append(group.Title).Append(" (").Append(group.Commands.Count).AppendLine(")");
            int width = MaxPathWidth(group.Commands);
            for (int i = 0; i < group.Commands.Count; i++)
            {
                ICommandDescriptor c = group.Commands[i];
                sb.Append("      ").Append(c.Path.PadRight(width + 2)).AppendLine(HelpText.Short(c.Description, NoteWidth));
            }
        }

        private static int MaxPathWidth(IReadOnlyList<ICommandDescriptor> list)
        {
            int w = 0;
            for (int i = 0; i < list.Count; i++)
            {
                int len = list[i].Path.Length;
                if (len > w) w = len;
            }
            return w;
        }
    }
}
