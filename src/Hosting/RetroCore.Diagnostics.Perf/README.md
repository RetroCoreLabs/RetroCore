# RetroCore.Diagnostics.Perf

Top-level cross-CPU performance reporter and regression gate for the
RetroCoreLabs Emulation ecosystem.

## What it does

Scans every `RetroCore.CPU.*/perf/perf-history.jsonl` file under
`Nuget/`, reads the latest run from each, classifies it against each CPU's own
`perf/perf-baseline.json`, and produces a single consolidated report:

```
Cross-CPU 1M-instruction perf report  (2026-04-16 12:34:56 UTC)
================================================================================
RetroCore.CPU.PowerPC  G3_750    57,915,952 instr/sec  [Improvement]
RetroCore.CPU.SPARC    MB86900   48,221,310 instr/sec  [WithinTolerance]
RetroCore.CPU.MC68K    M68000    23,104,778 instr/sec  [Regression]  ← investigate
================================================================================
```

The test **fails** when any CPU's latest run is a `Regression` against its own
baseline. This catches cases where a change to `CpuBase`, `RegistersBase`, or
the dispatch-table scaffolding silently hurts multiple CPUs at once — which a
per-package test would miss because each CPU looks green on its own when judged
against a recently-updated baseline.

## Design notes

- **No project references.** The test reads perf-history.jsonl files directly
  so the gate stays independent of the very infrastructure it audits.
- **No System.Text.Json dependency.** JSONL files are single-line objects; a
  few `IndexOf` calls extract the fields needed. Keeps the test fast and
  removes a failure surface.
- **Fresh-repo friendly.** When no perf files exist yet (e.g., after a clean
  clone, before any perf test has run) the gate skips with a diagnostic message
  rather than hard-failing.

## Running

```bash
# Run just this gate:
dotnet test src/Hosting/RetroCore.Diagnostics.Perf/tests/RetroCore.Diagnostics.Perf.Tests.csproj

# Inspect the aggregated history directly:
find Nuget -name perf-history.jsonl -exec cat {} \;
```

## License

MIT

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Diagnostics.Perf
```

## Usage

```csharp
using RetroCore.Diagnostics.Perf;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Diagnostics.Perf/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Diagnostics.Perf/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Diagnostics.Perf/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
