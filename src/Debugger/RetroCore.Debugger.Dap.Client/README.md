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
