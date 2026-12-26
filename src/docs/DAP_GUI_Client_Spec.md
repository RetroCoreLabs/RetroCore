# RetroCore DAP GUI Debugger — Functional & UX Specification

**Audience:** the LLM (or developer) maintaining a graphical DAP client used to debug RetroCore-emulated machines.
**Purpose:** describe what the GUI must do, what the developer-user expects from it, and the RetroCore-specific contract the UI has to surface so the resulting tool is genuinely useful — not a generic DAP front-end that mostly works but trips on emulator-specific semantics.

This document is intentionally framework-agnostic. Whether the GUI is built with SDL+ImGui, Qt, Avalonia, Electron, or browser-based, the same functional contract applies.

---

## 1 — What this debugger is for

The user is debugging code running inside an emulated CPU. The emulator is a host process (a C# program in RetroCore's case) that owns one or more CPU instances. The CPU runs a guest program in emulated RAM/ROM. The DAP server is an in-process component of the emulator that exposes the CPU's state over a DAP-over-TCP connection.

The debugger user is therefore **not** debugging a native program on the host OS. They are debugging:

- Vintage assembly running on a vintage CPU (8080, Z80, 6502, 6809, 68K, SPARC, ND-100, …).
- Possibly a ROM image (no source code — only disassembly + symbol map).
- Possibly self-modifying / hand-coded firmware that violates modern debugger assumptions.

The GUI must reflect this reality. Several common modern-debugger assumptions (source files exist, threads correspond to OS threads, return addresses are sacred) are wrong here and the UI must not lean on them.

---

## 2 — What the RetroCore DAP server actually provides

### 2.1 Capabilities the server supports

| Capability | Status | Notes |
|---|---|---|
| Instruction breakpoints | ✅ | The workhorse. Hex address list. |
| Function breakpoints | ✅ | Resolved via `ISymbolProvider.TryResolveName`. |
| Source-line breakpoints | ⚠️ | Only when the symbol provider carries source info (rare — stabs/DWARF readers). Most providers don't. |
| Data breakpoints (watchpoints) | ⚠️ | Requires `IWatchpointManager` wired on the machine. Some machines have it, many don't. Check `capabilities.supportsDataBreakpoints`. |
| Step in / over / out | ✅ | `stepOut` uses the pure-tracker `returnPc`. See §10 quirk #2. |
| Step back / reverse continue | ❌ | Not implemented. The server returns an error. |
| Stack trace | ✅ | Innermost-first frame ordering. |
| Variables / scopes | ✅ | Per-frame `Registers` scope from CPU register reflection. |
| Evaluate | ⚠️ | Register-name read only (`A`, `PC`, `SP`). Arithmetic/dereference TBD. |
| Memory read / write | ✅ | Hex byte payload. Supports memory-space prefixes on MMU machines (`virt:`, `phys:`, `ispace:`, `dspace:`, `@PIL`). |
| Disassemble | ✅ | Returns `address` + `instructionBytes` + `instruction` per row. |
| Symbol list | ✅ | All known address→name pairs. |
| Threads | ⚠️ | Always reports one thread (id=1) today. Multi-thread when ADR 0004 lands. |
| Modules | ❌ | No module concept in RetroCore (no dynamic loaders today). |
| Loaded sources | ⚠️ | Reports source files only when the symbol provider carries them. |
| Restart | ⚠️ | Resets the CPU; doesn't reload the ROM (host loads ROMs, not DAP). |
| `output` events (DAP REPL) | ✅ | Tracer + diagnostics + future divergence warnings (ADR 0005). |

### 2.2 Capabilities the server does NOT support — common mistakes

- **`launch` request** — RetroCore hosts (`DapMachineHost`, `retrocore-cli`, `MachineRunner`) do not accept program-file paths via DAP. The machine and its ROM are decided by the host's command-line flags BEFORE the TCP listener opens. A GUI offering a "Launch program" dialog must either route that to spawning the host process with the right flags, or refuse with a clear message.
- **Reverse execution** — `stepBack` / `reverseContinue` return errors. The GUI must grey the buttons out, not silently fail.
- **Multi-thread** — there is one thread today. The GUI can hard-code thread.id=1 for now, but it should be ready for thread enumeration when ADR 0004 lands.

### 2.3 Server lifecycle reality

The RetroCore DAP server:
- Lives **inside the emulator host process** — it is NOT a separate adapter executable.
- Binds TCP on the host's command-line port (default **4711**).
- Stays bound until the host process exits or `dap.stop` is called from the host's CLI.
- Accepts **one** active DAP client at a time today. Multiple connections are queued / rejected (verify per host build).
- Survives client disconnect. The emulator keeps running; the next client to connect picks up where the previous one left off.

---

## 3 — Connection lifecycle the GUI must support

```
        ┌─────────────────────────────────────────────┐
        │  Disconnected                                │
        │   (idle splash / connection dialog)          │
        └─────────────────────────────┬───────────────┘
                                      │ user clicks Connect
                                      ▼
        ┌─────────────────────────────────────────────┐
        │  Connecting                                  │
        │   TCP open, sending `initialize` request     │
        └─────────────────────────────┬───────────────┘
                                      │ server returns capabilities
                                      ▼
        ┌─────────────────────────────────────────────┐
        │  Initialized                                 │
        │   GUI knows server capabilities              │
        │   Sends `attach` (RetroCore) or `launch`     │
        └─────────────────────────────┬───────────────┘
                                      │ server returns success
                                      ▼
        ┌─────────────────────────────────────────────┐
        │  Attached                                    │
        │   GUI may set BPs, send `configurationDone`  │
        └─────────────────────────────┬───────────────┘
                                      │
              ┌───────────────────────┴────────────────────┐
              │                                            │
              ▼                                            ▼
        ┌──────────┐                                ┌──────────────┐
        │  Running │ ◄──── continue / stepIn ────── │   Stopped    │
        │          │ ─── stopped event arrives ───► │   reason:    │
        │          │                                │   breakpoint │
        └──────────┘                                │   step / pause│
                                                    │   entry      │
                                                    │   exception  │
                                                    └──────────────┘
                                                          │
                                                          │ user disconnects
                                                          ▼
                                                  ┌──────────────┐
                                                  │  Terminated  │
                                                  └──────────────┘
```

### 3.1 Required `initialize` arguments

The GUI must send these and respect the server's capability response:

```json
{
  "clientID": "your-debugger-id",
  "clientName": "Your Debugger Name",
  "adapterID": "retrocore-dap",
  "linesStartAt1": true,        // recommended — matches DAP default
  "columnsStartAt1": true,
  "pathFormat": "path",
  "supportsRunInTerminalRequest": false,
  "supportsVariableType": true,
  "supportsMemoryReferences": true,
  "supportsProgressReporting": false,
  "supportsInvalidatedEvent": true   // useful — server emits invalidated on register changes
}
```

### 3.2 `attach` vs `launch` — the distinction the GUI must enforce

| Request | When the GUI should send it |
|---|---|
| `attach` | The emulator is already running. The GUI connects, optionally pauses, inspects state, sets BPs, resumes. **This is the default for RetroCore.** |
| `launch` | The GUI is responsible for starting the emulator from scratch. RetroCore hosts don't currently support this via DAP. If the GUI wants to offer "Launch program", it must spawn the host process itself (e.g., `dotnet run --project src\Apps\DapMachineHost -- --machine X --dap --wait`) and then send `attach` once TCP is up. |

The GUI must default to `attach`. A "Launch new emulator" feature is a higher-level wrapper that ends in `attach`.

### 3.3 `configurationDone` is mandatory

After `attach` succeeds and the GUI has sent all its pre-execution config (initial breakpoints, exception filters, function breakpoints), it MUST send `configurationDone`. Until that arrives, the host may hold the CPU paused at entry (when launched with `--wait`).

---

## 4 — Loading binaries — four paths the GUI must understand

This is one of the most confusing areas for users coming from modern debuggers. RetroCore has **no single "load binary" button**. Code reaches RAM through one of four paths, and the GUI must surface the right one for each scenario.

### 4.1 Path A — the machine loads its own firmware

Most production machines (Dragon32, AppleI, AppleII, MacIIci, Sun3, Sun4m, CPM80) own their ROM/firmware in their constructor. The bytes are already in memory by the time the GUI attaches.

**GUI implication:** when attached to such a machine, the GUI should NOT offer a "Load program" option. Instead it should show "Machine: Dragon 32 — ROM already loaded" in the status bar. Loading a program would corrupt the working machine.

How to detect this: read `capabilities` and the machine's identity (the GUI can issue an `evaluate` request for a machine-info expression, or fetch a `module` list, or look at `loadedSources`). If the machine reports any sources / firmware regions, treat it as path A.

### 4.2 Path B — the host loads a program from its command line / CLI

Some hosts accept program paths via their startup args or via REPL commands (`mount`, `load`, etc.). This happens BEFORE DAP attach.

**GUI implication:** if the GUI launches the host itself (extending §3.2), it can pass the program path as a host arg. Otherwise, document that the user must mount the program at the host CLI before connecting.

### 4.3 Path C — DAP `writeMemory` after attach

The GUI writes program bytes directly into emulated RAM via repeated `writeMemory` calls, then sets PC to the entry point via `setVariable` / `evaluate`.

**GUI implication — this is the path most users will want.** A "Load binary to address" dialog with:
- File chooser (or hex paste field).
- Target address (defaults to 0 for 8080-class CPUs, to `$F000` for 6502 / 6809 reset-vector area).
- "Set PC to entry" checkbox.
- "Reset CPU and pause" checkbox.

After clicking OK the GUI does:
1. `pause` (if running).
2. Chunked `writeMemory` calls (1KB chunks recommended — DAP responses fit in one TCP frame at this size).
3. `setVariable(PC, <entry>)` (or `evaluate(expression="PC = …")`).
4. Optional `disassemble` to verify the program landed.
5. Leave the CPU paused so the user can set BPs.

### 4.4 Path D — the host has a CLI that supports `mount` / `loadbin` commands

`DapMachineHost` exposes a `cli>` REPL. Commands like `mem.write` or `mount` (if available — check `help`) can load programs.

**GUI implication:** if the GUI offers a "Host CLI" pane (recommended — see §7.11), the user can drop into it and type host commands directly. This is the escape hatch for everything DAP doesn't cover.

### 4.5 What the GUI must NEVER assume

- That `launch` will work (it doesn't on RetroCore — see §3.2).
- That a program file exists on the local filesystem (the user may have only hand-coded hex).
- That the user wants the program loaded at address 0 (varies per CPU).
- That the GUI knows what "the entry point" is (it depends on the program — let the user pick).

---

## 5 — Attaching to a "running process"

For RetroCore, a "process" is an attached machine inside the host. Lifecycle:

```
host process starts
  │
  ▼
machine catalog loaded (no machine attached yet)
  │
  ▼
user attaches a machine (via host CLI: `machine.start <id>` OR via host flag: `--machine <id>`)
  │
  ▼
machine is running (CPU executing) OR paused (if `--wait`)
  │
  ▼
DAP listener opens (via host flag: `--dap` OR via host CLI: `dap.start`)
  │
  ▼
GUI connects, sends `attach`
  │
  ▼
GUI sees one of three states (reported by `threads` + `stackTrace` + the initial `stopped` event):
   • Running freely
   • Paused at entry (because of `--wait`)
   • Paused at a previously-set breakpoint (rare — only if a prior session left BPs)
```

### 5.1 The "pause to attach" UX

A modern-debugger user expects to attach to a running process, click pause, and see the current state. The GUI must support this:

1. `attach` request succeeds → GUI knows it's connected but state is unclear.
2. GUI immediately sends `pause(threadId=1)`.
3. Server emits `stopped` event with `reason: "pause"`.
4. GUI fetches `stackTrace`, `scopes`, `variables` for frame 0.
5. UI lights up.

**Critical:** between `attach` succeeding and the `stopped` event arriving, the GUI is in an indeterminate state. Don't try to read frames or variables — they'll fail. Show a spinner: "Pausing emulator…".

### 5.2 What "frame 0" means when attaching mid-execution

The call stack tracker is **event-sourced** (see §10 quirk #3). It only knows about CALLs that happened **after** the DAP attach. So when the user attaches mid-execution:

- Frame 0 is the current PC — always valid.
- Older frames (i > 0) **may be missing** because they were pushed before attach.

The GUI must surface this. Suggested treatment:

- If `stackTrace` returns only frame 0 when the user expects more, render a placeholder row: `(history before attach — invisible to tracker)`.
- Provide a "Re-attach with --wait" button that quits and relaunches the host with stopOnEntry. That's the only way to recover full history.

### 5.3 The "process is always running" model

Unlike a native OS process, an emulated CPU doesn't have natural sleep / waiting states. It's always running — even when "doing nothing" (NOP loop, HLT). The GUI must:

- Treat `running` and `stopped` as the only states. Don't try to add "waiting on IO" / "sleeping" — those don't exist.
- Display CPU clock speed and instructions-executed counter prominently. Users want to know "is this running fast?".
- Offer a "Run for N instructions then pause" feature. The CPU runs at megahertz; pausing precisely at an event is essential.

---

## 6 — Required UI panels (in priority order)

### 6.1 Source / Disassembly — the main view

The largest panel. Toggle between two modes:

- **Source mode** — only available when the symbol provider returned `loadedSources`. Renders the source file with current-PC line highlighted.
- **Disassembly mode** — the default for ROM debugging. Renders `disassemble` output: address, hex bytes, mnemonic + operands. Current PC highlighted.

**Required features:**
- Step in / over / out buttons in the toolbar above this panel.
- Breakpoint gutter — click to toggle BP at that address.
- "Go to address" / "Go to symbol" search box.
- Follow PC on stop (toggleable).
- Show byte counts and instruction lengths.
- Symbolic annotation: render `0x0010` as `SUB` (or `SUB+0x4`) inline.

**Required keyboard shortcuts:**
- F5 = continue
- F10 = step over
- F11 = step in
- Shift+F11 = step out
- F9 = toggle breakpoint at cursor
- F6 = pause
- Ctrl+F5 = restart (sends `restart` request)

### 6.2 Registers

A flat list of every `[Register]`-decorated property from the CPU's Registers class. The server sends:
- `name` (e.g., `A`, `PC`, `SP`, `BC`).
- `value` as a hex string sized to the register's width (`0x42` for 8-bit, `0xF000` for 16-bit, `0x12345678` for 32-bit).
- Sometimes `type` (`uint8`, `uint16`).

**Required features:**
- Group by register family (Main, Index, Stack, Flags, Control, …) using `[RegisterGroup]` info if provided.
- Edit-in-place via `setVariable` request.
- Highlight registers that changed since the last stop.
- Render flag registers (PSW / CCR / SR) as a bit-decoded view (`Z N V C` checkboxes) — call `evaluate(expression="FLAGS")` and parse, OR use the chip-style register decode if the server exposes it.

### 6.3 Call stack

List frames returned by `stackTrace`, innermost-first (frame 0 = current).

**Required features:**
- Click a frame to make it active. The Registers / Variables panels then show that frame's scope.
- Render frame name per ADR 0002 — `SYMBOL`, `SYMBOL+0xN`, or `0xPC` (hex fallback).
- Annotate interrupt-induced frames (a small icon — they have `callerPc == returnPc`, see quirk #6).
- Annotate frames the server marks with `presentationHint: "subtle"` — these are stale / corrupted per ADR 0005. Render dimmed with a tooltip explaining.
- Show frame ordinals (`#0`, `#1`, …) — essential for deep recursion debugging.
- "Copy frame address" right-click action.

### 6.4 Breakpoints

Tabbed list:
- Instruction BPs (the workhorse — address + verified status).
- Source BPs (only if available).
- Function BPs (name → resolved address).
- Data BPs (watchpoints — only if `supportsDataBreakpoints`).

**Required features:**
- Enable / disable / delete per BP.
- Show hit count per BP.
- "Set BP at address" dialog with auto-complete from the symbol map.
- Indicate one-shot BPs from `stepOut` separately — they should be marked `(temporary)` and disappear after firing. Per ADR 0005, stale one-shots may leak; the GUI should offer a "Clean stale temporary breakpoints" action.

### 6.5 Memory

Hex editor view.

**Required features:**
- Address bar with prefix support (`virt:0x1000`, `phys:0x80000000`, `ispace:0x42`, `0x40@7` for ND-100 PIL 7).
- Editable cells (sends `writeMemory`).
- Search (forward / backward) for byte patterns.
- "Go to PC" and "Go to SP" shortcuts.
- ASCII column.
- Optional disassembly column.
- Highlight stack region (between SP and a sentinel — usually the last LDS / LXI SP value).
- Highlight recently-written addresses (watchpoint candidates).

### 6.6 Console / Output

Shows DAP `output` events.

**Required features:**
- Categorize by `category` field (`console`, `stdout`, `stderr`, `telemetry`).
- Filterable.
- Per ADR 0005 (when implemented), divergence warnings come through here — make them visually distinct (yellow / icon).
- Free-form `evaluate` input for arbitrary expressions when supported.

### 6.7 Threads

Today: always one thread. The panel can be hidden by default. When ADR 0004 lands (multi-context tracker for PILs / supervisor stacks / SMP), this becomes essential.

### 6.8 Symbols

Browser for `debug_symbol_list` output.

**Required features:**
- Filter / search by name.
- Sort by address or name.
- Double-click → go to address in Disassembly panel.
- "Set BP" right-click action.

### 6.9 Protocol inspector

Raw DAP JSON traffic.

**Required features:**
- Filter by direction (sent / received) and type (request / response / event).
- Pretty-printed JSON.
- "Re-send last request" for debugging the server.
- Critical when something goes wrong — the user shouldn't have to enable Wireshark to see what happened.

### 6.10 Server info

Static panel showing the server's `capabilities` response.

### 6.11 Host CLI passthrough — recommended, not required

A small terminal pane that pipes to the host process's stdin/stdout. Lets the user issue host CLI commands (`machine.list`, `dap.status`, `mem.dump`, …) without leaving the GUI.

This is what makes the GUI feel complete — without it, the user has to keep a separate terminal open.

### 6.12 Watch expressions

List of user-pinned expressions evaluated on every stop.

**Required features:**
- Add via right-click "Add to watches" anywhere a register or memory address is selected.
- Re-evaluated automatically on every `stopped` event.
- Show change indicator since previous evaluation.

---

## 7 — Core workflows from the developer's perspective

### 7.1 "I just attached — what now?"

The first 5 seconds matter most. After `attach` succeeds:

1. Pause the CPU automatically (best default — see §5.1).
2. Show the current PC's disassembly with a window of ±20 instructions.
3. Show the register pane populated.
4. Show the (possibly tiny) call stack.
5. Status bar: machine name, CPU type, clock speed, current PC.

The user should immediately see "where am I" without clicking anywhere.

### 7.2 "Set a breakpoint and run to it"

The most common debugger action:

1. User searches symbols in the Symbols panel, finds `INTERRUPT_HANDLER` at `0x0066`.
2. Right-click → "Set breakpoint here".
3. Press F5 (continue).
4. CPU runs; stopped event arrives at $0066.
5. Disassembly panel scrolls to $0066 and highlights the line.
6. Registers update.
7. Call stack updates.

Total clicks: 2. Total keystrokes: 1.

### 7.3 "Step through this function"

1. User F11 (step in) repeatedly OR F10 (step over) when entering CALLs they don't care about.
2. Each step refreshes Registers, updates Disassembly highlight, increments instructions-executed counter.
3. User notices something interesting in a register — clicks it to add to Watches.
4. Continue stepping; Watches show diffs.

### 7.4 "Why did execution go HERE instead of there?"

After a `stopped` event lands at an unexpected PC:

1. User looks at Call Stack. Frame 0 shows the unexpected location; older frames trace back.
2. If the frame is marked `subtle` (ADR 0005), tooltip says "Stack chain may be unreliable — return-PC corruption detected".
3. User opens Memory, navigates to the stack region (highlighted), sees the actual pushed return PCs.
4. User compares: tracker said it would return to $0006; silicon stack says $0007. Now they know self-modifying code rewrote a return.

This is the kind of bug emulated firmware actually has. The GUI must support discovering it.

### 7.5 "I want to run for exactly N instructions"

1. Toolbar button: "Run N instructions".
2. Input field: 1000.
3. CPU runs that many instructions, then stops automatically.
4. Useful for "I know the bug is around 10k instructions in".

This is implemented by the GUI as: arm an internal instruction-count BP (server may not have a direct API — fall back to repeated `stepIn` if needed, batched).

### 7.6 "Inject hex into RAM and execute"

The hand-coded program scenario (§4.3):

1. User clicks "Inject program".
2. Dialog: target address (default 0), hex bytes (multi-line paste), entry PC.
3. GUI pauses CPU.
4. Writes bytes via `writeMemory`.
5. Sets PC via `setVariable` or `evaluate("PC = …")`.
6. Disassembly auto-scrolls to entry PC.
7. User sets BPs and runs.

### 7.7 "Restart the emulator from scratch"

1. Ctrl+Shift+F5 = "Restart".
2. GUI sends `restart` request. Server resets the CPU + clears tracker + clears one-shot BPs (does NOT reload ROM — host owns ROMs).
3. GUI re-fetches initial state.

If the user wants ROM reloaded, they have to restart the host process. The GUI should offer "Restart host process" as a separate action when it manages the host's lifecycle.

### 7.8 "Save / restore state"

Currently unsupported by DAP. Some emulators support save-states; if RetroCore adds this, expose it as a custom request via the GUI's "Custom DAP request" pane (essential debugging escape hatch).

### 7.9 "Disassembly of a region I've never visited"

User types an address in the Disassembly "Go to" box → GUI sends `disassemble(memoryReference=addr, instructionCount=64)` → renders.

The DAP server reads memory live; the GUI does not need to cache.

### 7.10 "Symbolic search"

User types `INT` in a global search → GUI matches in the symbol list AND in the file/folder names from `loadedSources` → returns ranked results.

### 7.11 Right-click context menus

Everywhere. The right-click menu IS the discoverability mechanism for a debugger UI. Required menus:

- **On disassembly line:** Set BP / Run to here / Add address to watches / Copy address / Show this address in Memory / Disassemble from here / Set PC here.
- **On register:** Edit value / Add to watches / Copy hex / Copy decimal / Show as binary / Show as ASCII.
- **On call stack frame:** Switch to this frame / Copy frame address / Run to caller (set BP at caller and continue).
- **On memory cell:** Edit / Watch this address / Set data breakpoint / Copy byte / Copy region.
- **On symbol:** Go to / Set BP / Set BP and continue / Copy address.

---

## 8 — Error handling and recovery

### 8.1 The host disappears

`recv()` returns 0 or socket error. GUI transitions to Disconnected. Don't crash. Offer a "Reconnect" button.

### 8.2 A DAP request fails

Server returns `success: false` with a `message`. Surface it in the Console panel (categorized as `stderr`) AND show a non-modal toast. Never silently swallow.

### 8.3 The CPU enters an illegal state

Some opcodes cause `LastFaultingPC` to be set with a stop reason like `"illegal-instruction"` or `"address-error"`. The GUI must display the stop reason prominently in the status bar — not just "Stopped".

### 8.4 `stackTrace` returns zero frames

Possible. Means the CPU is at frame 0 with no history (just attached, no CALLs yet). Don't blank the panel — show a placeholder: "Frame 0 at $XXXX (no caller history)".

### 8.5 `variables` for a frame returns empty

The Registers scope is empty? Server bug. Re-fetch once. If still empty, log to Protocol panel.

### 8.6 GUI sends a stale `frameId`

Each `stopped` event invalidates the previous frame IDs. GUI must re-fetch frame IDs after every stop before sending `scopes` / `variables`. If a stale ID is sent, the server may return success with empty data — confusing. Strictly invalidate on every stop.

### 8.7 The user sends a step request while the CPU is running

The server may queue it or reject. GUI must disable step buttons whenever `state === "running"`. Re-enable on `stopped`.

---

## 9 — UX polish — the things that make it feel professional

### 9.1 First-launch quality-of-life

- Remember last successful host/port. Default the connect dialog to those values.
- Detect common host processes on the local machine (scan ports 4711–4720). Offer a connect drop-down.
- "New session" wizard: choose CPU → choose machine → choose program path → spawn host + attach. One click from cold start to debugging.

### 9.2 Color and contrast

- BPs in red.
- Current PC line in solid bright background.
- Stale / suspect frames in muted yellow (per ADR 0005).
- Hex values in monospace.
- Recently-changed values in a brief highlight that fades.

### 9.3 Always-visible status

A persistent status bar showing:
- Connection state (color-coded).
- Machine name / CPU type.
- Current PC.
- Instructions executed.
- Clock speed (real-time, derived from `instructionsExecuted` deltas).
- BP count.
- Memory-space mode (for MMU machines).

### 9.4 Drag-and-drop binaries

User drags a `.bin` / `.com` / `.rom` file onto the GUI window → automatic injection dialog opens with the file path pre-filled.

### 9.5 Session persistence

Save and restore:
- Last connected host/port.
- Open panels and their dock layout.
- Set breakpoints (per machine, by symbol name when possible — so they survive ROM changes).
- Watch expressions.
- Disassembly cursor position.

### 9.6 Multi-window support

User opens a second window for the Memory panel on a separate monitor. Common debugger pattern. Should be supported if the UI framework allows.

### 9.7 Performance for deep stacks

For ROMs / firmware that recurse deeply (some interpreters reach hundreds of frames), `stackTrace` should not freeze the UI. Stream the response, render lazily. Test with 1000+ frame depths.

### 9.8 Keyboard-driven by default

A power user should be able to drive the entire debugger from the keyboard. Mouse-only features are second-class. Provide a "Show keybindings" overlay.

---

## 10 — RetroCore-specific quirks the GUI MUST surface

These are documented in `DOCS/ADR/0001..0005.md`. The GUI should not require the user to read them — surface them in the UI when they're relevant.

### Quirk #1 — `Attach` overwrites the rich CallStackTracker

When the host attaches the session, it overwrites whatever rich tracker was previously installed. Symptom: stack trace shows raw hex frame names instead of symbolic ones. The host needs to re-install the tracker.

**GUI surfacing:** if `stackTrace` returns frames with hex-only names but a non-empty symbol list exists, show a yellow banner: "Symbolic frame names unavailable — host may need to re-install symbol provider after DAP attach". Linked help opens the ADR.

### Quirk #2 — One-shot stepOut BPs can leak on corrupted returns

If `stepOut` arms a BP at the recorded return PC and the program corrupts its stack to return elsewhere, the BP never fires and stays in the table.

**GUI surfacing:** track one-shot BPs separately. If a one-shot has been armed for > N seconds without firing, show a yellow indicator: "Step-out target may be stale — return address was corrupted". Offer "Clear stale one-shots".

### Quirk #3 — Tracker history starts at attach time

The call stack only contains CALLs observed AFTER attach.

**GUI surfacing:** when the call stack has fewer frames than the current SP suggests, render a placeholder bottom row: "(history before attach — not tracked)". Tooltip explains.

### Quirk #4 — No reverse execution

`stepBack` returns error. Buttons must be greyed out, not silently fail.

### Quirk #5 — Multi-thread shows only thread 1

For now. Plan for multi-thread when ADR 0004 lands.

### Quirk #6 — Interrupt frames have `callerPc == returnPc`

For a frame pushed by an interrupt (no CALL opcode), the two PCs are equal by definition. A user trained on modern debuggers may flag this as a bug.

**GUI surfacing:** icon next to interrupt-induced frames. Tooltip: "Interrupt-induced — `callerPc == returnPc` by silicon contract (no CALL opcode)".

### Quirk #7 — Symbol map is owned by the host, not by DAP

The GUI cannot upload symbols. If the host has none, the GUI shows hex everywhere. There's no `loadSymbols` request to send.

**GUI surfacing:** if the symbol list is empty, show in the Symbols panel: "Host did not provide a symbol map. To load symbols, restart the host with `--symbols path/to/file.sym`." Link to host docs.

### Quirk #8 — `restart` resets CPU but not ROM

Restarting via DAP zeros the registers, clears the tracker, clears one-shots — but the program in RAM stays. For some scenarios (RAM-loaded code via `writeMemory`) the user expects to re-inject the program after restart. GUI should offer "Restart and re-inject last program" as a separate action.

### Quirk #9 — Memory-space prefixes on MMU machines

ND-100, 68K MMU, SPARC: the same numeric address means different bytes depending on the space. Memory writes / reads / breakpoints accept `virt:`, `phys:`, `ispace:`, `dspace:` prefixes and a `@N` PIL suffix. The GUI must support these in the Memory panel's address bar.

### Quirk #10 — Host process lifecycle is separate from DAP session

When the user closes the GUI, the host keeps running. When the host crashes, the GUI gets a disconnect event but can't restart the host. If the GUI manages the host process lifecycle (via "New session" wizard), it should also offer "Kill host process" as a clear action.

---

## 11 — The "is this a good debugger?" checklist

A self-test for the GUI's owner. If you can answer "yes" to all of these, the tool is genuinely useful.

- [ ] A new user can go from launching the GUI to stopping at a breakpoint in their hand-coded program in under 60 seconds.
- [ ] The disassembly view follows PC automatically by default; the toggle is visible.
- [ ] Breakpoints can be set by clicking a gutter, by typing an address, by clicking a symbol name, and by right-clicking in disassembly.
- [ ] Pressing F5 / F10 / F11 / Shift+F11 / F6 / F9 does what they do everywhere else.
- [ ] When the CPU stops, the registers panel shows ALL registers — including flags decoded into bits.
- [ ] When a value changes, the change is visually obvious (highlight that fades).
- [ ] When the stack trace truncates (mid-execution attach), the user sees an explanation, not a confusing empty space.
- [ ] When a one-shot BP becomes stale, the user is notified.
- [ ] When an MMU-space prefix is required, the address bar supports it.
- [ ] When the host disconnects, the GUI offers reconnect, not a crash.
- [ ] The Protocol inspector shows every DAP message — no silent drops.
- [ ] A keyboard user can navigate the whole UI without touching the mouse.
- [ ] Disassembly + Memory panels feel responsive even on deep stack traces (1000+ frames).
- [ ] The Console / Output panel categorizes `stdout` / `stderr` / `telemetry` correctly.
- [ ] The Symbols panel supports search and "go to address" / "set BP" right-click.

---

## 12 — References

- **`DOCS/ADR/0001-call-stack-source-of-truth.md`** — pure-tracker contract (event-sourced, no history before attach).
- **`DOCS/ADR/0002-dap-frame-semantics.md`** — Frame quadruple contract (`callSitePc` / `returnPc` / `currentPc` / `symbolPc`). The GUI's frame rendering must follow this.
- **`DOCS/ADR/0003-corrupted-return-robustness.md`** — corruption tolerance baseline.
- **`DOCS/ADR/0004-multi-context-tracker.md`** — future multi-thread / PIL / supervisor-stack support. Plan the UI for it.
- **`DOCS/ADR/0005-corruption-recovery-semantics.md`** — frame integrity states (`Clean`, `CorruptedReturn`, etc.) and presentation hints. Render `subtle` frames dimmed.
- **`DOCS/DAP_Integration_Test_Report.md`** — the test suite that defines the server's behavior. If the GUI exhibits behavior that disagrees with one of these tests, the GUI is wrong.
- **`src/Apps/DapMachineHost/README.md`** — the canonical headless host. The GUI's "New session" wizard should produce a command line that matches this README's recipes.
