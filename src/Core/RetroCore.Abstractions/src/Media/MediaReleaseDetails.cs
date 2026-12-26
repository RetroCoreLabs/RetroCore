//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Media
{
    /// <summary>
    /// What is known about a release beyond its listing: the machine model and CPU it was made
    /// for, what players rated it, and its genres.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The listing fields (title, publisher, year, category) come from the site that holds the
    /// files. These come from elsewhere and are added after the search: the model and CPU from the
    /// emulator the site runs the release in (the Internet Archive's <c>emulator</c> field, mapped
    /// through the shared media metadata file), the rating and genres from a ratings database
    /// matched on platform, title and year.
    /// </para>
    /// <para>
    /// Every field may be empty; nothing is guessed. <see cref="None"/> is the value for a release
    /// nobody has added anything to.
    /// </para>
    /// </remarks>
    public sealed class MediaReleaseDetails
    {
        /// <summary>
        /// Creates the details.
        /// </summary>
        /// <param name="emulator">
        /// The emulator the site runs the release in, as the site names it (<c>pce-macplus</c>), or empty.
        /// </param>
        /// <param name="model">
        /// The machine model that emulator is (<c>Macintosh Plus</c>), or empty.
        /// </param>
        /// <param name="cpu">
        /// The CPU of that model (<c>68000</c>, <c>PowerPC 601</c>), or empty.
        /// </param>
        /// <param name="rating">
        /// The rating, or null when no database rated it.
        /// </param>
        /// <param name="genres">
        /// The genres the ratings database gives, or null for none.
        /// </param>
        public MediaReleaseDetails(string emulator, string model, string cpu, MediaRating? rating, string[]? genres)
        {
            Emulator = emulator ?? string.Empty;
            Model = model ?? string.Empty;
            Cpu = cpu ?? string.Empty;
            Rating = rating;
            Genres = genres ?? Array.Empty<string>();
        }

        /// <summary>
        /// Details with nothing in them.
        /// </summary>
        public static MediaReleaseDetails None { get; } = new MediaReleaseDetails(string.Empty, string.Empty, string.Empty, null, null);

        /// <summary>
        /// The emulator the site runs the release in, as the site names it; empty when unknown.
        /// </summary>
        public string Emulator { get; }

        /// <summary>
        /// The machine model that emulator is; empty when unknown.
        /// </summary>
        public string Model { get; }

        /// <summary>
        /// The CPU the release was made for; empty when unknown.
        /// </summary>
        public string Cpu { get; }

        /// <summary>
        /// What players rated it, or null.
        /// </summary>
        public MediaRating? Rating { get; }

        /// <summary>
        /// The genres, possibly empty.
        /// </summary>
        public string[] Genres { get; }

        /// <summary>
        /// The same details with the model and CPU set.
        /// </summary>
        /// <param name="model">
        /// The machine model.
        /// </param>
        /// <param name="cpu">
        /// The CPU.
        /// </param>
        /// <returns>
        /// A copy.
        /// </returns>
        public MediaReleaseDetails WithMachine(string model, string cpu)
        {
            return new MediaReleaseDetails(Emulator, model, cpu, Rating, Genres);
        }

        /// <summary>
        /// The same details with a rating and genres set.
        /// </summary>
        /// <param name="rating">
        /// The rating, or null.
        /// </param>
        /// <param name="genres">
        /// The genres, or null.
        /// </param>
        /// <returns>
        /// A copy.
        /// </returns>
        public MediaReleaseDetails WithRating(MediaRating? rating, string[]? genres)
        {
            return new MediaReleaseDetails(Emulator, Model, Cpu, rating, genres);
        }
    }
}
