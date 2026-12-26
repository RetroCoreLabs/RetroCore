# Symbol Lookup — Performance Baseline

Baseline numbers for the Bucket-1 hot-path lookups defined in §5.13 of
[`src/docs/symbol-provider.md`](../../docs/symbol-provider.md).
Captured from `dapsmoke --symbols-perf` running against a synthetic
`ViceLabelProvider` with 1000 symbols. The unit-test
`ZeroAllocationSmokeTests` gates against the same budget; BenchmarkDotNet
(`benchmarks/`) gives statistically precise numbers when needed.

## 2026-05-18 — Wave D9a initial baseline

Hardware: Intel i7-12700, .NET 9.0 Release JIT. Workload: 1,000,000
lookups per row, distributed across 1000 distinct symbols (defeats any
single-entry cache).

| Lookup | Total (ms) | ns / call | Total allocated (bytes) | Per-call alloc |
|---|---:|---:|---:|---:|
| `TryResolveAddressName` | 34.35 | 34.3 | 376 | ~0 |
| `TryGetSourceLine` | 40.63 | 40.6 | 376 | ~0 |
| Tracer combined (both, per "instruction") | 76.84 | 76.8 | 376 | ~0 |

**Interpretation**

- Per-call latency is dominated by the address-index binary search
  (log₂(1000) ≈ 10 probes). Tracer combined ≈ sum of the two individuals,
  as expected.
- Total allocated bytes (376) is ambient — Stopwatch / GC.Collect
  housekeeping, not per-call. A genuine per-call leak of even one
  small string would scale to ≥ 24 MB across 1M calls.
- Budget gate: 1,000,000 bytes across 1M lookups (≪ 24 MB minimum
  per-call leak). All three rows pass with ~99.96% headroom.

## Reproducing

```powershell
dotnet run --project src\Apps\DapSmokeRunner -c Release -- --symbols-perf
```

## Update protocol

Refresh this file whenever:

- Wave D5 lands (PCC composite provider has richer scope-walk paths
  that exercise different code).
- A `FrozenSymbolTable` change touches `TryResolveAddressName`,
  `TryGetSourceLine`, `AddressIndex.FindNearest`, or
  `SourceLineIndex.TryFindNearest`.
- The provider's data structures change.

Older baselines stay below — git blame is the timeline; this file
is a rolling snapshot of the most recent measurement set.

## Reference

- Hot-path contract: §5.13 of `src/docs/symbol-provider.md`
- Unit-test smoke gate: `tests/Internal/ZeroAllocationSmokeTests.cs`
- BenchmarkDotNet job: `benchmarks/Program.cs` (`SymbolLookupBenchmarks`)
- Runnable scenario: `src/Apps/DapSmokeRunner/SymbolsPerf.cs`
