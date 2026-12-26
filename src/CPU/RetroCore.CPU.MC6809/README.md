# RetroCore.CPU.MC6809

Motorola 6809 CPU emulator for the RetroCoreLabs Emulation ecosystem.

## Installation

```bash
dotnet add package RetroCore.CPU.MC6809
```

## Usage

```csharp
using RetroCore.CPU.MC6809;

CpuMC6809 cpu = new CpuMC6809(systemBus);
cpu.Reset();
int cycles = cpu.ExecuteOne();
```

## License

MIT License - see [LICENSE](LICENSE)

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.CPU.MC6809/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.CPU.MC6809/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.CPU.MC6809/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
