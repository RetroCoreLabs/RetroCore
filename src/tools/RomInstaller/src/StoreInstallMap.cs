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

namespace RetroCore.Tools.RomInstaller
{
    /// <summary>
    /// The install map of a store: the file <c>install-map.json</c> in the store's top folder. It
    /// lists the files of the store that are not machine ROM sets (drive ROMs, test data files,
    /// symbol files) and says where each goes under the RetroCore data folder.
    /// </summary>
    /// <remarks>
    /// <para><b>Why a file and not a rule.</b> The machine ROM sets have a fixed layout the tool can
    /// follow (<c>&lt;Family&gt;/roms/&lt;Machine&gt;/&lt;Set&gt;</c>). The other files have none: where
    /// a folder of the store goes in the data folder cannot be worked out from its name. So the
    /// store says it itself, one line per group of files, and the tool guesses nothing.</para>
    /// <para><b>The file</b>:</para>
    /// <code>
    /// {
    ///   "entries": [
    ///     { "from": "Generic/software/cpm-cpu-tests/*", "to": "TestData/CpmPrograms/" },
    ///     { "from": "Sun/software/sunos-tape-1/[0-9]*", "to": "TestData/SunTape/" }
    ///   ]
    /// }
    /// </code>
    /// <para><c>from</c> is a path inside the store, written with <c>/</c> between the folders. Its
    /// last part names the files in that one folder (folders under it are not read): a plain file
    /// name, or a pattern with <c>*</c> (any run of characters), <c>?</c> (one character) and
    /// <c>[...]</c> (one character out of a set, such as <c>[0-9]</c>; <c>[!...]</c> is one
    /// character NOT in the set). Upper and lower case count.</para>
    /// <para><c>to</c> is the folder under the data folder the files go to, written with <c>/</c>;
    /// each file keeps its name. A <c>to</c> that starts with <c>TestData/</c> names the test data
    /// folder: when the environment variable <c>RETROCORE_TESTDATA</c> puts that folder somewhere
    /// else, the files follow it (<see cref="RomStoreInstaller.InstallMap(StoreInstallMap, string, string?)"/>).</para>
    /// <para>Neither path may start with <c>/</c>, hold a drive letter, or hold <c>.</c> or
    /// <c>..</c> as a part, so an entry can never read outside the store or write outside the data
    /// folder. A file that breaks a rule is refused as a whole, with a text that names the file and
    /// the entry: nothing is copied from a map that is partly wrong.</para>
    /// </remarks>
    public sealed class StoreInstallMap
    {
        /// <summary>The name of the install map file in the store's top folder.</summary>
        public const string FileName = "install-map.json";

        /// <summary>The entries, in the order of the file.</summary>
        private readonly StoreInstallMapEntry[] _entries;

        /// <summary>
        /// Initializes a new instance of the <see cref="StoreInstallMap"/> class.
        /// </summary>
        /// <param name="path">The file the map was read from, a full path.</param>
        /// <param name="entries">The entries, in the order of the file.</param>
        private StoreInstallMap(string path, StoreInstallMapEntry[] entries)
        {
            Path = path;
            _entries = entries;
        }

        /// <summary>Gets the file the map was read from, a full path.</summary>
        public string Path { get; }

        /// <summary>Gets the entries, in the order of the file.</summary>
        public IReadOnlyList<StoreInstallMapEntry> Entries
        {
            get { return _entries; }
        }

        /// <summary>
        /// Reads the install map of a store.
        /// </summary>
        /// <param name="storeRoot">The store's top folder.</param>
        /// <returns>The map, or null when the store has no <c>install-map.json</c>.</returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when the file is there but is not a good install map; the text names the file and
        /// says what is wrong.
        /// </exception>
        public static StoreInstallMap? Read(string storeRoot)
        {
            if (storeRoot == null) throw new ArgumentNullException(nameof(storeRoot));

            string path = System.IO.Path.Combine(storeRoot, FileName);
            if (!File.Exists(path))
            {
                return null;
            }

            JsonDocument document;
            try
            {
                JsonDocumentOptions options = new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                };
                document = JsonDocument.Parse(File.ReadAllText(path), options);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("The install map " + path + " is not good JSON: " + ex.Message, ex);
            }

            using (document)
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("entries", out JsonElement list)
                    || list.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidDataException("The install map " + path + " must be an object with a list named \"entries\".");
                }

                StoreInstallMapEntry[] entries = new StoreInstallMapEntry[list.GetArrayLength()];
                int index = 0;
                JsonElement.ArrayEnumerator items = list.EnumerateArray();
                while (items.MoveNext())
                {
                    JsonElement item = items.Current;
                    string where = "The install map " + path + ", entry " + (index + 1);
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        throw new InvalidDataException(where + " must be an object with \"from\" and \"to\".");
                    }
                    string from = TextOf(item, "from", where);
                    string to = TextOf(item, "to", where);

                    string? problem = CheckFrom(from) ?? CheckTo(to);
                    if (problem != null)
                    {
                        throw new InvalidDataException(where + ": " + problem);
                    }
                    entries[index++] = new StoreInstallMapEntry(from, to);
                }
                return new StoreInstallMap(path, entries);
            }
        }

        /// <summary>
        /// Says whether a file name fits a pattern of <c>*</c>, <c>?</c> and <c>[...]</c>.
        /// </summary>
        /// <param name="pattern">The pattern: the last part of an entry's <c>from</c>.</param>
        /// <param name="name">The file name, without any folder.</param>
        /// <returns>True when the whole name fits; upper and lower case count.</returns>
        public static bool NameMatches(string pattern, string name)
        {
            if (pattern == null) throw new ArgumentNullException(nameof(pattern));
            if (name == null) throw new ArgumentNullException(nameof(name));
            return Matches(pattern.AsSpan(), name.AsSpan());
        }

        /// <summary>
        /// Splits a path of the map into its parts at <c>/</c>, leaving out an empty last part
        /// (a <c>to</c> may end in <c>/</c>).
        /// </summary>
        /// <param name="path">The path as written in the map.</param>
        /// <returns>The parts, first folder first.</returns>
        internal static string[] Parts(string path)
        {
            string trimmed = path.EndsWith('/') ? path.Substring(0, path.Length - 1) : path;
            return trimmed.Split('/');
        }

        /// <summary>The text of a property of an entry; refused when it is not there or not text.</summary>
        private static string TextOf(JsonElement item, string name, string where)
        {
            if (!item.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException(where + " has no \"" + name + "\" text.");
            }
            return value.GetString() ?? string.Empty;
        }

        /// <summary>What is wrong with a <c>from</c>, or null.</summary>
        private static string? CheckFrom(string from)
        {
            string? problem = CheckPath(from, "from");
            if (problem != null)
            {
                return problem;
            }
            if (from.EndsWith('/'))
            {
                return "\"from\" must end in a file name or a pattern such as *, not in a folder: " + from;
            }
            string[] parts = Parts(from);
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (HasPatternCharacter(parts[i]))
                {
                    return "\"from\" may hold *, ? and [ ] only in its last part (the file names): " + from;
                }
            }
            return null;
        }

        /// <summary>What is wrong with a <c>to</c>, or null.</summary>
        private static string? CheckTo(string to)
        {
            string? problem = CheckPath(to, "to");
            if (problem != null)
            {
                return problem;
            }
            if (HasPatternCharacter(to))
            {
                return "\"to\" is a folder and may not hold *, ? or [ ]: " + to;
            }
            return null;
        }

        /// <summary>The rules both paths share: not empty, relative, no drive, no <c>.</c> or <c>..</c> part.</summary>
        private static string? CheckPath(string path, string name)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return "\"" + name + "\" is empty.";
            }
            if (path.IndexOf('\\') >= 0)
            {
                return "\"" + name + "\" is written with / between the folders, not \\: " + path;
            }
            if (path[0] == '/' || path.IndexOf(':') >= 0)
            {
                return "\"" + name + "\" must be a path inside the " + (name == "from" ? "store" : "data folder")
                    + ", without a leading / or a drive letter: " + path;
            }
            string[] parts = Parts(path);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0 || parts[i] == "." || parts[i] == "..")
                {
                    return "\"" + name + "\" may not hold an empty part, . or ..: " + path;
                }
            }
            return null;
        }

        /// <summary>True when the text holds a character that makes it a pattern.</summary>
        private static bool HasPatternCharacter(string text)
        {
            return text.IndexOf('*') >= 0 || text.IndexOf('?') >= 0 || text.IndexOf('[') >= 0;
        }

        // The matcher: one pattern character at a time; * tries every length of the rest.
        private static bool Matches(ReadOnlySpan<char> pattern, ReadOnlySpan<char> name)
        {
            int p = 0;
            int n = 0;
            while (p < pattern.Length)
            {
                char c = pattern[p];
                if (c == '*')
                {
                    ReadOnlySpan<char> rest = pattern.Slice(p + 1);
                    for (int skip = n; skip <= name.Length; skip++)
                    {
                        if (Matches(rest, name.Slice(skip)))
                        {
                            return true;
                        }
                    }
                    return false;
                }
                if (n >= name.Length)
                {
                    return false;
                }
                if (c == '?')
                {
                    p++;
                    n++;
                    continue;
                }
                if (c == '[')
                {
                    int close = pattern.Slice(p + 1).IndexOf(']');
                    if (close > 0)
                    {
                        if (!InSet(pattern.Slice(p + 1, close), name[n]))
                        {
                            return false;
                        }
                        p += close + 2;
                        n++;
                        continue;
                    }
                    // A [ with no ] after it, or an empty [] : the character itself.
                }
                if (c != name[n])
                {
                    return false;
                }
                p++;
                n++;
            }
            return n == name.Length;
        }

        // One character against the inside of [ ]: single characters and ranges a-z; a leading !
        // turns the answer round.
        private static bool InSet(ReadOnlySpan<char> set, char c)
        {
            bool not = set.Length > 1 && set[0] == '!';
            if (not)
            {
                set = set.Slice(1);
            }
            bool found = false;
            int i = 0;
            while (i < set.Length)
            {
                if (i + 2 < set.Length && set[i + 1] == '-')
                {
                    if (c >= set[i] && c <= set[i + 2])
                    {
                        found = true;
                    }
                    i += 3;
                }
                else
                {
                    if (c == set[i])
                    {
                        found = true;
                    }
                    i++;
                }
            }
            return found != not;
        }
    }

    /// <summary>
    /// One entry of the install map: which files of the store, and the folder under the data
    /// folder they go to.
    /// </summary>
    public sealed class StoreInstallMapEntry
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="StoreInstallMapEntry"/> class.
        /// </summary>
        /// <param name="from">The path inside the store; its last part is a file name or a pattern.</param>
        /// <param name="to">The folder under the data folder.</param>
        internal StoreInstallMapEntry(string from, string to)
        {
            From = from;
            To = to;
        }

        /// <summary>Gets the path inside the store; its last part is a file name or a pattern.</summary>
        public string From { get; }

        /// <summary>Gets the folder under the data folder the files go to.</summary>
        public string To { get; }
    }
}
