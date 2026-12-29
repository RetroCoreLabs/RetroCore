# RetroCore.CPU.Base

Per-domain base for the RetroCoreLabs Emulation CPU.* family of packages.

## What's in here (v0.1.0)

Shared self-contained pieces that every concrete CPU package wants:

- **Runtime enums** — `IrqType`, `StopMode`, `BlockingState`, `BreakpointType`.
- **`InstructionFlags`** + `InstructionFlagsHelper` — cross-architecture instruction-metadata flags used for call-stack tracking, CFG construction, and data-flow analysis. Full behavioural docstrings preserved from `Emulated.HW`.
- **`BreakPoint`** — small data class for identifying a debugger breakpoint.

## Depends on

- `RetroCore.Abstractions`
- `RetroCore.Common`

## License

MIT — see [LICENSE](LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.Base
```

## Usage

```csharp
using RetroCore.CPU.Base;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->
