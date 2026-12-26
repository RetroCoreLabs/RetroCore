//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;

using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// <see cref="MountNotes.First"/>: the warning the status line shows about the media in a
    /// machine's drives.
    /// </summary>
    [TestFixture]
    public sealed class MountNotesTests
    {
        /// <summary>
        /// No drive with a note: nothing to show.
        /// </summary>
        [Test]
        public void NoNotes_GivesNull()
        {
            FakeStorage storage = new FakeStorage();
            storage.Mounted["hdd/0"] = true;

            Assert.That(MountNotes.First(storage), Is.Null);
        }

        /// <summary>
        /// The first mounted drive with a note, in slot order then unit order; an empty drive's
        /// note is not asked for.
        /// </summary>
        [Test]
        public void TheFirstMountedDriveWithANote_IsShown()
        {
            FakeStorage storage = new FakeStorage();
            storage.Notes["floppy/0"] = "empty drive, never shown";
            storage.Mounted["floppy/1"] = true;
            storage.Notes["floppy/1"] = "B: note";

            Assert.That(MountNotes.First(storage), Is.EqualTo("B: note"));
        }

        /// <summary>
        /// Several notes: the first, and how many more.
        /// </summary>
        [Test]
        public void SeveralNotes_TheFirstAndHowManyMore()
        {
            FakeStorage storage = new FakeStorage();
            storage.Mounted["floppy/0"] = true;
            storage.Notes["floppy/0"] = "A: note.";
            storage.Mounted["hdd/0"] = true;
            storage.Notes["hdd/0"] = "C: note.";

            Assert.That(MountNotes.First(storage), Is.EqualTo("A: note. (And 1 more warning about another drive.)"));
        }

        // Two slots, floppy (2 units) then hdd (2 units); mounted state and notes by "slot/unit".
        private sealed class FakeStorage : IStorageMountable
        {
            public readonly Dictionary<string, bool> Mounted = new Dictionary<string, bool>();
            public readonly Dictionary<string, string> Notes = new Dictionary<string, string>();

            private readonly StorageSlotDescriptor[] _slots =
            {
                new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 2, "floppy", new[] { ".img" }),
                new StorageSlotDescriptor("hdd", MachineMediaType.HardDisks, 2, "hard disk", new[] { ".img" }),
            };

            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots() => _slots;

            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly) => false;

            public bool MountFile(string slotId, int unit, string path, bool readOnly) => false;

            public bool Unmount(string slotId, int unit) => false;

            public bool IsMounted(string slotId, int unit) => Mounted.TryGetValue(slotId + "/" + unit, out bool m) && m;

            public MountedMediaInfo? GetMountInfo(string slotId, int unit) => null;

            public int AutoMount(string mediaDirectory) => 0;

            public string? MountNote(string slotId, int unit) => Notes.TryGetValue(slotId + "/" + unit, out string? n) ? n : null;
        }
    }
}
