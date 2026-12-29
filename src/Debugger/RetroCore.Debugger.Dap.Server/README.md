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
