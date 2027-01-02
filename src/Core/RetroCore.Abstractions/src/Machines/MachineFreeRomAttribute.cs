//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Names a free file that fills a ROM slot and can be fetched from its own project, such as
    /// EmuTOS for the Atari ST.
    /// </summary>
    /// <remarks>
    /// <para>A machine puts one on its class next to the <see cref="MachineRomAttribute"/> of the
    /// slot. A program offers to fetch a ROM only where one of these stands. The file is never part
    /// of the program: it is fetched when the user asks for it.</para>
    /// <para><see cref="Url"/> must name one fixed version, never "latest": the bytes are compared
    /// with <see cref="Sha256"/>, and any other file is refused. Only put a file here that the
    /// machine has been started with.</para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class MachineFreeRomAttribute : Attribute
    {
        /// <summary>
        /// Declares a free file for a ROM slot.
        /// </summary>
        /// <param name="slot">
        /// The slot it fills, as named by its <see cref="MachineRomAttribute.Slot"/>.
        /// </param>
        /// <param name="name">
        /// What the file is, with its version, for the user: <c>EmuTOS 1.4</c>.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="slot"/> or <paramref name="name"/> is empty.
        /// </exception>
        public MachineFreeRomAttribute(string slot, string name)
        {
            if (string.IsNullOrWhiteSpace(slot))
            {
                throw new ArgumentException("slot is required.", nameof(slot));
            }
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("name is required.", nameof(name));
            }
            Slot = slot;
            Name = name;
        }

        /// <summary>
        /// Gets the slot the file fills.
        /// </summary>
        public string Slot { get; }

        /// <summary>
        /// Gets what the file is, with its version.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets or sets the licence, in words: <c>GNU GPL version 2</c>.
        /// </summary>
        public string License { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the project's own page, where the source code is.
        /// </summary>
        public string ProjectUrl { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the address the file is fetched from, of one fixed version.
        /// </summary>
        public string Url { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the file's full name inside the zip file at <see cref="Url"/>, or empty when
        /// <see cref="Url"/> is the file itself.
        /// </summary>
        public string ArchiveMember { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the name the file is stored under in the machine's ROM folder. It must be one
        /// of the slot's <see cref="MachineRomAttribute.Files"/>, so that the machine finds it.
        /// </summary>
        public string FileName { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the file's size in bytes.
        /// </summary>
        public int Size { get; set; }

        /// <summary>
        /// Gets or sets the file's SHA-256, lower case hex.
        /// </summary>
        public string Sha256 { get; set; } = string.Empty;

        /// <summary>
        /// Gets every free file a machine class names, in the order they stand.
        /// </summary>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <returns>
        /// The files; empty when the class names none.
        /// </returns>
        public static IReadOnlyList<MachineFreeRomAttribute> ForMachine(Type machineType)
        {
            ArgumentNullException.ThrowIfNull(machineType);
            return (MachineFreeRomAttribute[])machineType.GetCustomAttributes(typeof(MachineFreeRomAttribute), inherit: false);
        }

        /// <summary>
        /// Finds the free file a machine class names for a slot.
        /// </summary>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <param name="slot">
        /// The slot name; case does not matter.
        /// </param>
        /// <returns>
        /// The file, or null when no free one is known.
        /// </returns>
        public static MachineFreeRomAttribute? Find(Type machineType, string slot)
        {
            IReadOnlyList<MachineFreeRomAttribute> all = ForMachine(machineType);
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i];
                }
            }
            return null;
        }
    }
}
