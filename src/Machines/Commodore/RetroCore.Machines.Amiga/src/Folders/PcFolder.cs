//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Machines.Amiga.Folders
{
    // A folder of this computer. Archives in it are shown as drawers, and each drawer gets an icon, so that Workbench shows it.
    internal sealed class PcFolder : ItemSource
    {
        // Workbench 3.1 shows names of up to 30 characters, and an icon adds ".info".
        private const int LongestDrawerName = 25;
        private const int LongestFileName = 30;

        private readonly string _path;
        private readonly OpenArchives _archives;

        public PcFolder(string path, OpenArchives archives)
        {
            _path = path;
            _archives = archives;
        }

        public override void Fill(FolderItem drawer)
        {
            string[] folders = Directory.GetDirectories(_path);
            string[] files = Directory.GetFiles(_path);
            Array.Sort(folders, StringComparer.OrdinalIgnoreCase);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            // Plain files first: an icon that is there is not made up.
            for (int i = 0; i < files.Length; i++)
            {
                if (!PackedArchive.IsArchive(files[i])) Add(drawer, new FileInfo(files[i]), LongestFileName, false, new PcFile(files[i]));
            }
            for (int i = 0; i < folders.Length; i++)
            {
                FolderItem item = Add(drawer, new DirectoryInfo(folders[i]), LongestDrawerName, true, new PcFolder(folders[i], _archives));
                AddIcon(drawer, item, new MadeIcon());
            }
            for (int i = 0; i < files.Length; i++)
            {
                if (!PackedArchive.IsArchive(files[i])) continue;
                PackedArchive archive = new PackedArchive(files[i], _archives);
                FolderItem item = Add(drawer, new FileInfo(files[i]), LongestDrawerName, true, new ArchiveDrawer(archive));
                AddIcon(drawer, item, new ArchiveIcon(archive));
            }
        }

        private static FolderItem Add(FolderItem drawer, FileSystemInfo there, int longest, bool isDirectory, ItemSource source)
        {
            string ending = isDirectory ? string.Empty : Path.GetExtension(there.Name);
            string stem = source is ArchiveDrawer || ending.Length != 0 ? Path.GetFileNameWithoutExtension(there.Name) : there.Name;
            string name = AmigaNames.Unused(drawer, stem, ending, longest);
            FolderItem item = new FolderItem(name, isDirectory, source) { Modified = there.LastWriteTime };
            drawer.Add(item);
            return item;
        }

        private static void AddIcon(FolderItem drawer, FolderItem of, ItemSource icon)
        {
            // Add does nothing when the folder has an icon with this name.
            drawer.Add(new FolderItem(of.Name + ".info", false, icon) { Modified = of.Modified });
        }

        private sealed class PcFile : ItemSource
        {
            private readonly string _path;

            public PcFile(string path) => _path = path;

            public override long Size => new FileInfo(_path).Length;

            public override Stream Open() => new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }

        private sealed class MadeIcon : ItemSource
        {
            public override long Size => DrawerIcon.Default.Length;

            public override Stream Open() => new MemoryStream(DrawerIcon.Default, false);
        }
    }
}
