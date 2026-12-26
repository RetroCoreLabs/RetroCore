# DapSmokeRunner

> See [`src/machine-run.md`](../../machine-run.md) for the full inventory of machine-launch entry points, and the `src/Makefile` for the `make dap-smoke` shortcut.

End-to-end smoke runner that drives the same DAP scenario across every
supported transport and asserts identical observable state.

## Run

```powershell
# From the repo root
dotnet run -c Release --project src/Apps/DapSmokeRunner/DapSmokeRunner.csproj
# Optional — force every transport
dotnet run -c Release --project src/Apps/DapSmokeRunner/DapSmokeRunner.csproj -- --all-transports
```

Exits `0` when every transport produced identical state, `1` on divergence.

## What it does

For each transport (InProcess, TCP loopback):

1. Spin up a minimal `CpuBase` + `MachineBase` pair.
2. Attach a `DapDebugSession` — auto-wires `IDebuggerHost` / `ICpuTracer` / bus watchpoints.
3. Run the scripted scenario:
   - `initialize` → `setInstructionBreakpoints` → `launch(stopOnEntry)` → `configurationDone`
   - Trigger a CPU pause → wait for the `stopped` event
   - `continue` → `disconnect`
4. Capture observable state: event count, breakpoints verified, capability set accepted.
5. Assert every transport's state matches.

This is the cheapest possible integration check that the package split works
as advertised — extend it with stdio + named-pipe + Unix-socket transports
once the tool is wired into CI.
