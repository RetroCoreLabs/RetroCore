# RetroCore.Commands.Abstractions

Zero-dependency contracts for the RetroCoreLabs CLI/scripting framework.
Host UIs (console, Terminal.Gui, Avalonia, Blazor) depend on **this package
alone** and never reference the runtime implementations.

## What's in here

- **Attributes** — `[CommandModule]`, `[Command]`, `[Arg]`, `[Opt]`. Applied to
  plain C# classes and methods; the runtime uses reflection to discover and
  bind them.
- **Interfaces** — `ICommandModule`, `ICommandDescriptor`, `IParameterDescriptor`,
  `IOptionDescriptor`, `ICommandInvocation`, `ICommandResult`, `ICommandContext`,
  `ICommandDispatcher`, `ICommandOutputSink`, `ICommandPrompter`.
- **Structured output model** — `ITableModel`, `ITreeModel`, `IProgressModel`.
  Render-agnostic: each UI adapter provides its own concrete renderer.
- **Named delegates** — `ModuleActivationPredicate`, `CompletionProvider`,
  `ContextChanged`, `CommandOutputLine`. No bare `Action`/`Func`/`EventHandler`.
- **Default models** — `CommandInvocation`, `CommandResult`, `CompletionItem`,
  `TableModel`, `TreeModel`, `ProgressModel` for callers that want ready-made
  value types.

## Design notes

- **Zero dependencies.** References no NuGet packages. The only runtime library
  this package ever depends on is `System.Runtime` (implicit).
- **One invocation pipeline, two sources.** Typed text (REPL / script) and
  structured UI call (menu click) both construct an `ICommandInvocation` and
  flow through the same dispatcher. UIs never need to parse text themselves to
  invoke a command.
- **Named delegates everywhere.** Following RetroCore coding standards, no event
  uses bare `Action`/`Func`/`EventArgs` — every callback has a purpose-built
  delegate with named parameters.
- **Thread affinity via context.** `ICommandContext` exposes
  `InvokeOnMachineThread(action)` so handlers never race background-threaded
  hosts (emulators, servers) regardless of which UI invoked them.

## License

MIT — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Commands.Abstractions
```

## Usage

```csharp
using RetroCore.Commands.Abstractions;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->
