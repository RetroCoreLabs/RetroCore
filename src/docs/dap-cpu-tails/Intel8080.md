The Intel 8080 is the canonical first port in the new NuGet ecosystem and
the simplest DAP integration. Two areas where it differs from the others:

### 9.1 HLT instruction and StopMode

`HLT` (`$76`) sets `Registers.stopMode |= StopMode.WAIT` — the silicon
halts until an external interrupt wakes it up. The `Generic8080Machine`
run loop checks **both** stop sources every iteration:

```csharp
if (machine.Intel8080.Registers.stopMode.HasFlag(StopMode.WAIT)
    || machine.Cpu.StopMode != StopMode.NONE)
{
    EnterHalted();
    return executed;
}
```

The first bit is the silicon path (HLT, INTR-disabled wait); the second is
the debugger path (breakpoint, `EnterStopMode(PAUSED)`). A debugger sees
both as `stopped` events but with different `reason` fields.

### 9.2 Eight-bit IO port space

The 8080 has 256 dedicated IO ports addressed via `IN port` / `OUT port`.
The DAP `readMemory` / `writeMemory` requests target the memory space only —
to inspect or poke an IO port from the debugger, use `evaluate` with an
expression that calls `Bus.ReadIO(n)` / `Bus.WriteIO(n, v)`. The 8080's
`FlatRamBus` exposes the port scratch as `IOPorts[0..255]`.

### 9.3 Eight RST vectors + INTR opcode latch

`RST n` (`$C7 | (n << 3)` for `n=0..7`) is a one-byte CALL to address
`n * 8`. The vectors live at `$00, $08, $10, $18, $20, $28, $30, $38`
inside the program area itself (no separate vector table — the 8080
predates the 68K's `VBR`). On an interrupt acknowledge cycle the
peripheral places a single byte on the bus, typically `RST n` or
`CALL nnnn`; the CPU latches it into `INTR_Opcode` and executes it.
DAP tests verify that the call-stack tracker records the latched RST
as a synthetic CALL frame.

### 9.4 The DAP test fixtures

The 8080's DAP suite is the most comprehensive in the repo and serves
as the reference implementation for every subsequent CPU:

| File | What it pins |
|---|---|
| `Cpu8080DapIntegrationTests` | Basic CALL/RET, nested calls, RST |
| `Cpu8080DapStepOutTests` | One-shot BP at deepest tracker frame's returnPc |
| `Cpu8080DapStackMemoryTests` | Little-endian word push: low byte at lower address |
| `Cpu8080DapCorruptedReturnTests` | Tracker / silicon divergence pinning |
| `Cpu8080DapInterruptTests` | INTR vector latch, EI/DI semantics |
| `Cpu8080DapNestedInterruptTests` | Interrupt during interrupt |
| `Cpu8080DapMidAttachTests` | Debugger attaches AFTER machine.Run starts |
| `Cpu8080DapAttachDetachTests` | Clean attach / detach round-trip |
| `Cpu8080DapInvalidFlowTests` | Stack underflow, wraparound, jump-into-middle |
| `Cpu8080DapJmpIntoMiddleTests` | Tracker handles JMP that lands mid-function |
| `Cpu8080DapDisassembleResponseTests` | `disassemble` request returns correctly-sized instructions |
| `Cpu8080DapRunLoopBreakpointTests` | machine.Run honors BPs (regression coverage from a real GUI bug) |
| `Cpu8080DapAdversarialCompositionTests` | Corrupted-return-during-nested-unwind etc. |

This breadth is the model the other CPUs aim for — MC6809 and MC68000
have ported the high-value subset; Z80 and MOS 6502 have rough parity.
