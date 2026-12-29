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
