# RetroCore.Hosting.Abstractions

Zero-dependency host-integration contracts for the RetroCoreLabs CLI
framework — the glue between Cli modules and the process that hosts them
(console runner, SDL2 runner, Avalonia runner). Host adapters implement
these interfaces; Cli command modules and built-in commands consume them
through the service container.

## What's in here

- `IDisplaySurface` — lets commands open / close / query the machine's
  graphics surface regardless of whether the host is Console (no surface),
  SDL2 (in-process window), or Avalonia (docked control).
- `IMachineSession` — single-slot machine ownership with atomic attach,
  detach, and switch. Observers see exactly one transition per swap.
- `IMachineCatalogue` / `MachineCatalogueEntry` — reflection-scanned,
  refresh-on-demand list of available machine DLLs. Feeds tab completion,
  menu builders, and scripted pickers.
- `ILogBridge` — subscribable log stream that adapts the purpose-built
  `Logger` so multiple UI surfaces can display entries without each
  hand-wiring the static events.
- `IRunnerServiceCollection` — minimal DI shim. Zero dependency on
  `Microsoft.Extensions.DependencyInjection`; hosts that want that
  container can adapt it via a one-file wrapper.

## Design notes

- **Zero external references.** Depends only on
  `RetroCore.Commands.Abstractions` and `RetroCore.Abstractions`
  (both zero-dep themselves).
- **Named delegates.** No bare `Action` / `Func` / `EventHandler`. Every
  callback has a purpose-built delegate in `Delegates.cs`.
- **Forward-only.** This package exists for the new NuGet-native runners
  and machines. It is never wired into the legacy `Emulated.*` namespace.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Hosting.Abstractions
```

## Usage

```csharp
using RetroCore.Hosting.Abstractions;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
