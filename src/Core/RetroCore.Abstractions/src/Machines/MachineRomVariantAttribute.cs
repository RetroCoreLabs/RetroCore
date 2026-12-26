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
    /// Names one known version of the chip in a ROM slot (a language version of a character ROM,
    /// for example), so a file holding it can be recognised by its checksum and shown by name.
    /// </summary>
    /// <remarks>
    /// <para>A machine puts one of these on its class for each version it knows, next to the
    /// <see cref="MachineRomAttribute"/> of the slot. <see cref="RomVariantCatalogue"/> reads them
    /// to list the versions present in the machine's ROM folders, and a
    /// <see cref="MachineOptionAttribute"/> with <see cref="MachineOptionAttribute.RomVariants"/>
    /// set turns that list into a dropdown in the configuration window.</para>
    /// <para>A file is recognised as this version when its SHA-1 equals <see cref="Sha1"/>,
    /// whatever its name. A user who has a version that is not declared here can still add it by
    /// naming the file after the slot's usual file with a name put in before the extension
    /// (<c>characters.swedish.bin</c> next to <c>characters.bin</c>); it is then listed under that
    /// name, marked as not known.</para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class MachineRomVariantAttribute : Attribute
    {
        /// <summary>
        /// Declares a known version of the chip in a ROM slot.
        /// </summary>
        /// <param name="slot">
        /// The slot the version belongs to, as named by its <see cref="MachineRomAttribute.Slot"/>.
        /// </param>
        /// <param name="id">
        /// The version's short name, as written in the option (<c>--character-rom=norwegian</c>):
        /// lower case letters, digits and hyphens.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="slot"/> or <paramref name="id"/> is empty.
        /// </exception>
        public MachineRomVariantAttribute(string slot, string id)
        {
            if (string.IsNullOrWhiteSpace(slot))
            {
                throw new ArgumentException("slot is required.", nameof(slot));
            }
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("id is required.", nameof(id));
            }
            Slot = slot;
            Id = id;
        }

        /// <summary>
        /// Gets the slot the version belongs to.
        /// </summary>
        public string Slot { get; }

        /// <summary>
        /// Gets the version's short name, as written in the option.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets or sets the plain name shown in the dropdown, for example <c>Norwegian (325078-02)</c>.
        /// </summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the SHA-1 of the chip's contents, 40 lower case hex digits.
        /// </summary>
        public string Sha1 { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a short plain description of the version: what it is and where it comes from.
        /// </summary>
        public string Description { get; set; } = string.Empty;
    }
}
