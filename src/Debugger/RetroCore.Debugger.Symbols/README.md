# RetroCore.Debugger.Symbols

Symbol-table readers (PCC stabs, a.out, nd100-ld linker map, VICE labels,
…) and the default `ISymbolProvider` implementation that auto-detects
format by extension + magic-bytes and dispatches to the right reader.
The `ISymbolProvider` interface itself lives one tier up in
[`RetroCore.Debugger.Abstractions`](https://retrocorelabs.github.io/RetroCore.Debugger.Abstractions/)
so machines and the DAP server can talk symbols without taking a
dependency on the readers.

## What's in here (Phase D Waves D1–D4)

- **Internal storage layer** (`src/Internal/`) — `FilePathInterner`,
  `AddressIndex` (sorted parallel arrays + binary search),
  `NameIndex` (`Dictionary<string,int>`, ordinal), `SourceLineIndex`
  (per-file sorted rows), `ScopeTree` (lexical scope brackets),
  `FrozenSymbolTable` (orchestrator), `SymbolTableBuilder` (mutable
  builder). Zero-allocation hot paths verified by smoke test.
- **VICE labels reader** (`src/Readers/Vice/`) — `ViceLabelReader`
  parses VICE `add_label` form + assembler `name = $ADDR` equates;
  `ViceLabelProvider` is the first concrete `ISymbolProvider` impl.
- **Benchmarks** (`benchmarks/`) — `SymbolLookupBenchmarks` with
  `[MemoryDiagnoser]` for the Bucket-1 hot-path lookups.

## Phase D plan + status

Currently paused after Wave D4 (VICE labels reader). Next pickup:
**Wave D5 — ND-100 PCC pipeline readers** (PccStabs + PccAout +
PccMap + `PccCompositeProvider`). The contract design + symbol-type
taxonomy + consumer/lookup buckets + DAP-request-to-method map are
captured in the `ISymbolProvider` XML doc comments (see the API
reference on the right).

## Depends on

- `RetroCore.Abstractions`
- `RetroCore.Debugger.Abstractions`

## License

MIT — see [LICENSE](LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Debugger.Symbols
```

## Usage

```csharp
using RetroCore.Debugger.Symbols;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->
