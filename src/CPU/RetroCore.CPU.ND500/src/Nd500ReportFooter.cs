//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// One-line completeness footers for ND-500 diagnostic reports, so every report states
    /// whether it is showing everything it recorded.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists.</b> A report that can contradict itself eventually will, and
    /// nothing in its output says which number to distrust. Several reports in this tree already
    /// print their own completeness by hand - the page-fault census prints
    /// <c>[buckets reconcile]</c>, the growable counter prints <c>[counts agree]</c>, the
    /// recording watch prints <c>dropped=</c>, the instruction trace says whether it wrapped -
    /// and every one of those exists because a plausible wrong number was once read as fact.
    /// Three files doing it is a habit; a helper makes it the convention.</para>
    /// <para><b>The failures these footers name.</b> A ring that WRAPPED is showing its tail, not
    /// its beginning, and reads as "it was always broken" when the onset simply scrolled out
    /// (measured 2026-08-25). A first-N cap that FILLED is showing the boot, not the failure. A
    /// count that disagrees with its own buckets means one of the two is lying - and a table that
    /// says so is worth more than one that looks tidy.</para>
    /// <para><b>Not a verdict.</b> These print what the instrument knows about itself. They do
    /// not interpret. A reader who sees <c>WRAPPED</c> still has to decide what it means for the
    /// question being asked.</para>
    /// </remarks>
    public static class Nd500ReportFooter
    {
        /// <summary>
        /// Footer for a RING - a buffer that overwrites its oldest entry when full.
        /// </summary>
        /// <param name="shown">Entries currently held and about to be printed.</param>
        /// <param name="recorded">Total entries ever recorded, including evicted ones.</param>
        /// <param name="capacity">Ring length.</param>
        /// <returns>
        /// <c>[all N recorded]</c> when nothing was lost, otherwise
        /// <c>[WRAPPED - showing the LAST n of N; the first m are gone]</c>.
        /// </returns>
        public static string Ring(int shown, long recorded, int capacity)
        {
            if (recorded <= capacity) return $"[all {recorded} recorded, ring holds {capacity}]";
            return $"[WRAPPED - showing the LAST {shown} of {recorded}; the first {recorded - capacity} are gone]";
        }

        /// <summary>
        /// Footer for a FIRST-N list - a buffer that keeps the earliest entries and counts the rest.
        /// </summary>
        /// <param name="shown">Entries held.</param>
        /// <param name="dropped">Entries that did not fit.</param>
        /// <returns>
        /// <c>[complete]</c> when nothing was dropped, otherwise a line saying this is the HEAD
        /// of the story rather than all of it.
        /// </returns>
        public static string FirstN(int shown, long dropped)
        {
            if (dropped <= 0) return $"[complete - {shown} recorded, none dropped]";
            return $"[FIRST {shown} ONLY - {dropped} more not recorded; this is the head, not all of it]";
        }

        /// <summary>
        /// Footer for a count that should equal the sum of its own breakdown.
        /// </summary>
        /// <param name="total">The headline count.</param>
        /// <param name="sumOfParts">Sum of the per-bucket counts.</param>
        /// <param name="partsName">What the buckets are, for the message.</param>
        /// <returns>
        /// <c>[counts agree]</c>, or a loud line naming both numbers. **When these disagree the
        /// report is lying and neither number may be quoted** - that is the point.
        /// </returns>
        public static string Reconciles(long total, long sumOfParts, string partsName = "buckets")
        {
            if (total == sumOfParts) return "[counts agree]";
            return $"[!! INCONSISTENT - total={total} but {partsName} sum to {sumOfParts}; "
                 + "neither number can be quoted until this is explained !!]";
        }

        /// <summary>
        /// Footer for a value an instrument cannot supply in the current configuration.
        /// </summary>
        /// <param name="why">Short reason, e.g. "no macro CPU on the hardware round".</param>
        /// <returns><c>n/a (why)</c>.</returns>
        /// <remarks>
        /// Print this instead of a blank or a zero. A blank where a number belongs reads as zero,
        /// and zero is a claim - aimed squarely at a reader whose question is whether the thing
        /// happened at all.
        /// </remarks>
        public static string Unavailable(string why) => $"n/a ({why})";

        /// <summary>Appends <see cref="Ring"/> to a builder, preceded by a space.</summary>
        public static StringBuilder AppendRingFooter(this StringBuilder sb, int shown, long recorded, int capacity)
            => sb.Append(' ').Append(Ring(shown, recorded, capacity));

        /// <summary>Appends <see cref="FirstN"/> to a builder, preceded by a space.</summary>
        public static StringBuilder AppendFirstNFooter(this StringBuilder sb, int shown, long dropped)
            => sb.Append(' ').Append(FirstN(shown, dropped));
    }
}
