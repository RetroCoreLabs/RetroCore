# RetroCore.Common

Tier 1 shared utilities for the RetroCoreLabs Emulation ecosystem.

## What's in here

- `Logger` — **purpose-built static logger for hardware / CPU / device debug output**, ported from the monorepo. Not a web-app logger; do not try to bridge it to `Microsoft.Extensions.Logging`.
  - **Hardware-oriented levels**: `Opcodes`, `CPU`, `Device`, `Machine`, `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Fatal`.
  - **Destinations**: `Disabled`, `Console`, `Trace` (DebugView), `Event` (in-process subscribers), `File` (under local-app-data trace folder). `Nats` enum value retained for API compat, routes to no-op until a transport extension is added.
  - **Address context**: every log call can attach a memory address for CPU/opcode tracing, formatted per the current `Numeric` presentation.
  - **Partial-line writes**: `Logger.LogC` / `Logger.DbgC` emit without trailing newline for byte-by-byte terminal tracing.
  - **Separate `Dbg` channel**: interactive debugger output is routed through `Logger.Dbg(...)` with its own destination + level, independent of source-code logging.
  - **Zero-overhead when disabled**: an `(int)lvl < (int)Level` branch at the top of each call — no virtual dispatch, no boxing, no allocation on filtered-out paths. Designed for `Opcodes`-level tracing that may fire millions of times per second.
- `Memory/MemoryLimitMonitor` + `ProcessMemory` — the one memory check of the window app, retrocore-cli and the test runs (default 4 GB, private bytes, warning at 75 %). The rule and the settings: `docs/architecture/memory-limit.md`.
- `Numeric` — `TryParseUInt32` with retro-system formats (`$hex`, `0xhex`, `0123` octal, `d1234` decimal), `Num2Str` overloads (byte/word/long/ulong/long), `NumericPresentation` enum, `Num2SignedString`.

## Depends on

- `RetroCore.Abstractions`

No other NuGet dependencies. In particular **no dependency on `Microsoft.Extensions.Logging.Abstractions`** — hardware debug logging has different requirements than web-app structured logging (branch-predictable hot-path filter, address context, partial-line writes, hardware-specific level categories), and bridging the two adds cost with no benefit.

## License

MIT — see [LICENSE](LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Common
```

## Usage

```csharp
using RetroCore.Common;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Common/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Common/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Common/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
