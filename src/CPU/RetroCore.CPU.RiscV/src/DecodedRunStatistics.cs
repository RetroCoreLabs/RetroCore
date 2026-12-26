//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// Counts from the decoded-run cache (<see cref="CpuRiscV.GetDecodedRunStatistics"/>).
    /// </summary>
    public readonly struct DecodedRunStatistics
    {
        /// <summary>
        /// Times the cache was emptied because it was full.
        /// </summary>
        public readonly long Refills;

        /// <summary>
        /// Runs decoded since the hart was made.
        /// </summary>
        public readonly long Decodes;

        /// <summary>
        /// Runs entered since the hart was made.
        /// </summary>
        public readonly long Entries;

        /// <summary>
        /// Steps taken inside runs since the hart was made.
        /// </summary>
        public readonly long Steps;

        /// <summary>
        /// Runs the cache holds now.
        /// </summary>
        public readonly int Held;

        /// <summary>
        /// Of those, the runs entered at least the asked number of times.
        /// </summary>
        public readonly int Hot;

        /// <summary>
        /// Entries into the hot runs.
        /// </summary>
        public readonly long HotEntries;

        /// <summary>
        /// Steps the hot runs would have taken had each entry run the whole run: an upper bound.
        /// </summary>
        public readonly long HotSteps;

        /// <summary>
        /// Makes the counts.
        /// </summary>
        /// <param name="refills">Times the cache was emptied for being full.</param>
        /// <param name="decodes">Runs decoded.</param>
        /// <param name="entries">Runs entered.</param>
        /// <param name="steps">Steps inside runs.</param>
        /// <param name="held">Runs held now.</param>
        /// <param name="hot">Hot runs held now.</param>
        /// <param name="hotEntries">Entries into the hot runs.</param>
        /// <param name="hotSteps">Upper bound of the steps in hot runs.</param>
        public DecodedRunStatistics(long refills, long decodes, long entries, long steps, int held, int hot, long hotEntries, long hotSteps)
        {
            Refills = refills;
            Decodes = decodes;
            Entries = entries;
            Steps = steps;
            Held = held;
            Hot = hot;
            HotEntries = hotEntries;
            HotSteps = hotSteps;
        }
    }
}
