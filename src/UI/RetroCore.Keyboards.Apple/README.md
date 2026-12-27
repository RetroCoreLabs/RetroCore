# RetroCore.Keyboards.Apple

Authored virtual-keyboard layouts for the Apple family (Apple I, Apple II / II+),
built with the universal `KeyboardLayoutBuilder` from
`RetroCore.Abstractions`. Apple machines are *latch* keyboards (a
single ASCII byte, no scanned matrix), so their on-screen keyboard is authored
here from the real hardware rather than auto-generated from a matrix.

Shared across the family's machines (the Apple II layout serves Apple II / II+),
so there is one definition, not one per model.

## License

MIT — see [LICENSE](https://github.com/RetroCoreLabs/RetroCore/blob/main/LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Keyboards.Apple
```

## Usage

```csharp
using RetroCore.Keyboards.Apple;

// var layout = AppleKeyboards.AppleII();
```

<!-- END nuget-template-sections -->
