# DAP Manual Test Plan — Intel 8080

**Purpose:** human-driven, step-by-step validation of the RetroCore DAP server against the Intel 8080 CPU emulator. Each step lists the action and the expected observable result. Failure at any step means the client and server disagree on the contract — investigate before continuing.

**Estimated time:** ~75 minutes for the full suite; ~10 minutes for the smoke-only path (sections 0, 1, 2, 14). The existing `DOCS/DAP_Smoke_Test_Procedure.md` is the 5-minute version of this document — run that first.

**Convention used throughout this doc:**
- *"In Terminal A"* / *"host REPL"* = the PowerShell window where `dapmachine` is running. Its prompt is `cli>`.
- *"In Terminal B"* / *"client"* = your DAP client (VS Code debug console, dap-debugger GUI command palette, MCP tool call, or C# harness — see §0.4).
- All filesystem paths are Windows-style absolute paths rooted at `E:\Dev\Repos\Ronny\RetroCore`.
- All hex addresses are byte addresses (8080 has no alignment constraints — every address is byte-granular).

**Companion documents:**
- `DOCS/DAP_Smoke_Test_Procedure.md` — 5-minute smoke for the 8080. Run that first to verify the DAP server itself works before exercising this fuller plan.
- `src/CPU/RetroCore.CPU.Intel8080/DAP.md` — protocol surface, frame-quadruple contract, supported commands.
- `DOCS/DAP_Integration_Test_Report.md` — auto-aggregated report of the 37+ Intel 8080 integration tests. This manual plan covers the same scenarios as a human walkthrough plus 8080-only manual exercises not in the auto suite.
- `DOCS/DAP_Manual_Test_Plan_MC68K.md` — sister plan for MC68K. The two share structure; differences here are all driven by 8080 hardware reality (no FPU, no supervisor mode, no exception vector table, RST $00-$38 traps, IM 0 interrupt injection).

**Validation status:** unvalidated — first run pending. Findings get recorded in §X below using the same X.N format as the MC68K plan.

---

## 0 — Prerequisites checklist

### 0.1 — Where everything lives

| Thing | Path |
|---|---|
| Repository root (everywhere this doc says "from the repo root") | `E:\Dev\Repos\Ronny\RetroCore` |
| Host project (the DAP server) | `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost` |
| Host executable (after build) | `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost\bin\Debug\net9.0\dapmachine.exe` |
| Per-CPU DAP doc (read first) | `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Intel8080\DAP.md` |
| Working folder for test binaries | `E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-8080\` |
| DAP listener port (default) | `localhost:4711` |
| Auto-test report (parallel comparison) | `E:\Dev\Repos\Ronny\RetroCore\DOCS\DAP_Integration_Test_Report.md` |

Create the working folder once now and leave it alone for the duration of the test run:

```powershell
# In any PowerShell window:
New-Item -ItemType Directory -Force -Path E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-8080 | Out-Null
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

Open **Terminal A** (PowerShell, not WSL):

```powershell
cd E:\Dev\Repos\Ronny\RetroCore
dotnet build src\Apps\DapMachineHost\DapMachineHost.csproj -c Debug --nologo
```

**Expected:** `Build succeeded. 0 Warning(s). 0 Error(s).` Don't proceed past Section 0 until this is green.

### 0.4 — Pick a DAP client (only need one)

| Client | How to start it | Connection |
|---|---|---|
| **VS Code** (recommended for visual stepping) | Open `E:\Dev\Repos\Ronny\RetroCore` as a folder; create `.vscode\launch.json` per §0.5; press F5 | Auto via launch.json |
| **`dap-debugger` GUI** | `cd ~/repos/libdap/tools/dap-debugger && cargo run` | `localhost:4711` |
| **MCP DAP tools** | In an LLM session that has `mcp__dap-debugger__*` tools | `mcp__dap-debugger__debug_connect host=localhost port=4711` |
| **In-repo `DapClient`** | C# harness against `src/Debugger/RetroCore.Debugger.Dap.Client/` | TCP socket to 4711 |

### 0.5 — VS Code launch.json (if using VS Code as client)

Save as `E:\Dev\Repos\Ronny\RetroCore\.vscode\launch.json`:

```json
{
  "version": "0.2.0",
  "configurations": [
    {
      "name": "Attach to dapmachine (8080, localhost:4711)",
      "type": "debugger-adapter",
      "request": "attach",
      "debugServer": 4711,
      "stopOnEntry": true
    }
  ]
}
```

### 0.6 — Checklist (tick before starting Section 1)

- [ ] `E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-8080\` exists.
- [ ] Section 0.3 build is green (0 errors / 0 warnings).
- [ ] A DAP client is built and ready (one of the four in §0.4).
- [ ] TCP port 4711 is free (`netstat -ano | findstr 4711` returns nothing).
- [ ] You have read `src\CPU\RetroCore.CPU.Intel8080\DAP.md` §5 — Frame quadruple contract. The plan references `callerPc` / `targetPc` / `returnPc` throughout.
- [ ] Two terminals are open: **Terminal A** sitting at `E:\Dev\Repos\Ronny\RetroCore` for the host, **Terminal B** for the client.

> **WSL → Windows note:** if your DAP client is in WSL and the host runs on Windows, replace `localhost` with the Windows host's eth0 IP — `ip route show | grep default` from WSL gives it.

### 0.7 — 8080 reality check

Before you start, internalise how the 8080 differs from the MC68K plan you may already know:

| Concept | MC68K | Intel 8080 |
|---|---|---|
| Reset PC | `LongAt($00000004)` after fetching SSP from `$0` | Hardware-cleared to `$0000`. No vector fetch. |
| Reset SP | `LongAt($00000000)` | Undefined (typically `$0000`). Programs always set SP via `LXI SP,nnnn`. |
| Address width | 24-bit (68000) / 32-bit (020+) | 16-bit (64 KB flat) |
| Data width | 8/16/32 | 8 only |
| Alignment | word/long must be even | none — every byte addressable |
| Endianness | Big-endian | Little-endian for word loads (`LXI`, `LHLD`, etc.) |
| Exception vectors | $00–$3FF (256 four-byte entries) | None. RST $00–$38 are CALL-to-fixed-address opcodes, not vectors. |
| Supervisor mode | S-bit, separate SSP/USP | None. One mode. |
| FPU | optional 68881/882 | None |
| Interrupts | 7 priority levels, autovector / vectored | One INT line + INTE flag. 8080 IM 0 — external hardware injects an opcode (typically `RST n`). |
| Software trap | `TRAP #n` (vectors $80-$BF) | `RST 0..7` — single-byte CALL to `$00, $08, $10, … $38`. |

These shape every section below: §7 covers `RST` traps instead of A-line / F-line / DIVU. §9 drives a queued `RST 1` via the host's `int.fire` REPL command. §8.5 covers `PUSH/POP` order. There's nothing analogous to the 68K's MMU/PMMU or USP/SSP split.

---

## 1 — Launch & attach

> **Reminder from §0.2:** every command labelled "**In Terminal A**" runs in the PowerShell window at `E:\Dev\Repos\Ronny\RetroCore`. Every command labelled "**In Terminal B / client**" runs against the connected DAP client.

### 1.1 — Materialise the smoke test files (Terminal A)

```powershell
cd E:\Dev\Repos\Ronny\RetroCore
$dir = "E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-8080"
# Program at $0000:
#   $0000  31 FF FF    LXI  SP,$FFFF       ; init stack
#   $0003  3E 42       MVI  A,$42          ; MAIN
#   $0005  CD 10 00    CALL $0010          ; -> SUB1
#   $0008  76          HLT                 ; return target
#   $0009  00 00 00 00 00 00 00            ; padding
#   $0010  3C          INR  A              ; SUB1
#   $0011  C9          RET
$prog = [byte[]](0x31,0xFF,0xFF, 0x3E,0x42, 0xCD,0x10,0x00, 0x76,
                 0x00,0x00,0x00,0x00,0x00,0x00,0x00,
                 0x3C, 0xC9)
$sym  = "0x0000 RESET`n0x0003 MAIN`n0x0008 DONE`n0x0010 SUB1`n"
[IO.File]::WriteAllBytes("$dir\smoke.bin", $prog)
[IO.File]::WriteAllText( "$dir\smoke.sym", $sym)
ls $dir
```

**Expected:** two files — `smoke.bin` (18 bytes), `smoke.sym` (~46 bytes).

### 1.2 — Launch the host (Terminal A)

```powershell
dotnet run --project src\Apps\DapMachineHost\DapMachineHost.csproj -- `
    --machine generic8080 `
    --load E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-8080\smoke.bin@0x0000 `
    --symbols E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-8080\smoke.sym `
    --dap --wait
```

**Expected stdout (last five lines):**
```
[host] loaded 18 bytes from 'E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-8080\smoke.bin' at $0000
[host] loaded 4 symbol(s) from 'E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-8080\smoke.sym'
[dap] listening on 0.0.0.0 (all interfaces):4711  (will hold at entry until first continue)
Attached (paused): Generic Intel 8080 (generic8080). …
cli>
```

**Leave this terminal running.** Closing it terminates the DAP server.

### 1.3 — Attach the DAP client (Terminal B)

Pick **one** of the four clients from §0.4. After attach:

**Expected `initialize` response capabilities (key flags):**
- `supportsConfigurationDoneRequest: true`
- `supportsInstructionBreakpoints: true`
- `supportsDataBreakpoints: true`
- `supportsDataBreakpointInfoRequest: true`  *(closed via X.2 on MC68K plan — same server, same flag)*
- `supportsSetVariable: true`  *(closed via X.1)*
- `supportsReadMemoryRequest: true` / `supportsWriteMemoryRequest: true`
- `supportsDisassembleRequest: true`
- `supportsRestartRequest: true` / `supportsTerminateRequest: true`

**Expected `attach` response + events:**
- `success: true`
- `output` event, `category: "console"` — greeting from the host.
- `initialized` event.
- `stopped` event with `reason: "entry"`, `threadId: 1`, `allThreadsStopped: true`.

If attach fails, the `--machine generic8080` resolution failed — check the host stdout for "unknown machine id".

### 1.4 — `threads`

```text
threads()
```

**Expected:** exactly one thread.
```json
{ "threads": [ { "id": 1, "name": "CPU" } ] }
```

### 1.5 — Initial `stackTrace`

```text
stackTrace(threadId=1, startFrame=0, levels=20)
```

**Expected:** exactly one frame. The CPU paused at entry — no CALL has executed, the tracker is empty.

```json
{
  "stackFrames": [
    { "id": <N>, "name": "RESET", "line": 0, "column": 0,
      "instructionPointerReference": "0x0000" }
  ],
  "totalFrames": 1
}
```

If `name` is `0x0000` instead of `RESET`, the symbol file wasn't loaded — re-verify §1.2 stdout shows the "loaded 4 symbol(s)" line.

---

## 2 — Basic execution control

### 2.1 — `continue` until HLT

```text
continue(threadId=1)
```

**Expected sequence on the host stdout:** CPU executes `LXI SP,$FFFF`, `MVI A,$42`, `CALL $0010` (push, jump), `INR A` (A=$43), `RET` (pop, jump back to `$0008`), `HLT` (latches `StopMode.WAIT`). The Run loop bails when WAIT is set.

**Expected event:** `stopped` with `reason: "halt"` (or `"step"` depending on the host's HLT-advance behaviour), `threadId: 1`.

**Expected `stackTrace` after the stop:** one frame at `$0008` (or `$0009`), name `DONE`. The CALL returned cleanly → tracker depth back to 0.

### 2.2 — Restart and `next` (step over)

```text
restart()
```

**Expected:** `success: true`, `stopped` event reason `entry`, PC back at `$0000`.

```text
next(threadId=1)                # step LXI SP,$FFFF
next(threadId=1)                # step MVI A,$42
variables(<Registers scope>)
```

**Expected:** A = `$42`, SP = `$FFFF`, PC = `$0005`.

### 2.3 — `stepIn` into the CALL

```text
next(threadId=1)                # still at $0005? confirm with stackTrace first
stepIn(threadId=1)              # at CALL $0010 — should step into SUB1
```

**Expected after stepIn:** PC = `$0010` (the CALL has executed; the tracker pushed a frame). `stackTrace` returns two frames:

```
frame 0:  name="SUB1"   pc="0x0010"
frame 1:  name="MAIN+0x2"  pc="0x0005"    # callerPc of the CALL
```

The "+0x2" is because `MAIN` is at $0003 and the CALL is at $0005 (`callerPc` − symbol address).

### 2.4 — `stepOut` from SUB1

```text
stepOut(threadId=1)
```

**Expected:** CPU runs INR A + RET; stops at `$0008` (the instruction after the CALL). `stackTrace` returns one frame, name `DONE`. Tracker depth back to 0.

### 2.5 — `pause` mid-run

```text
restart()
# program counter back at $0000
continue(threadId=1)
# while running, immediately:
pause(threadId=1)
```

**Expected:** `stopped` event with `reason: "pause"`. The program is short (the HLT at $0008 ends it), so depending on race timing the pause may land at HLT instead of mid-instruction — that's fine, both demonstrate the pause path is wired.

---

## 3 — Stack trace + symbols

Run the **nested call** program for this section. Replace `smoke.bin` in §1.1 with:

```
$0000  31 FF FF    LXI  SP,$FFFF       ; RESET
$0003  CD 10 00    CALL $0010          ; MAIN  →  L1
$0006  76          HLT                 ; DONE
$0007  00          NOP                 ; padding
$0010  CD 20 00    CALL $0020          ; L1    →  L2
$0013  C9          RET
$0020  3E 99       MVI  A,$99          ; L2
$0022  C9          RET
```

Symbols: `RESET@$0000`, `MAIN@$0003`, `DONE@$0006`, `L1@$0010`, `L2@$0020`.

```powershell
$prog = [byte[]](0x31,0xFF,0xFF, 0xCD,0x10,0x00, 0x76, 0x00,
                 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
                 0xCD,0x20,0x00, 0xC9,
                 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
                 0x3E,0x99, 0xC9)
$sym  = "0x0000 RESET`n0x0003 MAIN`n0x0006 DONE`n0x0010 L1`n0x0020 L2`n"
[IO.File]::WriteAllBytes("$dir\nested.bin", $prog)
[IO.File]::WriteAllText( "$dir\nested.sym", $sym)
```

Relaunch the host with `nested.bin` + `nested.sym`.

### 3.1 — BP at deepest level

```text
setInstructionBreakpoints(breakpoints=[{instructionReference: "0x0022"}])
continue(threadId=1)
# wait for stopped reason="breakpoint"
stackTrace(threadId=1, startFrame=0, levels=20)
```

**Expected three frames, innermost first:**

```
frame 0:  name="L2+0x2"      pc="0x0022"
frame 1:  name="L1+0x3"      pc="0x0013"      # callerPc of CALL at $0010-$0012
frame 2:  name="MAIN+0x3"    pc="0x0006"      # callerPc of CALL at $0003-$0005
```

Note both `L2+0x2` (current PC inside L2) and `L1+0x3` / `MAIN+0x3` (return points, NOT call sites — the 8080 frame quadruple uses `returnPc` for older frames per ADR 0002).

### 3.2 — Partial symbols

Replace the symbol file with only `RESET` and `MAIN` — drop `DONE`, `L1`, `L2`. Reload host. Re-hit the BP at `$0022`.

**Expected stack trace:**
```
frame 0:  name="0x0022"        pc="0x0022"   # no symbol — bare hex
frame 1:  name="0x0013"        pc="0x0013"
frame 2:  name="MAIN+0x3"      pc="0x0006"   # only MAIN resolves
```

Frame names degrade gracefully when no symbol matches.

### 3.3 — `stepOut` collapses one frame

From the BP at $0022:
```text
stepOut(threadId=1)
stackTrace(threadId=1, startFrame=0, levels=20)
```

**Expected two frames** — L2 is gone; frame 0 is now `L1+0x3` (we're at `$0013`).

```text
stepOut(threadId=1)
stackTrace(threadId=1, startFrame=0, levels=20)
```

**Expected one frame** — back at `DONE`.

---

## 4 — Register inspection

Re-launch with the original `smoke.bin` + `smoke.sym` from §1.1. Hit any BP (or just look at the entry-point variables).

### 4.1 — `scopes` enumeration

```text
scopes(frameId=<frame 0 id>)
```

**Expected** at minimum a `Registers` scope and possibly a `Flags` scope. Both have non-zero `variablesReference`.

### 4.2 — `variables` for Registers

```text
variables(variablesReference=<Registers>)
```

**Expected register list (Intel 8080):**

| Name | Type | Notes |
|---|---|---|
| A | `8-bit` | accumulator |
| B, C | `8-bit` each | BC register pair |
| D, E | `8-bit` each | DE register pair |
| H, L | `8-bit` each | HL register pair |
| SP | `16-bit` | stack pointer |
| PC | `16-bit` | program counter |
| F (or FLAGS) | `8-bit` | packed flags |
| SF, ZF, AC, PF, CF | `1-bit` each | individual flag bits |
| InterruptEnable | `1-bit` | INTE flip-flop |

Watch out for: hex-rendered values where width matches the type (A printed as `0x42`, not `0x00000042`).

### 4.3 — Individual flag bit-widths (post-X.3)

The CCR-bit fix from the MC68K X.3 finding lives in `RegisterDetail.cs` — shared by every CPU. Confirm here:

**Expected:** SF / ZF / AC / PF / CF / InterruptEnable all return `type: "1-bit"`. NOT `8-bit`. If any are `8-bit`, the MC68K X.3 fix regressed.

### 4.4 — `setVariable` round-trip

```text
setVariable(variablesReference=<Registers>, name="A", value="0x99")
variables(variablesReference=<Registers>)
```

**Expected:** the response from `setVariable` echoes the new value (`0x99`); the subsequent `variables` confirms it. Step one instruction, then re-read — confirm the new value persists across an execution step.

### 4.5 — Variable scope shape on inner frame

From any frame **deeper than 0** (e.g., inside SUB1 after `stepIn` from §2.3): request `scopes(frameId=<frame 1 id>)`.

**Expected:** the SAME scope shape as frame 0 (8080 has only one register file — there's no per-frame register snapshot). The values match the live register file, NOT a saved snapshot. Document this in the IDE the same way the MC68K plan does.

### 4.6 — Invalid `setVariable`

```text
setVariable(variablesReference=<Registers>, name="A", value="not-a-hex-value")
```

**Expected:** `success: false`, message about parse failure. Registers unchanged.

### 4.7 — Read-only register attempt

```text
setVariable(variablesReference=<Registers>, name="PC", value="0xDEAD")
```

**Expected behaviour:** either succeeds (PC is settable) or fails cleanly with a clear message. **Do NOT** silently no-op. Document whichever path the server takes — that's the contract.

---

## 5 — Memory operations

### 5.1 — `readMemory` flat RAM

```text
readMemory(memoryReference="0x0000", count=16)
```

**Expected:** base64-encoded 16 bytes matching the first 16 bytes of `smoke.bin` (`31 FF FF 3E 42 CD 10 00 76 00 00 00 00 00 00 00`).

### 5.2 — `readMemory` past end of program

```text
readMemory(memoryReference="0x0020", count=16)
```

**Expected:** 16 zero bytes — the rest of RAM is bus-initialised to 0.

### 5.3 — `writeMemory` round-trip

```text
writeMemory(memoryReference="0xC000", data="<base64 of 'DE AD BE EF'>")
readMemory(memoryReference="0xC000", count=4)
```

**Expected:** write reports `bytesWritten: 4`; read returns the same four bytes.

### 5.4 — Memory event after write

If the client subscribes to memory events (`supportsMemoryEvent` is true on the server), the `writeMemory` should emit a `memory` event with `memoryReference: "0xC000"`, `offset: 0`, `count: 4`. The IDE refreshes its memory view automatically.

### 5.5 — Data breakpoint via `dataBreakpointInfo` + `setDataBreakpoints`

```text
dataBreakpointInfo(name="0xC000", variablesReference=null)
# response includes dataId; pass that through:
setDataBreakpoints(breakpoints=[{dataId: "<dataId>", accessType: "write"}])
continue(threadId=1)
# from REPL Terminal A:  mem.write 0xC000 0xAA
```

**Expected:** `stopped` event with `reason: "data breakpoint"` (NOT `"pause"` — the X.0-era race that pre-empted the data BP event was fixed on 2026-05-29). `description` mentions the watched address.

### 5.6 — Disassemble at a hand-written address

After writing `0x3E 0x55` at `$C000`:

```text
disassemble(memoryReference="0xC000", instructionCount=1)
```

**Expected one row:** `instruction: "MVI A,$55"`, `instruction_bytes: "3E 55"`, `address: "0xC000"`, `symbol: null` (no symbol mapped here).

---

## 6 — Disassembly

### 6.1 — Disassemble from RESET

```text
disassemble(memoryReference="0x0000", instructionCount=8)
```

**Expected rows match smoke.bin:**
```
0x0000  LXI  SP,$FFFF       31 FF FF      symbol: RESET
0x0003  MVI  A,$42          3E 42         symbol: MAIN
0x0005  CALL $0010          CD 10 00      symbol: MAIN+0x2
0x0008  HLT                 76            symbol: DONE
0x0009  NOP                 00            symbol: DONE+0x1
...
0x0010  INR  A              3C            symbol: SUB1
0x0011  RET                 C9            symbol: SUB1+0x1
```

### 6.2 — Symbol annotation per row (post-X.5)

X.5 — `symbol` field is populated on every row using nearest-preceding match (exact = bare name, offset = `name+0xN`). Confirm at least three rows carry a non-null symbol field; addresses between symbols carry the preceding symbol's offset form.

### 6.3 — Disassemble crossing into uninitialised RAM

```text
disassemble(memoryReference="0x00FE", instructionCount=4)
```

**Expected:** four rows starting at `$00FE`. The decoder treats bytes as opcodes regardless — uninitialised RAM = `NOP` (0x00). Each row carries `symbol: null` (no symbol covers this range in the smoke fixture).

### 6.4 — Disassemble at an odd offset that splits a multi-byte instruction

```text
disassemble(memoryReference="0x0001", instructionCount=2)
```

**Expected:** row 0 at $0001 disassembles whatever the operand byte at $0001 happens to be when interpreted as an opcode (`FF` = `RST 7`). Row 1 picks up from `$0002`. The disassembler doesn't refuse — it's stateless and starts decoding at whatever byte you give it.

---

## 7 — 8080-specific traps & RST

The 8080 has no exception vector table. The only "trap" mechanisms are the eight `RST` single-byte instructions (`C7, CF, D7, DF, E7, EF, F7, FF` → CALL to `$00, $08, $10, $18, $20, $28, $30, $38`).

### 7.1 — Materialise the RST test program

```
$0000  31 FF FF    LXI  SP,$FFFF       ; RESET
$0003  CD 20 00    CALL $0020          ; MAIN
$0006  76          HLT                 ; DONE
$0008  3E AA       MVI  A,$AA          ; RST1   (executed when RST 1 fires)
$000A  C9          RET
$0020  CF          RST  1              ; SUB executes RST 1
$0021  C9          RET
```

Symbols: `RESET@$0000`, `MAIN@$0003`, `DONE@$0006`, `RST1@$0008`, `SUB@$0020`.

### 7.2 — Step into the `RST 1`

Set BP at `$0020` (entry to SUB). Continue. When stopped:

```text
stepIn(threadId=1)
```

**Expected:** PC = `$0008` (the RST 1 dispatch target). `stackTrace` shows THREE frames:

```
frame 0:  name="RST1"          pc="0x0008"
frame 1:  name="SUB+0x1"       pc="0x0021"
frame 2:  name="MAIN+0x3"      pc="0x0006"
```

The RST pushed `$0021` (return-after-RST) onto the silicon stack AND notified the tracker (`OnCall(callerPc=$0020, targetPc=$0008, returnPc=$0021)`). All three are visible.

### 7.3 — `stepOut` from RST handler

```text
stepOut(threadId=1)
```

**Expected:** PC = `$0021`. Frame collapses to two. The RST handler's RET balanced its push.

### 7.4 — `RST 7` (last vector)

Repeat 7.1-7.3 with `FF` (RST 7 → $0038) instead of `CF` (RST 1 → $0008). Verify the same shape, target address is `$0038`.

### 7.5 — Illegal `HLT` mid-flow (no exception, just halt)

The 8080 has no "illegal instruction" trap — every opcode is defined. The closest thing is `HLT` mid-execution. Set BP after a CALL, step over a `HLT` placed unexpectedly inline:

**Expected:** the `HLT` latches `StopMode.WAIT`. The Run loop bails. `stopped` event reason is `"halt"` or `"step"`. PC reads as `HLT_address` (the host doesn't auto-advance past HLT — `cpu.regs` from REPL confirms the live PC).

### 7.6 — IN / OUT to an unmapped port

The Generic 8080 machine has 256 IO ports all wired to a default sink that returns `$FF` on read, silently swallows writes.

```text
# Set up: MVI A, $42; OUT $80; HLT — write to a port.
# Then: IN $80 returns $FF, NOT $42 (no peripheral remembers it).
```

**Expected:** no DAP event. IO traps are silent — they don't surface as `stopped` events on Generic8080. (A peripheral-rich machine could surface them; that's machine-specific behaviour, not CPU-level.)

---

## 8 — Stack mechanics

### 8.1 — SP after `LXI SP,$FFFF`

From entry, step once. **Expected:** SP = `$FFFF`.

### 8.2 — SP after `CALL $0010`

Step once more (executes the CALL at $0005). **Expected:** SP = `$FFFD` (decremented by 2). PC = `$0010`.

### 8.3 — Stack contents at SP after CALL

```text
readMemory(memoryReference="0xFFFD", count=2)
```

**Expected:** two bytes `08 00` — little-endian `$0008`, the return address (CALL pushes `PC_after_CALL`). The instruction following CALL at `$0005-$0007` is `HLT` at `$0008`.

### 8.4 — SP restored after RET

Step into SUB1, then step over the RET. **Expected:** SP back to `$FFFF`. PC = `$0008`.

### 8.5 — `PUSH B` / `POP B` order

Hand-craft a program:
```
$0000  31 FF FF    LXI  SP,$FFFF
$0003  01 34 12    LXI  B,$1234       ; B=$12, C=$34 (LXI is little-endian)
$0006  C5          PUSH B             ; pushes B then C? or B(high)+C(low)?
$0007  01 00 00    LXI  B,$0000       ; clear BC
$000A  C1          POP  B
$000B  76          HLT
```

Step through. After the PUSH at $0006:
- `readMemory(memoryReference="0xFFFD", count=2)` → expected `34 12` (8080 stack stores in little-endian — same order as LXI's immediate).
- After POP B at $000A: B = `$12`, C = `$34` (restored).

### 8.6 — Push beyond `$0000` (stack underflow / wrap)

```
$0000  31 01 00    LXI  SP,$0001      ; SP=1 — one byte from wrap
$0003  C5          PUSH B             ; needs 2 bytes — writes to $0000 and wraps to $FFFF
$0004  76          HLT
```

After step:
- SP = `$FFFF` (wrapped).
- `readMemory($0000, 1)` and `readMemory($FFFF, 1)` show the two halves of the pushed BC.

The 8080 has no stack-bound check — SP wraps in 16-bit. **Expected:** no DAP event, no exception. Just the documented wrap behaviour.

### 8.7 — `XTHL` (eXchange Top of stack with HL)

Hand-craft:
```
$0000  31 FF FF    LXI  SP,$FFFF
$0003  21 34 12    LXI  H,$1234       ; H=$12, L=$34
$0006  E5          PUSH H             ; $FFFE/$FFFD = 34 12
$0007  21 78 56    LXI  H,$5678       ; H=$56, L=$78
$000A  E3          XTHL               ; swap HL with top of stack
$000B  76          HLT
```

After XTHL:
- H = `$12`, L = `$34` (popped from stack)
- `readMemory(memoryReference="0xFFFD", count=2)` → `78 56` (HL value got pushed)
- SP unchanged at `$FFFD`.

**Expected:** XTHL is observable via DAP register read AND memory read. Both must agree.

### 8.8 — Corrupted return address

This is the canonical scenario from `DOCS/DAP_Smoke_Test_Procedure.md` §11-§13:

```
$0000  31 FF FF    LXI  SP,$FFFF      ; RESET
$0003  CD 10 00    CALL $0010          ; MAIN
$0006  76          HLT                 ; DONE (real return target)
$0007  3E EE       MVI  A,$EE          ; REDIRECT (corrupted return lands here)
$0009  76          HLT
$0010  3E 07       MVI  A,$07          ; SUB
$0012  32 FD FF    STA  $FFFD          ; overwrite PCL on stack: $06 → $07
$0015  C9          RET                 ; will pop $0007 instead of $0006
```

Set BP at `$0015`. Continue. At BP:
- `stackTrace` shows two frames: `SUB` and `MAIN+0x3`.
- `readMemory($FFFD, 2)` returns `07 00` — the corruption is visible.
- The TRACKER recorded `returnPc=$0006`; the SILICON stack now has `$0007`. ADR 0003 says: tracker is the source of truth for the call-graph, BUT execution follows silicon — so the RET will land at `$0007`.

Step (`next`). **Expected:** PC = `$0007`, NOT `$0006`. Then execute `MVI A,$EE`; `variables` shows A = `$EE`. The REDIRECT path executed.

This is THE smoke-level proof of ADR 0001 / 0003 — the tracker and silicon are decoupled and the divergence is observable from DAP.

---

## 9 — Interrupts

The 8080's interrupt model: single INT line + INTE flip-flop. `EI` sets INTE; `DI` clears it. External hardware asserts INT and the CPU, if INTE=1, accepts and reads one opcode off the bus — almost always `RST n` (CF, D7, …, FF) so the CPU CALLs to `$00…$38`.

The DapMachineHost provides a REPL command `int.fire <opcode>` (Terminal A) to inject the next interrupt-acknowledge opcode. The default is `CF` (RST 1 → $0008).

### 9.1 — `int.fire` with INTE clear

Materialise:
```
$0000  31 FF FF    LXI  SP,$FFFF
$0003  F3          DI                  ; INTE=0
$0004  00          NOP                 ; loop
$0005  C3 04 00    JMP  $0004          ; spin
```

Symbols: `RESET@0`, `MAIN@$0003`, `LOOP@$0004`.

Launch. Continue. In Terminal A type `int.fire CF`. **Expected:** nothing happens. INTE=0 — the interrupt is queued but not accepted. PC stays in the loop.

### 9.2 — `int.fire` with INTE set

Replace `F3 DI` with `FB EI` (INTE=1). Restart, continue. In Terminal A type `int.fire CF`.

**Expected:**
- CPU accepts the interrupt on the next instruction boundary.
- Pushes return address (current PC after the interrupted instruction).
- Notifies the tracker via `OnCall(callerPc=<approximate>, targetPc=$0008, returnPc=<pushed>)`.
- If a BP is set at `$0008`, the host stops on it with reason `"breakpoint"`. Otherwise the CPU continues executing from `$0008`.

`stackTrace` shows two frames: handler at `$0008` and the interrupted location at the spin loop.

### 9.3 — Nested interrupt

Pattern: handler at `$0008` does `EI` early then a long sequence. While stopped inside, `int.fire CF` again.

**Expected:** the second interrupt is accepted; tracker depth grows to 3 (handler-2 / handler-1 / MAIN). `stepOut` collapses one level at a time.

### 9.4 — Interrupt with corrupted handler return

Set the handler's first byte to `32 FD FF` (`STA $FFFD`) to overwrite the pushed return address before the RET — same corrupted-return pattern as §8.8 but driven by an interrupt instead of an explicit CALL.

**Expected:** the divergence is symmetric — tracker reports the originally-pushed `returnPc`, silicon executes the rewritten one. Both visible from DAP.

### 9.5 — Disable from inside the handler

Handler executes `DI` before RET. After RET, `int.fire CF` is silent again until the next `EI` in main code.

**Expected behaviour:** INTE state visible in the `Registers` scope's `InterruptEnable` flag (per §4.2). Watching that bit toggle as you step through `EI` / `DI` is a useful sanity check.

---

## 10 — stepOut robustness

### 10.1 — `stepOut` from outermost frame

After §1.3's initial pause (one frame, depth 0):
```text
stepOut(threadId=1)
```

**Expected:** the server doesn't crash. The behaviour is server-defined — likely either run-to-HLT or step-one-instruction-then-stop. Both acceptable; document which path the server takes.

### 10.2 — `stepOut` after the call has already returned

Step until SUB1's RET has executed (you're now at `$0008` with depth 0). Issue `stepOut`. **Expected:** same as 10.1 — graceful no-op equivalent.

### 10.3 — `stepOut` after `stepOver`-ing a CALL

After `next` over a CALL (which auto-resolves the call and lands on the instruction after it without breaking into the subroutine), depth is unchanged. `stepOut` from there behaves as if no inner frame ever existed.

### 10.4 — `stepOut` during a corrupted-return scenario

§8.8 setup: BP at `$0015`. `stepOut`. **Expected:** CPU runs the RET (lands at `$0007`, the corrupted PC). `stopped` event arrives. PC = `$0007`. **Tracker depth = 0** — the OnReturn happened on RET even though silicon went to the wrong place.

This is the key ADR 0003 visibility test: the DAP `stackTrace` after stepOut on a corrupted RET shows ONE frame at `$0007` (or the corresponding symbol+offset), NOT two. The tracker correctly drained even though execution diverged.

---

## 11 — Adversarial scenarios

### 11.1 — Self-modifying code rewriting the next instruction

```
$0000  31 FF FF    LXI  SP,$FFFF
$0003  3E 00       MVI  A,$00         ; about to be rewritten
$0005  32 04 00    STA  $0004         ; STA modifies the byte at $0004 (the $00 operand)
$0008  76          HLT
```

Set BP at `$0008`. Continue. **Expected:** at the BP, `readMemory($0003, 2)` shows `3E 00` (the `MVI A,$00` opcode + its now-zeroed operand). `disassemble($0003, 1)` returns `MVI A,$00`. Step-back is NOT supported on 8080 (no reverse execution), so the original byte is gone — the host shows current state only.

### 11.2 — Code that JMPs into the middle of an instruction

```
$0000  31 FF FF    LXI  SP,$FFFF
$0003  C3 06 00    JMP  $0006         ; jump into the OPERAND of MVI below
$0006  3E AA       MVI  A,$AA
```

After the JMP, PC = `$0006`. The fetched opcode is `3E` (MVI A) — `disassemble($0006, 1)` returns `MVI A,$<next byte>` where the operand is `$AA`. Continuing executes MVI A,$AA.

But change `$0006` to `$0007` (jump one past the MVI opcode) — now PC = `$0007`, the fetched byte is `AA` which is `XRA D` (XOR A with D). The disassembler doesn't care that you jumped into the middle of an instruction.

**Expected:** the disassembler is purely byte-stream, not flow-aware. This is correct behaviour for an 8080 debugger.

### 11.3 — Deep recursion that exhausts the stack

Hand-craft an infinite-recursion program (`CALL` to self with no base case). Set BP after ~100 CALLs.

**Expected:** tracker depth grows monotonically. The frame quadruple chain is preserved (every `callerPc` / `returnPc` pair). `stackTrace` returns up to `levels` frames; `totalFrames` reflects the true depth. Stack wraps in 16-bit address space — eventually pushed return addresses start overwriting program code, and the program self-corrupts. Document where the host notices vs ignores this.

### 11.4 — RET with empty tracker (silicon push without tracker push)

Pre-load the silicon stack manually:
```
$0000  31 FF FF    LXI  SP,$FFFF
$0003  21 00 80    LXI  H,$8000       ; pseudo-return address
$0006  E5          PUSH H             ; manually push $8000
$0007  C9          RET                 ; RET pops $8000 even though no CALL pushed it
```

**Expected:** at the RET, tracker depth = 0 (no `OnCall` happened). Silicon PC goes to `$8000`. `stackTrace` shows ONE frame at `$8000` — the tracker treats this as an "orphan return", per ADR 0003.

### 11.5 — Concurrent BP fire + pause

Set 5+ instruction BPs. Continue. Issue `pause` from the client a few ms after continue.

**Expected:** ONE `stopped` event arrives. Either reason `"breakpoint"` (the BP won the race) or reason `"pause"` (the pause won). Never both, never duplicate events. This protects against the duplicate-event race that was closed on 2026-05-29 for data BPs (see X.0 in MC68K plan).

---

## 12 — Lifecycle

### 12.1 — `disconnect(terminateDebuggee=false)`

```text
disconnect(terminateDebuggee=false)
```

**Expected:** `success: true`. `terminated` event arrives. The host process keeps running. The next reconnect resets the tracker and BPs.

### 12.2 — Reconnect

```text
debug_connect(host=localhost, port=4711)
initialize / attach
threads / stackTrace
```

**Expected:** fresh state. Tracker depth 0. BPs from the previous session are CLEARED (BP state lives in the debug session, not the host).

### 12.3 — `restart`

```text
restart()
```

**Expected:** `stopped` event reason `entry`. PC = `$0000`. Memory unchanged (the `--load` files are not re-applied — `restart` is a CPU reset, not a host relaunch).

### 12.4 — `terminate`

```text
terminate()
```

**Expected:** `terminated` event. The host RETAINS the DAP listener and accepts a new client connection — `terminate` ends the debug SESSION, not the host process. (Different from `disconnect(terminateDebuggee=true)` which the 8080 host may not honour at all for this machine.)

### 12.5 — Host shutdown (Terminal A)

In Terminal A, type `exit` at the `cli>` prompt, or Ctrl+C.

**Expected:** clean shutdown; exit code 0. Any connected client receives a `terminated` event and a transport close.

---

## 13 — CPU-level variants

The Intel8080 package also emulates the 8085. Pass `--cpu-level 8085` to switch.

### 13.1 — Launch as 8085

```powershell
dotnet run --project src\Apps\DapMachineHost\DapMachineHost.csproj -- `
    --machine generic8080 `
    --cpu-level 8085 `
    --load …\smoke.bin@0x0000 `
    --symbols …\smoke.sym `
    --dap --wait
```

**Expected stdout:** `Attached (paused): Generic Intel 8080 (generic8080) [8085]`. The `--cpu-level` echoes back.

### 13.2 — 8085-specific flags

The 8085 adds two flags the 8080 doesn't have:
- **X5 (V flag)**: overflow indicator
- **K (X5 flag)**: signed comparison sign

**Expected:** `variables` for the `Registers` scope on an 8085 shows V and K as additional `1-bit` entries. On the plain 8080 they are absent.

### 13.3 — 8085-specific opcodes

The 8085 added `RIM` (Read Interrupt Mask, opcode `$20`) and `SIM` (Set Interrupt Mask, opcode `$30`). On the plain 8080 these are NOPs (or undefined depending on silicon). On the 8085 they execute meaningfully.

Step through a `RIM` instruction on the 8085 build. **Expected:** A register reflects the interrupt mask state.

### 13.4 — Cycle count differences

Some instructions differ in cycle count between 8080 and 8085 (e.g., `RST` = 11 cycles on 8080 vs 12 on 8085). Run a tight loop and read `TotalCycles` via `variables`. Compare against the same program on the other variant.

**Expected:** the cycle counts differ measurably. Document the delta for the test program.

---

## 14 — Exit / cleanup

### 14.1 — Disconnect cleanly

`disconnect(terminateDebuggee=false)` from Terminal B (as in §12.1).

### 14.2 — Shut down the host

`exit` at the `cli>` prompt in Terminal A.

### 14.3 — Inspect the host log

The host wrote stdout + stderr to the terminal. Capture and archive if you saw any failure: `Get-History | Out-File …\manual-8080-run-log.txt`.

### 14.4 — Wipe the test directory (optional)

```powershell
Remove-Item -Recurse -Force E:\Dev\Repos\Ronny\RetroCore\test-runs\manual-8080
```

### 14.5 — Report findings

If any expected outcome diverged from observed, file in §X below with the same `X.N` format the MC68K plan uses. Cite: which step failed, what was observed, the fix sketch.

---

## X — Validation findings

*To be populated on first run. Use the same `X.N` format as `DAP_Manual_Test_Plan_MC68K.md` §X:*

```
### X.N — <one-line title>

**Where**: which step / DAP message.
**Plan §X.Y**: what was expected.
**Reality**: what the server actually returned.
**Symptom**: user-visible impact.
**Fix sketch**: short pointer at the code site to change.
```

*The five MC68K findings (X.1 — supportsSetVariable, X.2 — supportsDataBreakpointInfoRequest, X.3 — 1-bit width, X.4 — 64-bit width, X.5 — disassemble symbol annotation) all live in shared server code (`DapSessionOptions.cs`, `RegisterDetail.cs`, `DapDebugSession.HandleDisassemble`). They were closed on 2026-05-30 — confirm by inspection while running this plan; they should NOT reappear here.*

---

## Cross-references

- **Per-CPU DAP doc:** `src/CPU/RetroCore.CPU.Intel8080/DAP.md`
- **Auto-test catalogue:** `DOCS/DAP_Integration_Test_Report.md` (§ Intel 8080)
- **Sister plan (MC68K):** `DOCS/DAP_Manual_Test_Plan_MC68K.md`
- **Frame quadruple contract:** `DOCS/ADR/0002-dap-frame-semantics.md`
- **Pure-tracker source-of-truth:** `DOCS/ADR/0001-call-stack-source-of-truth.md`
- **Corruption recovery semantics:** `DOCS/ADR/0003-corrupted-return-robustness.md`
- **5-minute smoke (run before this plan):** `DOCS/DAP_Smoke_Test_Procedure.md`
- **GUI client spec:** `DOCS/DAP_GUI_Client_Spec.md`

---

**End of plan.** When a step fails, capture the host's stdout/stderr and the client's protocol log for the 30 seconds around the failure — the JSON request/response pair is usually enough to localise the bug.
