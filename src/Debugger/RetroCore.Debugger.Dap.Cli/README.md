# RetroCore.Debugger.Dap.Cli

Cli command module that wraps `RetroCore.Debugger.Dap.Server`.
Reference this package from any Cli host (`machinerun`, `avaloniamachinerun`,
etc.) to get `dap.start` / `dap.stop` / `dap.status` commands in the REPL —
one entry point, one attach/detach lifecycle, every host.

## What it provides

- `DapCommandModule` — `[CommandModule]` auto-discovered by
  `CliIntegrationBootstrap`. Creates one `DapDebugSession` at startup,
  subscribes to `IMachineSession` attach/detach so the session follows
  the attached machine automatically. Exposes:
  - `dap.start [--port N]` — bind a TCP listener on port N (default 4711).
    Stays bound across machine detach/attach so editors keep the
    connection.
  - `dap.stop` — tear down every transport.
  - `dap.status` — attached / listening / tcp-port.

## Dependencies

- `RetroCore.Commands.Abstractions` — `[CommandModule]`, `ICommandContext`.
- `RetroCore.Hosting.Abstractions` — `IMachineSession`.
- `RetroCore.Debugger.Dap.Server` — the actual DAP session.
- `RetroCore.Machines.Base` — `MachineBase` cast target.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Debugger.Dap.Cli
```

## Usage

```csharp
using RetroCore.Debugger.Dap.Cli;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Debugger.Dap.Cli/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Debugger.Dap.Cli/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Debugger.Dap.Cli/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
