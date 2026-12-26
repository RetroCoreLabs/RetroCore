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
    /// What players thought of a release: a score, how many votes it rests on, and which
    /// database said so.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every source is put on one scale, 0 to 100, so releases rated by different databases can
    /// be sorted together: LaunchBox's community rating of 0 to 5 is multiplied by 20, IGDB's 0 to
    /// 100 is kept as it is. The source's own number is kept beside it, so a host can show what the
    /// database itself shows.
    /// </para>
    /// <para>
    /// A rating is never made up: a release no database rated has no rating, and sorts after every
    /// rated one.
    /// </para>
    /// </remarks>
    public sealed class MediaRating
    {
        /// <summary>
        /// Creates a rating.
        /// </summary>
        /// <param name="score">
        /// The score on the common 0 to 100 scale.
        /// </param>
        /// <param name="votes">
        /// How many votes the score rests on, or 0 when the source does not say.
        /// </param>
        /// <param name="source">
        /// The database's id, such as <c>launchbox</c>.
        /// </param>
        /// <param name="sourceScore">
        /// The score as the source states it, such as <c>4.08</c> out of 5.
        /// </param>
        /// <param name="sourceId">
        /// The release's id in that database, or empty.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// When <paramref name="score"/> is outside 0 to 100 or <paramref name="votes"/> is negative.
        /// </exception>
        public MediaRating(double score, int votes, string source, double sourceScore, string sourceId)
        {
            if (double.IsNaN(score) || score < 0 || score > 100)
            {
                throw new ArgumentOutOfRangeException(nameof(score), "A rating is 0 to 100 on the common scale.");
            }
            if (votes < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(votes));
            }
            Score = score;
            Votes = votes;
            Source = source ?? string.Empty;
            SourceScore = sourceScore;
            SourceId = sourceId ?? string.Empty;
        }

        /// <summary>
        /// The score, 0 to 100.
        /// </summary>
        public double Score { get; }

        /// <summary>
        /// How many votes the score rests on; 0 when the source does not say.
        /// </summary>
        public int Votes { get; }

        /// <summary>
        /// The database's id, such as <c>launchbox</c>.
        /// </summary>
        public string Source { get; }

        /// <summary>
        /// The score as the database states it.
        /// </summary>
        public double SourceScore { get; }

        /// <summary>
        /// The release's id in the database, or empty.
        /// </summary>
        public string SourceId { get; }

        /// <summary>
        /// The score as stars out of five with one decimal, for example <c>4.1</c>.
        /// </summary>
        public double Stars => Math.Round(Score / 20.0, 1);
    }
}
