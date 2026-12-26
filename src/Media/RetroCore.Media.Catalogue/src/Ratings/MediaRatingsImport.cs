//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Media.Catalogue.Ratings
{
    /// <summary>
    /// What one ratings import did: each platform file written, with its title and rating counts,
    /// and each platform the media metadata names that the database does not have.
    /// </summary>
    /// <remarks>
    /// Made by <see cref="LaunchBoxRatingsImporter.ImportForMetadata"/>, so the <c>media.ratings.import</c>
    /// command and the metadata window report the same numbers from the same code.
    /// </remarks>
    public sealed class MediaRatingsImport
    {
        private readonly List<Platform> _platforms = new List<Platform>();

        private readonly List<string> _missing = new List<string>();

        /// <summary>
        /// Creates an empty result.
        /// </summary>
        /// <param name="database">
        /// The ratings database, such as <c>launchbox</c>.
        /// </param>
        public MediaRatingsImport(string database)
        {
            Database = database ?? throw new ArgumentNullException(nameof(database));
        }

        /// <summary>
        /// The ratings database.
        /// </summary>
        public string Database { get; }

        /// <summary>
        /// The platform files written, in the order they were written.
        /// </summary>
        public IReadOnlyList<Platform> Platforms => _platforms;

        /// <summary>
        /// The platform names the media metadata gives for this database that the database does not have.
        /// </summary>
        public IReadOnlyList<string> Missing => _missing;

        /// <summary>
        /// How long the import took, in milliseconds.
        /// </summary>
        public long ElapsedMilliseconds { get; set; }

        /// <summary>
        /// Records one platform file.
        /// </summary>
        /// <param name="platform">
        /// The platform's name in the database.
        /// </param>
        /// <param name="titles">
        /// The titles in the file.
        /// </param>
        /// <param name="rated">
        /// How many of them have a rating.
        /// </param>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <param name="bytes">
        /// Its size.
        /// </param>
        public void AddPlatform(string platform, int titles, int rated, string path, long bytes)
        {
            _platforms.Add(new Platform(platform, titles, rated, path, bytes));
        }

        /// <summary>
        /// Records a platform name the database does not have.
        /// </summary>
        /// <param name="platform">
        /// The name as the media metadata gives it.
        /// </param>
        public void AddMissing(string platform)
        {
            _missing.Add(platform);
        }

        /// <summary>
        /// One platform file an import wrote.
        /// </summary>
        public sealed class Platform
        {
            /// <summary>
            /// Creates the record.
            /// </summary>
            /// <param name="name">
            /// The platform's name in the database.
            /// </param>
            /// <param name="titles">
            /// The titles in the file.
            /// </param>
            /// <param name="rated">
            /// How many have a rating.
            /// </param>
            /// <param name="path">
            /// The file.
            /// </param>
            /// <param name="bytes">
            /// Its size.
            /// </param>
            public Platform(string name, int titles, int rated, string path, long bytes)
            {
                Name = name;
                Titles = titles;
                Rated = rated;
                Path = path;
                Bytes = bytes;
            }

            /// <summary>
            /// The platform's name in the database.
            /// </summary>
            public string Name { get; }

            /// <summary>
            /// The titles in the file.
            /// </summary>
            public int Titles { get; }

            /// <summary>
            /// How many have a rating.
            /// </summary>
            public int Rated { get; }

            /// <summary>
            /// The file.
            /// </summary>
            public string Path { get; }

            /// <summary>
            /// Its size in bytes.
            /// </summary>
            public long Bytes { get; }
        }
    }
}
