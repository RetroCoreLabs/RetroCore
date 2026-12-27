//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Diagnostic scanner that locates candidate BDIO / ABSTrans records inside
    /// the shared MPM window by their byte-verified signature.
    /// </summary>
    /// <remarks>
    /// This is the S4-2 live-trace tool: when SINTRAN drives a real BDIO transfer,
    /// the DIOC does not yet know (S2, OPEN) which MPM address the request landed
    /// at. Scanning for the record's signature finds it, so a live capture can
    /// confirm the DSTBL/DMYAD/DNRPG values and pin the NUCLEUS record-base path.
    ///
    /// Signature (all byte-verified, NDInsight domino-nucleus-io/BDIO-DOMINO-DRIVER-CARVE.md):
    ///  - word 2  (DSOW1) == 1        the "abstrans message" marker.
    ///  - word 10 (DSCMD) is a known BDIO function (166B/167B/213B).
    ///  - word 20 (DMYAD high word) has bit 15 set (= bit 31 of the memory-address
    ///    double, always set by DCNVA).
    /// The three together are specific enough that false positives in a live dump
    /// are unlikely; each hit is logged with its decoded fields for confirmation.
    /// </remarks>
    public static class BdioRecordScanner
    {
        /// <summary>
        /// Scan the MPM window (or a sub-range of it) for candidate BDIO record
        /// bases, word-aligned. Returns the byte address of each record's word 0.
        /// </summary>
        /// <param name="mpm">
        /// The MPM window to scan.
        /// </param>
        /// <param name="startByte">
        /// First byte address to scan (rounded down to a word); 0 = window start.
        /// </param>
        /// <param name="endByte">
        /// One past the last byte address to scan; 0 = window end.
        /// </param>
        /// <returns>
        /// Byte addresses of candidate record word-0 (DSVER) positions.
        /// </returns>
        public static List<uint> Scan(MpmWindow mpm, uint startByte = 0, uint endByte = 0)
        {
            var hits = new List<uint>();
            if (mpm == null || !mpm.IsConfigured)
                return hits;

            uint lo = startByte == 0 ? mpm.Start : startByte;
            uint hi = endByte == 0 ? mpm.Start + mpm.Size : endByte;

            // A record must fit its whole verified header (MinWords) inside the range.
            uint span = (uint)(BdioRecord.MinWords * 2);
            if (hi < lo + span)
                return hits;

            for (uint b = lo & ~1u; b + span <= hi; b += 2)
            {
                if (!LooksLikeRecord(mpm, b))
                    continue;
                hits.Add(b);
                LogHit(mpm, b);
            }
            return hits;
        }

        /// <summary>
        /// True when the words at <paramref name="recordByteBase"/> match the BDIO
        /// record signature (DSOW1 marker + known function + DMYAD bit 31).
        /// </summary>
        /// <param name="mpm">
        /// The MPM window.
        /// </param>
        /// <param name="recordByteBase">
        /// Candidate record word-0 byte address.
        /// </param>
        /// <returns>
        /// True if the candidate matches the signature.
        /// </returns>
        public static bool LooksLikeRecord(MpmWindow mpm, uint recordByteBase)
        {
            if (mpm == null || !mpm.ContainsWord(recordByteBase + (uint)((BdioRecord.MinWords - 1) * 2)))
                return false;

            // word 2 = DSOW1 "abstrans message" marker == 1.
            if (mpm.ReadWord(recordByteBase + (uint)(BdioRecord.WordDsOw1 * 2)) != 1)
                return false;

            // word 10 = DSCMD is a known BDIO function.
            ushort cmd = mpm.ReadWord(recordByteBase + (uint)(BdioRecord.WordDsCmd * 2));
            if (cmd != (ushort)BdioFunction.Read
                && cmd != (ushort)BdioFunction.Write
                && cmd != (ushort)BdioFunction.Compare)
                return false;

            // word 20 = DMYAD high word must have bit 15 set (bit 31 of the double).
            ushort dmyadHi = mpm.ReadWord(recordByteBase + (uint)(BdioRecord.WordDmyAd * 2));
            return (dmyadHi & 0x8000) != 0;
        }

        // Log one matched record with its decoded fields (confirmation aid).
        private static void LogHit(MpmWindow mpm, uint recordByteBase)
        {
            System.Span<ushort> words = stackalloc ushort[BdioRecord.MinWords];
            mpm.ReadWords(recordByteBase, words);
            BdioRecord r = BdioRecord.Decode(words);
            Logger.Log(
                $"BdioRecordScanner: candidate @0x{recordByteBase:X8} "
                + $"fn={r.Function} disk={r.DiskBlockAddress} mem=0x{r.MemoryByteAddress:X8} pages={r.PageCount}",
                Logger.LogLevel.Device);
        }
    }
}
