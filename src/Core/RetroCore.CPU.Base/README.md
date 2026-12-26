# RetroCore.CPU.Base

Per-domain base for the RetroCoreLabs Emulation CPU.* family of packages.

## What's in here (v0.1.0)

Shared self-contained pieces that every concrete CPU package wants:

- **Runtime enums** — `IrqType`, `StopMode`, `BlockingState`, `BreakpointType`.
- **`InstructionFlags`** + `InstructionFlagsHelper` — cross-architecture instruction-metadata flags used for call-stack tracking, CFG construction, and data-flow analysis. Full behavioural docstrings preserved from `Emulated.HW`.
- **`BreakPoint`** — small data class for identifying a debugger breakpoint.

## What's *not* in here (deferred to a follow-up port)

- `CpuBase` (3100-line wrapper) and `RegistersBase` (reflection-driven register metadata).
- `IDisassembler` + `DisassemblyResult` / `DisassemblyResultPool` — transitively pull in `FetchedInstructionBase` / `InstructionBase` from `Emulated.HW`.
- `IBreakpointManager` / `AdvancedBreakpoint` — currently coupled to `Emulated.DAP`. Will land once the DAP extraction plan is complete.

These stay in `Emulated.HW\Common\CPU\` until the first native CPU (ND-100, Z80, MOS6502, …) is migrated to a NuGet package. The existing `CPU.MC68K`, `CPU.SPARC`, `CPU.PowerPC` packages do not inherit from `CpuBase` — they are standalone — so shipping CPU.Base without it does not block them.

## Depends on

- `RetroCore.Abstractions`
- `RetroCore.Common`

## License

MIT — see [LICENSE](LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.Base
```

## Usage

```csharp
using RetroCore.CPU.Base;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.CPU.Base/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.CPU.Base/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.CPU.Base/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
