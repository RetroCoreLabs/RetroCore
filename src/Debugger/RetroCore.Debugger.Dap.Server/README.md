# RetroCore.Debugger.Dap.Server

Attachable DAP server for the RetroCoreLabs Emulation ecosystem. Composes a
`DapDebugSession` against any `MachineBase` + concrete `CpuBase` and exposes
the session over five transports — in-process, TCP, Unix socket, named pipe,
stdio — without the machine or CPU knowing anything DAP-specific.

Consumed by NuGet-ecosystem machines and tools. Not consumed by the legacy
`Emulated.*` projects (those keep `Emulated.DAP` in place unchanged).

## Installation

```bash
dotnet add package RetroCore.Debugger.Dap.Server
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Usage

```csharp
using RetroCore.Debugger.Dap.Server;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Debugger.Dap.Server/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Debugger.Dap.Server/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Debugger.Dap.Server/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
