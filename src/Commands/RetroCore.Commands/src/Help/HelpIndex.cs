//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Registry;

namespace RetroCore.Commands.Help
{
    /// <summary>
    /// Searchable metadata index built from the registry's active module set.
    /// Produces grouped views (by category, by module) and full-text search
    /// results ranked by where the match occurred.
    /// </summary>
    /// <remarks>
    /// Index state is rebuilt on demand from the registry — there is no
    /// caching layer. For a small debugger command surface this is cheap; if
    /// profiling ever shows pain, cache behind the registry's activation
    /// event.
    /// </remarks>
    public sealed class HelpIndex
    {
        private readonly CommandRegistry _registry;

        /// <summary>Construct a help index bound to a registry.</summary>
        /// <param name="registry">Source of command descriptors.</param>
        public HelpIndex(CommandRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        /// <summary>
        /// Return all active commands grouped by category. Commands with no
        /// category fall under the module's category; commands with no module
        /// category are listed under <see cref="CommandCategories.Other"/>.
        /// </summary>
        public Dictionary<string, List<ICommandDescriptor>> GroupByCategory()
        {
            Dictionary<string, List<ICommandDescriptor>> groups =
                new Dictionary<string, List<ICommandDescriptor>>(StringComparer.OrdinalIgnoreCase);

            IReadOnlyList<ICommandDescriptor> active = _registry.GetActiveCommands();
            for (int i = 0; i < active.Count; i++)
            {
                ICommandDescriptor c = active[i];
                if (c.Hidden) continue;
                string key = string.IsNullOrWhiteSpace(c.Category) ? CommandCategories.Other : c.Category!;
                if (!groups.TryGetValue(key, out List<ICommandDescriptor>? list))
                {
                    list = new List<ICommandDescriptor>();
                    groups.Add(key, list);
                }
                list.Add(c);
            }
            return groups;
        }

        /// <summary>
        /// Gives the groups of the help in the order they are shown, each with its commands sorted by name.
        /// </summary>
        /// <returns>The groups that have a command now.</returns>
        public List<HelpGroup> Groups()
        {
            Dictionary<string, List<ICommandDescriptor>> byCategory = GroupByCategory();
            List<string> titles = new List<string>(byCategory.Keys);
            titles.Sort(CommandCategories.Compare);
            List<HelpGroup> groups = new List<HelpGroup>(titles.Count);
            for (int i = 0; i < titles.Count; i++)
            {
                List<ICommandDescriptor> commands = byCategory[titles[i]];
                commands.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
                groups.Add(new HelpGroup(titles[i], commands));
            }

            return groups;
        }

        /// <summary>
        /// Return all active commands grouped by owning module name.
        /// </summary>
        public Dictionary<string, List<ICommandDescriptor>> GroupByModule()
        {
            Dictionary<string, List<ICommandDescriptor>> groups =
                new Dictionary<string, List<ICommandDescriptor>>(StringComparer.OrdinalIgnoreCase);

            IReadOnlyList<ICommandDescriptor> active = _registry.GetActiveCommands();
            for (int i = 0; i < active.Count; i++)
            {
                ICommandDescriptor c = active[i];
                if (c.Hidden) continue;
                if (!groups.TryGetValue(c.ModuleName, out List<ICommandDescriptor>? list))
                {
                    list = new List<ICommandDescriptor>();
                    groups.Add(c.ModuleName, list);
                }
                list.Add(c);
            }
            return groups;
        }

        /// <summary>
        /// Rank-sorted full-text search. Hits on the command name outrank
        /// hits in aliases, which outrank description hits, which outrank
        /// parameter-description hits.
        /// </summary>
        /// <param name="query">Case-insensitive search substring.</param>
        /// <param name="maxResults">Cap on the returned list size.</param>
        public List<SearchHit> Search(string query, int maxResults = 100)
        {
            List<SearchHit> hits = new List<SearchHit>();
            if (string.IsNullOrWhiteSpace(query)) return hits;
            string needle = query.ToLowerInvariant();

            IReadOnlyList<ICommandDescriptor> active = _registry.GetActiveCommands();
            for (int i = 0; i < active.Count; i++)
            {
                ICommandDescriptor c = active[i];
                if (c.Hidden) continue;

                int score = ScoreMatch(c, needle);
                if (score > 0) hits.Add(new SearchHit(c, score));
                if (hits.Count >= maxResults * 3) break;     // overcollect, sort, trim
            }

            hits.Sort(CompareHit);
            if (hits.Count > maxResults) hits.RemoveRange(maxResults, hits.Count - maxResults);
            return hits;
        }

        private static int ScoreMatch(ICommandDescriptor c, string needle)
        {
            string path = c.Path.ToLowerInvariant();
            if (path == needle) return 1000;
            if (path.StartsWith(needle, StringComparison.Ordinal)) return 800;
            if (path.IndexOf(needle, StringComparison.Ordinal) >= 0) return 600;

            for (int i = 0; i < c.Aliases.Count; i++)
            {
                string a = c.Aliases[i].ToLowerInvariant();
                if (a == needle) return 500;
                if (a.StartsWith(needle, StringComparison.Ordinal)) return 400;
                if (a.IndexOf(needle, StringComparison.Ordinal) >= 0) return 300;
            }

            if (!string.IsNullOrEmpty(c.Description)
                && c.Description.ToLowerInvariant().IndexOf(needle, StringComparison.Ordinal) >= 0)
            {
                return 200;
            }

            for (int i = 0; i < c.Parameters.Count; i++)
            {
                IParameterDescriptor p = c.Parameters[i];
                if (!string.IsNullOrEmpty(p.Description)
                    && p.Description.ToLowerInvariant().IndexOf(needle, StringComparison.Ordinal) >= 0)
                {
                    return 100;
                }
            }

            return 0;
        }

        private static int CompareHit(SearchHit a, SearchHit b)
        {
            int cmp = b.Score.CompareTo(a.Score);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(a.Descriptor.Path, b.Descriptor.Path);
        }

        /// <summary>One hit in a <see cref="Search"/> result list.</summary>
        public readonly struct SearchHit
        {
            /// <summary>Construct a search hit.</summary>
            public SearchHit(ICommandDescriptor descriptor, int score)
            {
                Descriptor = descriptor;
                Score = score;
            }

            /// <summary>The matched command descriptor.</summary>
            public ICommandDescriptor Descriptor { get; }

            /// <summary>Relevance score (higher = better).</summary>
            public int Score { get; }
        }
    }
}
