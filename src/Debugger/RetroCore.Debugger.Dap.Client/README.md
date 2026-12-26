# RetroCore.Debugger.Dap.Client

Transport-agnostic DAP client for the RetroCoreLabs Emulation ecosystem.
`DapClient` is constructed against an `IDapTransport` — five
implementations ship out-of-the-box: in-process (same-binary direct
dispatch), TCP, Unix socket, named pipe, and stdio.

Does **not** reference `Dap.Server` — the in-process transport talks
through `IDapRequestSink` defined in Protocol, so consumers can publish
a client-only assembly without dragging the server in.

## Installation

```bash
dotnet add package RetroCore.Debugger.Dap.Client
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Usage

```csharp
using RetroCore.Debugger.Dap.Client;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Debugger.Dap.Client/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Debugger.Dap.Client/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Debugger.Dap.Client/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
