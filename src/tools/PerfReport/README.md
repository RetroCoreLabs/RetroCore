# PerfReport — RetroCore CPU performance aggregator

Aggregates `perf-history.jsonl` files written by every CPU package under
`Nuget/RetroCore.CPU.*/perf/` and emits a Markdown or CSV
throughput dashboard.

Each CPU package writes its own JSONL via `PerfHarness.RunAndRecord(...)`
during `dotnet test --filter Category=Performance`. This tool walks the
repo for those files and produces one table per processor model so readings
from a dev machine don't get mixed with CI.

## Usage

```powershell
# From the repo root — writes Markdown to stdout
dotnet run --project src\tools\PerfReport

# Markdown to file
dotnet run --project src\tools\PerfReport -- --format=markdown --output=perf-report.md

# CSV for spreadsheet ingestion
dotnet run --project src\tools\PerfReport -- --format=csv --output=perf.csv

# Only show runs on one processor model
dotnet run --project src\tools\PerfReport -- --processor="Intel(R) Core(TM) i7-12700"

# Only show runs from one CPU package
dotnet run --project src\tools\PerfReport -- --cpu=MC6809

# Only runs since a given date
dotnet run --project src\tools\PerfReport -- --since=2026-04-01
```

## Refreshing the data

```powershell
# Run every CPU package's perf gate — appends one line per benchmark to the JSONL
foreach ($sln in Get-ChildItem Nuget\RetroCore.CPU.*\*.sln) {
  dotnet test $sln.FullName --filter Category=Performance -c Release --nologo
}

# Regenerate the report
dotnet run --project src\tools\PerfReport -- --output=perf-report.md
```

## Output shape

One table per processor model, rows per `(package, variant, benchmark)`:

| CPU package | Variant | Benchmark | Latest instr/sec | Median instr/sec | ns/instr | Samples | Last run |
|-------------|---------|-----------|------------------:|------------------:|---------:|--------:|----------|
| `CPU.Z80` | `Z80` | `TightLoopNOP` | 25.6 M | 25.4 M | 39.00 | 7 | 2026-04-18 |
| `CPU.MC6809` | `MC6809` | `TightLoopNOP` | 14.2 M | 14.1 M | 70.19 | 3 | 2026-04-18 |

## Notes

- Median is across the last **10 matching runs** on the same processor — matches `PerfRecorder.MaximumHistorySamples`.
- Throughput columns use `M` / `k` suffixes in Markdown; CSV uses raw numbers for spreadsheet math.
- The tool walks up from the current working directory looking for a `Nuget\` folder — override with `--repo-root=PATH`.
- No `System.Text.Json` dependency — hand-parses the JSONL so it stays a trim-friendly single-file publish.
