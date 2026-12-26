# RetroCore.Debugger.Dap.Protocol

Pure DAP (Debug Adapter Protocol) contract package — every request / response / event DTO, enum, constant, Content-Length message framer, and JsonSerializerContext for the RetroCoreLabs Emulation ecosystem. Zero I/O, zero threads, zero runtime dependencies beyond `System.Text.Json`.

Consumed by:

- `RetroCore.Debugger.Dap.Server` — attachable debug session for NuGet-ecosystem machines
- `RetroCore.Debugger.Dap.Client` — transport-agnostic client (in-proc + TCP + Unix socket + named pipe + stdio)

## Installation

```bash
dotnet add package RetroCore.Debugger.Dap.Protocol
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Usage

```csharp
using RetroCore.Debugger.Dap.Protocol;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Debugger.Dap.Protocol/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Debugger.Dap.Protocol/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Debugger.Dap.Protocol/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
