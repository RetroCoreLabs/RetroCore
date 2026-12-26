# perf-history

Committed performance baselines for the Protocol package.

Each JSON file here captures the median ns/op for the four core benchmarks
(`ContentLengthWriter_WriteSampleBody`, `ContentLengthReader_ReadSampleBody`,
`DapMessageParser_ParseSampleRequest`, `DapMessageParser_SerializeSampleRequest`)
measured on the reference hardware. Format is one file per machine:

```
perf-history/
├── README.md                    — this file
├── dev-1.baseline.json          — example per-machine baseline
└── ci-linux.baseline.json
```

## Re-running

```powershell
# From the repo root
dotnet run -c Release --project src/Debugger/RetroCore.Debugger.Dap.Protocol/benchmarks/RetroCore.Debugger.Dap.Protocol.Benchmarks.csproj -- --filter FramingBenchmarks
```

BenchmarkDotNet writes results to `BenchmarkDotNet.Artifacts/` — take the
median ns/op from `results/FramingBenchmarks-report.csv` and save to a new
file here named after the machine tag.

## Baseline format

Keep it simple — one file per machine:

```json
{
  "machine": "dev-1",
  "cpu": "AMD Ryzen 9 5950X",
  "net": "9.0.100",
  "timestamp": "2026-04-17T12:00:00Z",
  "results": {
    "ContentLengthWriter_WriteSampleBody_ns": 400,
    "ContentLengthReader_ReadSampleBody_ns": 1200,
    "DapMessageParser_ParseSampleRequest_ns": 1500,
    "DapMessageParser_SerializeSampleRequest_ns": 2500
  }
}
```

Regression policy: if current run exceeds baseline × 1.5 on any metric, flag
as a regression.
