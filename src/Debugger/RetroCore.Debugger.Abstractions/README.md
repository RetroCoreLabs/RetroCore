# RetroCore.Debugger.Abstractions

Debugger-facing contracts for the RetroCoreLabs Emulation ecosystem. Zero concrete
debugger code — the JSON-RPC DAP implementation lives in a future
`RetroCore.Debugger.Dap` package; the concrete breakpoint-manager
and watchpoint-manager implementations live either with their consuming
machine or in the Dap package.

## What's in here

- `MemoryHookInfo` enum + `IMemoryHookProvider` — machines intercept the CPU at
  specific PCs (classic CP/M BDOS trap at 0x0005).
- `InstructionMetadataAttribute` — tags instruction-handler methods with
  `CPU.Base.InstructionFlags` (IsCall, IsReturn, IsConditionalBranch, …) so the
  instructionset builder copies the flags onto `InstructionBase` entries and the
  call-stack tracker knows which opcodes to watch.
- `ICallStackTracker` — records CALL / RET events for STEP OUT + stack-trace UI.
- `IWatchpointManager` — data-breakpoints intercepted at the **bus** via
  `ISystemBus.MemoryAccessed`; the machine wires this up in `AttachDebugger`.
- `DebuggerStopReason` enum — Breakpoint / Watchpoint / Step / Pause / Halt /
  Exception / Entry. Maps to DAP's "stopped" event reason.

## Design notes

- **Watchpoints intercept at the bus**, not the CPU. The `ISystemBus.MemoryAccessed`
  event already exists in `RetroCore.Abstractions`; the machine
  subscribes `IWatchpointManager.OnMemoryAccessed` to it. Zero CPU change, zero
  hot-path overhead when no debugger is attached.
- **Breakpoints intercept at the CPU** via `CPU.Base.IDebuggerHost.ShouldBreak(pc)` —
  one null-check per instruction when no host is attached, branch-predictable.
- **No DAP JSON-RPC coupling.** This package does not reference `Emulated.DAP`
  or any JSON-RPC library. The concrete DAP server + breakpoint manager land in
  the forthcoming `RetroCore.Debugger.Dap` package and implement
  these interfaces.

## Depends on

- `RetroCore.Abstractions`
- `RetroCore.CPU.Base`

## License

MIT — see [LICENSE](LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Debugger.Abstractions
```

## Usage

```csharp
using RetroCore.Debugger.Abstractions;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->
