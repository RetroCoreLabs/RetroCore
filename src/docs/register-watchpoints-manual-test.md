# Register Watchpoints — Manual Test Plan

Manual end-to-end test plan for the register-watchpoint feature across all surfaces:
C# DAP server, the `dap-debugger` MCP, the libdap CLI, and the SDL/ImGui GUI.

Feature reference: `src/CPU/RetroCore.CPU.MC68K/DAP.md` §7.1 and
`~/repos/libdap/docs/register-watchpoints.md`. Condition grammar is parsed **server-side only**
in `src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.RegisterWatch.cs`
(`TryParseRegisterCondition`).

The automated coverage already proves the engine + parsing: the 8 NUnit tests in
`Cpu68KDapRegisterWatchTests.cs` (6) and `Cpu8080DapRegisterWatchTests.cs` (2). This document
covers the **cross-process** paths a human must click/drive.

---

## 0. Prerequisites (build freshness — read first)

The running processes must be on the freshly-built code, or these tests give false negatives.

1. **RetroCore host** — start with MCP + DAP, building Release so it loads fresh NuGet code:
   ```
   cd E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli
   dotnet run -c Release --mcp --dap
   ```
   (If an unrelated machine fails to build, e.g. MacIIci, use `--no-build` to reuse the last
   good Release binaries.) The DAP server listens on TCP **4711**.

2. **dap-debugger MCP server** — must be **restarted** (not just reconnected) to pick up the
   `conditions` param + `debug_watch_register` tool. A long-running server process holds the old
   Python module in memory; kill it and relaunch (`python3 -m mcp_dap_server.server`), then
   reconnect the MCP client.

3. **libdap CLI / GUI** — rebuild:
   ```
   wsl bash -lc 'cd ~/repos/libdap/build && cmake --build . --target dap_debugger'
   wsl bash -lc 'cd ~/repos/libdap/tools/dap-debugger && cmake --build build'
   ```

A machine with registers must be started, e.g. `machine.start sun3` (MC68K, has `USP`, `D0`)
or `machine.start generic8080` (8-bit `A`).

---

## 1. C# server via the dap-debugger MCP

| # | Action | Expected |
|---|--------|----------|
| 1.1 | `debug_connect` host 127.0.0.1 port 4711 | `status: connected`, `supportsDataBreakpoints: true` |
| 1.2 | `machine.start sun3` (retrocore MCP) | machine attached |
| 1.3 | `debug_set_data_breakpoints` variables `["D0"]` (no condition) | one breakpoint, `verified: true`, **id ≥ 0x40000000** (register-watch id range, e.g. `1073741825`) |
| 1.4 | `debug_continue` | stops; `reason: "data breakpoint"`, `description: "register watch"` |
| 1.5 | `debug_watch_register` register `D0` condition `bit 0 -> 1` | verified register watch armed |
| 1.6 | `debug_continue` | stops only when D0 bit 0 rises 0→1 |
| 1.7 | `debug_set_data_breakpoints` variables `["D0"]` condition `["== 0xDEADBEEF"]` (a value boot won't reach) | continue runs without stopping on the watch |

PASS = 1.3 returns an id in the `0x40000000+` range AND 1.4 stops with the register-watch
description. (Confirms `reg:` resolution + arm + fire through the live server.)

---

## 2. libdap CLI (`dap_debugger`)

Connect the CLI to 4711, start a machine, then:

| # | Command | Expected |
|---|---------|----------|
| 2.1 | `watch reg:D0` | "Watchpoint N set at reg:D0 (register)" |
| 2.2 | `watch reg:D0 == 0x50000204` | watchpoint set with that condition |
| 2.3 | `watch reg:D0 bit 27 -> 1` | watchpoint set |
| 2.4 | `watch reg:D0 bit 27 changed` | watchpoint set |
| 2.5 | `info watchpoints` (or `info w`) | lists all the above WITH a populated **Condition** column |
| 2.6 | re-run `watch reg:D0 == 0x1` then `info w` | the conditions on the *earlier* watchpoints are still shown (not wiped) — confirms the condition-persistence fix |
| 2.7 | `continue` | stops when D0 satisfies one of the armed conditions; CLI shows the data-breakpoint stop |

PASS = 2.5 shows conditions, and 2.6 proves earlier conditions survive a re-issue.

---

## 3. SDL/ImGui GUI (`dap_gui_debugger`)

Launch the GUI, connect to 4711, start a machine, pause the CPU.

### 3a. Register right-click

| # | Action | Expected |
|---|--------|----------|
| 3.1 | Variables panel → right-click `D0` | menu has **Break on change**, **Register watch…** |
| 3.2 | Click **Break on change** | a `reg:D0` row appears in Watchpoints tab; continue stops on first change |
| 3.3 | Right-click `D0` → **Register watch…** | dialog opens, Register pre-set to `D0` |

### 3b. The dialog — value mode

| # | Action | Expected |
|---|--------|----------|
| 3.4 | Mode = **matches a value**, op `==`, value `0x50000204` | preview reads `reg:D0  == 0x50000204` |
| 3.5 | add mask `0xFFFF0000` | preview reads `reg:D0  & 0xFFFF0000 == 0x50000204` |
| 3.6 | **Set** | a `reg:D0` row with that condition appears in the Watchpoints tab |

### 3c. The dialog — bit mode (the headline visual feature)

| # | Action | Expected |
|---|--------|----------|
| 3.7 | Mode = **has a bit condition** | a **bit grid** appears, sized to the register width (32 buttons for D0), MSB→LSB |
| 3.8 | observe colours | bits set in D0's current value are **green**; the selected target bit is **blue** |
| 3.9 | click bit **27**, select **-> 1** | preview reads `reg:D0  bit 27 -> 1` |
| 3.10 | **Set**, then continue | stops only when D0 bit 27 rises 0→1 |

### 3d. Watchpoints tab — list / edit / clear

| # | Action | Expected |
|---|--------|----------|
| 3.11 | Watchpoints tab | register rows show `reg:NAME` in Data ID, a **dash** in Address, the **Condition** column populated |
| 3.12 | click **+ Register watch…** | dialog opens with register unselected (pick from dropdown) |
| 3.13 | click **E** on a register row | dialog re-opens pre-filled from that watch's condition |
| 3.14 | change it, **Update** | old row replaced by the edited one |
| 3.15 | **Clear All** | all watchpoints removed |

PASS = the bit grid renders with live colours (3.8) and arming bit 27 → 1 stops correctly (3.10).

---

## 4. Cross-cutting checks

- **Mixed set**: arm a memory watchpoint AND a register watch, then arm a second register
  watch. Confirm the memory watch is **not** lost (the client must re-send both kinds together).
- **Reason/id attribution**: when a register watch fires, the `stopped` event's hit id matches
  the id shown for that row (GUI) / returned by `setDataBreakpoints` (MCP).
- **Hot path**: with NO watch armed, normal run/step performance is unchanged (the armed check
  is a single predicted-false bool in `CheckBreakpointAndHaltIfHit`).

---

## 5. Known limitations to verify, not file as bugs

- A value-match watch fires on the **edge into** the matching state — it will not re-fire while
  the value stays matched. Re-arm or let it leave/re-enter to fire again.
- Register-watch ids are re-issued on every `setDataBreakpoints` (the set is cleared + re-armed);
  clients re-sync ids from the response, so attribution is correct within a session but ids are
  not stable across edits.
- The CLI currently has **no** unwatch/clear-watch command (only `watch` add + `info`). Use the
  GUI **Clear All**, or send an empty `setDataBreakpoints` programmatically.
