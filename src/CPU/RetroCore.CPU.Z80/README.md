# RetroCore.CPU.Z80

Zilog Z80 CPU emulator for the RetroCoreLabs Emulation ecosystem. Inherits from CPU.Base with the Musashi-style dual register surface (CpuStateZ80 struct + [Register]-decorated property wrappers). Supports the full Z80 register file: main + shadow AF/BC/DE/HL, IX, IY, I, R, SP, PC, IFF1/IFF2, interrupt modes 0/1/2.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.CPU.Z80.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.Z80
```

## Usage

```csharp
using RetroCore.CPU.Z80;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
