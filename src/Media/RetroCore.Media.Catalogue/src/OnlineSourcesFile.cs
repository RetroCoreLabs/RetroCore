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

using RetroCore.Abstractions.Paths;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The user's own list of web archives per machine: the file <c>Media/online-sources.json</c>
    /// under the RetroCore root. It adds sites the shipped list does not have, and switches off
    /// ones it does, without a rebuild. Sites come and go; this is where that is handled.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Decided 2026-10-31: the shipped list (<see cref="ShippedOnlineSources"/>, which replaced
    /// the <c>[OnlineMediaSource]</c> attributes the machine classes once carried) holds the
    /// defaults, and this file sits on top. An entry names a machine id (the
    /// <c>Id</c> of its <c>[Machine]</c> attribute, or <c>*</c> for every machine), a site id (a
    /// provider the app has, such as <c>internetarchive</c>), the site's root for that machine (a
    /// collection, a folder, a section) and a description. An entry with <c>enabled</c> false
    /// that matches a shipped default by machine, site and root switches that default off.
    /// </para>
    /// <para>
    /// The file is plain JSON so it can be edited by hand, and the Sites window in the picker
    /// writes the same shape:
    /// </para>
    /// <code>
    /// {
    ///   "sources": [
    ///     { "machine": "zxspectrum", "site": "internetarchive", "root": "collection:zx_spectrum_library_games",
    ///       "description": "ZX Spectrum games", "enabled": true }
    ///   ]
    /// }
    /// </code>
    /// <para>
    /// A damaged file is reported through <see cref="LoadError"/> and treated as empty, so the
    /// shipped defaults keep working; nothing is deleted or rewritten until the user saves.
    /// </para>
    /// </remarks>
    public sealed class OnlineSourcesFile
    {
        /// <summary>
        /// The machine id that means every machine.
        /// </summary>
        public const string AnyMachine = "*";

        private const string MediaFolderName = "Media";

        private const string FileName = "online-sources.json";

        private readonly List<Entry> _entries = new List<Entry>();

        /// <summary>
        /// Creates an empty list that saves to <paramref name="path"/>.
        /// </summary>
        /// <param name="path">
        /// The JSON file.
        /// </param>
        public OnlineSourcesFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("path is required.", nameof(path));
            }
            Path = path;
        }

        /// <summary>
        /// The JSON file this list reads and writes.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// The entries, in file order.
        /// </summary>
        public IReadOnlyList<Entry> Entries => _entries;

        /// <summary>
        /// Why the last <see cref="Load"/> could not read the file, or null when it read fine or
        /// the file does not exist yet.
        /// </summary>
        public string? LoadError { get; private set; }

        /// <summary>
        /// The default place: <c>Media/online-sources.json</c> under the RetroCore root.
        /// </summary>
        /// <returns>
        /// The absolute path; the file need not exist.
        /// </returns>
        public static string DefaultPath()
        {
            return System.IO.Path.Combine(RetroCorePaths.GetRoot(), MediaFolderName, FileName);
        }

        /// <summary>
        /// Reads the default file.
        /// </summary>
        /// <returns>
        /// The list, empty when there is no file.
        /// </returns>
        public static OnlineSourcesFile LoadDefault()
        {
            OnlineSourcesFile file = new OnlineSourcesFile(DefaultPath());
            file.Load();
            return file;
        }

        /// <summary>
        /// Reads the file, replacing the entries held so far. A missing file gives an empty list;
        /// a damaged one gives an empty list and sets <see cref="LoadError"/>.
        /// </summary>
        public void Load()
        {
            _entries.Clear();
            LoadError = null;
            if (!File.Exists(Path))
            {
                return;
            }
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(Path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                if (!doc.RootElement.TryGetProperty("sources", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
                {
                    LoadError = "The file has no \"sources\" array.";
                    return;
                }
                int index = 0;
                JsonElement.ArrayEnumerator e = arr.EnumerateArray();
                while (e.MoveNext())
                {
                    index++;
                    JsonElement it = e.Current;
                    string machine = ReadString(it, "machine");
                    string site = ReadString(it, "site");
                    string root = ReadString(it, "root");
                    if (machine.Length == 0 || site.Length == 0 || root.Length == 0)
                    {
                        LoadError = "Entry " + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + " lacks machine, site or root.";
                        _entries.Clear();
                        return;
                    }
                    bool enabled = !it.TryGetProperty("enabled", out JsonElement en) || en.ValueKind != JsonValueKind.False;
                    _entries.Add(new Entry(machine, site, root, ReadString(it, "description"), enabled, ReadParameters(it)));
                }
            }
            catch (JsonException ex)
            {
                _entries.Clear();
                LoadError = ex.Message;
            }
            catch (IOException ex)
            {
                _entries.Clear();
                LoadError = ex.Message;
            }
        }

        /// <summary>
        /// Writes the entries to the file, creating its folder when missing. The file is written
        /// whole, indented, so it stays easy to edit by hand.
        /// </summary>
        public void Save()
        {
            string? folder = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }
            using FileStream stream = new FileStream(Path, FileMode.Create, FileAccess.Write, FileShare.None);
            using Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            w.WriteStartObject();
            w.WriteStartArray("sources");
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                w.WriteStartObject();
                w.WriteString("machine", entry.Machine);
                w.WriteString("site", entry.Site);
                w.WriteString("root", entry.Root);
                w.WriteString("description", entry.Description);
                w.WriteBoolean("enabled", entry.Enabled);
                if (entry.Parameters.Count > 0)
                {
                    w.WriteStartObject("params");
                    IEnumerator<KeyValuePair<string, string>> pe = entry.Parameters.GetEnumerator();
                    while (pe.MoveNext())
                    {
                        w.WriteString(pe.Current.Key, pe.Current.Value);
                    }
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        /// <summary>
        /// Adds an entry, or replaces the one with the same machine, site and root.
        /// </summary>
        /// <param name="entry">
        /// The entry.
        /// </param>
        public void Put(Entry entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }
            int at = IndexOf(entry.Machine, entry.Site, entry.Root);
            if (at >= 0)
            {
                _entries[at] = entry;
            }
            else
            {
                _entries.Add(entry);
            }
        }

        /// <summary>
        /// Removes the entry with this machine, site and root, if there is one.
        /// </summary>
        /// <param name="machine">
        /// The machine id.
        /// </param>
        /// <param name="site">
        /// The site id.
        /// </param>
        /// <param name="root">
        /// The root.
        /// </param>
        /// <returns>
        /// True when something was removed.
        /// </returns>
        public bool Remove(string machine, string site, string root)
        {
            int at = IndexOf(machine, site, root);
            if (at < 0)
            {
                return false;
            }
            _entries.RemoveAt(at);
            return true;
        }

        /// <summary>
        /// The entries that apply to one machine: its own and the <c>*</c> ones, in file order.
        /// </summary>
        /// <param name="machineId">
        /// The machine id.
        /// </param>
        /// <returns>
        /// The entries, enabled or not.
        /// </returns>
        public Entry[] ForMachine(string machineId)
        {
            List<Entry> list = new List<Entry>();
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].AppliesTo(machineId))
                {
                    list.Add(_entries[i]);
                }
            }
            return list.ToArray();
        }

        private int IndexOf(string machine, string site, string root)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Matches(machine, site, root))
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// Reads the <c>params</c> object of an entry: every string-valued member, by name.
        /// </summary>
        /// <param name="element">
        /// The entry.
        /// </param>
        /// <returns>
        /// The values; empty when the entry has none.
        /// </returns>
        private static IReadOnlyDictionary<string, string> ReadParameters(JsonElement element)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (element.TryGetProperty("params", out JsonElement obj) && obj.ValueKind == JsonValueKind.Object)
            {
                JsonElement.ObjectEnumerator e = obj.EnumerateObject();
                while (e.MoveNext())
                {
                    if (e.Current.Value.ValueKind == JsonValueKind.String)
                    {
                        map[e.Current.Name] = (e.Current.Value.GetString() ?? string.Empty).Trim();
                    }
                }
            }
            return map;
        }

        private static string ReadString(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? string.Empty).Trim() : string.Empty;
        }

        /// <summary>
        /// One line of the file: a site root for a machine, switched on or off.
        /// </summary>
        public sealed class Entry
        {
            /// <summary>
            /// Creates an entry.
            /// </summary>
            /// <param name="machine">
            /// The machine id, or <see cref="AnyMachine"/>.
            /// </param>
            /// <param name="site">
            /// The site id, as a provider names it.
            /// </param>
            /// <param name="root">
            /// The site's root for this machine.
            /// </param>
            /// <param name="description">
            /// What it is, for the user; may be empty.
            /// </param>
            /// <param name="enabled">
            /// True to use it; false to switch off a shipped default with the same machine, site and root.
            /// </param>
            public Entry(string machine, string site, string root, string description, bool enabled)
                : this(machine, site, root, description, enabled, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))
            {
            }

            /// <summary>
            /// Creates an entry with extra values for the shape.
            /// </summary>
            /// <param name="machine">
            /// The machine id, or <see cref="AnyMachine"/>.
            /// </param>
            /// <param name="site">
            /// The site id, as a provider names it.
            /// </param>
            /// <param name="root">
            /// The site's root for this machine.
            /// </param>
            /// <param name="description">
            /// What it is, for the list.
            /// </param>
            /// <param name="enabled">
            /// False switches a matching shipped site off.
            /// </param>
            /// <param name="parameters">
            /// The shape's extra values, by name.
            /// </param>
            public Entry(string machine, string site, string root, string description, bool enabled, IReadOnlyDictionary<string, string> parameters)
            {
                Parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
                Machine = machine ?? throw new ArgumentNullException(nameof(machine));
                Site = site ?? throw new ArgumentNullException(nameof(site));
                Root = root ?? throw new ArgumentNullException(nameof(root));
                Description = description ?? string.Empty;
                Enabled = enabled;
            }

            /// <summary>
            /// The machine id from its <c>[Machine]</c> attribute, or <c>*</c>.
            /// </summary>
            public string Machine { get; }

            /// <summary>
            /// The site id a provider answers to.
            /// </summary>
            public string Site { get; }

            /// <summary>
            /// The site's root for this machine: a collection, a folder, a section.
            /// </summary>
            public string Root { get; }

            /// <summary>
            /// What it is, for the user.
            /// </summary>
            public string Description { get; }

            /// <summary>
            /// True to use it; false to switch a matching shipped default off.
            /// </summary>
            public bool Enabled { get; }

            /// <summary>
            /// The shape's extra values, by name; empty for most entries.
            /// </summary>
            public IReadOnlyDictionary<string, string> Parameters { get; }

            /// <summary>
            /// The values as <c>name=value</c> strings, the form the attribute carries.
            /// </summary>
            /// <returns>
            /// The pairs.
            /// </returns>
            public string[] ParameterPairs()
            {
                string[] pairs = new string[Parameters.Count];
                int i = 0;
                IEnumerator<KeyValuePair<string, string>> e = Parameters.GetEnumerator();
                while (e.MoveNext())
                {
                    pairs[i++] = e.Current.Key + "=" + e.Current.Value;
                }
                return pairs;
            }

            /// <summary>
            /// True when this entry is for the machine, by its id or by <c>*</c>.
            /// </summary>
            /// <param name="machineId">
            /// The machine id.
            /// </param>
            /// <returns>
            /// True when it applies.
            /// </returns>
            public bool AppliesTo(string machineId)
            {
                return Machine == AnyMachine || string.Equals(Machine, machineId, StringComparison.OrdinalIgnoreCase);
            }

            /// <summary>
            /// True when machine, site and root all match, ignoring case.
            /// </summary>
            /// <param name="machine">
            /// The machine id.
            /// </param>
            /// <param name="site">
            /// The site id.
            /// </param>
            /// <param name="root">
            /// The root.
            /// </param>
            /// <returns>
            /// True on a full match.
            /// </returns>
            public bool Matches(string machine, string site, string root)
            {
                return string.Equals(Machine, machine, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Site, site, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Root, root, StringComparison.OrdinalIgnoreCase);
            }

            /// <summary>
            /// True when this entry names the same site and root as a shipped default.
            /// </summary>
            /// <param name="site">
            /// The default's site id.
            /// </param>
            /// <param name="root">
            /// The default's root.
            /// </param>
            /// <returns>
            /// True when site and root match, ignoring case.
            /// </returns>
            public bool SameSource(string site, string root)
            {
                return string.Equals(Site, site, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Root, root, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
