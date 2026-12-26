//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The web archives each machine's software is fetched from, as shipped with the program:
    /// <c>Sources/online-sources.json</c>, an embedded resource of this package.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny, 2026-10-31: the site links on the machine classes "move into shipped JSON". The file
    /// groups the machines that share a list (the seven Apple II models, the three CoCos):
    /// </para>
    /// <code>
    /// { "version": 1,
    ///   "groups": [ { "name": "Dragon 32 and 64", "machines": [ "dragon32", "dragon64" ],
    ///     "sources": [ { "site": "worldofdragon", "root": "downloads/Software/Dragon",
    ///                    "description": "World of Dragon software archive, Dragon section",
    ///                    "params": { }, "about": "why it is there" } ] } ] }
    /// </code>
    /// <para>
    /// A machine is named by the <c>Id</c> of its <c>[Machine]</c> attribute. The user's own file
    /// (<see cref="OnlineSourcesFile"/>) is laid over this list by the registry: it adds sources,
    /// switches one of these off, or adds params to it.
    /// </para>
    /// </remarks>
    public sealed class ShippedOnlineSources
    {
        private const string ResourceName = "RetroCore.Media.Catalogue.Sources.online-sources.json";

        private static readonly object s_loadLock = new object();

        private static ShippedOnlineSources? s_shipped;

        private readonly Dictionary<string, List<MediaSourceDeclaration>> _byMachine = new Dictionary<string, List<MediaSourceDeclaration>>(StringComparer.OrdinalIgnoreCase);

        private readonly List<string> _machineIds = new List<string>();

        private readonly List<string> _groupNames = new List<string>();

        /// <summary>
        /// Creates an empty list; fill it with <see cref="Add"/>, or read one with <see cref="Parse"/>.
        /// </summary>
        public ShippedOnlineSources()
        {
        }

        /// <summary>
        /// Every machine id the list names, in the order the file names them.
        /// </summary>
        public IReadOnlyList<string> MachineIds => _machineIds;

        /// <summary>
        /// The group names, in file order.
        /// </summary>
        public IReadOnlyList<string> GroupNames => _groupNames;

        /// <summary>
        /// The list shipped inside this package, read once per process.
        /// </summary>
        /// <returns>
        /// The list; the same object on every call, never changed after it is read.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// When the resource is missing or not valid: a build mistake, reported rather than
        /// leaving every machine without sites.
        /// </exception>
        public static ShippedOnlineSources LoadShipped()
        {
            lock (s_loadLock)
            {
                if (s_shipped == null)
                {
                    using Stream? stream = typeof(ShippedOnlineSources).Assembly.GetManifestResourceStream(ResourceName);
                    if (stream == null)
                    {
                        throw new InvalidDataException("The shipped online sources (" + ResourceName + ") are not in " + typeof(ShippedOnlineSources).Assembly.GetName().Name + ".");
                    }
                    using StreamReader reader = new StreamReader(stream);
                    s_shipped = Parse(reader.ReadToEnd());
                }
                return s_shipped;
            }
        }

        /// <summary>
        /// Reads a list from JSON of the shape in the remarks.
        /// </summary>
        /// <param name="json">
        /// The text.
        /// </param>
        /// <returns>
        /// The list.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// When the text is not JSON, has no <c>groups</c> array, or an entry lacks a site or root.
        /// </exception>
        public static ShippedOnlineSources Parse(string json)
        {
            ShippedOnlineSources list = new ShippedOnlineSources();
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json ?? string.Empty, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (!doc.RootElement.TryGetProperty("groups", out JsonElement groups) || groups.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidDataException("The online sources have no \"groups\" array.");
                }
                JsonElement.ArrayEnumerator g = groups.EnumerateArray();
                while (g.MoveNext())
                {
                    string name = ReadString(g.Current, "name");
                    list._groupNames.Add(name);
                    List<MediaSourceDeclaration> sources = new List<MediaSourceDeclaration>();
                    if (g.Current.TryGetProperty("sources", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        JsonElement.ArrayEnumerator s = arr.EnumerateArray();
                        while (s.MoveNext())
                        {
                            string site = ReadString(s.Current, "site");
                            string root = ReadString(s.Current, "root");
                            if (site.Length == 0 || root.Length == 0)
                            {
                                throw new InvalidDataException("A source in group \"" + name + "\" has no site or no root.");
                            }
                            sources.Add(new MediaSourceDeclaration(site, root, ReadString(s.Current, "description"), ReadParameters(s.Current), ReadString(s.Current, "about")));
                        }
                    }
                    if (g.Current.TryGetProperty("machines", out JsonElement machines) && machines.ValueKind == JsonValueKind.Array)
                    {
                        JsonElement.ArrayEnumerator m = machines.EnumerateArray();
                        while (m.MoveNext())
                        {
                            string id = m.Current.ValueKind == JsonValueKind.String ? m.Current.GetString() ?? string.Empty : string.Empty;
                            for (int i = 0; i < sources.Count; i++)
                            {
                                list.Add(id, sources[i]);
                            }
                        }
                    }
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("The online sources are not valid JSON: " + ex.Message, ex);
            }
            return list;
        }

        /// <summary>
        /// Adds a source for a machine; a test builds its fake machine's list this way.
        /// </summary>
        /// <param name="machineId">
        /// The machine's id.
        /// </param>
        /// <param name="source">
        /// The source.
        /// </param>
        /// <exception cref="ArgumentException">
        /// When the id is empty.
        /// </exception>
        public void Add(string machineId, MediaSourceDeclaration source)
        {
            if (string.IsNullOrWhiteSpace(machineId))
            {
                throw new ArgumentException("A source needs a machine id.", nameof(machineId));
            }
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }
            if (!_byMachine.TryGetValue(machineId, out List<MediaSourceDeclaration>? sources))
            {
                sources = new List<MediaSourceDeclaration>();
                _byMachine[machineId] = sources;
                _machineIds.Add(machineId);
            }
            sources.Add(source);
        }

        /// <summary>
        /// The shipped sources of one machine, in file order.
        /// </summary>
        /// <param name="machineId">
        /// The machine's id.
        /// </param>
        /// <returns>
        /// The sources; empty when the list names no such machine.
        /// </returns>
        public MediaSourceDeclaration[] ForMachine(string machineId)
        {
            if (machineId == null || !_byMachine.TryGetValue(machineId, out List<MediaSourceDeclaration>? sources))
            {
                return Array.Empty<MediaSourceDeclaration>();
            }
            return sources.ToArray();
        }

        /// <summary>
        /// True when the list names the machine.
        /// </summary>
        /// <param name="machineId">
        /// The machine's id.
        /// </param>
        /// <returns>
        /// True when it has at least one source.
        /// </returns>
        public bool Names(string machineId)
        {
            return machineId != null && _byMachine.ContainsKey(machineId);
        }

        private static string ReadString(JsonElement e, string name)
        {
            return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
        }

        private static Dictionary<string, string>? ReadParameters(JsonElement e)
        {
            if (!e.TryGetProperty("params", out JsonElement obj) || obj.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            JsonElement.ObjectEnumerator p = obj.EnumerateObject();
            while (p.MoveNext())
            {
                map[p.Current.Name] = p.Current.Value.ValueKind == JsonValueKind.String ? p.Current.Value.GetString() ?? string.Empty : p.Current.Value.ToString();
            }
            return map;
        }
    }
}
