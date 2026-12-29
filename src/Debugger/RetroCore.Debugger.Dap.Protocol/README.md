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
