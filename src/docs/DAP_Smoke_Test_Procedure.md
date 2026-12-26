# DAP End-to-End Smoke Test Procedure

**Purpose:** validate the RetroCore DAP server against any DAP client (the visual GUI at `~/repos/libdap/tools/dap-debugger`, VS Code, the in-repo `DapClient`, or the MCP tools). Each step lists the action and the **expected** observable result. Failure at any step means the client and server disagree on the contract — investigate before continuing.

**Estimated time:** 5 minutes.

---

## 0 — Prerequisites

- `dotnet build src/Apps/DapMachineHost` succeeds.
- TCP port 4711 is free.
- Your DAP client is built and ready to connect.

If your client is in WSL and the host runs on Windows, the host IP from WSL is usually the Windows host's `eth0` IP — `ip route show | grep default` from WSL gives it.

---

## 1 — Launch the host

```powershell
dotnet run --project src\Apps\DapMachineHost -- --machine generic8080 --dap --wait
```

**Expected stdout:**
```
[dap] listening on localhost:4711  (will hold at entry until first continue)
Attached (paused): Generic Intel 8080 (generic8080). …
cli>
```

If you see `error CS0246` or a missing-csproj message, the in-flight `InstructionFlags` refactor isn't merged in your working tree. Stash unrelated changes or check out `7069d05d2`.

---

## 2 — Initial connection from the client

Client action: connect to `127.0.0.1:4711`, send `initialize` then `attach`.

**Expected server response to `initialize`:**
- `success: true`
- `body.capabilities` includes (at minimum): `supportsConfigurationDoneRequest`, `supportsInstructionBreakpoints`, `supportsFunctionBreakpoints`, `supportsStepInTargetsRequest`, `supportsRestartRequest`, `supportsTerminateRequest`.

**Expected server response to `attach`:**
- `success: true`
- An `output` event with `category: "console"` greeting.
- An `initialized` event (DAP convention).

**Expected state right after attach (because of `--wait`):**
- The CPU is paused.
- A `stopped` event arrives with `reason: "entry"`, `threadId: 1`, `allThreadsStopped: true`.

If `attach` returns `success: false`, check the host's stdout — most failures here are because `--machine` resolution failed.

---

## 3 — Send `configurationDone`

Client action: send `configurationDone`.

**Expected:** `success: true`. No body. After this point the host may release the CPU if you `continue` — until then it stays paused.

---

## 4 — Threads

Client action: send `threads`.

**Expected response:**
```json
{
  "threads": [
    { "id": 1, "name": "CPU" }
  ]
}
```

Only ever one thread today.

---

## 5 — Stack trace at entry

Client action: `stackTrace(threadId=1, startFrame=0, levels=20)`.

**Expected:** exactly one frame (frame 0). Because the CPU paused at entry, no CALLs have executed yet, so the tracker is empty.

```json
{
  "stackFrames": [
    { "id": <N>, "name": "0x0000", "line": 0, "column": 0,
      "instructionPointerReference": "0x0000" }
  ],
  "totalFrames": 1
}
```

If you see more than one frame here, the tracker is not empty at entry — that's a server bug worth filing.

---

## 6 — Scopes + variables for frame 0

Client action: `scopes(frameId=<N from step 5>)`.

**Expected:** a list of scopes including (at minimum) a `"Registers"` scope with a non-zero `variablesReference`.

Client action: `variables(variablesReference=<from Registers scope>)`.

**Expected:** a list of registers with `name`, `value`, `type`. Sample for 8080:

```
A    = 0x00     uint8
B    = 0x00     uint8
C    = 0x00     uint8
…
PC   = 0x0000   uint16
SP   = 0x0000   uint16
F    = 0x00     uint8
```

**Failure mode to watch for:** values rendered as 8-digit hex (`0x00000000`) instead of width-correct. That means `[Register(BitWidth = …)]` is missing on the CPU's register class — a quality bug in the CPU port (we just fixed all four in this session, so 8080 / Z80 / 6502 / 6809 should be clean).

---

## 7 — Write a hand-coded program into RAM

Client action: `writeMemory(memoryReference="0x0000", data="MTH/zRAA/EYAhzfTAA==")` (this is base64 of the 22-byte test program; or send hex if your client converts: `31 FF FF CD 10 00 76 3E EE 76 00 00 00 00 00 00 3E 07 32 FD FF C9`).

**Expected:** `success: true` with `bytesWritten: 22`.

**Failure mode:** if `bytesWritten` is less than expected, the bus rejected writes to some addresses — for a flat-RAM machine like `generic8080` this should never happen. If it does, suspect a bug in the host's `WriteMemory` plumbing.

---

## 8 — Verify the program landed via `disassemble`

Client action: `disassemble(memoryReference="0x0000", instructionOffset=0, instructionCount=10)`.

**Expected output (8080 mnemonics):**

```
0x0000  31 FF FF      LXI  SP, $FFFF
0x0003  CD 10 00      CALL $0010
0x0006  76            HLT
0x0007  3E EE         MVI  A, $EE
0x0009  76            HLT
0x000A  00            NOP
0x000B  00            NOP
0x000C  00            NOP
0x000D  00            NOP
0x000E  00            NOP
```

**Failure mode:** instructions decode wrong → CPU's disassembler is broken (unlikely now, but possible after refactors).

---

## 9 — Set an instruction breakpoint

Client action: `setInstructionBreakpoints(breakpoints=[{instructionReference: "0x0015"}])`.

**Expected:** `success: true`, response body contains `breakpoints: [{verified: true, instructionReference: "0x0015"}]`.

A `verified: false` here means the BP table refused the address — usually because the machine doesn't have memory at that address. For `generic8080` it's full flat RAM, so verified should always be true.

---

## 10 — Continue execution until the BP fires

Client action: `continue(threadId=1)`.

**Expected:**
1. Response `success: true`.
2. CPU executes `LXI SP`, then `CALL $0010`, then `MVI A, $07`, then `STA $FFFD`, then arrives at `RET` ($0015).
3. `stopped` event arrives with `reason: "breakpoint"`, `threadId: 1`, `hitBreakpointIds: [<id from step 9>]`.

If the `stopped` event doesn't arrive within a few seconds, the BP wasn't actually installed — re-check step 9's `verified` value.

---

## 11 — Stack trace inside the corrupted-RET scenario

Client action: `stackTrace(threadId=1, startFrame=0, levels=20)`.

**Expected:** exactly two frames:

```
frame 0:  name="0x0015" or "SUB" (if symbols loaded)   pc="0x0015"
frame 1:  name="0x0003" or "MAIN+0x3"                  pc="0x0003"
```

Frame 1 is the caller — `callerPc` of the CALL at $0003. This is the canonical Frame quadruple semantic from ADR 0002 (`callSitePc` populates older frames).

---

## 12 — Inspect the corrupted stack slot

Client action: `readMemory(memoryReference="0xFFFD", count=2)`.

**Expected response:**
```json
{ "address": "0xFFFD", "data": "<base64 of '07 00'>" }
```

Decoded: byte at `$FFFD` = `0x07` (PCL has been rewritten from `$06` to `$07` by the `STA` at $0012). Byte at `$FFFE` = `0x00` (PCH unchanged).

This proves the corrupted-return scenario: the silicon stack will pop `$0007` instead of the originally-pushed `$0006` when the RET executes next.

---

## 13 — Single-step the RET and confirm divergence

Client action: `next(threadId=1)` (step over).

**Expected:**
- `stopped` event with `reason: "step"`.
- Next `stackTrace`: frame 0 has `pc="0x0007"`. **NOT** `0x0006`. The corrupted return diverted control.

This is the pure-tracker contract from ADR 0003: the tracker recorded `returnPc=$0006` at CALL time, but the silicon stack was rewritten, so execution lands at the corrupted address.

---

## 14 — Continue to completion

Client action: `continue(threadId=1)`.

**Expected:**
- CPU executes `MVI A, $EE` at $0007, then HLT at $0009.
- `stopped` event with `reason: "halt"` or `"step"` and the CPU at PC=$0009 (or $000A depending on the host's HLT-advance behavior).

Client action: re-fetch variables.

**Expected:** register A = `0xEE`. This proves the REDIRECT path executed.

---

## 15 — Disconnect cleanly

Client action: `disconnect(terminateDebuggee=false)`.

**Expected:**
- Server response `success: true`.
- `terminated` event arrives.
- The host process keeps running. You can re-connect from a fresh client and the tracker / breakpoints are reset to a clean state.

If `disconnect` hangs the client (no response after 1 second), the server-side disconnect handling is broken — file a bug.

---

## 16 — Shutdown the host

In the host terminal, press `Ctrl+C` OR type `exit` at the `cli>` prompt.

**Expected:** clean shutdown, no stack trace, process exits with code 0.

---

## Pass criteria

You completed all 16 steps and observed the expected results.

You can now claim end-to-end DAP works for:
- TCP transport
- `initialize` / `attach` / `configurationDone` lifecycle
- Threads / stack trace / scopes / variables
- Memory read + write
- Disassembly
- Instruction breakpoints
- Continue + step
- Disconnect
- Tracker / silicon divergence observable
- Frame quadruple rendering

Anything broken at step N means the contract between your DAP client and the server disagrees there. Step N is the line in this document to fix together.

---

## Smoke-test from the MCP tools (alternative client)

To run the same procedure from within a Claude session via MCP:

```text
debug_connect(host="localhost", port=4711)
debug_status()                                                # step 2
debug_threads()                                               # step 4
debug_stack_trace(threadId=1)                                 # step 5
# … etc
debug_write_memory(memoryReference="0x0000",
                   data="31 FF FF CD 10 00 76 3E EE 76 00 00 00 00 00 00 3E 07 32 FD FF C9")
debug_disassemble(memoryReference="0x0000", instructionCount=10)
debug_set_instruction_breakpoints(addresses=["0x15"])
debug_continue()
# wait for stopped via repeated debug_status until state=="stopped"
debug_stack_trace(threadId=1)
debug_read_memory(memoryReference="0xFFFD", count=2)
debug_step_over(threadId=1)
debug_continue()
debug_disconnect()
```

Same expectations as steps 2-15 of the GUI procedure.
