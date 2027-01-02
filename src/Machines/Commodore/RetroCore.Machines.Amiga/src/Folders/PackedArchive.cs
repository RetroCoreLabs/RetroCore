//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Common;
using RetroIO.Storage.Core;
using RetroIO.Storage.Formats.Drivers;

namespace RetroCore.Machines.Amiga.Folders
{
    // The archives read last. A folder can hold thousands, and each one open holds a file of the host.
    internal sealed class OpenArchives : IDisposable
    {
        private const int Most = 8;

        private readonly AmigaArchiveDriver?[] _drivers = new AmigaArchiveDriver?[Most];
        private readonly string[] _paths = new string[Most];
        private int _next;

        public AmigaArchiveDriver Get(string path)
        {
            for (int i = 0; i < Most; i++)
            {
                if (_drivers[i] != null && _paths[i] == path) return _drivers[i]!;
            }
            AmigaArchiveDriver driver = PackedArchive.IsLzx(path) ? new LzxDriver() : new LhaDriver();
            try
            {
                driver.Mount(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), true);
            }
            catch
            {
                driver.Dispose();
                throw;
            }
            _drivers[_next]?.Dispose();
            _drivers[_next] = driver;
            _paths[_next] = path;
            _next = (_next + 1) % Most;
            return driver;
        }

        public void Dispose()
        {
            for (int i = 0; i < Most; i++)
            {
                _drivers[i]?.Dispose();
                _drivers[i] = null;
            }
        }
    }

    // One packed archive.
    internal sealed class PackedArchive
    {
        private const string IconEnding = ".info";

        private readonly string _path;
        private readonly OpenArchives _open;
        private bool _isLooked;
        private string _top = string.Empty;
        private string? _icon;
        private long _iconSize;

        public PackedArchive(string path, OpenArchives open)
        {
            _path = path;
            _open = open;
        }

        // Most archives hold one drawer with everything in it. Then that drawer is shown, not a drawer in a drawer.
        public string Top
        {
            get
            {
                Look();
                return _top;
            }
        }

        // The icon of the drawer in the archive, or null.
        public string? Icon
        {
            get
            {
                Look();
                return _icon;
            }
        }

        public long IconSize
        {
            get
            {
                Look();
                return _iconSize;
            }
        }

        public static bool IsArchive(string path)
        {
            return HasEnding(path, ".lha") || HasEnding(path, ".lzh") || IsLzx(path);
        }

        public static bool IsLzx(string path) => HasEnding(path, ".lzx");

        public DirectoryEntry[] List(string path) => _open.Get(_path).ListDirectory(path);

        public byte[] Read(string path) => _open.Get(_path).ReadFile(path);

        private static bool HasEnding(string path, string ending) => string.Equals(Path.GetExtension(path), ending, StringComparison.OrdinalIgnoreCase);

        private void Look()
        {
            if (_isLooked) return;
            _isLooked = true;
            try
            {
                DirectoryEntry[] entries = List(string.Empty);
                int drawers = 0;
                for (int i = 0; i < entries.Length; i++)
                {
                    if (!entries[i].Metadata.IsDirectory) continue;
                    drawers++;
                    _top = entries[i].Name;
                }
                if (drawers != 1) _top = string.Empty;
                for (int i = 0; i < entries.Length && _top.Length != 0; i++)
                {
                    if (entries[i].Metadata.IsDirectory) continue;
                    if (string.Equals(entries[i].Name, _top + IconEnding, StringComparison.OrdinalIgnoreCase))
                    {
                        _icon = entries[i].Name;
                        _iconSize = entries[i].Metadata.Size;
                    }
                    else
                    {
                        // Something else lies beside the drawer: show the archive as it is.
                        _top = string.Empty;
                    }
                }
            }
            catch (Exception problem) when (problem is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Logger.Log("[Amiga] The archive " + _path + " cannot be read: " + problem.Message, Logger.LogLevel.Warning);
                _top = string.Empty;
            }
        }
    }

    // What is in an archive, as a drawer named after the archive.
    internal sealed class ArchiveDrawer : ItemSource
    {
        private readonly PackedArchive _archive;
        private readonly string? _path;

        public ArchiveDrawer(PackedArchive archive, string? path = null)
        {
            _archive = archive;
            _path = path;
        }

        public override void Fill(FolderItem drawer)
        {
            string path = _path ?? _archive.Top;
            DirectoryEntry[] entries = _archive.List(path);
            for (int i = 0; i < entries.Length; i++)
            {
                FileMetadata about = entries[i].Metadata;
                string inside = path + "/" + entries[i].Name;
                ItemSource source = about.IsDirectory ? new ArchiveDrawer(_archive, inside) : new ArchiveFile(_archive, inside, about.Size);
                drawer.Add(new FolderItem(AmigaNames.Clean(entries[i].Name), about.IsDirectory, source)
                {
                    Modified = about.ModifiedTime ?? DateTime.MinValue,
                    Protection = about.GetProperty<uint>("Protection"),
                    Comment = about.GetProperty<string>("Comment") ?? string.Empty,
                });
            }
        }
    }

    internal sealed class ArchiveFile : ItemSource
    {
        private readonly PackedArchive _archive;
        private readonly string _path;

        public ArchiveFile(PackedArchive archive, string path, long size)
        {
            _archive = archive;
            _path = path;
            Size = size;
        }

        public override long Size { get; }

        public override Stream Open() => new MemoryStream(_archive.Read(_path), false);
    }

    // The icon for the drawer of an archive: its own, or a made-up one.
    internal sealed class ArchiveIcon : ItemSource
    {
        private readonly PackedArchive _archive;

        public ArchiveIcon(PackedArchive archive) => _archive = archive;

        public override long Size => _archive.Icon == null ? DrawerIcon.Default.Length : _archive.IconSize;

        public override Stream Open()
        {
            string? icon = _archive.Icon;
            if (icon == null) return new MemoryStream(DrawerIcon.Default, false);
            byte[] bytes = _archive.Read(icon);
            DrawerIcon.LetWorkbenchPlace(bytes);
            return new MemoryStream(bytes, false);
        }
    }
}
