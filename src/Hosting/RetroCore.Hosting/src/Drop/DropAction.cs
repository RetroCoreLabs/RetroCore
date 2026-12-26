//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Drop
{
    /// <summary>
    /// The kind of action a dropped file resolves to for the current machine.
    /// </summary>
    public enum DropActionKind
    {
        /// <summary>The file is not recognised by the current machine.</summary>
        Unhandled = 0,

        /// <summary>Insert the file as a cartridge.</summary>
        Cartridge = 1,

        /// <summary>Mount the file as a floppy disk image.</summary>
        MountDisk = 2,

        /// <summary>Mount the file as a cassette/tape image.</summary>
        MountTape = 3,

        /// <summary>Mount the file as a hard-disk image.</summary>
        MountHardDisk = 4,

        /// <summary>Push the file's text into the keyboard queue.</summary>
        KeyboardText = 5,

        /// <summary>Load the file directly into memory as a program and run it (e.g. a Commodore .prg).</summary>
        Program = 6,
    }

    /// <summary>
    /// The resolved routing for a dropped file: what to do, where, and a human message.
    /// </summary>
    /// <remarks>
    /// Produced by <see cref="DropClassifier"/> (a pure decision) and executed by
    /// <see cref="DropRouter"/>. The storage fields (<see cref="SlotId"/>, <see cref="Unit"/>) are
    /// only meaningful for the mount kinds.
    /// </remarks>
    public readonly struct DropAction
    {
        /// <summary>The resolved action kind.</summary>
        public readonly DropActionKind Kind;

        /// <summary>The absolute path of the dropped file.</summary>
        public readonly string Path;

        /// <summary>The storage slot id for the mount kinds, or empty.</summary>
        public readonly string SlotId;

        /// <summary>The unit within the slot for the mount kinds.</summary>
        public readonly int Unit;

        /// <summary>A human-readable description of the resolved action.</summary>
        public readonly string Message;

        /// <summary>
        /// Creates a drop action.
        /// </summary>
        /// <param name="kind">The action kind.</param>
        /// <param name="path">The dropped file path.</param>
        /// <param name="slotId">The storage slot id (mount kinds), or empty.</param>
        /// <param name="unit">The unit within the slot (mount kinds).</param>
        /// <param name="message">A human-readable description.</param>
        public DropAction(DropActionKind kind, string path, string slotId, int unit, string message)
        {
            Kind = kind;
            Path = path;
            SlotId = slotId;
            Unit = unit;
            Message = message;
        }
    }
}
