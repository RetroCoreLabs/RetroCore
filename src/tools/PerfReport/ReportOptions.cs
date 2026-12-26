// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code

using System;
using System.Globalization;

namespace RetroCore.Tools.PerfReport;

/// <summary>
/// Output format selected by <c>--format=</c>.
/// </summary>
internal enum ReportFormat
{
    /// <summary>GitHub-flavoured Markdown with one table per processor model.</summary>
    Markdown,

    /// <summary>Comma-separated values — one row per (cpu, benchmark, processor) bucket.</summary>
    Csv,
}

/// <summary>
/// Parsed command-line options for <see cref="Program"/>. Kept as a
/// record-like class so the <c>Parse</c> factory can mutate fields during
/// argument walking then hand back an immutable-by-convention view.
/// </summary>
internal sealed class ReportOptions
{
    /// <summary>Output format — Markdown unless <c>--format=csv</c>.</summary>
    public ReportFormat Format { get; private set; } = ReportFormat.Markdown;

    /// <summary>Optional file to write to; <c>null</c> means stdout.</summary>
    public string? OutputPath { get; private set; }

    /// <summary>Case-insensitive substring filter applied to <c>PerfRecord.ProcessorId</c>.</summary>
    public string? ProcessorFilter { get; private set; }

    /// <summary>Case-insensitive substring filter applied to <c>PerfRecord.CpuPackage</c>.</summary>
    public string? CpuFilter { get; private set; }

    /// <summary>Lower-bound timestamp — records with <c>TimestampUtc</c> earlier than <c>SinceUtc</c> are excluded.</summary>
    public DateTime? SinceUtc { get; private set; }

    /// <summary>Override for repo-root discovery — useful for running from a non-default CWD.</summary>
    public string? RepoRoot { get; private set; }

    /// <summary>True when <c>--help</c> was passed — <see cref="Program.Main"/> prints usage and exits.</summary>
    public bool ShowHelp { get; private set; }

    /// <summary>
    /// Walk <paramref name="args"/>, set matching fields, return the
    /// resulting options. Unknown arguments are silently ignored — this is
    /// a local tool, not a production CLI.
    /// </summary>
    public static ReportOptions Parse(string[] args)
    {
        ReportOptions o = new ReportOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--help" || arg == "-h" || arg == "/?")
            {
                o.ShowHelp = true;
                continue;
            }

            string? value = SplitValue(arg, out string? name);
            if (name == null) continue;

            switch (name)
            {
                case "--format":
                    if (string.Equals(value, "csv", StringComparison.OrdinalIgnoreCase)) o.Format = ReportFormat.Csv;
                    else if (string.Equals(value, "markdown", StringComparison.OrdinalIgnoreCase)) o.Format = ReportFormat.Markdown;
                    break;
                case "--output":
                case "--out":
                    o.OutputPath = value;
                    break;
                case "--processor":
                    o.ProcessorFilter = value;
                    break;
                case "--cpu":
                case "--package":
                    o.CpuFilter = value;
                    break;
                case "--since":
                    if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime parsed))
                    {
                        o.SinceUtc = parsed;
                    }
                    break;
                case "--repo-root":
                    o.RepoRoot = value;
                    break;
            }
        }
        return o;
    }

    /// <summary>
    /// Split an argument of form <c>--key=value</c>. When there's no '='
    /// character, <paramref name="name"/> is the whole argument and the
    /// return value is <c>null</c> (a boolean-style flag).
    /// </summary>
    private static string? SplitValue(string arg, out string? name)
    {
        int eq = arg.IndexOf('=');
        if (eq < 0)
        {
            name = arg;
            return null;
        }
        name = arg.Substring(0, eq);
        return arg.Substring(eq + 1);
    }
}
