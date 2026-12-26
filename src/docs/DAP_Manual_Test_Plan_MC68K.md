# DAP Manual Test Plan — Motorola MC68000

**Purpose:** human-driven, step-by-step validation of the RetroCore DAP server against the MC68000 CPU emulator. Each step lists the action and the expected observable result. Failure at any step means the client and server disagree on the contract — investigate before continuing.

**Estimated time:** ~90 minutes for the full suite; ~10 minutes for the smoke-only path (sections 0, 1, 2, 14).

**Convention used throughout this doc:**
- *"In Terminal A"* / *"host REPL"* = the PowerShell window where `dapmachine` is running. Its prompt is `cli>`.
- *"In Terminal B"* / *"client"* = your DAP client (VS Code debug console, dap-debugger GUI command palette, MCP tool call, or C# harness — see §0.4).
- All filesystem paths are Windows-style absolute paths rooted at `E:\Dev\Repos\Ronny\RetroCore`.
- All hex addresses are byte addresses unless noted.

**Companion documents:**
- `DOCS/DAP_Smoke_Test_Procedure.md` — 5-minute smoke for the 8080. Run that first to verify the DAP server itself works before exercising 68K-specific behaviour.
- `src/CPU/RetroCore.CPU.MC68K/DAP.md` — protocol surface, frame-quadruple contract, supported commands.
- `DOCS/DAP_Integration_Test_Report.md` — auto-aggregated report of the 38 MC68K integration tests. This manual plan covers the same scenarios as a human walkthrough plus 68K-only manual exercises not in the auto suite.

**Validation status:** sections 1.2, 2.1, 2.2, 2.5, 4.1, 4.2, 4.7, 6.1, 8.8 verified end-to-end on 2026-05-29 via MCP DAP tools against a live `dapmachine --machine generic68k --dap --wait` host. Findings recorded in §X below — five small server-side discrepancies, no protocol-level failures.

---

## 0 — Prerequisites checklist

### 0.1 — Where everything lives

| Thing | Path |
|---|---|
| Repository root (everywhere this doc says "from the repo root") | `E:\Dev\Repos\Ronny\RetroCore` |
| Host project (the DAP server) | `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost` |
| Host executable (after build) | `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost\bin\Debug\net9.0\dapmachine.exe` |
| Per-CPU DAP doc (read first) | `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.MC68K\DAP.md` |
| Working folder for test binaries (this doc creates them here) | `E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-mc68k\` |
| DAP listener port (default) | `localhost:4711` |
| Auto-test report (the parallel comparison) | `E:\Dev\Repos\Ronny\RetroCore\DOCS\DAP_Integration_Test_Report.md` |

Create the working folder once now and leave it alone for the duration of the test run:

```powershell
# In any PowerShell window:
New-Item -ItemType Directory -Force -Path E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-mc68k | Out-Null
```

All binaries you'll create live in that folder. Wipe it between major test passes if you want a clean slate.

### 0.2 — Two terminals: host + client

The DAP host runs in the **foreground** and prints log lines as the CPU executes. You'll need a **second terminal** (or VS Code's debug console, or the visual GUI) for the DAP client. Do NOT try to drive both from one window.

```
┌─ Terminal A: host (PowerShell) ───┐    ┌─ Terminal B: client (anywhere) ──┐
│ cd E:\Dev\Repos\Ronny\RetroCore   │    │ VS Code | dap-debugger GUI |    │
│ dotnet run --project …            │    │ DapClient harness | MCP tools    │
│ [dap] listening on localhost:4711 │◄───┤ connect to localhost:4711       │
│ Attached (paused): …              │    │                                  │
│ cli>                              │    │ initialize → continue → step …   │
└───────────────────────────────────┘    └──────────────────────────────────┘
```

Recommended layout: VS Code split window — left pane for the host (integrated terminal), right pane for the DAP debug view.

### 0.3 — Build the host once

Open **Terminal A** (PowerShell, not WSL — the build is faster on native Windows):

```powershell
cd E:\Dev\Repos\Ronny\RetroCore
dotnet build src\Apps\DapMachineHost\DapMachineHost.csproj -c Debug --nologo
```

**Expected:** `Build succeeded. 0 Warning(s). 0 Error(s).` Don't proceed past Section 0 until this is green.

### 0.4 — Pick a DAP client (only need one)

| Client | How to start it | Connection |
|---|---|---|
| **VS Code** (recommended for visual stepping) | Open `E:\Dev\Repos\Ronny\RetroCore` as a folder; create `.vscode\launch.json` per §0.5; press F5 | Auto via launch.json |
| **`dap-debugger` GUI** | `cd ~/repos/libdap/tools/dap-debugger && cargo run` (per `DOCS/DAP_Smoke_Test_Procedure.md`) | `localhost:4711` |
| **MCP DAP tools** | In an LLM session that has `mcp__dap-debugger__*` tools | `mcp__dap-debugger__debug_connect host=localhost port=4711` |
| **In-repo `DapClient`** | Write a 10-line C# harness — see `src/Debugger/RetroCore.Debugger.Dap.Client/` for the API | TCP socket to 4711 |

### 0.5 — VS Code launch.json (if using VS Code as client)

Save as `E:\Dev\Repos\Ronny\RetroCore\.vscode\launch.json`:

```json
{
  "version": "0.2.0",
  "configurations": [
    {
      "name": "Attach to dapmachine (MC68K, localhost:4711)",
      "type": "debugger-adapter",
      "request": "attach",
      "debugServer": 4711,
      "stopOnEntry": true
    }
  ]
}
```

The `type` value (`debugger-adapter`) is just a label your client extension recognises. Real value comes from `debugServer: 4711` — VS Code connects to that port.

### 0.6 — Checklist (tick before starting Section 1)

- [ ] `E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-mc68k\` exists.
- [ ] Section 0.3 build is green (0 errors / 0 warnings).
- [ ] A DAP client is built and ready (one of the four in §0.4).
- [ ] TCP port 4711 is free (`netstat -ano | findstr 4711` returns nothing).
- [ ] You have read `src\CPU\RetroCore.CPU.MC68K\DAP.md` §5 — Frame quadruple contract. The plan references `callSitePc` / `returnPc` / `currentPc` throughout.
- [ ] Two terminals are open: **Terminal A** sitting at `E:\Dev\Repos\Ronny\RetroCore` for the host, **Terminal B** for the client (or VS Code with launch.json ready).

> **WSL → Windows note:** if your DAP client is in WSL and the host runs on Windows, replace `localhost` with the Windows host's eth0 IP — `ip route show | grep default` from WSL gives it.

---

## 1 — Launch & attach

> **Reminder from §0.2:** every command labelled "**In Terminal A**" runs in the PowerShell window at `E:\Dev\Repos\Ronny\RetroCore`. Every command labelled "**In Terminal B / client**" runs against the connected DAP client (VS Code's debug console, the GUI's command palette, the MCP tool, or your C# harness).

### 1.1 — Materialise the smoke test files (Terminal A)

```powershell
cd E:\Dev\Repos\Ronny\RetroCore
$dir = "E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-mc68k"
$prog = [byte[]](0x4E,0x71, 0x4E,0x71, 0x60,0xFE)          # NOP NOP BRA *
$vec  = [byte[]](0x00,0x0F,0xFF,0xFC, 0x00,0x00,0x10,0x00) # SSP=$000FFFFC, PC=$00001000
$sym  = "0x1000 MAIN`n0x1004 IDLE`n"
[IO.File]::WriteAllBytes("$dir\smoke.bin", $prog)
[IO.File]::WriteAllBytes("$dir\smoke.vec", $vec)
[IO.File]::WriteAllText( "$dir\smoke.sym", $sym)
ls $dir
```

**Expected:** three files visible — `smoke.bin` (6 bytes), `smoke.vec` (8 bytes), `smoke.sym` (~25 bytes).

### 1.2 — Launch the host (Terminal A)

Still in `E:\Dev\Repos\Ronny\RetroCore`:

```powershell
dotnet run --project src\Apps\DapMachineHost\DapMachineHost.csproj -- `
    --machine generic68k `
    --load E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-mc68k\smoke.vec@0x0 `
    --load E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-mc68k\smoke.bin@0x1000 `
    --symbols E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-mc68k\smoke.sym `
    --dap --wait
```

**Expected stdout (last six lines):**
```
[host] loaded 8 bytes from 'E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-mc68k\smoke.vec' at $00000000
[host] loaded 6 bytes from 'E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-mc68k\smoke.bin' at $00001000
[host] loaded 2 symbol(s) from 'E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-mc68k\smoke.sym'
[dap] listening on 0.0.0.0 (all interfaces):4711  (will hold at entry until first continue)
Attached (paused): Generic Motorola MC68000 (generic68k). …
cli>
```

**Leave this terminal running.** Closing it terminates the DAP server. The `cli>` prompt is the host's REPL — you can type `cpu.regs`, `mem.read 0x1000 16`, etc. at any time without interfering with the connected client.

**Verify:** the four host lines all appear in order; no error lines.

### 1.2 — Attach the DAP client (Terminal B)

Pick **one** of the four clients from §0.4. Do NOT mix.

**If using VS Code:**
1. In a fresh window, `File → Open Folder…` → `E:\Dev\Repos\Ronny\RetroCore`.
2. Ensure `.vscode\launch.json` from §0.5 exists.
3. `Run → Start Debugging` (F5). Select the "Attach to dapmachine" config.
4. The Run/Debug panel should show the call stack with 1 frame, and the Variables panel populated with D0…D7, A0…A6, etc.

**If using the `dap-debugger` GUI:**
1. `cd ~/repos/libdap/tools/dap-debugger && cargo run` (per `DOCS/DAP_Smoke_Test_Procedure.md`).
2. In the GUI's Connect dialog: host `localhost`, port `4711`. Click Connect.

**If using MCP DAP tools (agent-driven):**
```
mcp__dap-debugger__debug_connect host=localhost port=4711
mcp__dap-debugger__debug_status            # confirm Attached
```

**If using the in-repo `DapClient`:** start your C# harness; it should call `transport.Connect("localhost", 4711)`, then issue `initialize`, then `attach`.

**Expected (any client):** `initialize` returns capabilities including:
- `supportsInstructionBreakpoints: true`
- `supportsDisassembleRequest: true`
- `supportsReadMemoryRequest: true`
- `supportsWriteMemoryRequest: true`
- `supportsSetVariable: true`

After `attach`, the client shows the machine as **paused at $1000**.

**Verify:** ask the client to show the current PC (in VS Code: hover over PC in the Variables panel, or `Debug Console: -exec read PC`; in the GUI: register pane; via MCP: `mcp__dap-debugger__debug_variables`). Must read `$00001000` — the value seeded into the reset vector at $000004 by the `--load smoke.vec@0x0` flag.

**If verification fails:** check the host terminal (A) — if you don't see `[dap] listening on … :4711` then the host didn't start the listener; restart with `--dap` explicit. If you see "Connection refused" on the client side, the host probably crashed — check Terminal A for a stack trace.

### 1.3 — Confirm symbols loaded

**Action:** request `stackTrace` from the client.

**Expected:** 1 frame whose Name resolves to `MAIN` (or `MAIN+0x0`), not a bare hex address.

**Verify:** if the name is `0x1000`, the `--symbols` flag silently failed — restart with `--no-banner` removed and confirm the `[host] loaded 2 symbol(s)` line printed at startup.

---

## 2 — Basic execution control

### 2.1 — Step over a single NOP

**Action:** issue DAP `next` (step over).

**Expected:** CPU executes the NOP at $1000; new PC = $1002. Single `stopped` event with `reason: "step"`.

**Verify:** read PC; must be `$00001002`. Read the variable `Cycles` — must be non-zero (4 cycles for NOP on 68000).

### 2.2 — Step over another NOP

**Action:** `next` again.

**Expected:** PC = $1004.

### 2.3 — Continue into the BRA-self idle

**Action:** `continue`.

**Expected:** CPU starts running; immediately settles in the BRA-self loop at $1004. No `stopped` event fires.

**Verify:** wait a second; PC is still $1004 (BRA-self pins it). The CPU is running, not paused.

### 2.4 — Pause the running CPU

**Action:** `pause`.

**Expected:** `stopped` event with `reason: "pause"`. CPU at $1004 (the BRA-self instruction).

### 2.5 — Set an instruction breakpoint at MAIN

**Action:** `setInstructionBreakpoints` with `[{instructionReference: "0x1000"}]`.

**Expected:** response includes one verified BP. `breakpoint` event fires with `verified: true`.

### 2.6 — Restart

**Action:** `restart`.

**Expected:** CPU resets; PC re-reads the vector and lands at $1000; `stopped` event with `reason: "entry"` or similar.

**Verify:** PC = $1000. The BP set in 2.5 should still be installed (DAP clients typically re-issue BPs on restart, but the server's table also persists across reset — both behaviours are acceptable).

### 2.7 — Continue and observe BP hit

**Action:** `continue`.

**Expected:** CPU executes nothing (PC was already at the BP). `stopped` event fires with `reason: "breakpoint"`. PC = $1000.

**Verify:** `LastStopReason` (visible in the client's status panel) contains the word "breakpoint".

### 2.8 — Clear the BP, continue, settle in idle

**Action:** `setInstructionBreakpoints` with an empty array. Then `continue`.

**Expected:** CPU runs through both NOPs into the BRA-self idle. PC = $1004.

---

## 3 — Stack trace + symbols

### 3.1 — Mount the Basic JSR/RTS program

Save Appendix A.2 (the basic program) at `$1000`, the same vec at `$0`, and these symbols:

```
0x1000 ENTRY
0x1010 MAIN
```

Restart the host with `--load`, `--symbols`. Or use `restart` + `mem.write` from the REPL.

### 3.2 — Continue and let it settle

**Action:** `continue` from PC=$1000.

**Expected:** CPU executes `JSR ($1010).L` → MAIN runs `MOVEQ #$77, D0` → `RTS` → returns to $1006 (BRA-self idle). PC settles at $1006.

### 3.3 — Verify D0 was loaded

**Action:** read register D0 via `variables`.

**Expected:** D0 = `$00000077` (MOVEQ #$77 zero-extends since high bit is clear).

### 3.4 — Stack trace shows 1 frame after balanced JSR/RTS

**Action:** `stackTrace { threadId: 1 }`.

**Expected:** exactly 1 frame, Name resolves to `ENTRY+0x6` (or `0x1006` if `ENTRY` symbol isn't installed — the BRA-self idle is past ENTRY's start).

**Verify:** `stackFrames.Count == 1`. Frame `instructionPointerReference` parses as $1006.

### 3.5 — Mount nested-3-deep program

Save Appendix A.3 + symbols:

```
0x1000 MAIN
0x1010 SUB1
0x1020 SUB2
```

Restart, continue, let it settle inside SUB2's BRA-self.

**Verify:** PC = $1022, D0 = `$FFFFFF99` (MOVEQ #-103 sign-extends).

### 3.6 — Stack trace shows 3 frames, innermost-first

**Action:** `stackTrace`.

**Expected:** 3 frames in this order:
1. `SUB2+0x2` (current, at the BRA-self)
2. `SUB1` (call site at $1016 — wait, that's the RTS. Let me restate. Frame 1 is at SUB1's callSitePc = $1010 → `SUB1`)
3. `MAIN` (call site at $1000 → `MAIN`)

**Verify:** `stackFrames[0].name` contains "SUB2"; `stackFrames[1].name` contains "SUB1"; `stackFrames[2].name` contains "MAIN".

### 3.7 — BSR.W variant

Save Appendix A.4 (`BSR.W +$0E` instead of `JSR.L`). Symbols:

```
0x1000 MAIN
0x1010 BSR_TARGET
```

Restart, continue. PC settles at $1004 (BSR.W's 4-byte return idle).

**Verify:** D0 = `$00000055`; `stackTrace` returns 1 frame; tracker recorded callerPc=$1000 even though BSR.W is shorter than JSR.L.

### 3.8 — Mid-attach renders current PC only (ADR 0001)

**Action:** disconnect the DAP client. From the host REPL, type `machine.step` several times to advance the CPU 5–10 instructions into the program WITHOUT a debugger attached. Then reconnect the DAP client.

**Expected:** `stackTrace` returns exactly 1 frame — the current PC only. No fake history reconstructed from the supervisor stack.

**Verify:** this is the documented pure-tracker limit. If the client shows 3 frames after mid-attach, the server is illegally reconstructing from memory — escalate.

### 3.9 — Stripped binary (no symbols) renders hex

**Action:** restart with `--load` but NO `--symbols`. Run the nested program to SUB2.

**Expected:** all 3 stack frames render as `0xNNNNNNNN` hex literals, not symbol names. No frame Name is empty.

### 3.10 — Recursion does not collapse duplicate frame names

Save Appendix A.5 (a `RECURSE` function that calls itself with `D1` as counter, depth=4). Run until paused at maximum recursion.

**Action:** `stackTrace`.

**Expected:** exactly 5 frames. Frames 1–4 all render as `RECURSE` (the recursive call sites). Frame 0 is also `RECURSE+offset`. The client must NOT collapse them into one row.

**Verify:** `stackFrames.Count == 5`; for `i in 0..4`, `frames[i].name` contains "RECURSE".

---

## 4 — Register inspection

### 4.1 — Scopes returns the Registers scope

**Action:** `scopes { frameId: 0 }`.

**Expected:** at least one scope returned, named `Registers` (or similar). `variablesReference` is a non-zero handle.

### 4.2 — Variables returns the full 68K register surface

**Action:** `variables { variablesReference: <handle from 4.1> }`.

**Expected:** at minimum these entries appear:
- D0, D1, D2, D3, D4, D5, D6, D7 (32-bit each)
- A0, A1, A2, A3, A4, A5, A6 (32-bit each)
- USP, SSP, MSP (32-bit each — A7 is intentionally NOT in the list because it's a virtual register)
- PC, PPC, VBR (32-bit)
- IR (16-bit)
- SR (16-bit, flags-register)
- CCR (8-bit)
- X, N, Z, V, C (1-bit each — individual CCR bits)
- S, M, T1, T0 (1-bit — mode bits)
- IPL (8-bit)
- SFC, DFC (8-bit, 68010+)

**Verify:** count ≥ 30. PC value matches the current execution point.

### 4.3 — Bit-width is reported correctly

**Action:** read the `Value` (or equivalent type-width hint) for each register.

**Expected:**
- D0–D7, A0–A6, USP/SSP/MSP, PC: shown as 8 hex digits (32-bit) or labelled 32-bit.
- SR: shown as 4 hex digits (16-bit) or labelled 16-bit.
- CCR: shown as 2 hex digits (8-bit) or labelled 8-bit.
- X/N/Z/V/C: shown as 0 or 1 (1-bit) or labelled 1-bit.

**Verify:** if PC shows as `0x1000` instead of `0x00001000`, the bit-width filter is broken — escalate.

### 4.4 — setVariable updates the CPU

**Action:** `setVariable` on D3 with value `0xDEADBEEF`.

**Expected:** response success. `invalidated` event fires with `areas: ["variables", "stacks"]` so the UI repaints. Subsequent `variables` request shows D3 = `0xDEADBEEF`.

**Verify:** also check that `cpu.regs` (host REPL) reports D3=$DEADBEEF.

### 4.5 — setVariable on a 1-bit flag

**Action:** `setVariable` on Z with value `1`.

**Expected:** success. Reading SR shows the Z bit (bit 2 of CCR) now set.

### 4.6 — setVariable rejects out-of-range values

**Action:** `setVariable` on CCR (8-bit) with value `0x1FF`.

**Expected:** request either fails (success: false) OR clamps to `0xFF` — but does NOT silently overflow into the unrelated SR supervisor byte.

**Verify:** read SR — its high byte must be unchanged.

### 4.7 — Internal scratch fields are not exposed

**Action:** scan the variables list for entries like `PrefetchAddress`, `PrefetchData`, `MmuEnabled`, `FlowChangeFlag`, `ReservedSRBits`, `Is010Plus`, `Is020Plus`, etc.

**Expected:** none of these appear (they live on `CpuState` but are NOT `[Register]`-decorated).

**Verify:** if any internal scratch field is visible, the IsVisible filter is broken — escalate.

### 4.8 — FPU registers visible at 68040+ (skip on M68000)

**Action:** restart with `--cpu-level M68040` (if the host exposes this; otherwise skip).

**Expected:** variables list additionally contains FP0–FP7 (64-bit), FPCR, FPSR, FPIAR (32-bit each).

---

## 5 — Memory operations

### 5.1 — readMemory returns the program bytes

**Action:** `readMemory { memoryReference: "0x1000", count: 12 }`.

**Expected:** response data is base64-encoded; decoded bytes are the first 12 bytes of the mounted program. For the basic program (Appendix A.2): `4E B9 00 00 10 10 60 FE 00 00 00 00`.

### 5.2 — readMemory across address-mask wrap

**Action:** `readMemory { memoryReference: "0xFFFFFFF0", count: 16 }`.

**Expected:** on M68000 (24-bit address mask) the request reads from `$00FFFFF0..$00FFFFFF` — outside the 1 MB RAM region. Behaviour is bus-dependent:
- The flat-RAM bus may return zeros, or
- The CPU may raise a bus error.

**Verify:** request does NOT crash the host. Either zeros or an explicit error response is acceptable.

### 5.3 — writeMemory at a known location

**Action:** `writeMemory { memoryReference: "0x2000", data: "<base64 of 'CAFE'>" }` (i.e. bytes `CA FE`).

**Expected:** response success. `memory` event fires with `memoryReference: "0x2000"` so client UI refreshes its memory view.

**Verify:** subsequent `readMemory { memoryReference: "0x2000", count: 2 }` returns the bytes `CA FE`.

### 5.4 — writeMemory at the vector table

**Action:** write 4 bytes `00 00 11 00` to address `0x94` (TRAP #5 vector).

**Expected:** success. Next time TRAP #5 fires, the CPU jumps to $1100 instead of whatever vector $94 previously held.

### 5.5 — Data watchpoint on a stack address

> **Wired as of 2026-05-29**: `SystemBus.WriteMemory` / `WriteMemory16` / `WriteMemory32` raise `Bus.MemoryAccessed`, the watchpoint manager fires on it, and `DapDebugSession.MatchAndFire` emits the stopped event. Verified by `Cpu68KDapDataBreakpointTests.DataBreakpoint_WriteToWatchedAddress_EmitsStoppedEvent`.

**Action:** `dataBreakpointInfo` + `setDataBreakpoints` on address `$FFFFB` (the low byte of SUB1's pushed return PC in the nested program). Reset the machine, continue.

**Expected:** when SUB1's JSR pushes the return PC and writes the low byte to $FFFFB, the watchpoint fires. `stopped` event with `reason: "data breakpoint"`.

**Verify (more important):** the `stopped` event's `reason` field is `"data breakpoint"` (or `DataBreakpoint` in the enum), NOT `"pause"`. A regression that races the BP reason against `OnCpuStopModeChanged`'s Pause emission is what motivated the dedicated reason-string skip in `DapDebugSession.OnCpuStopModeChanged`.

---

## 6 — Disassembly

### 6.1 — Disassemble at $1000 returns the JSR correctly

Use the basic program (Appendix A.2). Reset.

**Action:** `disassemble { memoryReference: "0x1000", instructionCount: 5 }`.

**Expected:** exactly 5 instructions returned, in this order:

| # | Address    | InstructionBytes              | Instruction (approx)       |
|---|------------|-------------------------------|----------------------------|
| 0 | `0x1000`   | `4E B9 00 00 10 10`           | `JSR ($00001010).L`        |
| 1 | `0x1006`   | `60 FE`                       | `BRA *` (or `BRA $1006`)   |
| 2 | `0x1008`   | (zero bytes)                  | `ORI.B #imm, D0` or `???`  |
| 3 | `0x100A`   | (zero bytes)                  | `ORI.B #imm, D0` or `???`  |
| 4 | `0x100C`   | (zero bytes)                  | `ORI.B #imm, D0` or `???`  |

**Verify (most important):** entry 0's `InstructionBytes` must contain **all six bytes** `4E B9 00 00 10 10`, NOT just `4E`. If only 1 byte appears, the disassembler exposure is broken — this regressed in a prior session and was fixed; this is the canary.

### 6.2 — Disassemble across the program origin shows symbols

Load the nested program (A.3) with symbols.

**Action:** `disassemble { memoryReference: "0x1000", instructionCount: 12 }`.

**Expected:** rows at $1000 (MAIN), $1010 (SUB1), $1020 (SUB2) carry the symbol name as a `symbol` field or in the `instruction` text.

### 6.3 — Disassemble through MOVEM

Save Appendix A.6 (a MOVEM-heavy program). Disassemble.

**Expected:** the 4-byte `MOVEM.L D0-D3/A0,-(A7)` (`48 E7 F0 80`) appears as a single row with all 4 bytes.

### 6.4 — Disassemble through TRAP #5

Use Appendix A.7. Disassemble at the TRAP instruction.

**Expected:** row at the TRAP address shows `4E 45` (2 bytes), instruction text `TRAP #5`.

### 6.5 — Disassemble through BSR.W

Use Appendix A.4. Disassemble at the BSR.

**Expected:** row at the BSR address shows `61 00 00 0E` (4 bytes), instruction text approximately `BSR.W $100E` (or `BSR.W +$0E`, formatter-dependent).

### 6.6 — Disassemble negative-direction offset

**Action:** `disassemble { memoryReference: "0x1010", instructionOffset: -3, instructionCount: 8 }`.

**Expected:** 8 instructions starting from a point before $1010, walking backwards by 3 instructions then forward.

**Note:** instruction-offset is hard for variable-width ISAs. The server may approximate; what matters is that 8 rows return and the row at $1010 still shows the SUB1 entry.

---

## 7 — 68K-specific exception flows

This is where the 68K diverges from every 8-bit CPU in the suite. **Read `src/CPU/RetroCore.CPU.MC68K/DAP.md` §9.3 (TRAP vs A-line push-PC divergence) before starting.**

### 7.1 — TRAP #5 entry pushes the post-fetch PC

Use Appendix A.7.

```
0x1000 MAIN
0x1100 TRAP5_HANDLER
```

Set a BP at $1100 (the handler entry). Continue.

**Expected:** TRAP #5 (opcode $4E45 at $1002) vectors via offset $94 → handler at $1100. CPU stops at the BP.

**Verify:**
- PC = $1100.
- `stackTrace` returns 2 frames: `[TRAP5_HANDLER, MAIN+0x2]`. The MAIN frame's call site = $1002 = the TRAP instruction's address. callerPc == returnPc per ADR 0002.
- SP points 6 bytes below the original SSP ($000FFFF6) — SR (2 bytes) + PC (4 bytes) pushed.

### 7.2 — RTE returns to the instruction AFTER TRAP

Clear the BP at $1100, set a BP at $1004 (the NOP after TRAP). Continue.

**Expected:** handler MOVEQ runs, RTE pops SR + PC. CPU stops at $1004.

**Verify:** PC = $1004 (NOT $1002). `stackTrace` count back to 1. SP back to original SSP.

### 7.3 — A-line emulator trap pushes the OPCODE address

Save Appendix A.8 (an `$A000` A-line opcode + handler at $1100 + vector 10 = $28 → $1100). Set BP at $1100. Continue.

**Expected:** A-line at $1000 vectors via offset $28 → handler. CPU stops at $1100.

**Verify:**
- `stackTrace` shows 2 frames; the MAIN frame's call site = $1000 (the A-line opcode itself, NOT $1002 — this is the A-line silicon contract).

### 7.4 — RTE returns to the A-line OPCODE (not past it)

Clear $1100 BP, set BP at $1000. From inside the handler, `continue`.

**Expected:** handler RTE pops SR + PC. CPU stops back at $1000 — the A-line opcode itself. If you continue again without modifying memory, it'd re-vector to the handler in an infinite loop (real Toolbox handlers increment the stacked PC before RTE).

**Verify:** PC = $1000. This is the documented Mac OS Toolbox dispatch pattern.

### 7.5 — F-line emulator trap (vector 11 = $2C)

Like 7.3 but with opcode `$F000`. Set vector $2C → $1100 first (via `mem.write`).

**Expected:** identical behaviour to A-line — PC at handler, RTE returns to the F-line opcode.

### 7.6 — Nested trap inside JSR

Save Appendix A.9 (JSR into SUB, SUB issues TRAP #5).

**Action:** set a BP at the TRAP5 handler. Continue from reset.

**Expected:** at the BP, `stackTrace` shows 3 frames: `[TRAP5_HANDLER, SUB, MAIN]`. Depth path: 0 → 1 (JSR) → 2 (TRAP) → 1 (RTE) → 0 (RTS).

**Verify:** continue past the RTE, then past SUB's RTS; PC settles at MAIN's BRA-self; `stackTrace.Count == 1`.

### 7.7 — Divide-by-zero trap (vector 5)

Save Appendix A.10:
- $1000: `MOVE.L #0, D1`
- $1006: `MOVE.L #$1234, D0`
- $100C: `DIVU.W D1, D0` (divide by zero)
- $100E: BRA-self

Vector $14 (= 5*4) → $1100; handler at $1100: MOVEQ #$DA, D0; RTE.

**Expected:** DIVU traps; CPU at handler ($1100). After RTE, PC at $100E.

### 7.8 — Illegal instruction (vector 4)

**Action:** mount a program with `$4AFC` (the canonical illegal-instruction opcode) at $1000. Set vector $10 → $1100. Continue.

**Expected:** vectors to handler. After RTE, PC re-enters the illegal opcode (silicon contract — handler must skip past it).

### 7.9 — Privilege violation (vector 8)

Save a program with a user-mode opcode that requires supervisor:
- $1000: `ANDI.W #$DFFF, SR` (clears S bit — drops to user mode). Now in user mode, USP is active.
- $1006: `MOVE.W SR, D0` — wait, MOVE-FROM-SR is privileged on 68010+. On 68000 it's NOT privileged. Use `MOVE.W D0, SR` (privileged on 68000 too).
- $1008: BRA-self

Vector $20 (= 8*4) → $1100. Continue.

**Expected:** the `MOVE.W D0, SR` in user mode traps to vector 8. CPU at handler. `stackTrace` shows the MAIN frame's call site = $1006 (the offending instruction).

**Verify:** SR's S bit is now SET again (trap entry forces supervisor mode).

### 7.10 — Bus error (read from unmapped region) — M68000 only

**Action:** use a program that does `MOVE.L $01000000, D0` (read from $01000000 — outside the 1 MB Generic68K RAM). Set vector $8 (= 2*4) → $1100.

**Expected:** address $01000000 wraps to $00000000 under the 68000's 24-bit address mask, so this actually reads vector $0 (SSP). NOT a bus error.

To actually trigger a bus error on Generic68K (1 MB RAM, mask $00FFFFFF): use `MOVE.L $00100000, D0` (= 1 MB exactly, just above RAM). Vector $8 must be seeded.

**Expected:** bus error vector dispatched. PC at handler. The 68000's bus-error stack frame includes SSW + fault address + 22 words of internal state.

**Note:** the Generic68K flat RAM bus may return zeros for the high addresses rather than raising bus error. If so, this test is N/A — bus error semantics depend on the specific machine's bus implementation, not the CPU.

### 7.11 — Address error (odd word fetch) — M68000 only

**Action:** mount a program where the PC ends up odd-aligned:
- $1000: `JMP $1003` (jump to odd address)

Vector $C (= 3*4) → $1100.

**Expected:** address error vector dispatched on the next instruction fetch. PC at handler.

**Note:** 68020+ tolerates odd word access (only odd long access traps). If `--cpu-level` is M68020+, this test may not trigger.

---

## 8 — Stack mechanics

### 8.1 — Big-endian longword push verification

Use the basic program. Set a BP at $1010 (MAIN entry). Continue.

**Action:** read 4 bytes at the current SSP.

**Expected:** memory at `[SSP, SSP+3]` reads as `00 00 10 06` — the post-JSR return PC ($00001006), big-endian.

**Verify (3 views of one fact, per the StackMemory integration test):**
1. **Write sequence**: the 68K pushes the long via 1 longword write (`SP -= 4; mem[SP..SP+3] = (PC>>24, PC>>16, PC>>8, PC)`).
2. **Final layout**: byte at SSP = $00, SSP+1 = $00, SSP+2 = $10, SSP+3 = $06.
3. **Logical longword**: `(b0<<24)|(b1<<16)|(b2<<8)|b3 = $00001006` matches what RTS will pop.

### 8.2 — RTS restores SSP exactly

Continue past the RTS.

**Expected:** SSP back to the value before the JSR. Difference = +4.

### 8.3 — Switch to user mode and observe USP

**Action:** from the host REPL, `cpu.regs` shows current SSP. Then issue `cpu.set SR 0x0700` (clear S bit — drops to user mode, IPL=7). 

**Expected:** A7 now resolves to USP, not SSP. In the variables view, USP, SSP, MSP all appear as separate entries.

**Verify:** USP is a different value from SSP (was untouched while running supervisor). Push something via `mem.write` — only USP advances.

### 8.4 — MSP on 68020+ master mode (skip on M68000)

If `--cpu-level M68020` is used:

**Action:** set the M bit in SR (`MOVE.W #$3000, SR` — supervisor + master). A7 now resolves to MSP.

**Expected:** MSP visible as a separate register; JSR/RTS work but operate on MSP.

### 8.5 — MOVEM predecrement save layout

Save Appendix A.6 (MOVEM-heavy program). Step through it.

**Action:** before the MOVEM.L D0-D3/A0,-(A7), record SSP. Step the MOVEM. Record SSP again.

**Expected:** SSP delta = -20 (5 longwords × 4 bytes).

**Verify (canonical layout per the Movem integration test):** read 20 bytes at the new SSP. Layout from low to high address:

| Offset | Bytes (BE long) | Content |
|--------|-----------------|---------|
| +0     | 11 11 11 11     | D0      |
| +4     | 22 22 22 22     | D1      |
| +8     | 33 33 33 33     | D2      |
| +12    | 44 44 44 44     | D3      |
| +16    | 00 00 AA AA     | A0      |

If A0 appears before D0 (i.e. the order is reversed), the mask-bit interpretation for `-(An)` is wrong — escalate.

### 8.6 — MOVEM postincrement restore

Continue past the trash + restore sequence in A.6.

**Expected:** SSP back to start. All five registers byte-exact recovered.

### 8.7 — STOP instruction halts the CPU

Save Appendix A.11: `STOP #$2700` (= $4E72 $2700). Continue.

**Expected:** CPU enters StopMode. `stopped` event with `reason: "step"` or `"runtime"` and a descriptive message about STOP.

**Note:** waking from STOP requires an external IRQ with level > 0 and ≥ IPL in SR. Test 9.5 covers wake-from-STOP.

### 8.8 — A7 is NOT exposed as a separate register

**Action:** scan the variables list for `A7`.

**Expected:** `A7` is NOT present — `A0..A6` are the only address registers exposed. The active A7 is reported via USP/SSP/MSP based on current mode bits. This is intentional (`MC68KRegisters.cs` deliberately omits A7).

**Verify:** if A7 appears, it would be ambiguous (which of USP/SSP/MSP?) — this is a regression.

---

## 9 — Interrupts

### 9.1 — Raise auto-vectored IRQ from the host

Mount the basic program. Set a BP at the IRQ handler address you choose (e.g. seed vector $64 = autovector level 1 → $1200; install a small handler at $1200).

**Action:** from the host REPL, `cpu.raise-irq 1` (or equivalent).

**Expected:** at the next instruction boundary, the CPU services IRQ level 1, pushes SR+PC, jumps to vector $64 contents. BP at handler fires.

**Verify:** `stackTrace` shows 2 frames; the MAIN frame's callerPc == returnPc (the IRQ-interrupted instruction's address).

### 9.2 — Vectored IRQ via OnInterruptAcknowledged

Same as 9.1 but with a non-zero vector number provided at IRQ-ack time. Verify the handler at that vector runs.

### 9.3 — IPL masking

**Action:** set SR to `$2700` (supervisor, IPL=7). Raise IRQ level 1.

**Expected:** the IRQ is NOT serviced (level 1 ≤ IPL 7 — wait, that's "≤ IPL means masked"). The CPU continues without entering the handler.

**Verify:** drop IPL to 0 (`cpu.set SR 0x2000`). Now the pending IRQ should service.

### 9.4 — Level-7 NMI bypasses IPL

**Action:** SR=$2700 (IPL=7). Raise IRQ level 7.

**Expected:** IRQ-7 is serviced because level 7 is the non-maskable level (compares ">" not "≥" on the 68K).

### 9.5 — Wake from STOP via IRQ

Use Appendix A.11 (STOP program). After the CPU enters StopMode, raise IRQ level > current IPL.

**Expected:** CPU wakes, services the IRQ, runs the handler.

### 9.6 — IRQ during JSR (nested frame)

Run the nested program; set a BP inside SUB2 ($1020); continue; pause at SUB2. Raise an IRQ. Set a BP at the IRQ handler.

**Expected:** tracker depth was 2 (MAIN→SUB1→SUB2). After IRQ entry, depth = 3. `stackTrace` shows 4 frames: `[HANDLER, SUB2, SUB1, MAIN]`.

---

## 10 — stepOut robustness

### 10.1 — Basic stepOut to JSR's returnPc

Use the nested program. Pause inside SUB2.

**Action:** `stepOut`.

**Expected:** server installs a one-shot BP at SUB1's returnPc ($1016). CPU resumes, runs the RTS, stops at $1016. `stackTrace.Count == 2`.

### 10.2 — stepOut with TRAP fired mid-SUB

Use Appendix A.12 (SUB issues a TRAP between its NOP and RTS).

**Action:** pause inside SUB at $1010. `stepOut`. Continue.

**Expected:** TRAP fires, handler runs, RTE returns to $1014 (SUB's RTS), RTS returns to $1006 — the stepOut BP fires there.

**Verify:** PC = $1006. tracker.Depth = 0.

### 10.3 — Stale stepOut BP after corrupted-RTS

Use Appendix A.13 (SUB corrupts its own return-PC low byte via `MOVE.B #$0E, 3(A7)`).

**Action:** pause inside SUB before the corruption. `stepOut`. Continue.

**Expected:** the stepOut BP was installed at the original returnPc ($1006), but the corrupted RTS lands at $100E instead. The BP at $1006 is NEVER reached.

**Verify (documented ADR 0003 limit):** the BP is still in the table after the CPU runs to completion. `setInstructionBreakpoints { ... }` from the client to enumerate active BPs should still show $1006. This is intentional — the future frame-integrity marker (ADR 0003 follow-up) will sweep stale BPs.

### 10.4 — stepOut across an A-line trap

Mount an A-line program that's been called via JSR. Pause inside the A-line handler. `stepOut`.

**Expected:** stepOut BP installed at the A-line instruction's address (which is what's on the stack — A-line push-PC contract). After RTE, the CPU hits the BP at the A-line opcode itself.

---

## 11 — Adversarial scenarios

These mirror the four `Cpu68KDapAdversarialCompositionTests`. Each is a stress test of the tracker's robustness contract (ADR 0003): no crash, no infinite loop, no negative depth.

### 11.1 — Corrupted-return during nested unwind

Use Appendix A.14. SUB2 rewrites SUB1's pushed PC at A7+7 then RTSs cleanly. SUB1's RTS pulls the corrupted PC and lands at REDIRECT.

**Action:** continue from reset; let it run to completion.

**Expected:** D0 = `$FFFFFFEE`. tracker.Depth = 0. Max depth seen during execution = 2.

**Verify:** `stackTrace` after the program settles shows 1 frame (the REDIRECT idle).

### 11.2 — Self-modifying-return executed 4 times in a loop

Appendix A.15. SUB writes to its own pushed PC's low byte (idempotent — value stays the same), but the store-into-stack path runs 4 times.

**Expected:** D1 = 0, D0 = `$FFFFFFDA`. tracker observes 4 OnCall + 4 OnReturn (depth oscillates 0→1→0 four times).

### 11.3 — Corrupted recursion 3-deep + outermost-frame corruption

Appendix A.16. RECURSE recurses 3 deep. At the bottom (D1=0) it rewrites the OUTERMOST frame's pushed return PC at A7+11. Middle and inner RTSs are clean; outermost RTS diverts to REDIRECT.

**Expected:** max depth = 3. D0 = `$FFFFFFCC`. tracker drains to 0.

### 11.4 — TRAP fires DURING a corrupted-return unwind

Appendix A.17. SUB corrupts its pushed PC, then issues TRAP #5. Handler RTEs; SUB's RTS then pulls the corrupted PC.

**Expected:** max depth = 2 (JSR frame + TRAP frame). D0 = `$FFFFFFDD`. tracker observes 2 pushes + 2 pops; final depth 0.

### 11.5 — Deep recursion + multiple corrupted returns

(Not in the auto suite — manual extension.) Modify A.16 to recurse 6 deep AND corrupt the 2nd and 4th frames. Verify tracker depth never goes negative, final depth = 0, the redirected returns land at the expected addresses.

---

## 12 — Lifecycle

### 12.1 — Detach mid-frame

Run the nested program; pause inside SUB2; tracker depth = 2.

**Action:** disconnect the client (DAP `disconnect` with `terminateDebuggee: false`).

**Expected:** host stays running. The machine and CPU continue executing — confirm via host REPL `cpu.regs` that PC advances.

**Verify (no leak):** reattach with a fresh client; `stackTrace` reports the current state, no stale frames.

### 12.2 — Reattach sees existing frames

Continue from 12.1. While paused inside SUB2 (pre-disconnect), the tracker holds 2 frames.

**Action:** disconnect, then reconnect.

**Expected:** new session's first `stackTrace` returns 3 frames (current PC + 2 caller frames). Tracker persisted across the session boundary.

### 12.3 — Restart fully resets CPU + tracker

**Action:** `restart`.

**Expected:** PC re-reads vectors, lands at $1000. tracker.Depth = 0. All registers reset to power-on values. The BP table either persists (server policy) or clears (client policy — explicit re-arm).

### 12.4 — Terminate

**Action:** `disconnect { terminateDebuggee: true }` or `terminate`.

**Expected:** host's DAP listener detaches; the host process keeps running (you can still type at the REPL). A subsequent attach from a fresh client succeeds.

---

## 13 — CPU-level variants

These exercise capabilities only available on later 68K family members. Re-launch the host with the desired CPU level (if exposed):

```powershell
dotnet run --project src\Apps\DapMachineHost -- `
    --machine generic68k --cpu-level M68010 …
```

> **Note:** as of this writing the `--cpu-level` flag may not be exposed by DapMachineHost. If not, edit `Generic68KMachine.cs` parameterless ctor to use the level you want OR add the flag (~10 LOC). Skip this section if the level can't be changed.

### 13.1 — M68010 — MOVEC visible, RTD works

**Action:** disassemble a program with `MOVEC VBR, A0` (opcode `$4E7A 8801`) and `RTD #16` (opcode `$4E74 0010`).

**Expected:** disassembler renders both correctly. CPU executes them without traps.

### 13.2 — M68020 — MSP register, scaled index addressing

**Action:** scopes/variables now show MSP. Disassemble a `MOVE.L D0, (A0, D1.W*4)` (scaled index — 68020+ only). Verify the index-scale factor is decoded.

### 13.3 — M68040 — FPU registers

**Action:** scopes show FP0–FP7, FPCR, FPSR, FPIAR. Run a small FPU program (`FMOVE.D #1.0, FP0`). Verify FP0 reads as `0x3FF0000000000000`.

---

## 14 — Exit / cleanup

### 14.1 — Disconnect

**Action:** issue DAP `disconnect`.

**Expected:** client cleanly closes the socket. Host stays running (REPL still responsive).

### 14.2 — Terminate the host

**Action:** in the host REPL, type `exit` (or Ctrl-C).

**Expected:** host prints `Goodbye.` and exits 0.

**Verify:** port 4711 is free again (`netstat -ano | findstr 4711` empty).

---

## Appendix A — Test programs (hex dumps)

All addresses are byte addresses. Save each as a binary file and load with `--load <file>@<addr>`. The vector file (A.0) is shared by every test that doesn't override vectors $0..$3FF.

### A.0 — Default vector table (8 bytes)

Load at `0x0`. Sets SSP = `$000FFFFC` and reset PC = `$00001000`.

```
00 0F FF FC 00 00 10 00
```

### A.1 — Smoke (Section 1)

Load at `0x1000`. 6 bytes.

```
4E 71 4E 71 60 FE
```

`NOP` `NOP` `BRA *`

### A.2 — Basic JSR/RTS

Load at `0x1000`. 20 bytes.

```
4E B9 00 00 10 10 60 FE 00 00 00 00 00 00 00 00
70 77 4E 75
```

`JSR ($1010).L` `BRA *` (pad) `MOVEQ #$77, D0` `RTS`

### A.3 — Nested JSR/JSR (3-deep)

Load at `0x1000`. 36 bytes.

```
4E B9 00 00 10 10 60 FE 00 00 00 00 00 00 00 00
4E B9 00 00 10 20 4E 75 00 00 00 00 00 00 00 00
70 99 60 FE
```

MAIN JSRs SUB1; SUB1 JSRs SUB2; SUB2 loads D0=$FFFFFF99 and idles.

### A.4 — BSR.W

Load at `0x1000`. 20 bytes.

```
61 00 00 0E 60 FE 00 00 00 00 00 00 00 00 00 00
70 55 4E 75
```

`BSR.W +$0E` (callerPc=$1000, returnPc=$1004) → `MOVEQ #$55, D0` `RTS`.

### A.5 — Recursion (depth 4)

Load at `0x1000`. 34 bytes.

```
70 03 4E B9 00 00 10 10 60 FE 00 00 00 00 00 00
4A 00 67 0C 53 00 4E B9 00 00 10 10 4E 75 00 00
4E 75
```

D0=3; JSR RECURSE @ $1010; idle. RECURSE: TST.B D0; BEQ base (+12); SUBQ.B #1, D0; JSR self; RTS. base @ $1020: RTS.

### A.6 — MOVEM save/restore

Load at `0x1000`. 52 bytes.

```
20 3C 11 11 11 11 22 3C 22 22 22 22 24 3C 33 33
33 33 26 3C 44 44 44 44 20 7C 00 00 AA AA 48 E7
F0 80 70 00 72 00 74 00 76 00 41 F8 00 00 4C DF
01 0F 60 FE
```

Seeds D0=$11111111, D1=$22222222, D2=$33333333, D3=$44444444, A0=$0000AAAA; MOVEM.L D0-D3/A0,-(A7); MOVEQs/LEA to trash registers; MOVEM.L (A7)+, D0-D3/A0; BRA *.

### A.7 — TRAP #5

Load at `0x1000`. 8 bytes program + 4 bytes handler at $1100.

Program @ $1000:
```
4E 71 4E 45 4E 71 60 FE
```

Handler @ $1100:
```
70 7B 4E 73
```

Vector for TRAP #5 lives at $94. Either:
- Pre-seed via a 4-byte file: `00 00 11 00`, load at `0x94`, OR
- `mem.write 0x94 0x00000000 0x11000000` from the REPL after attach (note byte order).

### A.8 — A-line emulator trap

Program @ $1000:
```
A0 00 4E 71 60 FE
```

Handler @ $1100:
```
70 55 4E 73
```

Vector $28 → $00001100.

### A.9 — Nested trap (TRAP inside JSR)

Program @ $1000:
```
4E B9 00 00 10 10 60 FE 00 00 00 00 00 00 00 00
4E 45 4E 75
```

Handler @ $1100:
```
70 7B 4E 73
```

Vector $94 → $00001100.

### A.10 — Divide-by-zero

Program @ $1000:
```
22 3C 00 00 00 00 20 3C 00 00 12 34 80 C1 60 FE
```

`MOVE.L #0, D1` `MOVE.L #$1234, D0` `DIVU.W D1, D0` `BRA *`

Handler @ $1100: `70 DA 4E 73`. Vector $14 → $00001100.

### A.11 — STOP

Program @ $1000:
```
4E 72 27 00 4E 71 60 FE
```

`STOP #$2700` `NOP` `BRA *`. The NOP is post-STOP — only reachable via wake-from-IRQ.

### A.12 — stepOut + TRAP-mid-SUB

Program @ $1000:
```
4E B9 00 00 10 10 4E 71 60 FE 00 00 00 00 00 00
4E 71 4E 45 4E 75
```

Handler @ $1100: `4E 73` (just RTE). Vector $94 → $00001100.

### A.13 — Stale stepOut (corrupted-return)

Program @ $1000:
```
4E B9 00 00 10 20 4E 71 4E 71 4E 71 4E 71 4E 71
70 DD 60 FE 00 00 00 00 00 00 00 00 00 00 00 00
1F 7C 00 0E 00 03 4E 75
```

JSR → SUB at $1020; SUB does `MOVE.B #$0E, 3(A7)` then RTS → diverts to $100E (REDIRECT).

### A.14 — Adversarial: corrupted-return during nested unwind

Program @ $1000:
```
4E B9 00 00 10 20 4E 71 4E 71 4E 71 4E 71 4E 71
70 EE 60 FE 00 00 00 00 00 00 00 00 00 00 00 00
4E B9 00 00 10 40 4E 75 00 00 00 00 00 00 00 00
00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
1F 7C 00 0E 00 07 4E 75
```

SUB2 (@ $1040) writes $0E to A7+7 — SUB1's pushed PC low byte. SUB1 RTSs → REDIRECT at $100E.

### A.15 — Adversarial: 4× self-modifying loop

Program @ $1000:
```
72 04 4E B9 00 00 10 20 53 01 66 F6 60 FE 00 00
00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
1F 7C 00 08 00 03 70 DA 4E 75
```

`MOVEQ #4, D1; loop: JSR SUB; SUBQ.B #1, D1; BNE loop; BRA *`. SUB (@ $1020): idempotent corruption + sentinel + RTS.

### A.16 — Adversarial: corrupted recursion 3-deep

Program @ $1000:
```
72 03 4E B9 00 00 10 20 4E 71 4E 71 4E 71 4E 71
70 CC 60 FE 00 00 00 00 00 00 00 00 00 00 00 00
53 01 67 06 4E B9 00 00 10 20 4E 75 1F 7C 00 10
00 0B 4E 75
```

RECUR (@ $1020): SUBQ.B #1, D1; BEQ base (+6); JSR self; RTS. base (@ $102C): `MOVE.B #$10, 11(A7)` (corrupt outermost frame) + RTS → outermost return diverts to REDIRECT at $1010.

### A.17 — Adversarial: TRAP during corrupted unwind

Program @ $1000:
```
4E B9 00 00 10 20 4E 71 4E 71 4E 71 4E 71 4E 71
70 DD 60 FE 00 00 00 00 00 00 00 00 00 00 00 00
1F 7C 00 0E 00 03 4E 45 4E 75
```

SUB (@ $1020): corrupts return; TRAP #5; RTS (pulls corrupted PC → REDIRECT). Handler @ $1100: `4E 73`. Vector $94 → $00001100.

---

## Appendix B — Vector table reference

Critical 68000 vectors (offsets = vector_number × 4):

| Vector | Offset | Cause                          | Notes                              |
|--------|--------|--------------------------------|------------------------------------|
| 0      | $00    | Reset SSP                      | Loaded into SSP on reset           |
| 1      | $04    | Reset PC                       | Loaded into PC on reset            |
| 2      | $08    | Bus error                      | Bus-error frame format             |
| 3      | $0C    | Address error                  | Bus-error frame format             |
| 4      | $10    | Illegal instruction            | $4AFC is the canonical opcode      |
| 5      | $14    | Divide by zero                 | DIVU/DIVS trap                     |
| 6      | $18    | CHK / CHK2                     |                                    |
| 7      | $1C    | TRAPV                          |                                    |
| 8      | $20    | Privilege violation            | User-mode supervisor opcode        |
| 9      | $24    | Trace                          | T1 bit set                         |
| 10     | $28    | A-line                         | `$Axxx` opcode — push-PC = PPC     |
| 11     | $2C    | F-line                         | `$Fxxx` opcode — push-PC = PPC     |
| 24     | $60    | Spurious                       |                                    |
| 25–31  | $64–7C | Autovectors level 1–7          | Default IRQ vectors                |
| 32–47  | $80–BC | TRAP #0–#15                    | TRAP #5 is at offset $94           |
| 64+    | $100+  | User-defined / device vectors  |                                    |

Seed via `--load file@addr` or `writeMemory`. 4 bytes per vector, big-endian.

---

## Appendix C — Expected-vs-actual log template

Copy-paste this skeleton into a fresh markdown file at the start of testing; fill in per-step actuals.

```markdown
# DAP Manual Test Run — MC68K — <DATE>

**Tester:** <name>
**Host build:** <git sha>
**Client:** <VS Code / GUI / DapClient / MCP>
**CPU level:** M68000 (default) / M68010 / M68020 / M68040

## Section 1 — Launch & attach
- [ ] 1.1 Launch the host                  — PASS / FAIL — <notes>
- [ ] 1.2 Attach the DAP client            — PASS / FAIL
- [ ] 1.3 Confirm symbols loaded            — PASS / FAIL

## Section 2 — Basic execution control
- [ ] 2.1 Step over a single NOP            — PASS / FAIL
- [ ] 2.2 Step over another NOP             — PASS / FAIL
... (one line per step) ...

## Failures detail

### N.M — <title>
**Expected:** …
**Actual:** …
**Server log lines around the failure:**
…
**Client message:** …

## Summary
- Total steps: 80
- Pass: __
- Fail: __
- Skipped (N/A on this CPU level / bus): __
```

---

## X — Validation findings (2026-05-29, closed 2026-05-30)

A focused subset of this plan was driven end-to-end against a live `dapmachine` host via MCP DAP tools, with the smoke program from §1.1 mounted. Sections **1.2, 2.1, 2.2, 2.5, 4.1, 4.2, 4.7, 6.1, 8.8** observed to pass per the documented expectations. Five small server-side discrepancies surfaced — none were protocol-level failures. **All five are now closed and re-verified live on the wire on 2026-05-30.**

### X.1 — `supportsSetVariable` advertised as `false` ✅ CLOSED

**Where**: `initialize` response capabilities; §1.2 and §4.4 of this plan promise `true`.
**Fix**: `DapSessionOptions.cs` — flag set to `true`.
**Verified**: 2026-05-30 — capabilities response shows `"supportsSetVariable": true`.

### X.2 — `supportsDataBreakpointInfoRequest` advertised as `false` ✅ CLOSED

**Where**: `initialize` response capabilities; §5.5.
**Fix**: `DapSessionOptions.cs` — flag set to `true`.
**Verified**: 2026-05-30 — capabilities response shows `"supportsDataBreakpointInfoRequest": true`.

### X.3 — Individual CCR flag bit-width reported as `8-bit` ✅ CLOSED

**Where**: `variables` request response, scope `Registers`.
**Fix**: `RegisterDetail.cs::registerBits` switch — added `case 1 → return 1` (was falling through to default → 0, then upstream coerced to "8-bit").
**Verified**: 2026-05-30 — X, N, Z, V, C, S, M, T1, T0, Stop, Halted, HasFCOverride all report `type: "1-bit"`.

### X.4 — FPU registers + `TotalCycles` report type `0-bit` ✅ CLOSED

**Where**: `variables` request, scope `Registers`.
**Fix**: `RegisterDetail.cs::registerBits` switch — added `case 16 → return 64` for the `[Register(BitWidth = 64)]`-decorated `ulong`-backed FPU/long fields.
**Verified**: 2026-05-30 — FP0..FP7 and `TotalCycles` all report `type: "64-bit"`.

### X.5 — `disassemble` response `symbol` field is `null` even when one matches ✅ CLOSED

**Where**: `disassemble` response per row.
**Fix**: `DapDebugSession.HandleDisassemble` — added `ISymbolProvider.TryResolveAddress` lookup per row on both the CPU-disassembler path and the byte-record path. Exact hits return the bare symbol; offsets render as `name+0xN`.
**Verified**: 2026-05-30 — disassembly at $1000 returns `"symbol": "MAIN"`, $1002 returns `"symbol": "MAIN+0x2"`, $1004 returns `"symbol": "IDLE"`.

### Not yet validated by this run

Sections 3 (stack trace + symbols nested), 5 (memory ops), 7 (68K-specific exception flows — TRAP / A-line / F-line / DIVU / CHK / privilege / address error), 8 (stack mechanics other than 8.8), 9 (interrupts), 10 (stepOut), 11 (adversarial), 12 (lifecycle), 13 (CPU-level variants).

The full §1-§14 validation needs ~30 minutes of additional MCP drive time. The auto-test suite (`tests/DapIntegration/`, 38 tests) covers the same scenarios programmatically.

---

## Cross-references

- **Per-CPU DAP doc:** `src/CPU/RetroCore.CPU.MC68K/DAP.md`
- **Auto-test catalogue:** `DOCS/DAP_Integration_Test_Report.md` (§ Motorola MC68000)
- **Frame quadruple contract:** `DOCS/ADR/0002-dap-frame-semantics.md`
- **Pure-tracker source-of-truth:** `DOCS/ADR/0001-call-stack-source-of-truth.md`
- **Corruption recovery semantics:** `DOCS/ADR/0003-corrupted-return-robustness.md`
- **8080 smoke procedure (run first):** `DOCS/DAP_Smoke_Test_Procedure.md`
- **GUI client spec:** `DOCS/DAP_GUI_Client_Spec.md`

---

**End of plan.** When a step fails, capture the host's stdout/stderr and the client's protocol log for the 30 seconds around the failure — the JSON request/response pair is usually enough to localise the bug.
