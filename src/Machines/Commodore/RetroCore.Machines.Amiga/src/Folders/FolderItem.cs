//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Machines.Amiga.Folders
{
    // A file or a drawer as the Amiga sees it.
    internal sealed class FolderItem
    {
        private readonly List<FolderItem> _children = new List<FolderItem>();

        // Amiga names are the same in capital and small letters.
        private readonly Dictionary<string, FolderItem> _byName = new Dictionary<string, FolderItem>(StringComparer.OrdinalIgnoreCase);

        public FolderItem(string name, bool isDirectory, ItemSource? source)
        {
            Name = name;
            IsDirectory = isDirectory;
            Source = source;
        }

        public string Name { get; set; }

        public bool IsDirectory { get; }

        public FolderItem? Parent { get; private set; }

        // Where it comes from, or null when the Amiga made it.
        public ItemSource? Source { get; }

        // True when the bytes of the file are among the saved changes.
        public bool IsSaved { get; set; }

        // The Amiga's own bits: the lowest four are set when something is NOT allowed.
        public uint Protection { get; set; }

        public string Comment { get; set; } = string.Empty;

        public DateTime Modified { get; set; }

        // True when the drawer has been read.
        public bool IsFilled { get; set; }

        public bool IsRemoved { get; private set; }

        // How many locks and open files there are, and whether one of them wants the item for itself.
        public int Users { get; set; }

        public bool IsExclusive { get; set; }

        // The bytes while the file is open.
        public Stream? Content { get; set; }

        public bool IsContentWritable { get; set; }

        public int ContentUsers { get; set; }

        public IReadOnlyList<FolderItem> Children => _children;

        public FolderItem? Find(string name) => _byName.GetValueOrDefault(name);

        // False when there is one with that name already.
        public bool Add(FolderItem child)
        {
            if (!_byName.TryAdd(child.Name, child)) return false;
            _children.Add(child);
            child.Parent = this;
            child.IsRemoved = false;
            return true;
        }

        public void Remove(FolderItem child)
        {
            _byName.Remove(child.Name);
            _children.Remove(child);
            child.IsRemoved = true;
        }
    }
}
