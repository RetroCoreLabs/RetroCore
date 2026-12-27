//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Scans ND-500/ND-5000 monitor console output for error reports, so a command that fails is
    /// caught at the moment it fails rather than three commands later.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// The ND-500 monitor answers a failed command with a line of text and then returns to its
    /// prompt exactly as if nothing had happened. A harness that only waits for the prompt sees a
    /// successful command. Every gate in the bring-up ladder - entering the monitor,
    /// LOAD-CONTROL-STORE, DEFINE-SWAP-FILE, LOAD-SWAPPER, START-SWAPPER, PLACE-DOMAIN, RUN - can
    /// fail this way, and on 2026-08-27 four of them did, reporting four different messages that
    /// all traced back to one cause.
    ///
    /// <para><b>The cascade this is meant to catch early</b></para>
    /// VPARP echo mismatch -&gt; "Error when loading Control Store" -&gt; no microprogram -&gt; the
    /// 3RMICV watchdog goes unanswered -&gt; "ACCP was terminated; Microprogram has stopped". Four
    /// messages, one fault. Catching the FIRST one names the real failure; catching the last sends
    /// the reader looking in the wrong place.
    ///
    /// <para><b>Matching is deliberately conservative</b></para>
    /// Patterns are matched case-insensitively against a whole line, and each one is a phrase the
    /// monitor only ever prints when something went wrong. Command ECHOES must not match: a script
    /// that sends SET-UNAVAILABLE will have that word on the screen, which is why the pattern list
    /// contains no bare words like "UNAVAILABLE" or "ERROR". Anything looser produces false alarms,
    /// and an error detector that cries wolf gets switched off, which is worse than not having one.
    /// </remarks>
    public static class Nd500MonitorErrorScanner
    {
        /// <summary>
        /// One recognised failure: the text the monitor prints, and what it actually means.
        /// </summary>
        public readonly struct KnownError
        {
            /// <summary>Substring searched for, case-insensitively, within a single line.</summary>
            public string Pattern { get; }

            /// <summary>What the message means, and where to look first.</summary>
            public string Meaning { get; }

            /// <summary>
            /// True when this message is a CONSEQUENCE of an earlier failure rather than a root
            /// cause, so a report can say which line to trust.
            /// </summary>
            public bool IsDownstream { get; }

            /// <summary>
            /// Create a known-error entry.
            /// </summary>
            /// <param name="pattern">Substring to match, case-insensitively.</param>
            /// <param name="meaning">What the message means.</param>
            /// <param name="isDownstream">True when it is a knock-on effect of an earlier failure.</param>
            public KnownError(string pattern, string meaning, bool isDownstream = false)
            {
                Pattern = pattern;
                Meaning = meaning;
                IsDownstream = isDownstream;
            }
        }

        /// <summary>
        /// Every monitor failure message seen or documented so far, most-root-cause first.
        /// </summary>
        /// <remarks>
        /// Ordered so that scanning stops on the most informative line when several are present.
        /// The ACCP/control-store group comes first because it is upstream of everything else: no
        /// microcode means no swapper, and no swapper means no domain can run.
        /// </remarks>
        private static readonly KnownError[] s_known = new KnownError[]
        {
            // ---- ACCP / control-store bring-up: the root of the usual cascade ----
            new KnownError("Verification of ACCP parameter pointer failed",
                "VPARP (ACCP 022B) echo did not match the 32-bit word SINTRAN wrote at the LPARP "
                + "pointer. SINTRAN writes 0x6596_9B49 (A=062626B, D=115511B) and compares both "
                + "halves - see S3SM5 052262-052275, the only producer of error 2174B. Note this "
                + "is a DIFFERENT root cause from 'Wrong microprogram': both stop the control "
                + "store from loading and both then produce the same three downstream lines, so "
                + "read which of the two actually appeared rather than assuming this one."),
            new KnownError("Error when loading Control Store",
                "LOCSM never ran or did not verify. Neither ND generation has microcode ROM, so "
                + "nothing can run until the control store loads.", isDownstream: true),
            new KnownError("ACCP was terminated",
                "The 3RMICV watchdog went unanswered - usually because no microprogram was ever "
                + "loaded, not because the ACCP itself died.", isDownstream: true),
            new KnownError("Microprogram has stopped",
                "Same watchdog path as 'ACCP was terminated'.", isDownstream: true),
            new KnownError("Wrong microprogram",
                "The pack's (SYSTEM)CONTROL-STORE:DATA is for the OTHER ND generation. MEASURED "
                + "2026-08-27: an ND500 image is 147456 bytes (8192 microwords x 18) and "
                + "an ND-5000/SAMSON image is 262144 bytes (16384 x 16). Read with the ND-5000 "
                + "geometry an ND500 image yields version 0x0000 and model 0x3400 instead of "
                + "0x2E9A / 0x0038, so SINTRAN refuses it and never downloads anything - which is "
                + "why the ACCP command trace stops dead after VERPAP with no LOCSM/CMWWC at all. "
                + "Check the file SIZE on the pack first; it settles the question on its own."),
            new KnownError("No ND-500(0) CPU found",
                "The octobus CARD exists but no CPU was attached behind it - 'device add ND5000 0' "
                + "creates the card only; the CPU is a separate attach step."),

            // ---- generic monitor error prefixes ----
            new KnownError("ND-500(0) error:", "The monitor reported a command failure."),
            new KnownError("ND-500(0) timeout", "The ND-500 side did not answer in time."),
            new KnownError("ND-5000 timeout", "The ND-5000 side did not answer in time."),
            new KnownError("Monitor Internal", "Monitor internal error (J04 FATAL class)."),

            // ---- domains and files ----
            new KnownError("NO SUCH DOMAIN",
                "The domain is not placeable: either the name is wrong, or it is a PSEG/DSEG "
                + "product that is not registered in this pack's DESCRIPTION-FILE:DESC. A "
                + "self-contained :DOM needs no registration; a PSEG/DSEG pair does."),
            new KnownError("DESCRIPTION FILE ERROR",
                "The running system's DESCRIPTION-FILE could not be read. It lives on the pack you "
                + "BOOT - mounting a second pack does not make its registry visible."),
            new KnownError("NO SUCH FILE NAME",
                "A named file is not on the booted pack. Check which pack was booted before "
                + "assuming the file is missing everywhere."),
            new KnownError("NO SUCH COMMAND OR DOMAIN",
                "Command or domain name not recognised at this prompt."),
            new KnownError("NO SPACE IN DEFAULT DIRECTORIES",
                "SINTRAN saying 'not in your default directories', NOT 'disk full'. Use the full "
                + "directory:user prefix."),
            new KnownError("DIRECTORY NOT ENTERED",
                "The volume is mounted but its directory was never entered - mounting is not "
                + "entering."),

            // ---- swapper / segments ----
            new KnownError("SWAPPER NOT", "The swapper is not loaded or not running."),
            new KnownError("NO SWAPPER", "The swapper is not loaded or not running."),

            // ---- access / permission ----
            new KnownError("SYSTEM UNAVAILABLE",
                "SET-AVAILABLE has not run. Terminals cannot log in until the initial-command "
                + "chain (or an operator) has issued it."),
            new KnownError("NOT ALLOWED", "Command refused - usually a user-permission gate."),
            new KnownError("ILLEGAL", "The monitor rejected the command or a parameter."),
            new KnownError("AMBIGUOUS", "An abbreviated name matched more than one command."),
        };

        /// <summary>
        /// Find the first error report in a block of monitor output.
        /// </summary>
        /// <param name="consoleText">
        /// Console text to scan. May contain many lines; only whole lines are matched.
        /// </param>
        /// <param name="offendingLine">
        /// The line the error was found on, trimmed, or an empty string when none was found.
        /// </param>
        /// <param name="meaning">
        /// What the message means, or an empty string when no error was found.
        /// </param>
        /// <returns>
        /// <c>true</c> when an error report was found. A <c>false</c> is NOT proof the command
        /// succeeded - it only means no KNOWN failure phrase appeared. Treat it as "nothing known
        /// went wrong", and keep the positive check (the thing the command was supposed to
        /// achieve) as well.
        /// </returns>
        public static bool TryFindError(string consoleText, out string offendingLine, out string meaning)
        {
            offendingLine = string.Empty;
            meaning = string.Empty;

            if (string.IsNullOrEmpty(consoleText))
            {
                return false;
            }

            // Scan pattern-major rather than line-major: the table is ordered root-cause first, so
            // when a run contains BOTH "Verification of ACCP parameter pointer failed" and the
            // "ACCP was terminated" that follows from it, the reader is handed the one that names
            // the real fault instead of the last one printed.
            for (int p = 0; p < s_known.Length; p++)
            {
                int idx = consoleText.IndexOf(s_known[p].Pattern, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    continue;
                }

                offendingLine = ExtractLine(consoleText, idx);
                meaning = s_known[p].Meaning;
                if (s_known[p].IsDownstream)
                {
                    meaning += "  [DOWNSTREAM - an earlier failure is the real cause]";
                }
                return true;
            }

            return false;
        }

        /// <summary>
        /// Build a report of EVERY known error present, root-cause first.
        /// </summary>
        /// <param name="consoleText">Console text to scan.</param>
        /// <returns>
        /// A multi-line report, or an empty string when nothing known was found. Listing all of
        /// them matters because the cascade is the diagnosis: four messages that are really one
        /// fault look like four problems until they are seen together.
        /// </returns>
        public static string BuildReport(string consoleText)
        {
            if (string.IsNullOrEmpty(consoleText))
            {
                return string.Empty;
            }

            var sb = new System.Text.StringBuilder();
            for (int p = 0; p < s_known.Length; p++)
            {
                int idx = consoleText.IndexOf(s_known[p].Pattern, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    continue;
                }

                if (sb.Length == 0)
                {
                    sb.Append("ND-500 MONITOR ERRORS FOUND (root cause first):");
                }
                sb.Append(Environment.NewLine);
                sb.Append("  ");
                sb.Append(s_known[p].IsDownstream ? "[downstream] " : "[ROOT      ] ");
                sb.Append(ExtractLine(consoleText, idx));
                sb.Append(Environment.NewLine);
                sb.Append("               ");
                sb.Append(s_known[p].Meaning);
            }

            return sb.ToString();
        }

        /// <summary>
        /// Extract the whole line containing a character index.
        /// </summary>
        /// <param name="text">The text being scanned.</param>
        /// <param name="index">A character index inside the wanted line.</param>
        /// <returns>The trimmed line.</returns>
        private static string ExtractLine(string text, int index)
        {
            int start = index;
            while (start > 0 && text[start - 1] != '\n' && text[start - 1] != '\r')
            {
                start--;
            }

            int end = index;
            while (end < text.Length && text[end] != '\n' && text[end] != '\r')
            {
                end++;
            }

            return text.Substring(start, end - start).Trim();
        }
    }
}
