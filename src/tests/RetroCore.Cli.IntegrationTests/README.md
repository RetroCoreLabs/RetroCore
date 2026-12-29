# RetroCore.Cli.IntegrationTests

End-to-end integration tests that wire up the full `RetroCore.Cli.*`
stack and exercise real scenarios automatically: script execution, REPL
exit flow, dynamic module activation, help routing, tab completion,
error handling.

Each scenario that previously required a human sitting at a console is
now a single `dotnet test` target away.

## Run

```powershell
cd src\tests\RetroCore.Cli.IntegrationTests\tests
dotnet test -c Release
```

## License

MIT

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Cli.IntegrationTests
```

## Usage

```csharp
using RetroCore.Cli.IntegrationTests;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->
