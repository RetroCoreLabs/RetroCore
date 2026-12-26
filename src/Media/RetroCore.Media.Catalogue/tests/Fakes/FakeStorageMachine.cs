//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Media.Catalogue.Tests.Fakes
{
    /// <summary>
    /// A machine with one cassette slot (.cas) and a two-drive floppy slot (.dsk, .vdk), given the
    /// World of Dragon Dragon root (<see cref="TestShippedSources.WithFakeStorageMachine"/>), as the
    /// Dragon 32 is by the shipped list. Records every mount.
    /// </summary>
    public sealed class FakeStorageMachine : IStorageMountable
    {
        /// <summary>
        /// The one source the tests give this machine.
        /// </summary>
        public static readonly MediaSourceDeclaration DragonSource = new MediaSourceDeclaration("worldofdragon", "downloads/Software/Dragon", "Test root");

        private readonly StorageSlotDescriptor[] _slots =
        {
            new StorageSlotDescriptor("tape", MachineMediaType.Tapes, 1, "Cassette tape", new[] { ".cas" }, allowsNewFile: true),
            new StorageSlotDescriptor("disk", MachineMediaType.Disks, 2, "Floppy drive", new[] { ".dsk", ".vdk" }),
        };

        private readonly Dictionary<string, string> _mounted = new Dictionary<string, string>();

        /// <summary>
        /// Every <c>slot:unit=path</c> mount call, in order.
        /// </summary>
        public List<string> Mounts { get; } = new List<string>();

        /// <summary>
        /// The read-only flag of the last mount.
        /// </summary>
        public bool LastReadOnly { get; private set; }

        /// <inheritdoc />
        public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots() => _slots;

        /// <inheritdoc />
        public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly)
        {
            return Record(slotId, unit, name, readOnly);
        }

        /// <inheritdoc />
        public bool MountFile(string slotId, int unit, string path, bool readOnly)
        {
            return Record(slotId, unit, path, readOnly);
        }

        /// <inheritdoc />
        public bool Unmount(string slotId, int unit)
        {
            return _mounted.Remove(Key(slotId, unit));
        }

        /// <inheritdoc />
        public bool IsMounted(string slotId, int unit)
        {
            return _mounted.ContainsKey(Key(slotId, unit));
        }

        /// <inheritdoc />
        public MountedMediaInfo? GetMountInfo(string slotId, int unit)
        {
            if (_mounted.TryGetValue(Key(slotId, unit), out string? path))
            {
                return new MountedMediaInfo(slotId, unit, path, 0, LastReadOnly);
            }
            return null;
        }

        /// <inheritdoc />
        public int AutoMount(string mediaDirectory) => 0;

        /// <summary>
        /// The disk slot refuses any file whose name contains "800k", the way a Macintosh 512K
        /// refuses an 800K image; the tape slot takes everything.
        /// </summary>
        public string? MediaProblem(string slotId, int unit, string path)
        {
            if (slotId == "disk" && System.IO.Path.GetFileName(path).IndexOf("800k", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "That is an 800K disk; this drive reads 400K disks only.";
            }
            return null;
        }

        private bool Record(string slotId, int unit, string path, bool readOnly)
        {
            Mounts.Add(slotId + ":" + unit + "=" + path);
            LastReadOnly = readOnly;
            _mounted[Key(slotId, unit)] = path;
            return true;
        }

        private static string Key(string slotId, int unit) => slotId + ":" + unit;
    }
}
