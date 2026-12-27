//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ConsoleLineClassifier.cs
// PURPOSE: Force EVERY line the emulated SINTRAN console produced to be looked at
//          exactly once, and make an unread line fail the run.
//
//   WHY THIS EXISTS. On 2026-09-04 the eight-program ND-5000 DOM queue was reported
//   as running clean. It was not: not one of the eight programs completed, seven
//   never reached MON 0B, three printed nothing at all, and 22 defects were sitting
//   in logs that had already been declared green. Four of those defects fired in
//   EVERY SINGLE RUN and had been read as background noise for seven investigation
//   sections - among them
//       "ND-5000 timeout: ACCP was terminated; Microprogram has stopped"
//   which lands on the very first @nd-500, before any command is typed.
//
//   The cause was the search method, not the logs. Grepping a 74 MB capture for the
//   thing you suspect can only ever confirm or deny something you already imagined;
//   it cannot show you the thing you did not think of, which is the whole reason you
//   are looking. (Project rule #0b, written down months before it was disobeyed.)
//
//   THE FIX IS TO INVERT THE DEFAULT.
//     old: a console line is ignored unless someone goes looking for it.
//     new: a console line is a FAILURE unless someone has explicitly classified it.
//
//   That turns "ignoring a line" from the thing that happens when nobody looks into
//   an action a person has to consciously take and sign, with a written reason.
//
//   TRACTABILITY - this is what makes it practical rather than aspirational. The
//   eight run logs are ~74 MB each, but they are NOT 600 MB of distinct information.
//   Normalise the literals away (hex, decimal, octal, floats) and the whole corpus
//   collapses to 301 distinct line SHAPES, 191 of them console text, and 130 shapes
//   present in every single run. 191 is a number a person reads once. After that a
//   new run only presents its NEW shapes - usually a handful.
//
//   WHAT THIS DELIBERATELY DOES NOT DO. It does not decide whether a line is bad.
//   A human classifies each shape once, in console-lines.tsv, and a NORMAL verdict
//   must carry a REASON - "looks fine" is not a classification. The classifier only
//   guarantees that no line escapes that decision.
//
//   See E:\Dev\Ronny\ND5000UC\DETECTION.md for the method and
//       E:\Dev\Ronny\ND5000UC\BUGS.md for the defects it is currently tracking.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// The verdict a human has recorded for one normalized console line shape.
    /// </summary>
    public enum ConsoleLineVerdict
    {
        /// <summary>
        /// Nobody has ever classified this shape. This is the default for anything not in
        /// the table, and it is what makes the mechanism work: an unread line fails the run.
        /// </summary>
        Unclassified = 0,

        /// <summary>
        /// Understood, expected and harmless - and the table row carries the reason why.
        /// </summary>
        Normal = 1,

        /// <summary>
        /// Understood, and it is a defect. The row names the BUGS.md entry it belongs to.
        /// </summary>
        KnownBug = 2,
    }

    /// <summary>
    /// One row of the classification table.
    /// </summary>
    /// <remarks>
    /// <para><b>Why the reason is not optional</b></para>
    /// A <see cref="ConsoleLineVerdict.Normal"/> row with an empty <see cref="Reason"/> is
    /// indistinguishable from nobody having thought about it. The loader rejects those, so
    /// the table cannot silently decay back into "ignore everything".
    /// </remarks>
    public sealed class ConsoleLineRule
    {
        /// <summary>
        /// The normalized shape this rule matches, as produced by
        /// <see cref="ConsoleLineClassifier.Normalize"/>.
        /// </summary>
        public string Shape { get; }

        /// <summary>
        /// What a human decided about this shape.
        /// </summary>
        public ConsoleLineVerdict Verdict { get; }

        /// <summary>
        /// For <see cref="ConsoleLineVerdict.KnownBug"/>, the BUGS.md id (for example <c>B2</c>).
        /// Empty for a NORMAL row.
        /// </summary>
        public string BugId { get; }

        /// <summary>
        /// Why this verdict was given. Required, and printed in the report.
        /// </summary>
        public string Reason { get; }

        /// <summary>
        /// Creates a rule.
        /// </summary>
        /// <param name="shape">
        /// The normalized line shape.
        /// </param>
        /// <param name="verdict">
        /// The recorded verdict.
        /// </param>
        /// <param name="bugId">
        /// The BUGS.md id when <paramref name="verdict"/> is a known bug; otherwise empty.
        /// </param>
        /// <param name="reason">
        /// The written justification for the verdict.
        /// </param>
        public ConsoleLineRule(string shape, ConsoleLineVerdict verdict, string bugId, string reason)
        {
            Shape = shape;
            Verdict = verdict;
            BugId = bugId ?? string.Empty;
            Reason = reason ?? string.Empty;
        }
    }

    /// <summary>
    /// What one run's console text amounted to, once every line had been classified.
    /// </summary>
    public sealed class ConsoleClassificationResult
    {
        /// <summary>
        /// Shapes with no rule, with the number of raw lines each covered. Any entry here
        /// fails the run.
        /// </summary>
        public Dictionary<string, int> Unclassified { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>
        /// Known-bug shapes seen, keyed by shape, with occurrence counts.
        /// </summary>
        public Dictionary<string, int> KnownBugHits { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>
        /// Occurrence counts per BUGS.md id, so the report can lead with "B2 x3".
        /// </summary>
        public Dictionary<string, int> BugTotals { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>
        /// Number of raw lines that matched a NORMAL rule.
        /// </summary>
        public int NormalLines { get; set; }

        /// <summary>
        /// Total raw non-blank console lines considered.
        /// </summary>
        public int TotalLines { get; set; }

        /// <summary>
        /// True when nothing was left unread. Known bugs do NOT clear this flag - they are
        /// tracked in BUGS.md and reported loudly, but they are not new information.
        /// </summary>
        public bool AllLinesClassified
        {
            get { return Unclassified.Count == 0; }
        }
    }

    /// <summary>
    /// Normalises console text into line shapes and looks each shape up in a checked-in
    /// classification table.
    /// </summary>
    /// <remarks>
    /// <para><b>The normalisation</b></para>
    /// Literals are what make two occurrences of the same message look different, so they are
    /// replaced by placeholders. The order matters:
    ///  - hex first (<c>0x...</c>), because its digits would otherwise be eaten by the decimal rule.
    ///  - identity hashes (<c>#12345</c>) next, since they change on every run and carry no meaning
    ///    to a classifier.
    ///  - floats before integers, or <c>1.5</c> becomes <c>&lt;N&gt;.&lt;N&gt;</c>.
    ///  - ND octal (<c>377B</c>) before plain integers, because the trailing B is the only thing
    ///    that distinguishes a radix in SINTRAN output. Losing it would merge <c>MON 0B</c>
    ///    (exit) with <c>MON 0</c>, which are not the same event.
    /// </remarks>
    public static class ConsoleLineClassifier
    {
        // Applied in this order. See the class remarks for why the order is load-bearing.
        private static readonly Regex RxHex = new Regex(@"0x[0-9A-Fa-f]+", RegexOptions.Compiled);
        private static readonly Regex RxHash = new Regex(@"#\d+", RegexOptions.Compiled);
        private static readonly Regex RxFloat = new Regex(@"\b\d+\.\d+\b", RegexOptions.Compiled);
        private static readonly Regex RxOctal = new Regex(@"\b\d+B\b", RegexOptions.Compiled);
        private static readonly Regex RxInt = new Regex(@"\b\d+\b", RegexOptions.Compiled);
        private static readonly Regex RxSpace = new Regex(@"\s+", RegexOptions.Compiled);

        /// <summary>
        /// Reduces one raw console line to the shape used as the classification key.
        /// </summary>
        /// <param name="line">
        /// A single raw line of console text.
        /// </param>
        /// <returns>
        /// The normalized shape, or an empty string for a blank line (blank lines are not
        /// classified - they carry no information and would swamp the table).
        /// </returns>
        public static string Normalize(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;

            string l = line.TrimEnd();
            l = RxHex.Replace(l, "<HEX>");
            l = RxHash.Replace(l, "#<N>");
            l = RxFloat.Replace(l, "<F>");
            l = RxOctal.Replace(l, "<OCT>");
            l = RxInt.Replace(l, "<N>");
            l = RxSpace.Replace(l, " ");
            return l.Trim();
        }

        /// <summary>
        /// Loads the classification table from a tab-separated file.
        /// </summary>
        /// <remarks>
        /// Format, one rule per line: <c>shape</c> TAB <c>NORMAL</c>|<c>BUG:&lt;id&gt;</c> TAB <c>reason</c>.
        /// Lines starting with <c>#</c> and blank lines are comments. A row whose reason is empty is
        /// REJECTED rather than accepted quietly - see <see cref="ConsoleLineRule"/>.
        /// </remarks>
        /// <param name="path">
        /// Full path to the table file.
        /// </param>
        /// <returns>
        /// The rules, keyed by shape. Empty when the file does not exist, which makes the very
        /// first run report every shape as unclassified - the intended bootstrap.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when a row is malformed or carries no reason.
        /// </exception>
        public static Dictionary<string, ConsoleLineRule> LoadTable(string path)
        {
            var rules = new Dictionary<string, ConsoleLineRule>(StringComparer.Ordinal);
            if (!File.Exists(path)) return rules;

            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i];
                if (raw.Length == 0) continue;
                if (raw[0] == '#') continue;

                string[] parts = raw.Split('\t');
                if (parts.Length < 3)
                    throw new InvalidDataException(
                        $"{path} line {i + 1}: expected 3 tab-separated fields (shape, verdict, reason), got {parts.Length}.");

                string shape = parts[0].Trim();
                string verdictText = parts[1].Trim();
                string reason = parts[2].Trim();

                if (shape.Length == 0) continue;

                if (reason.Length == 0)
                    throw new InvalidDataException(
                        $"{path} line {i + 1}: every rule must carry a reason. A verdict with no reason is "
                        + "indistinguishable from nobody having looked at the line.");

                ConsoleLineVerdict verdict;
                string bugId = string.Empty;
                if (verdictText.Equals("NORMAL", StringComparison.OrdinalIgnoreCase))
                {
                    verdict = ConsoleLineVerdict.Normal;
                }
                else if (verdictText.StartsWith("BUG:", StringComparison.OrdinalIgnoreCase))
                {
                    verdict = ConsoleLineVerdict.KnownBug;
                    bugId = verdictText.Substring(4).Trim();
                    if (bugId.Length == 0)
                        throw new InvalidDataException(
                            $"{path} line {i + 1}: BUG: verdict must name a BUGS.md id, e.g. BUG:B2.");
                }
                else
                {
                    throw new InvalidDataException(
                        $"{path} line {i + 1}: verdict must be NORMAL or BUG:<id>, got '{verdictText}'.");
                }

                // A duplicate shape means two people classified the same line differently, which is
                // exactly the disagreement worth surfacing rather than resolving by last-one-wins.
                if (rules.ContainsKey(shape))
                    throw new InvalidDataException(
                        $"{path} line {i + 1}: shape already classified earlier in the file: '{shape}'.");

                rules[shape] = new ConsoleLineRule(shape, verdict, bugId, reason);
            }

            return rules;
        }

        /// <summary>
        /// Classifies every line of one run's console text.
        /// </summary>
        /// <param name="consoleText">
        /// The full terminal stream for the run.
        /// </param>
        /// <param name="rules">
        /// The table from <see cref="LoadTable"/>.
        /// </param>
        /// <returns>
        /// The per-run tally.
        /// </returns>
        public static ConsoleClassificationResult Classify(string consoleText, Dictionary<string, ConsoleLineRule> rules)
        {
            var result = new ConsoleClassificationResult();
            if (string.IsNullOrEmpty(consoleText)) return result;

            string[] lines = consoleText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string shape = Normalize(lines[i]);
                if (shape.Length == 0) continue;   // blank lines carry nothing to classify

                result.TotalLines++;

                ConsoleLineRule rule;
                if (!rules.TryGetValue(shape, out rule))
                {
                    int seen;
                    result.Unclassified.TryGetValue(shape, out seen);
                    result.Unclassified[shape] = seen + 1;
                    continue;
                }

                if (rule.Verdict == ConsoleLineVerdict.Normal)
                {
                    result.NormalLines++;
                    continue;
                }

                int hits;
                result.KnownBugHits.TryGetValue(shape, out hits);
                result.KnownBugHits[shape] = hits + 1;

                int total;
                result.BugTotals.TryGetValue(rule.BugId, out total);
                result.BugTotals[rule.BugId] = total + 1;
            }

            return result;
        }

        /// <summary>
        /// Renders the classification report.
        /// </summary>
        /// <remarks>
        /// <para><b>Ordering is deliberate</b></para>
        /// Unclassified lines come first, then known bugs, then the normal count. The report is
        /// meant to be printed at the TOP of a run's output, because the failure that started all
        /// this was putting the good news in a tidy table and the bad news three paragraphs below
        /// it. A caveat separated from the claim it qualifies is a hidden caveat.
        /// </remarks>
        /// <param name="result">
        /// The tally from <see cref="Classify"/>.
        /// </param>
        /// <param name="rules">
        /// The table, used to print each known bug's recorded reason.
        /// </param>
        /// <returns>
        /// The report text.
        /// </returns>
        public static string BuildReport(ConsoleClassificationResult result, Dictionary<string, ConsoleLineRule> rules)
        {
            var sb = new StringBuilder();
            sb.AppendLine("===== CONSOLE CLASSIFICATION REPORT =====");
            sb.AppendLine($"console lines considered : {result.TotalLines}");
            sb.AppendLine($"UNCLASSIFIED shapes      : {result.Unclassified.Count}");
            sb.AppendLine($"known-bug lines          : {result.KnownBugHits.Count} shapes");
            sb.AppendLine($"normal lines             : {result.NormalLines}");
            sb.AppendLine();

            if (result.Unclassified.Count > 0)
            {
                sb.AppendLine("--- UNCLASSIFIED - nobody has ever looked at these lines. THIS FAILS THE RUN. ---");
                sb.AppendLine("Classify each one in Emulated.Tests\\ND100\\console-lines.tsv as NORMAL (with a");
                sb.AppendLine("reason) or BUG:<id> (with a BUGS.md entry). Do not classify NORMAL to make it quiet.");
                foreach (var kv in result.Unclassified)
                    sb.AppendLine($"  x{kv.Value,-6} {kv.Key}");
                sb.AppendLine();
            }

            if (result.BugTotals.Count > 0)
            {
                sb.AppendLine("--- KNOWN BUGS FIRING IN THIS RUN (see BUGS.md) ---");
                foreach (var kv in result.BugTotals)
                    sb.AppendLine($"  {kv.Key,-6} x{kv.Value}");
                sb.AppendLine();
                sb.AppendLine("  detail:");
                foreach (var kv in result.KnownBugHits)
                {
                    ConsoleLineRule rule;
                    string why = rules.TryGetValue(kv.Key, out rule) ? rule.Reason : string.Empty;
                    sb.AppendLine($"  x{kv.Value,-6} {kv.Key}");
                    if (why.Length > 0) sb.AppendLine($"           -> {why}");
                }
                sb.AppendLine();
                sb.AppendLine("  A run with known-bug lines in it is NOT a clean run, whatever else passed.");
                sb.AppendLine();
            }

            if (result.Unclassified.Count == 0 && result.BugTotals.Count == 0)
                sb.AppendLine("every console line is classified, and no known-bug line fired.");

            sb.AppendLine("=========================================");
            return sb.ToString();
        }
    }
}
