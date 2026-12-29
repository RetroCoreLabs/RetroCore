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
using RetroCore.Abstractions.Storage;

namespace RetroCore.Media.Catalogue.Tests.Fakes
{
    /// <summary>
    /// A machine with one SCSI slot whose targets hold a hard disk, a tape or a CD-ROM, for the tests of
    /// what a picker offers for each kind. Nothing can be mounted in it.
    /// </summary>
    public sealed class FakeTypedTargetMachine : IStorageMountable
    {
        private static readonly StorageDeviceType[] Kinds =
        {
            new StorageDeviceType("disk", "Hard disk", MachineMediaType.HardDisks, new[] { ".hda" }),
            new StorageDeviceType("tape", "QIC tape", MachineMediaType.Tapes, new[] { ".tap" }),
            new StorageDeviceType("cdrom", "CD-ROM", MachineMediaType.OpticalDisks, new[] { ".iso" }),
        };

        private readonly StorageSlotDescriptor[] _slots =
        {
            new StorageSlotDescriptor("scsi", MachineMediaType.HardDisks, 7, "SCSI target", new[] { ".hda", ".tap", ".iso" }, deviceTypes: Kinds),
        };

        /// <inheritdoc />
        public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots() => _slots;

        /// <inheritdoc />
        public string? SuggestDeviceType(string slotId, string path)
        {
            for (int i = 0; i < Kinds.Length; i++)
            {
                if (path.EndsWith(Kinds[i].FileExtensions[0], StringComparison.Ordinal)) return Kinds[i].Id;
            }
            return null;
        }

        /// <summary>
        /// Names the kind it was asked about, so a test sees that the chosen kind reaches the machine.
        /// </summary>
        /// <param name="slotId">
        /// The slot.
        /// </param>
        /// <param name="unit">
        /// The unit.
        /// </param>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="deviceType">
        /// The chosen kind.
        /// </param>
        /// <returns>
        /// The kind in words.
        /// </returns>
        public string? MediaProblem(string slotId, int unit, string path, string? deviceType) => "asked as " + deviceType;

        /// <inheritdoc />
        public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly) => false;

        /// <inheritdoc />
        public bool MountFile(string slotId, int unit, string path, bool readOnly) => false;

        /// <inheritdoc />
        public bool Unmount(string slotId, int unit) => false;

        /// <inheritdoc />
        public bool IsMounted(string slotId, int unit) => false;

        /// <inheritdoc />
        public MountedMediaInfo? GetMountInfo(string slotId, int unit) => null;

        /// <inheritdoc />
        public int AutoMount(string mediaDirectory) => 0;
    }
}
