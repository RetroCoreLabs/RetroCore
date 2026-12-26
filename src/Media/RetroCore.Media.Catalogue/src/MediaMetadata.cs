//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;

using RetroCore.Abstractions.Paths;
using RetroCore.Media.Catalogue.Ratings;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The catalogue's shared metadata, read from one JSON file: platforms and their machines,
    /// each machine's CPU, the CPU families, the emulator names sites use, and each platform's
    /// name in the ratings databases.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ronny, 2026-10-31: "All of this should be driven by json metadata if possible. one common
    /// json metadata, editable." The file ships inside this package as
    /// <c>Metadata/media-metadata.json</c>; a file of the same shape at
    /// <c>Media/media-metadata.json</c> under the RetroCore root is laid over it entry by entry
    /// (<see cref="LayOver"/>): an emulator, a platform or a CPU family with the same key replaces
    /// the shipped one, a new key adds one. Nothing is computed that the file does not say.
    /// </para>
    /// <para>
    /// The CPU filter rests on it: the Internet Archive names the emulator its page runs an item
    /// in (<c>vmac-colormac</c>); <see cref="TryGetEmulator"/> turns that into a model and a CPU
    /// (Macintosh II, 68020); <see cref="Fit"/> says whether that runs on the machine's CPU
    /// (<see cref="CpuOf"/>, 68000 for the Mac Classic: it does not).
    /// </para>
    /// </remarks>
    public sealed class MediaMetadata
    {
        private const string MediaFolderName = "Media";

        private const string FileName = "media-metadata.json";

        private const string ResourceName = "RetroCore.Media.Catalogue.Metadata.media-metadata.json";

        private readonly Dictionary<string, string[]> _families = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, Emulator> _emulators = new Dictionary<string, Emulator>(StringComparer.OrdinalIgnoreCase);

        private readonly List<MediaPlatform> _platforms = new List<MediaPlatform>();

        private readonly Dictionary<string, MediaRatingsDatabase> _ratingsDatabases = new Dictionary<string, MediaRatingsDatabase>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Creates empty metadata; fill it with <see cref="Parse"/> or <see cref="LayOver"/>.
        /// </summary>
        public MediaMetadata()
        {
        }

        /// <summary>
        /// The platforms, in file order.
        /// </summary>
        public IReadOnlyList<MediaPlatform> Platforms => _platforms;

        /// <summary>
        /// The CPU family names.
        /// </summary>
        public IReadOnlyCollection<string> CpuFamilies => _families.Keys;

        /// <summary>
        /// The emulator names known.
        /// </summary>
        public IReadOnlyCollection<string> EmulatorNames => _emulators.Keys;

        /// <summary>
        /// The ratings databases the file says where to fetch from, by id.
        /// </summary>
        public IReadOnlyCollection<string> RatingsDatabaseIds => _ratingsDatabases.Keys;

        /// <summary>
        /// The path of the user's file: <c>Media/media-metadata.json</c> under the RetroCore root.
        /// </summary>
        /// <returns>
        /// The absolute path, whether or not the file exists.
        /// </returns>
        public static string UserFilePath()
        {
            return Path.Combine(RetroCorePaths.GetRoot(), MediaFolderName, FileName);
        }

        /// <summary>
        /// The metadata this package ships, as written in <c>Metadata/media-metadata.json</c>.
        /// </summary>
        /// <returns>
        /// The shipped metadata.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// When the file is missing from the package; a build fault, never a user's.
        /// </exception>
        public static MediaMetadata LoadShipped()
        {
            using Stream? stream = typeof(MediaMetadata).Assembly.GetManifestResourceStream(ResourceName);
            if (stream == null)
            {
                throw new InvalidDataException("The shipped media metadata (" + ResourceName + ") is not in " + typeof(MediaMetadata).Assembly.GetName().Name + ".");
            }
            using StreamReader reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }

        /// <summary>
        /// The shipped metadata with the user's file laid over it, when there is one.
        /// </summary>
        /// <returns>
        /// The metadata to use.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// When the user's file is not valid JSON of this shape; it is reported, not skipped.
        /// </exception>
        public static MediaMetadata LoadDefault()
        {
            MediaMetadata shipped = LoadShipped();
            string user = UserFilePath();
            if (File.Exists(user))
            {
                MediaMetadata overlay;
                try
                {
                    overlay = Parse(File.ReadAllText(user));
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException("The media metadata file " + user + " is not valid JSON: " + ex.Message, ex);
                }
                shipped.LayOver(overlay);
            }
            return shipped;
        }

        /// <summary>
        /// Reads metadata from JSON text.
        /// </summary>
        /// <param name="json">
        /// The text of a <c>media-metadata.json</c>.
        /// </param>
        /// <returns>
        /// The metadata.
        /// </returns>
        /// <exception cref="JsonException">
        /// When the text is not JSON.
        /// </exception>
        public static MediaMetadata Parse(string json)
        {
            MediaMetadata m = new MediaMetadata();
            using JsonDocument doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            JsonElement top = doc.RootElement;
            if (top.TryGetProperty("cpuFamilies", out JsonElement families) && families.ValueKind == JsonValueKind.Array)
            {
                JsonElement.ArrayEnumerator e = families.EnumerateArray();
                while (e.MoveNext())
                {
                    string? family = ReadString(e.Current, "family");
                    if (!string.IsNullOrEmpty(family))
                    {
                        m._families[family] = ReadStrings(e.Current, "cpus");
                    }
                }
            }
            if (top.TryGetProperty("emulators", out JsonElement emulators) && emulators.ValueKind == JsonValueKind.Object)
            {
                JsonElement.ObjectEnumerator e = emulators.EnumerateObject();
                while (e.MoveNext())
                {
                    // Plain strings (the "about" line) are notes, not emulators.
                    if (e.Current.Value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    m._emulators[e.Current.Name] = new Emulator(ReadString(e.Current.Value, "model") ?? string.Empty, ReadString(e.Current.Value, "cpu") ?? string.Empty);
                }
            }
            if (top.TryGetProperty("ratingsDatabases", out JsonElement databases) && databases.ValueKind == JsonValueKind.Array)
            {
                JsonElement.ArrayEnumerator e = databases.EnumerateArray();
                while (e.MoveNext())
                {
                    string? id = ReadString(e.Current, "id");
                    if (string.IsNullOrEmpty(id))
                    {
                        continue;
                    }
                    m._ratingsDatabases[id] = new MediaRatingsDatabase(id, ReadString(e.Current, "name") ?? id, ReadString(e.Current, "download") ?? string.Empty,
                        ReadBool(e.Current, "autoDownload", false), ReadInt(e.Current, "refreshDays", 30), ReadInt(e.Current, "retryHours", 24));
                }
            }
            if (top.TryGetProperty("platforms", out JsonElement platforms) && platforms.ValueKind == JsonValueKind.Array)
            {
                JsonElement.ArrayEnumerator e = platforms.EnumerateArray();
                while (e.MoveNext())
                {
                    string? name = ReadString(e.Current, "name");
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }
                    Dictionary<string, string> ratings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (e.Current.TryGetProperty("ratings", out JsonElement r) && r.ValueKind == JsonValueKind.Object)
                    {
                        JsonElement.ObjectEnumerator re = r.EnumerateObject();
                        while (re.MoveNext())
                        {
                            if (re.Current.Value.ValueKind == JsonValueKind.String)
                            {
                                ratings[re.Current.Name] = re.Current.Value.GetString() ?? string.Empty;
                            }
                        }
                    }
                    m.PutPlatform(new MediaPlatform(name, ReadStrings(e.Current, "machines"), ReadString(e.Current, "cpu") ?? string.Empty, ratings));
                }
            }
            return m;
        }

        /// <summary>
        /// Lays <paramref name="overlay"/> over this metadata: each CPU family, emulator and
        /// platform of the overlay replaces the one with the same key here, or is added.
        /// </summary>
        /// <param name="overlay">
        /// The user's metadata.
        /// </param>
        public void LayOver(MediaMetadata overlay)
        {
            if (overlay == null)
            {
                throw new ArgumentNullException(nameof(overlay));
            }
            Dictionary<string, string[]>.Enumerator f = overlay._families.GetEnumerator();
            while (f.MoveNext())
            {
                _families[f.Current.Key] = f.Current.Value;
            }
            Dictionary<string, Emulator>.Enumerator em = overlay._emulators.GetEnumerator();
            while (em.MoveNext())
            {
                _emulators[em.Current.Key] = em.Current.Value;
            }
            for (int i = 0; i < overlay._platforms.Count; i++)
            {
                PutPlatform(overlay._platforms[i]);
            }
            Dictionary<string, MediaRatingsDatabase>.Enumerator db = overlay._ratingsDatabases.GetEnumerator();
            while (db.MoveNext())
            {
                _ratingsDatabases[db.Current.Key] = db.Current.Value;
            }
        }

        /// <summary>
        /// Where a ratings database is fetched from.
        /// </summary>
        /// <param name="id">
        /// The database id, such as <c>launchbox</c>.
        /// </param>
        /// <param name="database">
        /// The entry.
        /// </param>
        /// <returns>
        /// False when the file names no such database.
        /// </returns>
        public bool TryGetRatingsDatabase(string id, out MediaRatingsDatabase? database)
        {
            return _ratingsDatabases.TryGetValue(id ?? string.Empty, out database);
        }

        /// <summary>
        /// Adds a ratings database entry or replaces the one with the same id.
        /// </summary>
        /// <param name="database">
        /// The entry.
        /// </param>
        public void SetRatingsDatabase(MediaRatingsDatabase database)
        {
            if (database == null)
            {
                throw new ArgumentNullException(nameof(database));
            }
            _ratingsDatabases[database.Id] = database;
        }

        /// <summary>
        /// Removes a ratings database entry.
        /// </summary>
        /// <param name="id">
        /// The database id.
        /// </param>
        /// <returns>
        /// False when it was not there.
        /// </returns>
        public bool RemoveRatingsDatabase(string id)
        {
            return _ratingsDatabases.Remove(id);
        }

        /// <summary>
        /// The machine model and CPU an emulator name stands for.
        /// </summary>
        /// <param name="emulator">
        /// The site's emulator name, such as <c>pce-macplus</c>.
        /// </param>
        /// <param name="model">
        /// The machine model.
        /// </param>
        /// <param name="cpu">
        /// Its CPU.
        /// </param>
        /// <returns>
        /// False when the name is not in the file.
        /// </returns>
        public bool TryGetEmulator(string emulator, out string model, out string cpu)
        {
            if (!string.IsNullOrEmpty(emulator) && _emulators.TryGetValue(emulator, out Emulator? e))
            {
                model = e.Model;
                cpu = e.Cpu;
                return true;
            }
            model = string.Empty;
            cpu = string.Empty;
            return false;
        }

        /// <summary>
        /// The platform a machine belongs to.
        /// </summary>
        /// <param name="machineId">
        /// The <c>[Machine]</c> id.
        /// </param>
        /// <returns>
        /// The platform, or null when the file does not list the machine.
        /// </returns>
        public MediaPlatform? PlatformOf(string machineId)
        {
            for (int i = 0; i < _platforms.Count; i++)
            {
                if (_platforms[i].Has(machineId))
                {
                    return _platforms[i];
                }
            }
            return null;
        }

        /// <summary>
        /// The CPU of a machine, from its platform.
        /// </summary>
        /// <param name="machineId">
        /// The <c>[Machine]</c> id.
        /// </param>
        /// <returns>
        /// The CPU, or empty when the file does not say.
        /// </returns>
        public string CpuOf(string machineId)
        {
            MediaPlatform? p = PlatformOf(machineId);
            return p != null ? p.Cpu : string.Empty;
        }

        /// <summary>
        /// The family a CPU is in, and its place there (0 the oldest).
        /// </summary>
        /// <param name="cpu">
        /// The CPU name.
        /// </param>
        /// <param name="family">
        /// The family's name.
        /// </param>
        /// <param name="rank">
        /// The place in the family.
        /// </param>
        /// <returns>
        /// False when no family lists the CPU.
        /// </returns>
        public bool TryRank(string cpu, out string family, out int rank)
        {
            if (!string.IsNullOrEmpty(cpu))
            {
                Dictionary<string, string[]>.Enumerator e = _families.GetEnumerator();
                while (e.MoveNext())
                {
                    string[] cpus = e.Current.Value;
                    for (int i = 0; i < cpus.Length; i++)
                    {
                        if (string.Equals(cpus[i], cpu, StringComparison.OrdinalIgnoreCase))
                        {
                            family = e.Current.Key;
                            rank = i;
                            return true;
                        }
                    }
                }
            }
            family = string.Empty;
            rank = -1;
            return false;
        }

        /// <summary>
        /// Whether a release made for <paramref name="releaseCpu"/> runs on a machine with <paramref name="machineCpu"/>.
        /// </summary>
        /// <param name="releaseCpu">
        /// The CPU the release was made for.
        /// </param>
        /// <param name="machineCpu">
        /// The machine's CPU.
        /// </param>
        /// <returns>
        /// The answer, <see cref="MediaCpuFit.Unknown"/> whenever the families cannot say.
        /// </returns>
        public MediaCpuFit Fit(string releaseCpu, string machineCpu)
        {
            if (!TryRank(releaseCpu, out string releaseFamily, out int releaseRank) || !TryRank(machineCpu, out string machineFamily, out int machineRank))
            {
                return MediaCpuFit.Unknown;
            }
            if (!string.Equals(releaseFamily, machineFamily, StringComparison.OrdinalIgnoreCase))
            {
                return MediaCpuFit.OtherFamily;
            }
            return releaseRank <= machineRank ? MediaCpuFit.Runs : MediaCpuFit.NeedsLaterCpu;
        }

        /// <summary>
        /// The user's own file alone, not laid over anything: what the editor shows and saves.
        /// </summary>
        /// <returns>
        /// The user's metadata; empty when there is no file yet.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// When the file is not valid JSON of this shape.
        /// </exception>
        public static MediaMetadata LoadUser()
        {
            string user = UserFilePath();
            if (!File.Exists(user))
            {
                return new MediaMetadata();
            }
            try
            {
                return Parse(File.ReadAllText(user));
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("The media metadata file " + user + " is not valid JSON: " + ex.Message, ex);
            }
        }

        /// <summary>
        /// The CPUs of a family, oldest first.
        /// </summary>
        /// <param name="family">
        /// The family's name.
        /// </param>
        /// <returns>
        /// The CPUs; empty when the family is not in the file.
        /// </returns>
        public string[] CpusOf(string family)
        {
            return !string.IsNullOrEmpty(family) && _families.TryGetValue(family, out string[]? cpus) ? cpus : Array.Empty<string>();
        }

        /// <summary>
        /// Adds a CPU family or replaces the one with the same name.
        /// </summary>
        /// <param name="family">
        /// The family's name.
        /// </param>
        /// <param name="cpus">
        /// Its CPUs, oldest first: a release for a CPU later in the list does not run on an earlier one.
        /// </param>
        public void SetCpuFamily(string family, string[] cpus)
        {
            if (string.IsNullOrWhiteSpace(family))
            {
                throw new ArgumentException("A CPU family needs a name.", nameof(family));
            }
            _families[family.Trim()] = cpus ?? throw new ArgumentNullException(nameof(cpus));
        }

        /// <summary>
        /// Removes a CPU family.
        /// </summary>
        /// <param name="family">
        /// The family's name.
        /// </param>
        /// <returns>
        /// False when it was not there.
        /// </returns>
        public bool RemoveCpuFamily(string family)
        {
            return _families.Remove(family);
        }

        /// <summary>
        /// Adds an emulator name or replaces the one with the same name.
        /// </summary>
        /// <param name="emulator">
        /// The name a site uses, such as <c>pce-macplus</c>.
        /// </param>
        /// <param name="model">
        /// The machine model it stands for.
        /// </param>
        /// <param name="cpu">
        /// That model's CPU.
        /// </param>
        public void SetEmulator(string emulator, string model, string cpu)
        {
            if (string.IsNullOrWhiteSpace(emulator))
            {
                throw new ArgumentException("An emulator entry needs the name the site uses.", nameof(emulator));
            }
            _emulators[emulator.Trim()] = new Emulator(model ?? string.Empty, cpu ?? string.Empty);
        }

        /// <summary>
        /// Removes an emulator name.
        /// </summary>
        /// <param name="emulator">
        /// The name.
        /// </param>
        /// <returns>
        /// False when it was not there.
        /// </returns>
        public bool RemoveEmulator(string emulator)
        {
            return _emulators.Remove(emulator);
        }

        /// <summary>
        /// Adds a platform or replaces the one with the same name.
        /// </summary>
        /// <param name="platform">
        /// The platform.
        /// </param>
        public void SetPlatform(MediaPlatform platform)
        {
            PutPlatform(platform ?? throw new ArgumentNullException(nameof(platform)));
        }

        /// <summary>
        /// Removes a platform.
        /// </summary>
        /// <param name="name">
        /// The platform's name.
        /// </param>
        /// <returns>
        /// False when it was not there.
        /// </returns>
        public bool RemovePlatform(string name)
        {
            for (int i = 0; i < _platforms.Count; i++)
            {
                if (string.Equals(_platforms[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    _platforms.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Writes the metadata as a <c>media-metadata.json</c> of the shape <see cref="Parse"/> reads.
        /// </summary>
        /// <returns>
        /// The JSON text, indented.
        /// </returns>
        public string ToJson()
        {
            using MemoryStream stream = new MemoryStream();
            using (Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteNumber("version", 1);
                w.WriteString("about", "The user's media metadata, laid over the metadata RetroCore ships, entry by entry: a CPU family, emulator or platform here replaces the shipped one with the same name.");
                w.WriteStartArray("cpuFamilies");
                Dictionary<string, string[]>.Enumerator f = _families.GetEnumerator();
                while (f.MoveNext())
                {
                    w.WriteStartObject();
                    w.WriteString("family", f.Current.Key);
                    WriteStrings(w, "cpus", f.Current.Value);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartObject("emulators");
                Dictionary<string, Emulator>.Enumerator em = _emulators.GetEnumerator();
                while (em.MoveNext())
                {
                    w.WriteStartObject(em.Current.Key);
                    w.WriteString("model", em.Current.Value.Model);
                    w.WriteString("cpu", em.Current.Value.Cpu);
                    w.WriteEndObject();
                }
                w.WriteEndObject();
                w.WriteStartArray("ratingsDatabases");
                Dictionary<string, MediaRatingsDatabase>.Enumerator db = _ratingsDatabases.GetEnumerator();
                while (db.MoveNext())
                {
                    MediaRatingsDatabase d = db.Current.Value;
                    w.WriteStartObject();
                    w.WriteString("id", d.Id);
                    w.WriteString("name", d.Name);
                    w.WriteString("download", d.DownloadUrl);
                    w.WriteBoolean("autoDownload", d.AutoDownload);
                    w.WriteNumber("refreshDays", d.RefreshDays);
                    w.WriteNumber("retryHours", d.RetryHours);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("platforms");
                for (int i = 0; i < _platforms.Count; i++)
                {
                    MediaPlatform p = _platforms[i];
                    w.WriteStartObject();
                    w.WriteString("name", p.Name);
                    WriteStrings(w, "machines", p.Machines);
                    w.WriteString("cpu", p.Cpu);
                    w.WriteStartObject("ratings");
                    IEnumerator<KeyValuePair<string, string>> r = p.Ratings.GetEnumerator();
                    while (r.MoveNext())
                    {
                        w.WriteString(r.Current.Key, r.Current.Value);
                    }
                    w.WriteEndObject();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>
        /// Saves the metadata to a file, written whole to a side file first so a failed write
        /// never leaves half a file.
        /// </summary>
        /// <param name="path">
        /// The file, usually <see cref="UserFilePath"/>.
        /// </param>
        public void Save(string path)
        {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }
            string side = path + ".new";
            File.WriteAllText(side, ToJson());
            File.Move(side, path, true);
        }

        private static void WriteStrings(Utf8JsonWriter w, string name, string[] values)
        {
            w.WriteStartArray(name);
            for (int i = 0; i < values.Length; i++)
            {
                w.WriteStringValue(values[i]);
            }
            w.WriteEndArray();
        }

        private void PutPlatform(MediaPlatform platform)
        {
            for (int i = 0; i < _platforms.Count; i++)
            {
                if (string.Equals(_platforms[i].Name, platform.Name, StringComparison.OrdinalIgnoreCase))
                {
                    _platforms[i] = platform;
                    return;
                }
            }
            _platforms.Add(platform);
        }

        private static string? ReadString(JsonElement e, string name)
        {
            return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        private static bool ReadBool(JsonElement e, string name, bool otherwise)
        {
            if (!e.TryGetProperty(name, out JsonElement v))
            {
                return otherwise;
            }
            return v.ValueKind == JsonValueKind.True || (v.ValueKind != JsonValueKind.False && otherwise);
        }

        private static int ReadInt(JsonElement e, string name, int otherwise)
        {
            return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : otherwise;
        }

        private static string[] ReadStrings(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out JsonElement v) || v.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<string>();
            }
            List<string> list = new List<string>(v.GetArrayLength());
            JsonElement.ArrayEnumerator a = v.EnumerateArray();
            while (a.MoveNext())
            {
                if (a.Current.ValueKind == JsonValueKind.String)
                {
                    list.Add(a.Current.GetString() ?? string.Empty);
                }
            }
            return list.ToArray();
        }

        /// <summary>
        /// One emulator name's machine model and CPU.
        /// </summary>
        private sealed class Emulator
        {
            public Emulator(string model, string cpu)
            {
                Model = model;
                Cpu = cpu;
            }

            public string Model { get; }

            public string Cpu { get; }
        }
    }
}
