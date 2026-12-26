//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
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
        private readonly HelpIndex _index;

        /// <summary>Construct a renderer.</summary>
        /// <param name="index">Source of command metadata.</param>
        public HelpRenderer(HelpIndex index)
        {
            _index = index ?? throw new ArgumentNullException(nameof(index));
        }

        /// <summary>Render a category-grouped overview of all active commands.</summary>
        public string RenderOverview()
        {
            Dictionary<string, List<ICommandDescriptor>> groups = _index.GroupByCategory();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Available commands:");
            sb.AppendLine();

            List<string> keys = new List<string>(groups.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < keys.Count; k++)
            {
                string cat = keys[k];
                List<ICommandDescriptor> commands = groups[cat];
                sb.Append("== ").Append(cat).Append(" (").Append(commands.Count).AppendLine(")");
                commands.Sort(CompareByPath);
                int width = MaxPathWidth(commands);
                for (int i = 0; i < commands.Count; i++)
                {
                    ICommandDescriptor c = commands[i];
                    sb.Append("  ");
                    sb.Append(c.Path.PadRight(width + 2));
                    sb.AppendLine(c.Description);
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        /// <summary>Render detailed help for a single command descriptor.</summary>
        /// <param name="c">The descriptor to render.</param>
        public string RenderCommand(ICommandDescriptor c)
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
                sb.Append("  ").Append(c.Path.PadRight(width + 2)).AppendLine(c.Description);
            }
            return sb.ToString();
        }

        private static int CompareByPath(ICommandDescriptor a, ICommandDescriptor b)
            => string.CompareOrdinal(a.Path, b.Path);

        private static int MaxPathWidth(List<ICommandDescriptor> list)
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
