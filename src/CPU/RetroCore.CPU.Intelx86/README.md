# RetroCore.CPU.Intelx86

Intel x86 family CPU emulator (8086 / 8088 / 80186 / 80286 / 80386 /
80486, real mode + protected mode). Silicon level is selected at
construction time via the `CpuLevel` ctor parameter. See
`src/docs/README.md` for scope, architecture overview,
**SingleStepTests/8088 conformance status** (99.30 % across ~3 M
cases — **zero unresolved failures**; remaining 21 K cases are
legacy-parity DIV / IDIV undefined-flag tolerance), and re-run
instructions. **Protected-mode architecture** (segmentation,
paging, gates, task switching) is documented in
`docs/protected-mode.md`. See `CHANGELOG.md` for release history
and `TODO.md` for outstanding work.

**Phase C v2 (2026-05-19) COMPLETE — 714 tests passing.**
Protected mode now covers descriptor-walking segmentation
(GDT/LDT), 32-bit paging with PSE/PGE, fault delivery (#GP/#PF/
#NP/#SS/#TS/#DF/triple-fault), CPL transitions with TSS-based
stack switch, conforming code segments, 16- and 32-bit interrupt/
trap/call/task gates, 32-bit IRET with CPL restore, and full
hardware task switching for 32-bit TSS.

**Floating-point unit (2026-11-18):** the i486 DX's on-chip x87 unit can be fitted with
`Cpu8086.FitMathUnit(true)` (80486 only; without it the 486 is the 486 SX). It computes in
the 80-bit format through `RetroCore.Common.SoftFloat`, never through a host
`double`. An unmasked overflow or underflow with a register destination writes the result
with its exponent biased by 24576 and sets ES, the fault following at the next math
instruction (i486 Programmer's Reference Manual 1992, 16.2.5). Code in `src/MathUnit/`, tests
in `tests/Instructions/X87MathUnitTests.cs`, open points in `Nuget/BUGS.md` (the "Intel x87"
rows).

> Renamed from `RetroCore.CPU.Intel8086` in Phase 8
> (2026-05-18). The original 8086 port was the first deliverable;
> Wave 4.5b extended the dispatch table to cover the rest of the
> Intel real-mode family, so the package was renamed to reflect the
> broader scope. Silicon-specific type names (`Cpu8086`,
> `Intel8086Registers`, `RealModeSegmenter`, ...) are deliberately
> retained — mirroring the `Chips.MC68K` family-package pattern.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.Intelx86
```

## Usage

```csharp
using RetroCore.CPU.Intelx86;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.CPU.Intelx86/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.CPU.Intelx86/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.CPU.Intelx86/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
