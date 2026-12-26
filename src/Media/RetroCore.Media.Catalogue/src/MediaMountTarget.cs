//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The three ways a downloaded file can go into a machine.
    /// </summary>
    public enum MediaMountKind
    {
        /// <summary>
        /// A storage slot and unit through <c>IStorageMountable.MountFile</c>: tape, floppy, hard disk.
        /// </summary>
        StorageSlot,

        /// <summary>
        /// The cartridge port through <c>ICartridgeMachine.InsertCartridgeFromFile</c>.
        /// </summary>
        Cartridge,

        /// <summary>
        /// Straight into memory through <c>IProgramLoadable.LoadProgramFile</c>.
        /// </summary>
        Program,
    }

    /// <summary>
    /// One place a file with a given extension can be mounted on the running machine.
    /// </summary>
    public readonly struct MediaMountTarget
    {
        /// <summary>
        /// Creates a target.
        /// </summary>
        /// <param name="kind">How the file goes in.</param>
        /// <param name="slotId">The storage slot id, or empty for a cartridge or program.</param>
        /// <param name="unit">The unit within the slot, or 0.</param>
        /// <param name="mediaCategory">The media category of the slot, or <see cref="MachineMediaType.Cartridges"/> / <see cref="MachineMediaType.Programs"/>.</param>
        /// <param name="description">The slot description, or the words "Cartridge port" / "Program loader".</param>
        public MediaMountTarget(MediaMountKind kind, string slotId, int unit, MachineMediaType mediaCategory, string description)
        {
            Kind = kind;
            SlotId = slotId;
            Unit = unit;
            MediaCategory = mediaCategory;
            Description = description;
        }

        /// <summary>
        /// How the file goes in.
        /// </summary>
        public MediaMountKind Kind { get; }

        /// <summary>
        /// The storage slot id, or empty for a cartridge or program.
        /// </summary>
        public string SlotId { get; }

        /// <summary>
        /// The unit within the slot, or 0.
        /// </summary>
        public int Unit { get; }

        /// <summary>
        /// The media category the target holds.
        /// </summary>
        public MachineMediaType MediaCategory { get; }

        /// <summary>
        /// Words for the user.
        /// </summary>
        public string Description { get; }

        /// <summary>
        /// A short label such as <c>tape:0</c>, <c>disk:1</c>, <c>cartridge</c> or <c>program</c>.
        /// </summary>
        /// <returns>The label.</returns>
        public string ToDisplayString()
        {
            switch (Kind)
            {
                case MediaMountKind.Cartridge:
                    return "cartridge";
                case MediaMountKind.Program:
                    return "program";
                default:
                    return SlotId + ":" + Unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
    }
}
