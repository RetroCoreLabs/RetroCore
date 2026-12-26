# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added
- Initial package skeleton.
- `MemoryHookInfo` enum + `IMemoryHookProvider` — CPU PC-based hook protocol.
- `InstructionMetadataAttribute` — tag instruction-handler methods with `CPU.Base.InstructionFlags`.
- `ICallStackTracker` — CALL / RET observer for STEP OUT + stack trace.
- `IWatchpointManager` — data-breakpoint manager, intercepts at the bus via `ISystemBus.MemoryAccessed`.
- `DebuggerStopReason` enum (Breakpoint / Watchpoint / Step / Pause / Halt / Exception / Entry).

### Deferred
- `IBreakpointManager` (DAP-coupled shape from Emulated.HW) — lands in `RetroCore.Debugger.Dap`.
- `DisassemblyResult` / `DisassemblyResultPool` + zero-alloc `IDisassembler` — lands when the first debugger consumer needs them.
