# DocFX — Per-Package API Documentation

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\docs\docfx.md`

Every `RetroCoreLabs.*` package in this folder ships a self-contained
[DocFX](https://dotnet.github.io/docfx/) site under `<pkg>/docfx/` that
renders the package's XML doc comments into a browsable static site. The
site is per-package by design — no cross-package references — because
each package is intended to eventually migrate to its own GitHub repo
under `github.com/RetroCoreLabs/`, where it has to stand alone.

Coverage: **74 / 74 `RetroCoreLabs.*` src packages** have a DocFX site
that builds clean (0 warnings, 0 errors). Verified by
`scripts\build-docfx-all.ps1`.

---

## Per-package layout

Each package's `docfx/` folder contains six tracked files:

```
<pkg>/
├── docfx/
│   ├── docfx.json        DocFX config; metadata.src points only at
│   │                     the local src/<pkg>.csproj — no cross-package refs
│   ├── index.md          Landing page
│   ├── toc.yml           Top-level navigation
│   ├── README.md         Local-build instructions + post-migration URL
│   ├── api/
│   │   └── index.md      API reference landing
│   └── .gitignore        Ignores _site/, generated api/*.yml, obj/
└── src/
    └── <pkg>.csproj      Source of XML docs (already there)
```

Generated artefacts (NOT tracked):

- `<pkg>/docfx/_site/` — the rendered static site (HTML + CSS + JS + search index).
- `<pkg>/docfx/api/*.yml` — DocFX metadata (one YAML file per type).
- `<pkg>/docfx/obj/` — DocFX intermediate cache.

---

## Local build

Prerequisite (one-time):

```powershell
dotnet tool install -g docfx
```

Then, for a single package:

```powershell
cd src\Machines\Sun\RetroCore.Machines.Sun3
docfx docfx/docfx.json --serve
```

The `--serve` flag boots a local web server at <http://localhost:8080/>.
Drop the flag for a one-shot build into `<pkg>/docfx/_site/`.

For every package at once (validates the whole ecosystem):

```powershell
pwsh src\eng\scripts\build-docfx-all.ps1
```

Filter to a substring when iterating on one area:

```powershell
pwsh src\eng\scripts\build-docfx-all.ps1 -Filter Chips
pwsh src\eng\scripts\build-docfx-all.ps1 -Filter Sun3
```

Exit code is non-zero when any package fails. Failures print the offending
package name + the first matching `error`/`fail` lines from DocFX output.

---

## Adding DocFX to a new package

When `_template` is forked into a new `RetroCoreLabs.*` package:

```powershell
pwsh src\eng\scripts\add-docfx-to-package.ps1 `
    -PackageDirectory Nuget\RetroCore.Chips.MyNewChip
```

The script writes the six canonical files. It refuses to overwrite an
existing `docfx/` folder unless `-Force` is supplied. The friendly title
in browser tabs is derived from the package name (e.g.
`RetroCore.Chips.Mostek` → "RetroCore Emulation Chips
Mostek"); manually edit `<pkg>/docfx/docfx.json` if a different display
name is wanted.

---

## GitHub Pages publishing

Every package also ships a dormant GitHub Actions workflow at
`<pkg>/.github/workflows/docs.yml` that will auto-publish the DocFX
site to GitHub Pages on push to `master` once the package extracts to
its own GitHub repo. The workflow does nothing here (no Actions runner
in this monorepo) but is shipped in-place so extraction → first push →
live site needs zero manual configuration beyond a single Settings
toggle. Full design and migration sequence in
[`docfx-publish-plan.md`](docfx-publish-plan.md).

Three things the workflow does at runtime that the local-build does NOT:

1. Copies `README.md` over `docfx/index.md` (the local stub is replaced
   by the real README as the landing page).
2. Copies `CHANGELOG.md` (when present) into `docfx/changelog.md` and
   adds it to the top nav.
3. Mirrors `docs/*.md` (when present) into `docfx/docs/` and generates a
   sub-nav for it.

None of those injected files are committed; the source tree stays
clean. The published site is rich; the local build (`docfx
docfx/docfx.json`) remains a fast API-only preview.

Workflow regeneration:

```powershell
pwsh src\eng\scripts\sync-docs-workflow.ps1          # sweep all 74 packages + _template
pwsh src\eng\scripts\sync-docs-workflow.ps1 -Filter Sun3
```

The canonical workflow YAML lives as a here-string inside the sync
script — single source of truth, drift-proof by construction.

## What's NOT done

The DocFX sites are **local-build only inside this monorepo**. The
following are deliberately deferred until each package extracts to its
own GitHub repo:

- **No CI publish from this monorepo.** The `<pkg>/.github/workflows/docs.yml`
  workflows are dormant here; they activate the moment the package
  becomes its own GitHub repo and gets a runner.
- **No GitHub Pages URLs yet.** The `globalMetadata._gitContribute.repo`
  field points at `https://github.com/RetroCoreLabs/<pkg>` for each
  package; those repos don't exist yet, so the "Edit this page" link
  + post-migration URL in `<pkg>/docfx/README.md` are placeholders.
- **No cross-package linking.** Intentional — see top of this doc. If a
  type from another package is referenced in XML docs, DocFX will render
  it as plain text (the `cref` target is unresolvable inside the
  per-package metadata window).
- **README relative-link audit.** Most `<pkg>/README.md` files reference
  paths that only exist inside this monorepo (e.g.
  `../../docs/architecture.md`). Once the README becomes the
  published landing page in a standalone repo, those links 404. A
  per-package audit + fix is required before extraction. Tracked in
  [`docfx-publish-plan.md`](docfx-publish-plan.md) §7.1.

---

## Implementation history

Phase D of the original A→D plan. Status as of 2026-06-05:

- 47 packages had DocFX sites from earlier sessions (the original
  `RetroCore.Abstractions/docfx/` was the reference
  pattern).
- 27 packages were missing — generated in bulk via
  `add-docfx-to-package.ps1` (commit `8423b84c7`).
- All 74 sites verified to build with 0 warnings, 0 errors.

Files added in commit `8423b84c7`:

- `src/eng/scripts/add-docfx-to-package.ps1` — per-package generator.
- `src/eng/scripts/build-docfx-all.ps1` — all-package validator.
- 27 × `<pkg>/docfx/` folders × 6 files each = 162 generated files.

---

## Related docs

- [`architecture.md`](architecture.md) — overall package layer / dependency rules.
- [`docs\PACKAGE-STANDARD.md`](../PACKAGE-STANDARD.md) — naming + folder
  conventions every package follows; DocFX layout is part of this standard.
- [`getting-started.md`](getting-started.md) — full new-package workflow,
  including the DocFX step.
