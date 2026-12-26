# DocFX → GitHub Pages Publishing — Plan

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\docs\docfx-publish-plan.md`
**Status:** PLAN — awaiting approval, no code written yet.
**Related:** [`docfx.md`](docfx.md) (current local-build DocFX setup).

---

## 0. Goal

When each `RetroCoreLabs.*` package extracts from this monorepo into its
own GitHub repository under `github.com/RetroCoreLabs/`, the repo must
auto-publish its API documentation site to GitHub Pages on every push to
`master`. The published site must include:

- The auto-generated API reference (from XML doc comments).
- The package's **README.md** as the landing page.
- The package's **CHANGELOG.md** as a top-nav item.
- Any additional `*.md` files under `docs/` as nav-discoverable pages.

End-user URL pattern:
`https://retrocorelabs.github.io/<package-name>/`

This doc plans the workflow, the README/CHANGELOG/docs integration
mechanics, and the bootstrap path for all 74 future repos.

---

## 1. Locked decisions (asked + answered)

| Decision | Choice |
|---|---|
| **Workflow distribution** | **Full workflow copy in every repo.** No central reusable workflow / composite action. Each repo owns its own `.github/workflows/docs.yml`. Updates propagate via a sync script. |
| **Trigger** | **Push to `master` only.** No tag-based, no PR-publish. PRs build but don't deploy (catches breakage early). |
| **Site content** | **README.md landing + CHANGELOG.md top-nav + every `*.md` under `docs/`.** Plus the auto-generated API reference. |
| **Bootstrap** | **Both `_template/` and a sync script.** Template ships the workflow for any new package; sync script (`scripts\sync-docs-workflow.ps1`) drops it into every existing package so when the package is extracted to GitHub the workflow is already in place. |

---

## 2. Workflow shape — what `.github/workflows/docs.yml` does

The workflow lives at `<repo>/.github/workflows/docs.yml` in EVERY package
repo. Plain GitHub Actions YAML — no `uses:` reference to a reusable
workflow, no composite action.

**Trigger:**

```yaml
on:
  push:
    branches: [master]
  pull_request:
    branches: [master]
  workflow_dispatch:
```

`workflow_dispatch` is included for manual forced rebuilds (useful when
only template/config changes upstream). PR pushes build only — no
deploy step.

**Jobs:**

1. **`build`** — runs on every push and PR:
   - Checkout (`actions/checkout@v4`).
   - Setup .NET (`actions/setup-dotnet@v4`, version pinned to whatever
     `global.json` says — currently .NET 9).
   - `dotnet restore` + `dotnet build -c Release` of `src/<pkg>.csproj`.
     DocFX reflects on the built DLL for symbol metadata.
   - Install DocFX as a local tool (`dotnet tool install`).
   - **Pre-build content injection** (see §3):
     - Copy `README.md` → `docfx/index.md`.
     - Copy `CHANGELOG.md` → `docfx/changelog.md`.
     - Copy `docs/*.md` → `docfx/docs/` (mirror layout).
     - Regenerate `docfx/toc.yml` with discovered docs files.
   - `docfx docfx/docfx.json` → produces `docfx/_site/`.
   - Upload `docfx/_site/` as the Pages artifact
     (`actions/upload-pages-artifact@v3`).

2. **`deploy`** — runs ONLY on push to `master` (not on PR):
   - `needs: build`.
   - `actions/deploy-pages@v4` consumes the artifact.
   - `permissions: pages: write, id-token: write`.

**Concurrency:**

```yaml
concurrency:
  group: pages
  cancel-in-progress: false
```

Standard GitHub Pages concurrency guard — never cancel an in-flight
deploy, but a newer build supersedes a queued one.

---

## 3. README + CHANGELOG + docs/ integration mechanics

The current per-package layout (from `docfx.md`) has:
- `docfx/index.md` — a one-line stub that links to `api/index.md`.
- `docfx/toc.yml` — a two-row nav (Home, API Reference).

For the published site we want:
- Landing = the package README, not the stub.
- CHANGELOG visible from the top nav.
- Any `docs/*.md` (per-package design notes) reachable from the nav.

**Approach: workflow-time content injection, not source-tree changes.**

The local `docfx/index.md` stub stays as-is for local-build use. The
GitHub workflow does the README → index swap as a PRE-BUILD step,
so the published site's landing is always the README, but the source
tree stays clean.

### 3.1 README.md → docfx/index.md

Workflow step (before `docfx build`):

```bash
cp README.md docfx/index.md
```

DocFX renders Markdown as-is. Relative links inside the README (e.g.
`[Architecture](docs/architecture.md)`) won't resolve in the
extracted package (no `_shared/` at the repo root); we'll need a
README-link audit before extraction. **Flagged as a follow-up below.**

### 3.2 CHANGELOG.md → docfx/changelog.md + toc entry

```bash
[ -f CHANGELOG.md ] && cp CHANGELOG.md docfx/changelog.md
```

Then regenerate `docfx/toc.yml` to include the changelog entry when the
file exists:

```yaml
- name: Home
  href: index.md
- name: Changelog              # only when CHANGELOG.md exists
  href: changelog.md
- name: Docs                   # only when docs/*.md exists
  href: docs/
- name: API Reference
  href: api/
  topicHref: api/index.md
```

The workflow regenerates `toc.yml` from a tiny template script (PowerShell
since the rest of the tooling is PowerShell).

### 3.3 docs/*.md → docfx/docs/

```bash
[ -d docs ] && cp -r docs docfx/docs
```

DocFX auto-discovers `docfx/docs/**.md` per the existing `build.content`
config (`docfx.json` already has `docs/**.md` in its content globs).

A nested `docfx/docs/toc.yml` is generated from the discovered files (one
entry per md file, alphabetical, friendly name = filename with hyphens
replaced by spaces).

### 3.4 Source tree stays clean

None of the `docfx/index.md`, `docfx/changelog.md`, `docfx/docs/**`
content is committed. The package's `.gitignore` (already in place) plus
explicit ignores for the injected paths handle this. The injected files
exist only inside the workflow runner's filesystem.

---

## 4. GitHub Pages publish mechanism

**Choice: `actions/deploy-pages` (official), not `peaceiris/actions-gh-pages` (third-party).**

Rationale:
- Official action; no third-party trust concern when this rolls out across
  74 repos.
- Doesn't require a `gh-pages` branch — Pages is configured to deploy from
  the workflow artifact, not from a branch.
- Cleaner permissions model (`pages: write, id-token: write`).

Per-repo setup (one-time, manual step in each new repo's settings):
- Settings → Pages → Source = "GitHub Actions".

This setting cannot be configured via the workflow file; the sync script
will note it in the workflow's header comment as a one-time setup step.

---

## 5. Sync script — `scripts/sync-docs-workflow.ps1`

Mirror of the existing `add-docfx-to-package.ps1` pattern:

```powershell
pwsh src\eng\scripts\sync-docs-workflow.ps1                            # sync all 74
pwsh src\eng\scripts\sync-docs-workflow.ps1 -Filter Sun3              # one package
pwsh src\eng\scripts\sync-docs-workflow.ps1 -PackageDirectory ...     # explicit
```

**Behavior:**

1. Locate the package's root (the dir containing `<pkg>.sln`).
2. Create `<pkg>/.github/workflows/` if missing.
3. Write `<pkg>/.github/workflows/docs.yml` from an embedded template.
4. The template is parameterised by package name + primary csproj path
   (same lookup logic as `add-docfx-to-package.ps1`).
5. Idempotent — writing the same content twice is a no-op (but re-runnable
   when the template updates).

**Where the canonical template lives:**

- The PowerShell script holds it as a here-string. Single source of truth.
- A copy is also dropped into `_template/.github/workflows/docs.yml` so
  a fresh package created from `_template/` has it from day one.
- `_template/` and the script must stay in sync — the sync script will
  itself update `_template/.github/workflows/docs.yml` whenever it runs,
  so drift is impossible by construction.

---

## 6. Migration sequence (per package)

When a package is extracted from this monorepo to its own GitHub repo:

1. **Before extraction** (in this monorepo):
   - Verify `<pkg>/.github/workflows/docs.yml` exists (sync script).
   - Audit `<pkg>/README.md` for relative links that won't resolve in a
     standalone repo (the README-link audit, see §3.1 follow-up).
   - Verify `<pkg>/docfx/docfx.json` exists and `docfx docfx/docfx.json`
     builds clean locally.

2. **At extraction time** (during the repo split):
   - The `<pkg>/.github/` folder is included in the extraction tarball.
   - The new repo arrives with the workflow already in place.

3. **First push to the new repo** (one-time setup in the new repo):
   - Enable Pages with Actions as the source. Two equivalent paths:
     - **CLI** (preferred; same command is printed in every
       `<pkg>/.github/workflows/docs.yml` header and every
       `<pkg>/README.md`):
       ```bash
       gh api -X POST /repos/RetroCoreLabs/<pkg>/pages -f build_type=workflow
       ```
       If Pages was already enabled (HTTP 409), use `PUT` instead to
       switch the source:
       ```bash
       gh api -X PUT /repos/RetroCoreLabs/<pkg>/pages -f build_type=workflow
       ```
     - **UI**: Settings → Pages → Source = "GitHub Actions".
   - Trigger the workflow (push or `workflow_dispatch`).
   - First run: ~3-5 min build + deploy.
   - Site live at `https://retrocorelabs.github.io/<pkg>/`.

4. **Verify** — the workflow includes a smoke check (`curl -sI` of the
   deployed URL after a 30-second wait) so failures are caught in CI
   logs, not by a human noticing later.

---

## 7. Follow-ups flagged during planning (not blocking)

These don't block the initial implementation but should be tracked:

1. **README relative-link audit.** Every `<pkg>/README.md` likely
   references paths that exist only inside this monorepo (e.g.
   `../../docs/architecture.md`). When the README becomes the
   landing in a standalone repo, those links 404. Need a one-shot
   audit + per-package fix before extraction. Could be automated:
   `scripts/audit-readme-links.ps1` that walks every README and flags
   `..` paths or refs to `_shared/`.

2. **Cross-package `cref` references.** XML doc comments that
   `<see cref="RetroCoreLabs.Other.Type"/>` won't resolve once the
   package is standalone. DocFX renders them as plain text. We
   accepted this in `docfx.md`. May want a lint step that warns when a
   package's XML docs reference symbols outside its own assembly.

3. **NuGet symbol-server publish.** Out of scope for this plan but the
   package CI workflow should also publish `.snupkg` symbols to
   nuget.org so users get IntelliSense + step-into. Plan separately.

4. **Custom domain.** Not in scope. If wanted later (e.g.
   `retrocorelabs.github.io/<repo>/`), it's a per-repo Pages setting
   change + a `CNAME` file written by the workflow. Trivial to add later.

5. **PR-build artifact preview.** Could publish PR-build artifacts to a
   sub-path (`retrocorelabs.github.io/<pkg>/pr/123/`) so reviewers can
   browse the rendered docs before merge. Defer until the basic flow
   works.

---

## 8. What gets implemented next (subject to approval of this plan)

1. **`scripts/sync-docs-workflow.ps1`** — the bootstrap script. Holds
   the canonical workflow YAML as a here-string. Parameter-pluggable
   per package.

2. **`_template/.github/workflows/docs.yml`** — initial copy of the
   template so new packages cloned from `_template` get it for free.

3. **Sweep run** — execute the sync script over all 74 packages. Verify
   each `<pkg>/.github/workflows/docs.yml` is in place. No GitHub
   Actions runs until each package is actually on GitHub (the
   workflows are dormant in the monorepo).

4. **Documentation update** — append a §"GitHub Pages publishing" to
   `src/docs/docfx.md` linking back here. Add a README row
   linking to this plan (already discoverable from the existing DocFX
   row, but explicit is better).

5. **Optional smoke test** — invoke the workflow logic locally on one
   package using `act` (the GitHub Actions local runner) to confirm
   the YAML actually executes before committing.

---

## 9. Out of scope

- Setting up GitHub Pages in each repo (manual one-time step).
- Creating the 74 GitHub repos (separate migration project).
- Custom domain (deferred to a follow-up).
- PR-preview deploys (deferred).
- NuGet publish workflow (separate concern).
- Cross-package documentation linking (intentionally not solved; each
  package's docs site stands alone).
