//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The branch cache of the MC68060, for counting time only.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> M68060 User's Manual, sections 1.2 and 5.11: 256 entries in sets of four, found by the address of
    /// the branch before translation, with "a five-state prediction model based on past execution history".</para>
    /// <para><b>ASSUMPTION</b>, because the manual does not say what the five states are or how they follow each
    /// other:</para>
    ///  - One state is "not there". The other four are a count from 0 to 3, one up for each time the branch is taken and one
    ///    down for each time it is not. At 2 and 3 it is predicted as taken.
    ///  - A branch comes in when it runs for the first time, at 2 when it is taken and at 1 when it is not.
    ///  - The set is chosen by bits 7 to 2 of the address, and its four places are filled in turn.
    /// </remarks>
    internal sealed class Mc68060BranchCache
    {
        private const int Sets = 64;
        private const int Ways = 4;
        private const int MostTaken = 3;
        private const int Taken = 2;

        // Bit 0 of an address is 0 for every branch: it holds the privilege here. 1 is for an empty place.
        private const uint Supervisor = 1;
        private const byte Empty = 0xFF;

        private readonly uint[] _addresses = new uint[Sets * Ways];
        private readonly byte[] _counts = new byte[Sets * Ways];
        private readonly byte[] _next = new byte[Sets];

        /// <summary>
        /// What the cache says of a branch.
        /// </summary>
        internal enum Prediction
        {
            /// <summary>
            /// The branch is not in the cache.
            /// </summary>
            None,

            /// <summary>
            /// It will not be taken.
            /// </summary>
            NotTaken,

            /// <summary>
            /// It will be taken.
            /// </summary>
            Taken,
        }

        /// <summary>
        /// Makes an empty cache.
        /// </summary>
        public Mc68060BranchCache()
        {
            Clear(onlyUser: false);
        }

        /// <summary>
        /// Takes the entries out: all of them, or those of user mode (CABC and CUBC of CACR, section 5.1).
        /// </summary>
        /// <param name="onlyUser">
        /// Whether those of supervisor mode stay.
        /// </param>
        public void Clear(bool onlyUser)
        {
            for (int place = 0; place < _counts.Length; place++)
            {
                if (!onlyUser || (_addresses[place] & Supervisor) == 0) _counts[place] = Empty;
            }
        }

        /// <summary>
        /// Gives the prediction for a branch, and learns from what it did.
        /// </summary>
        /// <param name="address">
        /// The address of the branch.
        /// </param>
        /// <param name="isSupervisor">
        /// Whether it ran in supervisor mode.
        /// </param>
        /// <param name="isTaken">
        /// Whether it was taken.
        /// </param>
        /// <returns>
        /// The prediction from before it ran.
        /// </returns>
        public Prediction Predict(uint address, bool isSupervisor, bool isTaken)
        {
            uint tag = isSupervisor ? address | Supervisor : address;
            int set = (int)(address >> 2) & (Sets - 1);
            int first = set * Ways;
            for (int place = first; place < first + Ways; place++)
            {
                byte count = _counts[place];
                if (count == Empty || _addresses[place] != tag) continue;
                if (isTaken && count < MostTaken) _counts[place]++;
                else if (!isTaken && count > 0) _counts[place]--;
                return count >= Taken ? Prediction.Taken : Prediction.NotTaken;
            }

            int chosen = first + _next[set];
            _next[set] = (byte)((_next[set] + 1) % Ways);
            _addresses[chosen] = tag;
            _counts[chosen] = (byte)(isTaken ? Taken : Taken - 1);
            return Prediction.None;
        }
    }
}
