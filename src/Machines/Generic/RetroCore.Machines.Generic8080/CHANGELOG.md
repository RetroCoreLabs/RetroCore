# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added

- Package scaffolded from `src\eng\_template`.
- `FlatRamBus : ISystemBus` — 64 KB flat RAM, 256-byte IO port scratch buffer, `OnIOWrite` / `OnIORead` callbacks for test-time IO mocking, raises `MemoryAccessed` for watchpoint support.
- `Generic8080Machine : MachineBase` with `[MachineDescription(...)]`:
  - Composes a `Cpu8080` + `FlatRamBus` via strongly-typed `Intel8080` and `Ram` properties (base `Cpu` / `Bus` still resolve up through implicit upcasts).
  - `Reset()` clears RAM + CPU, transitions to `Stopped`.
  - `Run(maxInstructions)` retires instructions in 1024-sized batches, checks `StopRequested` between batches (no per-instruction volatile read), terminates early when the CPU latches `StopMode.WAIT` (HLT) and transitions to `Halted`.
- 10 NUnit tests validate the complete stack end-to-end:
  - Construction — default + pre-built bus + Reset zeroes RAM and CPU.
  - Execution — MVI + ADD + HLT program (A = 8), DCR + JNZ countdown loop with conditional branch evaluation.
  - Budget honoring — infinite JMP-0 loop stops at `maxInstructions`.
  - Cooperative stop — `Stop()` from another thread interrupts the run loop promptly.
  - IO — `OUT` invokes `FlatRamBus.OnIOWrite`; `IN` reads via `OnIORead`.
  - Debugger attachment — host implementing `IDebuggerHost + ICpuTracer + IWatchpointManager` receives bus memory accesses after `AttachDebugger`; `DetachDebugger` unsubscribes cleanly.
