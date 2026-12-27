# RetroCore.CPU.MOS6502

MOS Technology 6502 and WDC 65C02 CPU emulator package.

See `src/docs/README.md` (the packed NuGet readme) for current port status and variant coverage. Authoritative layout and coding rules for this package live in:

- `..\docs\PACKAGE-STANDARD.md` (§6.12 + §6.12a — dual-surface registers, typed Registers / Instructionset / Disassembler fields, non-virtual `ExecuteOne()`).
- `..\..\DOCS\CSharp_Coding_Standards.md`
- `..\..\DOCS\CpuEmulation_CodingStandards.md`

## Cycle / bus-trace accuracy

[`cycle-fix.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/CPU/RetroCore.CPU.MOS6502/cycle-fix.md) — status and plan for per-cycle bus accuracy against
the Tom Harte SingleStepTests corpus. **Final state is 256/256 opcodes correct**
(~2.56M cases); the per-cycle bus trace is exact for **96/256** opcodes. The doc maps
the 160 diverging opcodes by root cause (missing internal "dummy" cycles), describes
the bus-validation test harness, and lays out the fix approaches with value/risk.
Current decision: measure + document only — no in-tree machine needs sub-instruction
bus timing yet.

## Build

From this folder:

```
dotnet build RetroCore.CPU.MOS6502.sln
```

## Test

```
dotnet test RetroCore.CPU.MOS6502.sln
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.MOS6502
```

## Usage

```csharp
using RetroCore.CPU.MOS6502;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.CPU.MOS6502/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.CPU.MOS6502/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.CPU.MOS6502/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
