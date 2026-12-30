//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RetroCore.Machines.Amiga.Folders
{
    // Everything the Amiga changed, in a folder of its own: new and changed files as plain files under "Files", and in
    // "Changes.txt" what a plain file cannot say. The folder that is shown is never written to.
    internal sealed class SavedChanges
    {
        private const string FilesFolder = "Files";
        private const string ListName = "Changes.txt";
        private const string ListOf = "folder";
        private const string Deleted = "deleted";
        private const string About = "about";
        private const char Between = '\t';

        private readonly string _files;
        private readonly string _list;
        private readonly string _shown;
        private readonly SortedSet<string> _deleted = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly SortedDictionary<string, string> _about = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public SavedChanges(string folder, string shown)
        {
            _files = Path.Combine(folder, FilesFolder);
            _list = Path.Combine(folder, ListName);
            _shown = shown;
            Load();
        }

        // Nothing is made before the first change.
        public string Files => _files;

        // Two folders with the same name do not share their changes. A folder that was moved keeps them.
        public static string FolderFor(string home, string shown)
        {
            string name = AmigaNames.ToPc(AmigaNames.Clean(Path.GetFileName(Path.TrimEndingDirectorySeparator(shown))));
            for (int number = 1; ; number++)
            {
                string folder = Path.Combine(home, number == 1 ? name : name + " " + number.ToString(CultureInfo.InvariantCulture));
                string? of = ShownBy(folder);
                if (of == null || of == shown || !Directory.Exists(of)) return folder;
            }
        }

        public string PathOf(FolderItem item)
        {
            string path = _files;
            string[] names = NamesOf(item);
            for (int i = 0; i < names.Length; i++) path = Path.Combine(path, AmigaNames.ToPc(names[i]));
            return path;
        }

        public bool IsDeleted(FolderItem drawer, string name) => _deleted.Contains(Key(drawer, name));

        public void MarkDeleted(FolderItem item)
        {
            string key = Key(item.Parent!, item.Name);
            _about.Remove(key);
            if (item.Source != null) _deleted.Add(key);
            Store();
        }

        // The Amiga's bits, comment and date of a file or drawer.
        public void Remember(FolderItem item)
        {
            _about[Key(item.Parent!, item.Name)] = string.Join(Between, new string[]
            {
                item.Protection.ToString("X", CultureInfo.InvariantCulture),
                item.Modified.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
                AmigaNames.ToPc(item.Comment),
            });
            Store();
        }

        public void Recall(FolderItem item)
        {
            if (!_about.TryGetValue(Key(item.Parent!, item.Name), out string? line)) return;
            string[] parts = line.Split(Between);
            if (parts.Length != 3) return;
            if (uint.TryParse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint protection)) item.Protection = protection;
            if (DateTime.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime modified)) item.Modified = modified;
            item.Comment = AmigaNames.FromPc(parts[2]);
        }

        // A drawer took its content along: what is known about it goes with it.
        public void Move(string from, string to)
        {
            List<string> keys = new List<string>(_about.Count);
            using (SortedDictionary<string, string>.Enumerator each = _about.GetEnumerator())
            {
                while (each.MoveNext())
                {
                    string key = each.Current.Key;
                    if (key.Equals(from, StringComparison.OrdinalIgnoreCase) || key.StartsWith(from + "/", StringComparison.OrdinalIgnoreCase)) keys.Add(key);
                }
            }
            for (int i = 0; i < keys.Count; i++)
            {
                string line = _about[keys[i]];
                _about.Remove(keys[i]);
                _about[to + keys[i].Substring(from.Length)] = line;
            }
            Store();
        }

        public string Key(FolderItem drawer, string name)
        {
            string[] names = NamesOf(drawer);
            StringBuilder key = new StringBuilder();
            for (int i = 0; i < names.Length; i++) key.Append(AmigaNames.ToPc(names[i])).Append('/');
            return key.Append(AmigaNames.ToPc(name)).ToString();
        }

        // From the top down, without the volume itself.
        private static string[] NamesOf(FolderItem item)
        {
            int depth = 0;
            for (FolderItem? at = item; at!.Parent != null; at = at.Parent) depth++;
            string[] names = new string[depth];
            for (FolderItem at = item; depth > 0; at = at.Parent!) names[--depth] = at.Name;
            return names;
        }

        private static string? ShownBy(string folder)
        {
            string list = Path.Combine(folder, ListName);
            if (!File.Exists(list)) return null;
            string[] lines = File.ReadAllLines(list);
            return lines.Length != 0 && lines[0].StartsWith(ListOf + Between, StringComparison.Ordinal) ? lines[0].Substring(ListOf.Length + 1) : null;
        }

        private void Load()
        {
            if (!File.Exists(_list)) return;
            string[] lines = File.ReadAllLines(_list);
            for (int i = 0; i < lines.Length; i++)
            {
                string[] parts = lines[i].Split(Between, 3);
                if (parts[0] == Deleted && parts.Length == 2) _deleted.Add(parts[1]);
                else if (parts[0] == About && parts.Length == 3) _about[parts[1]] = parts[2];
            }
        }

        // Written beside the old list and then put in its place, so there is always a whole one.
        private void Store()
        {
            StringBuilder text = new StringBuilder();
            text.Append(ListOf).Append(Between).Append(_shown).Append('\n');
            using (SortedSet<string>.Enumerator each = _deleted.GetEnumerator())
            {
                while (each.MoveNext()) text.Append(Deleted).Append(Between).Append(each.Current).Append('\n');
            }
            using (SortedDictionary<string, string>.Enumerator each = _about.GetEnumerator())
            {
                while (each.MoveNext()) text.Append(About).Append(Between).Append(each.Current.Key).Append(Between).Append(each.Current.Value).Append('\n');
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_list)!);
            string fresh = _list + ".new";
            File.WriteAllText(fresh, text.ToString());
            File.Move(fresh, _list, true);
        }
    }
}
