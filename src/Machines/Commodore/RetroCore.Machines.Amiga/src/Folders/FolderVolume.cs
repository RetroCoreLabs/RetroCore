//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Common;

namespace RetroCore.Machines.Amiga.Folders
{
    // The time the Amiga has now.
    internal delegate DateTime AmigaTime();

    // The disk the Amiga sees: a folder of this computer with the saved changes laid over it.
    internal sealed class FolderVolume : IDisposable
    {
        private const uint DeleteBit = 1;
        private const uint WriteBit = 4;
        private const uint ArchiveBit = 0x10;

        // The longest comment a FileInfoBlock holds.
        private const int LongestComment = 79;

        private readonly OpenArchives _archives = new OpenArchives();
        private readonly SavedChanges _saved;
        private readonly AmigaTime _now;

        public FolderVolume(string folder, string savesHome, bool readOnly, AmigaTime now)
        {
            string shown = Path.GetFullPath(Path.TrimEndingDirectorySeparator(folder));
            string name = Path.GetFileName(shown);
            _saved = new SavedChanges(SavedChanges.FolderFor(savesHome, shown), shown);
            _now = now;
            IsReadOnly = readOnly;
            Root = new FolderItem(AmigaNames.Unused(new FolderItem("_", true, null), name.Length == 0 ? "Folder" : name, string.Empty, 30), true, new PcFolder(shown, _archives))
            {
                Modified = Directory.GetLastWriteTime(shown),
            };
        }

        public FolderItem Root { get; }

        public bool IsReadOnly { get; }

        // What is free on the disk of this computer where the changes go.
        public long FreeBytes
        {
            get
            {
                string? root = Path.GetPathRoot(_saved.Files);
                return string.IsNullOrEmpty(root) ? 0 : new DriveInfo(root).AvailableFreeSpace;
            }
        }

        public void Dispose() => _archives.Dispose();

        // Reads a drawer the first time somebody looks into it.
        public void Fill(FolderItem drawer)
        {
            if (drawer.IsFilled) return;
            drawer.IsFilled = true;
            if (drawer.Source != null)
            {
                try
                {
                    drawer.Source.Fill(drawer);
                }
                catch (Exception problem) when (problem is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    Logger.Log("[Amiga] The drawer " + drawer.Name + " cannot be read: " + problem.Message, Logger.LogLevel.Warning);
                }
            }
            for (int i = drawer.Children.Count - 1; i >= 0; i--)
            {
                if (_saved.IsDeleted(drawer, drawer.Children[i].Name)) drawer.Remove(drawer.Children[i]);
            }
            string there = _saved.PathOf(drawer);
            if (Directory.Exists(there)) AddSaved(drawer, new DirectoryInfo(there).GetFileSystemInfos());
            for (int i = 0; i < drawer.Children.Count; i++) _saved.Recall(drawer.Children[i]);
        }

        private static void AddSaved(FolderItem drawer, FileSystemInfo[] entries)
        {
            for (int i = 0; i < entries.Length; i++)
            {
                bool isDirectory = entries[i] is DirectoryInfo;
                string name = AmigaNames.FromPc(entries[i].Name);
                FolderItem? item = drawer.Find(name);
                if (item == null)
                {
                    item = new FolderItem(name, isDirectory, null) { Modified = entries[i].LastWriteTime };
                    drawer.Add(item);
                }
                if (!item.IsDirectory && !isDirectory) item.IsSaved = true;
            }
        }

        // Follows a path of AmigaDOS: '/' at the front or doubled goes one drawer up, all before a ':' is the volume.
        public DosError Find(FolderItem from, string path, out FolderItem? item)
        {
            DosError error = FindDrawer(from, path, out FolderItem? drawer, out string name);
            item = drawer;
            if (error != DosError.None || name.Length == 0) return error;
            Fill(drawer!);
            item = drawer!.Find(name);
            return item == null ? DosError.ObjectNotFound : DosError.None;
        }

        // The drawer a path leads to and the last name in it; no name when the path is the drawer itself.
        public DosError FindDrawer(FolderItem from, string path, out FolderItem? drawer, out string name)
        {
            drawer = from;
            int at = path.LastIndexOf(':') + 1;
            if (at != 0) drawer = Root;
            name = string.Empty;
            while (at < path.Length)
            {
                int slash = path.IndexOf('/', at);
                if (slash < 0)
                {
                    name = path.Substring(at);
                    break;
                }
                string step = path.Substring(at, slash - at);
                at = slash + 1;
                if (step.Length == 0)
                {
                    if (drawer.Parent == null) return DosError.ObjectNotFound;
                    drawer = drawer.Parent;
                    continue;
                }
                Fill(drawer);
                FolderItem? next = drawer.Find(step);
                if (next == null) return DosError.ObjectNotFound;
                // "name/" is the same as "name".
                if (at == path.Length && !next.IsDirectory)
                {
                    name = step;
                    break;
                }
                if (!next.IsDirectory) return DosError.ObjectWrongType;
                drawer = next;
            }
            return name.Length == 0 || drawer.IsDirectory ? DosError.None : DosError.ObjectWrongType;
        }

        public long SizeOf(FolderItem item)
        {
            if (item.IsDirectory) return 0;
            if (item.Content != null) return item.Content.Length;
            return item.IsSaved || item.Source == null ? new FileInfo(_saved.PathOf(item)).Length : item.Source.Size;
        }

        // One more user of the bytes. Close it with CloseContent.
        public void OpenContent(FolderItem item)
        {
            if (item.Content == null)
            {
                item.Content = item.IsSaved || item.Source == null
                    ? new FileStream(_saved.PathOf(item), FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                    : item.Source.Open();
                item.IsContentWritable = false;
            }
            item.ContentUsers++;
        }

        public void CloseContent(FolderItem item)
        {
            if (--item.ContentUsers > 0) return;
            item.Content?.Dispose();
            item.Content = null;
            if (!item.IsContentWritable) return;
            item.IsContentWritable = false;
            _saved.Remember(item);
        }

        // The first write to an open file makes the copy that belongs to the Amiga. All who have it open see the change.
        public DosError MakeWritable(FolderItem item)
        {
            if (item.IsContentWritable) return Touch(item);
            if (IsReadOnly) return DosError.DiskWriteProtected;
            if ((item.Protection & WriteBit) != 0) return DosError.WriteProtected;
            string path = _saved.PathOf(item);
            if (!item.IsSaved && item.Source != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                item.Content!.Position = 0;
                using FileStream copy = new FileStream(path, FileMode.Create, FileAccess.Write);
                item.Content.CopyTo(copy);
            }
            item.Content!.Dispose();
            item.Content = OpenForWriting(path, FileMode.Open);
            item.IsContentWritable = true;
            item.IsSaved = true;
            return Touch(item);
        }

        private DosError Touch(FolderItem item)
        {
            item.Modified = _now();
            // The bit "is in a backup" goes off with every change.
            item.Protection &= ~ArchiveBit;
            return DosError.None;
        }

        // A new, empty file that is open, or an old one made empty.
        public DosError Create(FolderItem drawer, string name, out FolderItem? item)
        {
            Fill(drawer);
            item = drawer.Find(name);
            if (IsReadOnly) return DosError.DiskWriteProtected;
            if (item != null)
            {
                if (item.IsDirectory) return DosError.ObjectWrongType;
                if (item.Users != 0) return DosError.ObjectInUse;
                if ((item.Protection & DeleteBit) != 0) return DosError.DeleteProtected;
                if ((item.Protection & WriteBit) != 0) return DosError.WriteProtected;
            }
            else if (!AmigaNames.IsValid(name)) return DosError.InvalidComponentName;
            bool isNew = item == null;
            item ??= new FolderItem(name, false, null);
            if (isNew) drawer.Add(item);
            try
            {
                string path = _saved.PathOf(item);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                item.Content = OpenForWriting(path, FileMode.Create);
            }
            catch
            {
                if (isNew) drawer.Remove(item);
                throw;
            }
            item.IsContentWritable = true;
            item.IsSaved = true;
            item.ContentUsers = 1;
            return Touch(item);
        }

        // Every write goes to the file at once: an emulator that is closed loses nothing.
        private static FileStream OpenForWriting(string path, FileMode mode) => new FileStream(path, mode, FileAccess.ReadWrite, FileShare.ReadWrite, 1);

        public DosError CreateDrawer(FolderItem drawer, string name, out FolderItem? item)
        {
            Fill(drawer);
            item = null;
            if (IsReadOnly) return DosError.DiskWriteProtected;
            if (drawer.Find(name) != null) return DosError.ObjectExists;
            if (!AmigaNames.IsValid(name)) return DosError.InvalidComponentName;
            FolderItem made = new FolderItem(name, true, null) { IsFilled = true, Modified = _now() };
            Directory.CreateDirectory(Path.Combine(_saved.PathOf(drawer), AmigaNames.ToPc(name)));
            drawer.Add(made);
            _saved.Remember(made);
            item = made;
            return DosError.None;
        }

        public DosError Delete(FolderItem item)
        {
            if (IsReadOnly) return DosError.DiskWriteProtected;
            if (item.Users != 0 || item.Parent == null) return DosError.ObjectInUse;
            if ((item.Protection & DeleteBit) != 0) return DosError.DeleteProtected;
            if (item.IsDirectory)
            {
                Fill(item);
                if (item.Children.Count != 0) return DosError.DirectoryNotEmpty;
            }
            string path = _saved.PathOf(item);
            if (item.IsDirectory && Directory.Exists(path)) Directory.Delete(path);
            else if (!item.IsDirectory && File.Exists(path)) File.Delete(path);
            _saved.MarkDeleted(item);
            item.Parent.Remove(item);
            return DosError.None;
        }

        public DosError Rename(FolderItem item, FolderItem drawer, string name)
        {
            Fill(drawer);
            if (IsReadOnly) return DosError.DiskWriteProtected;
            if (item.Parent == null) return DosError.ObjectWrongType;
            if (!AmigaNames.IsValid(name)) return DosError.InvalidComponentName;
            FolderItem? there = drawer.Find(name);
            if (there != null && there != item) return DosError.ObjectExists;
            if (item.Users != 0) return DosError.ObjectInUse;
            for (FolderItem? above = drawer; above != null; above = above.Parent)
            {
                if (above == item) return DosError.ObjectInUse;
            }
            // A drawer of the folder that is shown stays where it is: everything in it would have to be copied.
            if (item.IsDirectory && item.Source != null) return DosError.WriteProtected;

            string from = _saved.PathOf(item);
            string to = Path.Combine(_saved.PathOf(drawer), AmigaNames.ToPc(name));
            string oldKey = _saved.Key(item.Parent, item.Name);
            string newKey = _saved.Key(drawer, name);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            FolderItem moved = item;
            if (item.IsDirectory)
            {
                if (from != to) Directory.Move(from, to);
                _saved.Move(oldKey, newKey);
            }
            else
            {
                if (item.IsSaved || item.Source == null) File.Move(from, to, false);
                else CopyTo(item.Source, to);
                // The old name is gone, and what has the new name was made by the Amiga.
                moved = new FolderItem(name, false, null) { IsSaved = true, Protection = item.Protection, Comment = item.Comment, Modified = item.Modified };
            }
            if (item.Source != null) _saved.MarkDeleted(item);
            else if (!item.IsDirectory) _saved.Move(oldKey, newKey);
            item.Parent.Remove(item);
            moved.Name = name;
            drawer.Add(moved);
            _saved.Remember(moved);
            return DosError.None;
        }

        private static void CopyTo(ItemSource source, string path)
        {
            using Stream from = source.Open();
            using FileStream to = new FileStream(path, FileMode.Create, FileAccess.Write);
            from.CopyTo(to);
        }

        public DosError SetProtection(FolderItem item, uint bits)
        {
            if (IsReadOnly) return DosError.DiskWriteProtected;
            if (item.Parent == null) return DosError.ObjectWrongType;
            item.Protection = bits;
            _saved.Remember(item);
            return DosError.None;
        }

        public DosError SetComment(FolderItem item, string comment)
        {
            if (IsReadOnly) return DosError.DiskWriteProtected;
            if (item.Parent == null) return DosError.ObjectWrongType;
            if (comment.Length > LongestComment) return DosError.CommentTooBig;
            item.Comment = comment;
            _saved.Remember(item);
            return DosError.None;
        }

        public DosError SetDate(FolderItem item, DateTime date)
        {
            if (IsReadOnly) return DosError.DiskWriteProtected;
            if (item.Parent == null) return DosError.ObjectWrongType;
            item.Modified = date;
            _saved.Remember(item);
            return DosError.None;
        }
    }
}
