# README + CHANGELOG Standards

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\docs\readme-standards.md`
**Related:** [`docfx.md`](docfx.md), [`docfx-publish-plan.md`](docfx-publish-plan.md).

Every `RetroCoreLabs.*` package ships **ONE** `README.md` and **ONE**
`CHANGELOG.md`, both at the package root. That same file is what the
NuGet `.nupkg` ships (via `<PackageReadmeFile>`), what GitHub renders on
the repo home page, and what the workflow injects as the DocFX site's
landing page. One source of truth, no drift.

---

## 1. Template structure

Canonical layout at `src/eng/_template/README.md`. Every package README
ends up matching this shape after the sync scripts run:

```markdown
# <PackageName>

<one-paragraph description of what the package does>

## Installation
```bash
dotnet add package <PackageName>
```

## Usage
```csharp
using <PackageName>;
// example
```

## License
MIT License — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed) -->
…Installation / Usage / License sections injected here if the README
   lacks them as hand-written content…
<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed) -->
…copy-pasteable `gh` CLI command + Pages URL…
<!-- END docfx-pages-setup -->
```

Two managed blocks (each marker-bracketed) sit at the END of the
README. Everything ABOVE them is hand-written package-specific
content — long-form descriptions, architecture notes, usage examples,
boot-status fences, link tables, anything else.

---

## 2. How NuGet actually consumes the README

Every package's `<pkg>/src/<pkg>.csproj` carries:

```xml
<PackageReadmeFile>README.md</PackageReadmeFile>
…
<None Include="..\README.md"    Pack="true" PackagePath="\" />
<None Include="..\CHANGELOG.md" Pack="true" PackagePath="\" />
```

The csproj lives in `<pkg>/src/`, so `..\README.md` resolves to
`<pkg>/README.md`. The `..\` prefix is mandatory — historically the
csprojs pointed at `docs\README.md` (a duplicate at
`<pkg>/src/docs/README.md`) and the two files drifted across 74/74
packages. Consolidated 2026-06-06; the duplicate path no longer exists.

---

## 3. The seven sync + audit scripts

All under `src/eng/scripts/`. Every script is **idempotent** (re-running
with no template change is a no-op) and uses HTML-comment marker
blocks so injected content can be updated verbatim without ever
touching surrounding prose.

| Script | What it does | When to run |
|---|---|---|
| `migrate-readmes-to-root.ps1` | One-shot: rewrites csprojs from `docs\README.md` to `..\README.md`, deletes the `src/docs/README.md` duplicate (root kept), moves orphan `src/docs/CHANGELOG.md` files up, removes empty `src/docs/` folders. | Already executed 2026-06-06; idempotent so re-running is safe. |
| `sync-package-readme-pages-setup.ps1` | Injects the `gh` CLI Pages-enable block at the bottom of every README. Auto-creates a stub README from the csproj `<Description>` when none exists. | After editing the template, or when a new package needs the block. |
| `sync-package-readme-template-sections.ps1` | Injects Installation / Usage / License sections, but only the ones MISSING (skips sections the package already hand-wrote). | After editing the canonical sections inside the script. |
| `sync-docs-workflow.ps1` | Drops the dormant `.github/workflows/docs.yml` into every package + `_template`. | After editing the workflow YAML embedded in the script. |
| `add-docfx-to-package.ps1` | Generates the per-package `docfx/` folder (config + index + toc + readme + api landing). | When a new package is created. |
| `audit-readme-links.ps1` | Flags every link in every README that points at `../`, `_shared/`, sibling packages, or files that don't exist locally. Exit code 1 on findings. | Before extracting any package to its own GitHub repo. |
| `audit-readme-quality.ps1` | Per-package check against the template structure: H1 matches package name, has description, Installation/Usage/License sections present, install command is canonical, no `TEMPLATE_DESCRIPTION` placeholder, has the docfx-pages-setup block. Exit code 1 on any failure. | After running any of the sync scripts. |
| `build-docfx-all.ps1` | Runs `docfx build` on every package. Validates DocFX configs across the ecosystem. | After any sync or template change. |

Convention: every sync script accepts `-Filter <substring>` for targeted
runs and `-PackageDirectory <path>` for single-package mode.

---

## 4. Editing a template, propagating to all packages

The canonical content for both managed blocks lives **inside the sync
script as a PowerShell here-string** — not in a separate template file.
Single source of truth, drift-proof by construction.

To change wording, code-fence content, URLs, etc.:

1. Edit the here-string at the top of the relevant script (e.g.
   `sync-package-readme-template-sections.ps1` for Installation / Usage
   / License copy).
2. Run the script with no args to sweep all packages:
   ```powershell
   pwsh src\eng\scripts\sync-package-readme-template-sections.ps1
   ```
3. Run `audit-readme-quality.ps1` to confirm no regressions.
4. Commit the regenerated READMEs together with the script change so
   reviewers see the propagation.

The marker block surrounds only the auto-managed content. Hand-written
sections OUTSIDE the markers are preserved verbatim across every
re-sweep.

---

## 5. Current audit state (2026-06-06)

```
$ pwsh src\eng\scripts\audit-readme-quality.ps1
Packages scanned     : 78
Packages clean       : 78
Packages with issues : 0
```

```
$ pwsh src\eng\scripts\audit-readme-links.ps1
Packages scanned : 79
Packages clean   : 79
Packages dirty   : 0
Total links      : 187
```

`_template/` is intentionally excluded from the quality audit (it
deliberately carries the `RetroCore.TEMPLATE`
placeholder).

---

## 6. CHANGELOG

Same one-source-of-truth rule applies. Each package has a single
`<pkg>/CHANGELOG.md` at root, packed into the `.nupkg` via the same
`<None Include="..\CHANGELOG.md">` line. The DocFX publish workflow
(see [`docfx-publish-plan.md`](docfx-publish-plan.md) §3.2) copies it
into the published Pages site and adds a top-nav entry. Use whatever
CHANGELOG format you like — Keep a Changelog, conventional commits,
or free-form — there's no audit on its shape.

---

## 7. What's NOT enforced

- **Description quality.** The audit checks that *some* description
  paragraph exists (>20 chars); it doesn't grade the writing. Empty
  csproj `<Description>` tags do produce thin stub READMEs — fix the
  csproj.
- **Usage examples.** The bulk-injected `// Usage examples to be added.`
  placeholder satisfies the audit but doesn't actually teach anyone
  how to use the package. Replacing it with real examples is hand
  work, per package.
- **Cross-package links during the staggered extraction window.**
  Sibling links rewritten to `https://retrocorelabs.github.io/<pkg>/`
  will 404 until that sibling repo is also live. Accepted trade-off
  (see [`docfx-publish-plan.md`](docfx-publish-plan.md) §7).
