//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// One version of a ROM slot's chip found on disk: its short name, what to call it, and the file
    /// that holds it.
    /// </summary>
    /// <remarks>
    /// Made by <see cref="RomVariantCatalogue.FindPresent"/>. The slot's usual file is always one
    /// of them (<see cref="IsUsualFile"/>), even when it is missing, so a dropdown always has the
    /// machine's own default to go back to.
    /// </remarks>
    public sealed class RomVariantChoice
    {
        /// <summary>
        /// Initializes a new <see cref="RomVariantChoice"/>.
        /// </summary>
        /// <param name="id">
        /// The short name, as written in the option.
        /// </param>
        /// <param name="label">
        /// The plain name for a dropdown.
        /// </param>
        /// <param name="description">
        /// One plain sentence about the version and its file.
        /// </param>
        /// <param name="path">
        /// The file's full path, or null when the file is missing.
        /// </param>
        /// <param name="sha1">
        /// The file's SHA-1, lower case hex; empty when there is no file.
        /// </param>
        /// <param name="data">
        /// The file's contents; empty when there is no file.
        /// </param>
        /// <param name="isKnown">
        /// True when the checksum is one the machine declares.
        /// </param>
        /// <param name="isUsualFile">
        /// True for the slot's usual file.
        /// </param>
        public RomVariantChoice(string id, string label, string description, string? path, string sha1, byte[] data, bool isKnown, bool isUsualFile)
        {
            Id = id ?? string.Empty;
            Label = label ?? string.Empty;
            Description = description ?? string.Empty;
            Path = path;
            Sha1 = sha1 ?? string.Empty;
            Data = data ?? Array.Empty<byte>();
            IsKnown = isKnown;
            IsUsualFile = isUsualFile;
        }

        /// <summary>
        /// Gets the short name, as written in the option (<c>default</c>, <c>norwegian</c>, ...).
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets the plain name for a dropdown, for example <c>Norwegian (325078-02)</c>.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Gets one plain sentence about the version and the file it is in.
        /// </summary>
        public string Description { get; }

        /// <summary>
        /// Gets the full path of the file, or null when it is missing.
        /// </summary>
        public string? Path { get; }

        /// <summary>
        /// Gets the file's SHA-1 as 40 lower case hex digits, or an empty string when there is no file.
        /// </summary>
        public string Sha1 { get; }

        /// <summary>
        /// Gets the file's contents; empty when there is no file.
        /// </summary>
        public byte[] Data { get; }

        /// <summary>
        /// Gets a value indicating whether the checksum is one the machine declares
        /// (<see cref="MachineRomVariantAttribute"/>).
        /// </summary>
        public bool IsKnown { get; }

        /// <summary>
        /// Gets a value indicating whether this is the slot's usual file (the value
        /// <see cref="RomVariantCatalogue.DefaultChoice"/>).
        /// </summary>
        public bool IsUsualFile { get; }
    }
}
