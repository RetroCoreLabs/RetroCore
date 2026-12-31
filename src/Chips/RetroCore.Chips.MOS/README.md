# RetroCore.Chips.MOS

MOS Technology peripheral chip emulations: 6522 VIA (Versatile Interface Adapter).

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.MOS.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.MOS
```

## Usage

```csharp
using RetroCore.Chips.MOS;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

The VIC-II and the CIA are based on [chips](https://github.com/floooh/chips) by Andre Weissflog, and the SID filter on
[Old School Engine 2](https://github.com/cadaver/oldschoolengine2) by Lasse Oorni and jsSID by Hermit. See
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

<!-- END nuget-template-sections -->


## Controller ports

`CIA/MOS6526/CommodoreControlPorts` holds the C64 and C128 control ports: their descriptions and the CIA #1 lines a joystick pulls low, with the manual pages it is built from. See `src/docs/architecture/controller-input-design.md`.
