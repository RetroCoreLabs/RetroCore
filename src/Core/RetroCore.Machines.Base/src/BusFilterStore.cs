//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// The bus monitor filters the user saved under a name, kept in one small text file so the window, the
    /// commands and the MCP tools share them.
    /// </summary>
    /// <remarks>
    /// A filter is saved for a kind of bus, not for one bus of one machine: the filter words are those of the kind
    /// (every IEC bus knows <c>line:</c>), so a filter saved on the C64 is there on the C128 too. The file has one
    /// line for each filter: kind, name and filter with a tab between. It is read again on every call, so a filter
    /// saved in the window is seen by a command at once.
    /// </remarks>
    public sealed class BusFilterStore
    {
        private readonly string _path;

        /// <summary>The name of the file in the settings folder.</summary>
        public const string FileName = "bus-filters.txt";

        /// <summary>The longest name a filter can be saved under.</summary>
        public const int LongestName = 40;

        /// <summary>Makes a store on a file, which need not be there yet.</summary>
        /// <param name="path">The file.</param>
        public BusFilterStore(string path)
        {
            _path = path ?? throw new ArgumentNullException(nameof(path));
        }

        /// <summary>Gets the file the filters are kept in.</summary>
        public string FilePath => _path;

        /// <summary>Makes the store on the user's own file, in the settings folder.</summary>
        /// <returns>The store.</returns>
        public static BusFilterStore ForUser()
        {
            return new BusFilterStore(Path.Combine(RetroCorePaths.GetSettingsRoot(), FileName));
        }

        /// <summary>Gives the word a kind of bus is saved under.</summary>
        /// <param name="kind">The kind.</param>
        /// <returns>The kind in small letters: iec, scsi, ata, isa, econet, memory.</returns>
        public static string KindName(BusKind kind)
        {
            return kind.ToString().ToLowerInvariant();
        }

        /// <summary>Says whether a text can be the name of a saved filter.</summary>
        /// <param name="name">The text.</param>
        /// <returns>True for 1 to 40 letters, digits, minus signs and underscores.</returns>
        public static bool IsName(string? name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > LongestName)
            {
                return false;
            }
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (!char.IsLetterOrDigit(c) && c != '-' && c != '_')
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Lists the saved filters, in the order they were saved.</summary>
        /// <param name="kind">Only the filters of this kind of bus; null or empty for all.</param>
        /// <param name="into">The list they are added to.</param>
        public void List(string? kind, List<BusSavedFilter> into)
        {
            if (into == null) throw new ArgumentNullException(nameof(into));
            List<BusSavedFilter> all = ReadAll();
            for (int i = 0; i < all.Count; i++)
            {
                if (string.IsNullOrEmpty(kind) || string.Equals(all[i].Kind, kind, StringComparison.OrdinalIgnoreCase))
                {
                    into.Add(all[i]);
                }
            }
        }

        /// <summary>Finds a saved filter.</summary>
        /// <param name="kind">The kind of bus.</param>
        /// <param name="name">The name; big and small letters count as the same.</param>
        /// <param name="text">The filter; empty when there is none.</param>
        /// <returns>True when there is a filter of that name for that kind of bus.</returns>
        public bool TryGet(string kind, string name, out string text)
        {
            List<BusSavedFilter> all = ReadAll();
            int at = IndexOf(all, kind, name);
            text = at < 0 ? string.Empty : all[at].Text;
            return at >= 0;
        }

        /// <summary>Saves a filter under a name; one of that name for the same kind of bus is replaced.</summary>
        /// <param name="kind">The kind of bus.</param>
        /// <param name="name">The name.</param>
        /// <param name="text">The filter, on one line.</param>
        /// <param name="error">Why it was not saved, in plain words; empty when saved.</param>
        /// <returns>True when saved.</returns>
        public bool TrySave(string kind, string name, string text, out string error)
        {
            if (!IsName(name))
            {
                error = "A filter's name is 1 to 40 letters, digits, minus signs and underscores, not '" + name + "'.";
                return false;
            }
            string line = (text ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (line.Length == 0)
            {
                error = "There is no filter to save.";
                return false;
            }
            List<BusSavedFilter> all = ReadAll();
            BusSavedFilter saved = new BusSavedFilter(kind.ToLowerInvariant(), name, line);
            int at = IndexOf(all, kind, name);
            if (at >= 0)
            {
                all[at] = saved;
            }
            else
            {
                all.Add(saved);
            }
            return TryWriteAll(all, out error);
        }

        /// <summary>Takes a saved filter away.</summary>
        /// <param name="kind">The kind of bus.</param>
        /// <param name="name">The name.</param>
        /// <param name="error">Why the file could not be written; empty otherwise.</param>
        /// <returns>True when there was such a filter and it is gone.</returns>
        public bool TryDelete(string kind, string name, out string error)
        {
            error = string.Empty;
            List<BusSavedFilter> all = ReadAll();
            int at = IndexOf(all, kind, name);
            if (at < 0)
            {
                return false;
            }
            all.RemoveAt(at);
            return TryWriteAll(all, out error);
        }

        private static int IndexOf(List<BusSavedFilter> all, string kind, string name)
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Kind, kind, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(all[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        // A file that is not there, or cannot be read, is an empty list: nothing was saved yet.
        private List<BusSavedFilter> ReadAll()
        {
            List<BusSavedFilter> all = new List<BusSavedFilter>();
            string[] lines;
            try
            {
                if (!File.Exists(_path))
                {
                    return all;
                }
                lines = File.ReadAllLines(_path);
            }
            catch (IOException)
            {
                return all;
            }
            catch (UnauthorizedAccessException)
            {
                return all;
            }
            for (int i = 0; i < lines.Length; i++)
            {
                string[] parts = lines[i].Split('\t');
                if (parts.Length == 3 && IsName(parts[1]) && parts[2].Trim().Length > 0)
                {
                    all.Add(new BusSavedFilter(parts[0].Trim().ToLowerInvariant(), parts[1], parts[2].Trim()));
                }
            }
            return all;
        }

        private bool TryWriteAll(List<BusSavedFilter> all, out string error)
        {
            string[] lines = new string[all.Count];
            for (int i = 0; i < all.Count; i++)
            {
                lines[i] = all[i].Kind + "\t" + all[i].Name + "\t" + all[i].Text;
            }
            try
            {
                string? folder = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }
                File.WriteAllLines(_path, lines);
            }
            catch (IOException ex)
            {
                error = "The saved filters could not be written to " + _path + ": " + ex.Message;
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                error = "The saved filters could not be written to " + _path + ": " + ex.Message;
                return false;
            }
            error = string.Empty;
            return true;
        }
    }
}
