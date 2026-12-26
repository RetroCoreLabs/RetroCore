//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// Declares one ROM a card needs (an option ROM, a DSP program), with the same fields as a
    /// machine's ROM slot.
    /// </summary>
    /// <remarks>
    /// The ROM is found under the name card id, a dot, and <see cref="Slot"/> (for example
    /// <c>sb20.dsp</c>, see <see cref="IsaCardRoms.SlotName"/>), so the existing ROM overrides
    /// work for cards too (<c>--rom:sb20.dsp=PATH</c>, or a line in <c>roms.override.json</c>).
    /// The machine looks for the file in its own ROM folder, then in the ROM folder shared by the
    /// PC cards (<see cref="IsaCardRoms.SharedFolderName"/>), both with their subfolders, and
    /// hands what it found to the card. See the ISA design, section 3, in the shared
    /// architecture documents.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class IsaCardRomAttribute : Attribute
    {
        /// <summary>
        /// Declares a ROM slot of the card.
        /// </summary>
        /// <param name="slot">
        /// The slot's short name, unique on the card (for example <c>bios</c> or <c>dsp</c>).
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="slot"/> is empty.
        /// </exception>
        public IsaCardRomAttribute(string slot)
        {
            if (string.IsNullOrWhiteSpace(slot))
            {
                throw new ArgumentException("A card ROM needs a slot name.", nameof(slot));
            }
            Slot = slot;
            Files = Array.Empty<string>();
            Sizes = Array.Empty<int>();
            Md5 = Array.Empty<string>();
        }

        /// <summary>
        /// Gets the slot's short name.
        /// </summary>
        public string Slot { get; }

        /// <summary>
        /// Gets or sets the file names searched for, in order.
        /// </summary>
        public string[] Files { get; set; }

        /// <summary>
        /// Gets or sets the accepted file sizes in bytes; empty accepts any size.
        /// </summary>
        public int[] Sizes { get; set; }

        /// <summary>
        /// Gets or sets the accepted MD5 sums (lower-case hex); empty skips the check.
        /// </summary>
        public string[] Md5 { get; set; }

        /// <summary>
        /// Gets or sets whether the card cannot work without this ROM.
        /// </summary>
        public bool Required { get; set; } = true;

        /// <summary>
        /// Gets or sets what the ROM is, in plain words.
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the ROM's short name in plain words, which starts the line the machine
        /// configuration window shows for the card (for example "DSP program found: PATH").
        /// Empty means "ROM".
        /// </summary>
        public string ShortName { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the command that makes the file when it is not shipped (for example
        /// <c>pwsh src/eng/scripts/build-sb-dsp-rom.ps1</c>); empty when there is none. It is
        /// named in the text that says the ROM is missing.
        /// </summary>
        public string BuildCommand { get; set; } = string.Empty;
    }
}
