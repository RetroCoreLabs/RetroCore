//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// One platform of the shared media metadata: the machines that make it up, their CPU, and
    /// the platform's name in each ratings database.
    /// </summary>
    public sealed class MediaPlatform
    {
        /// <summary>
        /// Creates a platform.
        /// </summary>
        /// <param name="name">
        /// The platform's name, such as <c>Commodore 64</c>; the key an overlay replaces it by.
        /// </param>
        /// <param name="machines">
        /// The <c>[Machine]</c> ids that belong to it.
        /// </param>
        /// <param name="cpu">
        /// The CPU of those machines, as the CPU families name it (<c>68000</c>), or empty.
        /// </param>
        /// <param name="ratings">
        /// The platform's name in each ratings database, by database id (<c>launchbox</c>).
        /// </param>
        public MediaPlatform(string name, string[] machines, string cpu, IReadOnlyDictionary<string, string> ratings)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Machines = machines ?? Array.Empty<string>();
            Cpu = cpu ?? string.Empty;
            Ratings = ratings ?? new Dictionary<string, string>();
        }

        /// <summary>
        /// The platform's name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The <c>[Machine]</c> ids that belong to it.
        /// </summary>
        public string[] Machines { get; }

        /// <summary>
        /// The CPU of its machines, or empty.
        /// </summary>
        public string Cpu { get; }

        /// <summary>
        /// The platform's name in each ratings database, by database id.
        /// </summary>
        public IReadOnlyDictionary<string, string> Ratings { get; }

        /// <summary>
        /// The platform's name in one ratings database.
        /// </summary>
        /// <param name="database">
        /// The database id, such as <c>launchbox</c>.
        /// </param>
        /// <returns>
        /// The name, or null when the database has no such platform.
        /// </returns>
        public string? RatingsName(string database)
        {
            return Ratings.TryGetValue(database, out string? name) && name.Length > 0 ? name : null;
        }

        /// <summary>
        /// True when <paramref name="machineId"/> is one of this platform's machines.
        /// </summary>
        /// <param name="machineId">
        /// A <c>[Machine]</c> id; compared without regard to case.
        /// </param>
        /// <returns>
        /// True when it belongs here.
        /// </returns>
        public bool Has(string machineId)
        {
            for (int i = 0; i < Machines.Length; i++)
            {
                if (string.Equals(Machines[i], machineId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
