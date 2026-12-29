# RetroCore.SystemBus

Canonical ISystemBus implementation for the RetroCoreLabs Emulation ecosystem. Three-tier dispatch — runtime-toggleable overlays (ROM banking), fast-path byte[] memory (RAM/ROM), slow-path device mappers (memory-mapped + I/O port). Machines compose by calling InstallFastMemory / InstallOverlay / AttachMemoryDevice / AttachIODevice; they must NOT subclass ISystemBus.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.SystemBus.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.SystemBus
```

## Usage

```csharp
using RetroCore.SystemBus;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
