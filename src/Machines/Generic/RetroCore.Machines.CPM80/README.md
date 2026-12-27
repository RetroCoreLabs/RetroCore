# RetroCore.Machines.CPM80

Minimal CP/M 2.2 machine for the RetroCoreLabs Emulation ecosystem — Intel 8080 CPU + flat 64KB RAM + BDOS syscall trap at 0x0005. Intended for running CP/M diagnostic binaries (8080PRE.COM, TEST8080.COM, 8080EXM.COM) to validate the 8080 instruction set end-to-end. No disk, no FCB, no CCP command interpreter — just enough BDOS to run a single .COM file and capture its console output.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.CPM80.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.CPM80
```

## Usage

```csharp
using RetroCore.Machines.CPM80;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.CPM80/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.CPM80/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.CPM80/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
