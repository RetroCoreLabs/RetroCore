# RetroCore.Debugger.Dap.Parity.Tests

Cross-cutting parity test project that validates the C# DAP Protocol + Server
packages stay feature-equivalent with the `libdap` C reference library
(<https://github.com/RetroCoreLabs/libdap>, local checkout at
`~/repos/libdap` in WSL).

The fixtures live under `fixtures/`:

- `libdap_capabilities.json` — every libdap capability flag, mapped to the
  matching property name on `RetroCore.Debugger.Dap.Protocol.Types.Capabilities`.
- `libdap_commands.json` — every libdap request name.
- `libdap_events.json` — every libdap event name.
- `scenarios/*.jsonl` — scripted DAP transcripts captured from libdap's
  `dap_mock_server`; replayed against the C# server to assert byte-level
  response equivalence.

This project is NOT packed — it lives under `Nuget/` only because that's the
home of the three published packages it exercises.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Debugger.Dap.Parity.Tests
```

## Usage

```csharp
using RetroCore.Debugger.Dap.Parity.Tests;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
