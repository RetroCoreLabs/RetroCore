//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// The swapper-to-ND-100 function codes carried in <c>SWPFU</c> on a MON 377B, with their
    /// names and expected argument counts.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// The harness logs <c>SWPFU</c> as a bare number, so a reader has to remember that 4 is the
    /// page allocation and 2 is the disk transfer. Every discussion of these runs then talks in
    /// names while every log talks in digits, and the two are matched by hand each time.
    ///
    /// <para><b>Source</b></para>
    /// <c>SWPDECODER</c> (MP:913) dispatches <c>SWPFU</c> when it is less than or equal to
    /// <c>SWFMAX</c> = 6; anything larger falls through to the fatal arm. Names, argument counts
    /// and the per-function behaviour are carved in
    /// <c>N5SWAP-SWMSG-FIELD-DOSSIER-RELAY-2026-08-17.md</c> and
    /// <c>ND500-MAILBOX-MESSAGE-CATALOG.md</c>:
    ///  - 0 ESWPFATAL - the fatal arm; no argument count.
    ///  - 1 LNEWSWAP, 4 args - start current work, find the next requester.
    ///  - 2 LSWPAGE, 7 args - the disk transfer, and the dominant code by volume.
    ///  - 3 LPRSUSPEND - NEVER USED; the real routine is "Suspend proc. not implemented" and goes
    ///    straight to the fatal arm, so seeing this code at all is itself the finding.
    ///  - 4 LALLOPAGE, 6 args - allocate a new page to the file.
    ///  - 5 LDATREADY, 3 args - copy the swapper message to the requester and restart it.
    ///  - 6 LCLTSB, 2 args - clear the multi-CPU TSB.
    ///
    /// <para><b>What this does NOT do</b></para>
    /// It names a code; it does not validate one. A wrong argument count is reported, never
    /// corrected, because the guest's own value is the measurement.
    /// </remarks>
    public static class SintranSwapperFunction
    {
        /// <summary>
        /// The largest code <c>SWPDECODER</c> dispatches. Anything above this takes the fatal arm.
        /// </summary>
        public const int SwfMax = 6;

        private static readonly string[] Names =
        {
            "ESWPFATAL",
            "LNEWSWAP",
            "LSWPAGE",
            "LPRSUSPEND",
            "LALLOPAGE",
            "LDATREADY",
            "LCLTSB",
        };

        /// <summary>
        /// Expected argument count per code, or -1 where the carve records none.
        /// </summary>
        private static readonly int[] ArgCounts = { -1, 4, 7, -1, 6, 3, 2 };

        /// <summary>
        /// Gets the carved name of a swapper function code.
        /// </summary>
        /// <param name="code">
        /// The <c>SWPFU</c> value as the guest wrote it.
        /// </param>
        /// <returns>
        /// The name, or a marker naming the code when it is outside the dispatched range - a code
        /// above <see cref="SwfMax"/> is not an error here, it is what the machine took the fatal
        /// arm on.
        /// </returns>
        public static string Name(int code)
        {
            if (code < 0 || code > SwfMax)
            {
                return $"UNKNOWN({code}) - above SWFMAX, takes the fatal arm";
            }
            return Names[code];
        }

        /// <summary>
        /// Gets the argument count the carve records for a code.
        /// </summary>
        /// <param name="code">
        /// The <c>SWPFU</c> value as the guest wrote it.
        /// </param>
        /// <returns>
        /// The expected count, or -1 when the carve records none for this code.
        /// </returns>
        public static int ExpectedArgCount(int code)
        {
            if (code < 0 || code > SwfMax)
            {
                return -1;
            }
            return ArgCounts[code];
        }

        /// <summary>
        /// Renders a code for a log line, and flags an argument count that disagrees with the
        /// carve.
        /// </summary>
        /// <param name="code">
        /// The <c>SWPFU</c> value as the guest wrote it.
        /// </param>
        /// <param name="argCount">
        /// The argument count actually seen, or -1 when the caller did not observe one.
        /// </param>
        /// <returns>
        /// A short string naming the code, with a mismatch marker when
        /// <paramref name="argCount"/> differs from the carved value.
        /// </returns>
        public static string Describe(int code, int argCount = -1)
        {
            string text = $"{code}={Name(code)}";
            int expected = ExpectedArgCount(code);
            if (argCount >= 0 && expected >= 0 && argCount != expected)
            {
                text += $" [argc {argCount}, carve says {expected}]";
            }
            if (code == 3)
            {
                text += " [NEVER USED - the routine is not implemented and goes to the fatal arm]";
            }
            return text;
        }
    }
}
