# RetroCore.Commands

Runtime for the RetroCoreLabs CLI/scripting framework — registry, dispatcher,
text parser, parameter binder, help index, completion engine.

Depends on [`RetroCore.Commands.Abstractions`](https://retrocorelabs.github.io/RetroCore.Commands.Abstractions/).

## What's in here

- `CommandRegistry` — reflects over assemblies for `[CommandModule]` types,
  tracks activation state, exposes the active command set to UIs.
- `CommandDispatcher` — single entry point for typed text and structured UI
  invocations; wraps every handler in a `GuardedHandler` for
  activation/thread-marshalling/exception containment.
- `CommandTextParser` — lightweight in-house tokenizer with quoted strings,
  comment stripping, and option syntax (`--name value`, `--name=value`,
  `-n value`, `--flag`).
- `CommandBinder` — binds parsed tokens (or UI form dicts) to handler
  parameter arrays with type conversion, defaults, and validation.
- `HelpIndex` + `HelpRenderer` — searchable command metadata and plain-text
  renderer.
- `CompletionEngine` + `BuiltInCompletionProviders` — tab-completion logic
  keyed by parameter type.

## License

MIT — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Commands
```

## Usage

```csharp
using RetroCore.Commands;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->
