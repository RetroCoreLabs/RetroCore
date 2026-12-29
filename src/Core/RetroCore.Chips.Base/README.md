# RetroCore.Chips.Base

Per-domain base classes for the RetroCoreLabs Emulation Chips.* family of packages.

## What's in here

- `ChipBase` — minimal abstract base implementing `IChip` with sensible defaults (`Name`, `ChipType`, `IsEnabled`) plus a virtual `Tick()` for schedulable chips.
- `Ne558QuadTimer` — the NE558 quad timer (Philips product specification, 31 August 1994): four one-shots fired together, each falling after factor x (R + series R) x C on the machine's clock. The PC game port and the Apple II paddles use it.

## What's not in here (yet)

Shared chip-scheduler helpers, bank-controller helpers, and sound-chip state live in `Emulated.HW` until at least two concrete chip families actually need them. YAGNI: premature abstractions get added back when a second consumer appears, per the porting checklist in `PACKAGE-STANDARD.md` §9.

## Depends on

- `RetroCore.Abstractions`
- `RetroCore.Common`

## License

MIT — see [LICENSE](LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Base
```

## Usage

```csharp
using RetroCore.Chips.Base;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->
